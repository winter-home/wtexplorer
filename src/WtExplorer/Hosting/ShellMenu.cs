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
        var handle = Native.CreatePopupMenu();
        var opened = new ShellMenu(view, menu, handle, owner);
        if (handle == IntPtr.Zero || menu.QueryContextMenu(handle, 0, FirstId, LastId, how) < 0)
        {
            opened.Dispose();
            return null;
        }

        return opened;
    }

    // 셸은 키 상태를 실행 정보로만 본다.
    public void Invoke(string verb, bool isShiftDown)
    {
        var name = Marshal.StringToHGlobalAnsi(verb);
        try
        {
            Invoke(name, isShiftDown);
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    public void Invoke(ShellMenuItem item) => Invoke((IntPtr)(item.Id - FirstId));

    public bool IsOf(object view) => ReferenceEquals(_view, view);

    // 기본 항목(굵게 보이는 항목)이 여는 항목(open)이면 그 글자다. 「&」는 셸의 표기 그대로다.
    // 셸은 여러 항목을 고르면(16개부터) 여는 항목을 빼고 다른 항목을 기본으로 한다.
    public string? OpenText()
    {
        var at = Native.GetMenuDefaultItem(_handle, 1, 0);
        var text = new StringBuilder(260);
        return at >= 0
            && VerbOf(_menu, Native.GetMenuItemID(_handle, at) - FirstId) == "open"
            && Native.GetMenuString(_handle, (uint)at, text, text.Capacity, Native.MF_BYPOSITION) > 0 ? text.ToString() : null;
    }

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

    private void Invoke(IntPtr verb, bool isShiftDown = false)
    {
        var info = new CMINVOKECOMMANDINFO
        {
            Size = (uint)Marshal.SizeOf<CMINVOKECOMMANDINFO>(),
            Mask = isShiftDown ? Native.CMIC_MASK_SHIFT_DOWN : 0,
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
