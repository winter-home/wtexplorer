using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 셸 메뉴의 항목 하나다. Text의 「&」는 셸의 표기 그대로다.
internal sealed record ShellMenuItem(uint Id, string Text, ImageSource? Icon, bool IsEnabled, bool IsChecked);

// 뷰가 내주는 선택이나 바탕(빈 곳)의 셸 메뉴다. 화면에 띄우지 않고 항목을 읽거나 실행하는 데만 쓴다.
internal sealed class ShellMenu : IDisposable
{
    public const string NewFolder = "NewFolder";

    public const string OpenInNewTabText = "새 탭에서 열기";

    private const string SortAscending = "sortascending";

    private const uint FirstId = 1;
    private const uint LastId = 0x7fff;

    private readonly IShellView _view;
    private readonly IContextMenu _menu;
    private readonly IntPtr _handle;
    private readonly IntPtr _owner;

    private ShellMenu(IShellView view, IContextMenu menu, IntPtr handle, IntPtr owner)
    {
        _view = view;
        _menu = menu;
        _handle = handle;
        _owner = owner;
    }

    // of는 선택의 메뉴(SVGIO_SELECTION)인지 바탕의 메뉴(SVGIO_BACKGROUND)인지, how는 메뉴를 채우는 방법(CMF_*)이다.
    public static ShellMenu? Open(IShellView view, uint of, uint how, IntPtr owner)
    {
        var iid = typeof(IContextMenu).GUID;
        if (view.GetItemObject(of, ref iid, out var found) != 0 || found is not IContextMenu menu)
        {
            return null;
        }

        // 메뉴가 뷰를 알아야 새로 만든 항목과 붙여넣은 항목을 뷰에서 고르고, 새 항목을 이름을 고치는 상태로 둔다.
        // 뷰는 자기가 띄울 때만 이것을 알려 준다.
        (menu as IObjectWithSite)?.SetSite(view);

        // 메뉴에 항목을 채워야 이름으로 동작을 시킬 수 있다.
        // 돌려주기 전에는 이 메서드가 핸들을 쥔다. 셸 확장이 채우다 던져도 놓는다(예외 뒤에도 앱은 계속 돈다).
        var handle = Native.CreatePopupMenu();
        var opened = new ShellMenu(view, menu, handle, owner);
        try
        {
            if (handle == IntPtr.Zero || menu.QueryContextMenu(handle, 0, FirstId, LastId, how) < 0)
            {
                opened.Dispose();
                return null;
            }
        }
        catch
        {
            opened.Dispose();
            throw;
        }

        return opened;
    }

    // 셸은 키 상태를 실행 정보로만 본다.
    // 파일 작업(삭제·붙여넣기)은 늦게 끝나도 된다고 알려야 셸이 다른 스레드에서 한다(ShellThreadRef도 있어야 한다). 아니면 끝날 때까지 화면이 멈춘다.
    public void Invoke(string verb, bool isShiftDown)
    {
        var name = Marshal.StringToHGlobalAnsi(verb);
        try
        {
            Invoke(name, Native.CMIC_MASK_ASYNCOK | (isShiftDown ? Native.CMIC_MASK_SHIFT_DOWN : 0));
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    public void Invoke(ShellMenuItem item) => Invoke((IntPtr)(item.Id - FirstId), 0);

    public bool IsOf(object view) => ReferenceEquals(_view, view);

    public bool OpensByDefault() => OpenItemAt(_menu, _handle) >= 0;

    // 기본 항목(굵게 보이는 항목)이 여는 항목(open)이면 그 글자다. 「&」는 셸의 표기 그대로다.
    // 셸은 여러 항목을 고르면(16개부터) 여는 항목을 빼고 다른 항목을 기본으로 한다.
    public string? OpenText()
    {
        var at = OpenItemAt(_menu, _handle);
        var text = new StringBuilder(260);
        return at >= 0 && Native.GetMenuString(_handle, (uint)at, text, text.Capacity, Native.MF_BYPOSITION) > 0 ? text.ToString() : null;
    }

    // 기본 항목이 여는 항목이면 그 자리, 아니면 -1이다. 셸은 동작 이름을 대소문자 없이 견준다.
    private static int OpenItemAt(IContextMenu menu, IntPtr handle) =>
        Native.GetMenuDefaultItem(handle, 1, 0) is var at and >= 0
        && string.Equals(VerbOf(menu, Native.GetMenuItemID(handle, at) - FirstId), "open", StringComparison.OrdinalIgnoreCase) ? at : -1;

    // 바탕 메뉴에서 「새로 만들기」 하위 메뉴의 항목이다.
    public IReadOnlyList<ShellMenuItem?> NewItems() => ItemsBeside(NewFolder);

    // 바탕 메뉴에서 「정렬 기준」 하위 메뉴의 항목이다. 기준 열에는 동작 이름이 없어 번호로만 시킬 수 있다.
    public IReadOnlyList<ShellMenuItem?> SortItems() => ItemsBeside(SortAscending);

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            Native.DestroyMenu(_handle);
        }

        // 메뉴와 뷰가 서로를 붙잡은 채 남지 않게 한다.
        (_menu as IObjectWithSite)?.SetSite(null);
        Marshal.ReleaseComObject(_menu);
    }

    // 그 동작을 가진 하위 메뉴의 항목이다. 구분선은 null이다. 찾지 못하면 비어 있다.
    private IReadOnlyList<ShellMenuItem?> ItemsBeside(string verb)
    {
        for (uint at = 0; at < Native.GetMenuItemCount(_handle); at++)
        {
            if (Info(_handle, at) is not { SubMenu: not 0 } parent)
            {
                continue;
            }

            // 하위 메뉴는 열릴 때 채워진다. 띄우지 않으므로 열린 것으로 알려 채운다. 알릴 길이 없는 메뉴는 이미 채워 둔 것을 읽는다.
            (_menu as IContextMenu2)?.HandleMenuMsg(Native.WM_INITMENUPOPUP, parent.SubMenu, (IntPtr)at);
            var items = Items(parent.SubMenu);
            if (items.Exists(item => item is not null && VerbOf(_menu, item.Id - FirstId) == verb))
            {
                return items;
            }
        }

        return [];
    }

    private void Invoke(IntPtr verb, uint mask)
    {
        var info = new CMINVOKECOMMANDINFO
        {
            Size = (uint)Marshal.SizeOf<CMINVOKECOMMANDINFO>(),
            Mask = mask,
            Owner = _owner,
            Verb = verb,
            Show = Native.SW_SHOWNORMAL,
        };
        _menu.InvokeCommand(ref info);
    }

    private static List<ShellMenuItem?> Items(IntPtr menu)
    {
        var items = new List<ShellMenuItem?>();
        var text = new StringBuilder(260);
        for (uint at = 0; at < Native.GetMenuItemCount(menu); at++)
        {
            if (Info(menu, at) is not { } info)
            {
                continue;
            }

            if ((info.Type & Native.MFT_SEPARATOR) != 0)
            {
                items.Add(null);
            }
            else if (info.Id is >= FirstId and <= LastId && Native.GetMenuString(menu, at, text, text.Capacity, Native.MF_BYPOSITION) > 0)
            {
                items.Add(new ShellMenuItem(
                    info.Id,
                    text.ToString(),
                    ShellIcons.OfMenuBitmap(info.Bitmap),
                    (info.State & Native.MFS_DISABLED) == 0,
                    (info.State & Native.MFS_CHECKED) != 0));
            }
        }

        return items;
    }

    private static MENUITEMINFO? Info(IntPtr menu, uint at)
    {
        var info = new MENUITEMINFO
        {
            Size = (uint)Marshal.SizeOf<MENUITEMINFO>(),
            Mask = Native.MIIM_FTYPE | Native.MIIM_STATE | Native.MIIM_ID | Native.MIIM_SUBMENU | Native.MIIM_BITMAP,
        };
        return Native.GetMenuItemInfo(menu, at, true, ref info) ? info : null;
    }

    // 위치 하나의 기본 항목이 여는 항목(open)인지다.
    public static bool Opens(byte[] idList)
    {
        var iid = typeof(IShellItem2).GUID;
        if (Native.SHCreateItemFromIDList(idList, ref iid, out var item) != 0 || item is null)
        {
            return false;
        }

        object? found = null;
        var handle = IntPtr.Zero;
        try
        {
            var handler = UiObject;
            var menuId = typeof(IContextMenu).GUID;
            if (item.BindToHandler(IntPtr.Zero, ref handler, ref menuId, out found) != 0 || found is not IContextMenu menu)
            {
                return false;
            }

            handle = Native.CreatePopupMenu();
            return handle != IntPtr.Zero
                && menu.QueryContextMenu(handle, 0, FirstId, LastId, Native.CMF_DEFAULTONLY) >= 0
                && OpenItemAt(menu, handle) >= 0;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                Native.DestroyMenu(handle);
            }

            if (found is not null)
            {
                Marshal.ReleaseComObject(found);
            }

            Marshal.ReleaseComObject(item);
        }
    }

    private static readonly Guid UiObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");

    // 메뉴의 첫 번호에서 센 항목의 동작 이름이다. 없으면 null이다.
    public static string? VerbOf(IContextMenu menu, uint offset)
    {
        var name = new byte[2 * 64];
        if (menu.GetCommandString((UIntPtr)offset, Native.GCS_VERBW, IntPtr.Zero, name, (uint)name.Length / 2) != 0)
        {
            return null;
        }

        var verb = Encoding.Unicode.GetString(name);
        var end = verb.IndexOf('\0');
        return end < 0 ? verb : verb[..end];
    }
}
