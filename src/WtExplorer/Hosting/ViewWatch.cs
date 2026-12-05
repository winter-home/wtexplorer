using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 뷰에 시킬 수 있는 편집 명령이다. 지금 할 수 있는 것을 알릴 때는 묶어서 쓴다.
[Flags]
internal enum ViewActions
{
    None = 0,
    Cut = 1,
    Copy = 2,
    Rename = 4,
    Delete = 8,
    Paste = 16,
    Create = 32,
}

// SelectedBytes는 선택한 것이 모두 크기를 가진 파일일 때만 있다.
// Actions는 선택한 항목 모두에 할 수 있는 명령이다. 위치에 달린 명령(붙여넣기, 새로 만들기)은 들어 있지 않다.
internal readonly record struct ViewStatus(int ItemCount, int SelectedCount, long? SelectedBytes, ViewActions Actions, ViewKind? Kind);

internal sealed class ViewWatch : IDisposable
{
    // 뷰가 내는 알림(DShellFolderViewEvents) 가운데 선택, 열거 끝, 보기 모드, 내용, 정렬 끝, 아이콘 크기, 선택한 항목 자체가 바뀐 것이다.
    private static readonly Guid Events = new("62112aa2-ebe4-11cf-a5fb-0020afe7292d");
    private static readonly int[] Changes = [200, 201, 205, 207, 214, 215, 220];

    // 셸 메뉴에 시킬 때의 동작 이름이다. 잘라내기·복사·삭제는 선택의 메뉴에, 붙여넣기와 새 폴더는 바탕의 메뉴에 있다.
    private static readonly Dictionary<ViewActions, (uint Of, string Verb)> Verbs = new()
    {
        [ViewActions.Cut] = (Native.SVGIO_SELECTION, "cut"),
        [ViewActions.Copy] = (Native.SVGIO_SELECTION, "copy"),
        [ViewActions.Delete] = (Native.SVGIO_SELECTION, "delete"),
        [ViewActions.Paste] = (Native.SVGIO_BACKGROUND, "paste"),
        [ViewActions.Create] = (Native.SVGIO_BACKGROUND, ShellMenu.NewFolder),
    };

    private static readonly UIntPtr HookId = 1;

    // 뷰가 띄우는 메뉴에 넣는 「새 탭에서 열기」의 번호다. 뷰의 항목과 겹치면 넣지 않는다.
    private const uint OpenInNewTab = 0xFFF0;

    private readonly IFolderView2 _view;

    // 알림을 내는 객체다. 붙잡아 두지 않으면 수거되면서 연결이 끊겨, 알림이 처음 얼마 동안만 온다.
    private readonly object _source;
    private readonly Action _changed;
    private readonly Action<IReadOnlyList<ShellLocation>> _opened;

    // 뷰 창의 메시지와 메뉴가 받는 입력을 먼저 받는 함수다. 걸려 있는 동안 수거되면 안 된다.
    private readonly Native.SubclassProc _hook;
    private readonly Native.HookProc _filter;
    private IntPtr _window;
    private IntPtr _filterHook;

    // 뷰가 메뉴를 띄우기 시작해 그 맨 위 메뉴를 아직 열지 않았다.
    private bool _awaitsMenu;

    // 메뉴 루프의 깊이와 항목을 넣은 루프의 깊이다. 메뉴 안에서 메뉴를 띄울 수 있어(TPM_RECURSE) 안쪽 루프의 끝으로 바깥 메뉴의 상태를 지우지 않는다.
    private int _menuDepth;
    private int _addedDepth = int.MaxValue;

    // 「새 탭에서 열기」를 넣은 메뉴와 그 메뉴를 띄운 선택이다. 고르면 메뉴가 닫힌 뒤 그 선택을 연다.
    private IntPtr _menu;
    private IShellItemArray? _menuFolders;
    private bool _isChosen;

    private ViewWatch(IFolderView2 view, object source, Action changed, Action<IReadOnlyList<ShellLocation>> opened)
    {
        _view = view;
        _source = source;
        _changed = changed;
        _opened = opened;
        _hook = OnMessage;
        _filter = OnMenuInput;
    }

    // 폴더 뷰가 아닌 뷰(웹 화면으로 그리는 위치)나 알림을 내지 않는 뷰에서는 null이다.
    // opened는 메뉴에서 「새 탭에서 열기」를 골랐을 때 그 메뉴를 띄운 폴더들과 함께 부른다.
    public static ViewWatch? Attach(object view, Action changed, Action<IReadOnlyList<ShellLocation>> opened)
    {
        var iid = Native.IID_IDispatch;
        if (view is not IFolderView2 folderView
            || ((IShellView)view).GetItemObject(Native.SVGIO_BACKGROUND, ref iid, out var source) != 0
            || source is null)
        {
            return null;
        }

        var watch = new ViewWatch(folderView, source, changed, opened);
        try
        {
            foreach (var change in Changes)
            {
                ComEventsHelper.Combine(source, Events, change, changed);
            }

            // 창을 얻지 못하면 메뉴에 「새 탭에서 열기」를 넣지 않는다.
            if (((IShellView)view).GetWindow(out var window) == 0 && Native.SetWindowSubclass(window, watch._hook, HookId, UIntPtr.Zero))
            {
                watch._window = window;
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            watch.Dispose();
            return null;
        }

        return watch;
    }

    // 뷰가 답하지 않으면 null이다. 읽지 못한 것을 빈 폴더로 보이지 않는다.
    public ViewStatus? Read()
    {
        if (_view.ItemCount(Native.SVGIO_ALLVIEW, out var items) != 0
            || _view.ItemCount(Native.SVGIO_SELECTION, out var selected) != 0
            || _view.GetViewModeAndIconSize(out var mode, out var iconSize) != 0)
        {
            return null;
        }

        long? bytes = null;
        var actions = ViewActions.None;
        if (selected > 0)
        {
            ReadSelection(out bytes, out actions);
        }

        return new ViewStatus(items, selected, bytes, actions, ViewKinds.Of(mode, iconSize));
    }

    public void Show(ViewKind kind)
    {
        var (mode, iconSize) = kind.ShellValue();
        _view.SetViewModeAndIconSize(mode, iconSize);
    }

    // 뷰가 받지 않으면 뷰의 정렬은 그대로다.
    public void Sort(SortOrder sort)
    {
        var key = new PROPERTYKEY { FormatId = sort.FormatId, PropertyId = sort.PropertyId };
        _view.SetSortColumns([new SORTCOLUMN { Key = key, Direction = sort.IsDescending ? -1 : 1 }], 1);
    }

    // 뷰의 보기 종류와 정렬의 첫 기준이다. 읽지 못한 것은 null이다.
    public (ViewKind? Kind, SortOrder? Sort) ReadView()
    {
        ViewKind? kind = _view.GetViewModeAndIconSize(out var mode, out var iconSize) == 0 ? ViewKinds.Of(mode, iconSize) : null;
        if (_view.GetSortColumnCount(out var count) != 0 || count < 1)
        {
            return (kind, null);
        }

        var columns = new SORTCOLUMN[count];
        return _view.GetSortColumns(columns, count) != 0
            ? (kind, null)
            : (kind, new SortOrder(columns[0].Key.FormatId, columns[0].Key.PropertyId, columns[0].Direction < 0));
    }

    // 실패는 셸이 알린다. owner는 셸이 띄우는 창(확인, 진행)의 부모다.
    public void Run(ViewActions action, IntPtr owner, bool isShiftDown)
    {
        if (action == ViewActions.Rename)
        {
            _view.DoRename();
        }
        else if (Verbs.TryGetValue(action, out var target))
        {
            using var menu = ShellMenu.Open((IShellView)_view, target.Of, Native.CMF_NORMAL, owner);
            menu?.Invoke(target.Verb, isShiftDown);
        }
    }

    // 하위 메뉴(새로 만들기, 정렬 기준)의 항목을 읽을 바탕 메뉴다. 쓰고 나면 닫아야 한다.
    // 셸은 하위 메뉴를 뒤에서 마저 채울 수 있다. 한 번 읽어 옮겨 보이므로 다 채운 것을 달라고 한다.
    public ShellMenu? OpenMenu(IntPtr owner) =>
        ShellMenu.Open((IShellView)_view, Native.SVGIO_BACKGROUND, Native.CMF_SYNCCASCADEMENU, owner);

    public bool Shows(ShellMenu menu) => menu.IsOf(_view);

    // 뷰에서 선택한 것이 모두 폴더이면 그 폴더들이다. 아니면(선택이 없을 때, 폴더 뷰가 아닐 때 포함) 비어 있다.
    public static IReadOnlyList<ShellLocation> SelectedFolders(object view)
    {
        if (view is not IFolderView2 shown || FolderSelection(shown) is not { } items)
        {
            return [];
        }

        // 일부만 읽었으면 없는 것으로 본다. 읽은 것만 열면 나머지는 열지도 알리지도 않는다.
        try
        {
            var folders = Locations(items);
            return items.GetCount(out var count) == 0 && count == folders.Count ? folders : [];
        }
        finally
        {
            Marshal.ReleaseComObject(items);
        }
    }

    // 글자는 보지 않는다. 셸 확장이 직접 그리는 항목은 글자가 없다.
    public static bool OpensSelection(object view)
    {
        using var own = ShellMenu.Open((IShellView)view, Native.SVGIO_SELECTION, Native.CMF_DEFAULTONLY, IntPtr.Zero);
        return own?.OpensByDefault() == true;
    }

    // 선택한 것이 모두 폴더인지다. 항목을 하나씩 읽지 않는다.
    public static bool SelectsFolders(object view)
    {
        if (view is not IFolderView2 shown || FolderSelection(shown) is not { } items)
        {
            return false;
        }

        Marshal.ReleaseComObject(items);
        return true;
    }

    // 뷰에서 고른 항목 수다. 읽지 못하면 0이다.
    public static int SelectedCount(object view) => view is IFolderView2 shown && shown.ItemCount(Native.SVGIO_SELECTION, out var count) == 0 ? count : 0;

    // 뷰의 포커스 항목이다. 없으면 null이다.
    public static byte[]? FocusedItem(object view)
    {
        var iid = ShellItemId;
        if (view is not IFolderView2 shown || shown.GetFocusedItem(out var index) != 0 || index < 0 || shown.GetItem(index, ref iid, out var item) != 0 || item is null)
        {
            return null;
        }

        try
        {
            return Native.IdListOf(item);
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static readonly Guid ShellItemId = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    // 뷰가 보이는 폴더다. 읽지 못하면 null이다.
    public byte[]? Folder()
    {
        var iid = PersistFolder2Id;
        if (_view.GetFolder(ref iid, out var folder) != 0 || folder is null)
        {
            return null;
        }

        try
        {
            return Native.IdListOf(folder);
        }
        finally
        {
            Marshal.ReleaseComObject(folder);
        }
    }

    private static readonly Guid PersistFolder2Id = new("1ac3d9f0-175c-11d1-95be-00609797ea4f");

    public void Dispose()
    {
        Unhook();
        foreach (var change in Changes)
        {
            ComEventsHelper.Remove(_source, Events, change, _changed);
        }
    }

    private void Unhook()
    {
        // 메뉴가 떠 있는 채 닫히면(실패한 탐색 뒤 같은 뷰에 다시 붙는 경우 등) 메뉴를 닫는다.
        if (_menu != IntPtr.Zero)
        {
            Native.EndMenu();
        }

        EndMenu(opens: false);
        if (_window != IntPtr.Zero)
        {
            Native.RemoveWindowSubclass(_window, _hook, HookId);
            _window = IntPtr.Zero;
        }
    }

    // 뷰 창에 오는 메시지를 뷰보다 먼저 받는다. 여기서 난 예외는 받을 곳이 없어 앱을 끝내므로 받아 남기고, 뷰의 처리는 그대로 잇는다.
    // 메뉴는 뷰가 만들고 띄우고 실행한다. 앱이 띄우면 누른 자리(그룹 머리 등)와 키 상태에 따라 뷰가 바꾸는 항목과 동작을 따라 만들어야 한다.
    private IntPtr OnMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        try
        {
            if (Watch(hwnd, msg, wParam, lParam) is { } handled)
            {
                return handled;
            }
        }
        catch (Exception exception)
        {
            ErrorLog.Write(exception, nameof(ViewWatch));
        }

        return Native.DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    // 뷰의 처리를 이미 거친 결과를 주거나, 아직이면 null을 준다.
    private IntPtr? Watch(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            // 메뉴를 띄우는(TrackPopupMenu) 것이면 참이다. 그다음 처음 열리는 메뉴가 맨 위 메뉴다. 항목을 넣은 메뉴가 떠 있으면 안쪽 메뉴에는 넣지 않는다.
            case Native.WM_ENTERMENULOOP:
                _menuDepth++;
                _awaitsMenu = wParam != IntPtr.Zero && _menu == IntPtr.Zero;
                break;

            // 뷰가 항목을 다 채운 뒤에 넣는다. lParam의 윗자리는 창 메뉴인지다.
            case Native.WM_INITMENUPOPUP when _awaitsMenu && ((lParam.ToInt64() >> 16) & 0xffff) == 0:
                _awaitsMenu = false;
                var result = Native.DefSubclassProc(hwnd, msg, wParam, lParam);
                try
                {
                    AddOpenInNewTab(wParam);
                }
                catch (Exception exception)
                {
                    ErrorLog.Write(exception, nameof(ViewWatch));
                }

                return result;

            case Native.WM_EXITMENULOOP:
                _menuDepth = Math.Max(0, _menuDepth - 1);
                if (_menuDepth < _addedDepth)
                {
                    EndMenu(opens: true);
                }

                break;

            case Native.WM_NCDESTROY:
                Unhook();
                break;
        }

        return null;
    }

    // 폴더만 고른 메뉴의 여는 항목 다음에 넣는다. 탐색기가 두는 자리다.
    // 바탕을 누르면 뷰가 선택을 먼저 비워 넣지 않는다. 열 머리의 메뉴는 이 창에 오지 않는다.
    private void AddOpenInNewTab(IntPtr menu)
    {
        if (Native.GetMenuState(menu, OpenInNewTab, Native.MF_BYCOMMAND) != uint.MaxValue || FolderSelection(_view) is not { } folders)
        {
            return;
        }

        // 셸을 부르는 동안(뷰가 메뉴를 채울 때와 여는 항목을 찾을 때) 메시지가 돌아 이 연결이 닫혔으면 넣지 않는다. 닫힌 뒤에 건 훅은 풀 곳이 없다.
        var open = OpenItemOf(menu);
        if (open < 0 || _window == IntPtr.Zero)
        {
            Marshal.ReleaseComObject(folders);
            return;
        }

        // 고른 것을 가로채지 못하면 넣지 않는다. 메뉴가 그 번호를 돌려주면 뷰는 모르는 번호로 실행하려 한다.
        _filterHook = Native.SetWindowsHookEx(Native.WH_MSGFILTER, _filter, IntPtr.Zero, Native.GetCurrentThreadId());
        _menuFolders = folders;
        if (_filterHook == IntPtr.Zero || !Native.InsertMenu(menu, (uint)open + 1, Native.MF_BYPOSITION, (UIntPtr)OpenInNewTab, ShellMenu.OpenInNewTabText))
        {
            EndMenu(opens: false);
            return;
        }

        _menu = menu;
        _addedDepth = _menuDepth;
    }

    // 여는 항목은 선택의 메뉴의 기본 항목이다. 기본 항목이 여는 항목이 아니면(폴더를 많이 고르면) 넣지 않는다. 메뉴의 기본 항목으로 찾지 않는다: 그룹 머리를 누르면 뷰가 그룹의 항목(그룹 축소 등)을 앞에 두고 그것을 기본 항목으로 한다.
    private int OpenItemOf(IntPtr menu)
    {
        using var own = ShellMenu.Open((IShellView)_view, Native.SVGIO_SELECTION, Native.CMF_DEFAULTONLY, IntPtr.Zero);
        if (own?.OpenText() is not { } open)
        {
            return -1;
        }

        var text = new StringBuilder(260);
        for (var at = 0; at < Native.GetMenuItemCount(menu); at++)
        {
            if (Native.GetMenuString(menu, (uint)at, text, text.Capacity, Native.MF_BYPOSITION) > 0 && text.ToString() == open)
            {
                return at;
            }
        }

        return -1;
    }

    // 메뉴가 받는 입력을 메뉴보다 먼저 본다. 넣은 항목을 고르는 입력(놓은 버튼, Enter)이면 그 입력을 버리고 메뉴를 닫는다.
    // 그러면 메뉴는 아무것도 고르지 않은 것으로 끝나 뷰가 실행하지 않는다.
    // 버튼은 놓은 자리의 창이 맨 위 메뉴의 창일 때만 본다. 화면 끝에서는 하위 메뉴가 맨 위 메뉴를 덮고 펼쳐질 수 있다.
    // 메뉴 창은 이 스레드의 창이다. 다른 스레드의 창(메뉴 밖에서 놓은 버튼)에는 묻지 않는다. 그 창이 응답하지 않으면 이 스레드가 멈춘다.
    // 본문이 Win32 호출뿐이라 예외를 받지 않는다. 셸이나 관리 코드를 부르게 되면 OnMessage처럼 받아 남겨야 한다(예외가 앱을 끝낸다).
    private IntPtr OnMenuInput(int code, IntPtr wParam, IntPtr lParam)
    {
        // 메뉴 안에서 띄운 메뉴가 떠 있는 동안에는 보지 않는다. 그 메뉴의 Enter가 바깥 메뉴에서 밝혀진 항목을 고른 것이 된다.
        // 뷰 창이 띄운 것은 메뉴 루프의 깊이로, 다른 창(셸 확장 등)이 띄운 것은 지금 메뉴의 주인으로 가린다.
        if (code == Native.MSGF_MENU && _menu != IntPtr.Zero && _menuDepth == _addedDepth && MenuOwner() == _window)
        {
            var input = Marshal.PtrToStructure<MSG>(lParam);
            var point = new POINT { X = input.pt_x, Y = input.pt_y };
            var chooses = input.message is Native.WM_LBUTTONUP or Native.WM_RBUTTONUP
                ? Native.WindowFromPoint(point) is var under
                    && Native.GetWindowThreadProcessId(under, out _) == Native.GetCurrentThreadId()
                    && Native.SendMessage(under, Native.MN_GETHMENU, IntPtr.Zero, IntPtr.Zero) == _menu
                    && Native.MenuItemFromPoint(under, _menu, point) is >= 0 and var at
                    && Native.GetMenuItemID(_menu, at) == OpenInNewTab
                : input.message == Native.WM_KEYDOWN && (int)input.wParam == Native.VK_RETURN
                    && Native.GetMenuState(_menu, OpenInNewTab, Native.MF_BYCOMMAND) is var state && state != uint.MaxValue && (state & Native.MF_HILITE) != 0;
            if (chooses)
            {
                _isChosen = true;
                Native.EndMenu();
                return 1;
            }
        }

        return Native.CallNextHookEx(_filterHook, code, wParam, lParam);
    }

    private static IntPtr MenuOwner()
    {
        var info = new GUITHREADINFO { Size = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        return Native.GetGUIThreadInfo(Native.GetCurrentThreadId(), ref info) ? info.MenuOwner : IntPtr.Zero;
    }

    // 넣은 항목을 지운다. 훅을 푼 뒤에 남은 항목을 고르면 아무 일도 일어나지 않는다.
    // 상태를 먼저 비운 뒤 셸을 부른다. 셸을 부르는 동안 메시지가 돌아 이 연결이 닫히면(Unhook) 같은 선택을 또 놓게 된다.
    private void EndMenu(bool opens)
    {
        if (_filterHook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_filterHook);
            _filterHook = IntPtr.Zero;
        }

        if (_menu != IntPtr.Zero)
        {
            Native.DeleteMenu(_menu, OpenInNewTab, Native.MF_BYCOMMAND);
        }

        var folders = _menuFolders;
        var opensFolders = opens && _isChosen;
        _menuFolders = null;
        _menu = IntPtr.Zero;
        _addedDepth = int.MaxValue;
        _isChosen = false;
        _awaitsMenu = false;
        if (folders is null)
        {
            return;
        }

        try
        {
            if (opensFolders)
            {
                _opened(Locations(folders));
            }
        }
        finally
        {
            Marshal.ReleaseComObject(folders);
        }
    }

    // 선택한 것이 모두 폴더이면 그 선택이다. 받은 쪽이 놓는다.
    // 압축 파일은 폴더로 치지 않는다. 폴더로도 열리지만 파일이고, 뷰가 띄우는 메뉴와 여는 동작을 그대로 둔다.
    private static IShellItemArray? FolderSelection(IFolderView2 view)
    {
        var found = view.GetSelection(false, out var items);
        if (items is null)
        {
            return null;
        }

        if (found == 0
            && items.GetAttributes(Native.SIATTRIBFLAGS_AND | Native.SIATTRIBFLAGS_ALLITEMS, Native.SFGAO_FOLDER, out var folders) >= 0
            && (folders & Native.SFGAO_FOLDER) != 0
            && items.GetAttributes(Native.SIATTRIBFLAGS_OR | Native.SIATTRIBFLAGS_ALLITEMS, Native.SFGAO_STREAM, out var files) >= 0
            && (files & Native.SFGAO_STREAM) == 0)
        {
            return items;
        }

        Marshal.ReleaseComObject(items);
        return null;
    }

    // PIDL을 구하지 못한 항목은 뺀다.
    private static IReadOnlyList<ShellLocation> Locations(IShellItemArray items)
    {
        var idLists = new List<byte[]>();
        if (items.GetCount(out var count) != 0)
        {
            return [];
        }

        for (uint at = 0; at < count; at++)
        {
            if (items.GetItemAt(at, out var item) != 0 || item is null)
            {
                continue;
            }

            var idList = Native.IdListOf(item);
            Marshal.ReleaseComObject(item);
            if (idList is not null)
            {
                idLists.Add(idList);
            }
        }

        return [.. idLists.Select(ShellPath.Location)];
    }

    private void ReadSelection(out long? bytes, out ViewActions actions)
    {
        bytes = null;
        actions = ViewActions.None;

        // 선택이 그새 없어졌으면 빈 배열과 함께 1(S_FALSE)이 온다. 그 배열도 놓아야 한다.
        var found = _view.GetSelection(false, out var items);
        if (items is null)
        {
            return;
        }

        // 선택 배열과 항목의 래퍼를 바로 놓는다. 수만 개를 고르면 수거될 때까지 그만큼 쌓인다.
        try
        {
            if (found != 0)
            {
                return;
            }

            const uint Asked = Native.SFGAO_CANMOVE | Native.SFGAO_CANCOPY | Native.SFGAO_CANRENAME | Native.SFGAO_CANDELETE;
            if (items.GetAttributes(Native.SIATTRIBFLAGS_AND, Asked, out var allowed) >= 0)
            {
                actions = ((allowed & Native.SFGAO_CANMOVE) != 0 ? ViewActions.Cut : 0)
                    | ((allowed & Native.SFGAO_CANCOPY) != 0 ? ViewActions.Copy : 0)
                    | ((allowed & Native.SFGAO_CANRENAME) != 0 ? ViewActions.Rename : 0)
                    | ((allowed & Native.SFGAO_CANDELETE) != 0 ? ViewActions.Delete : 0);
            }

            bytes = TotalBytes(items);
        }
        finally
        {
            Marshal.ReleaseComObject(items);
        }
    }

    private static long? TotalBytes(IShellItemArray items)
    {
        if (items.GetCount(out var count) != 0)
        {
            return null;
        }

        ulong total = 0;
        for (uint at = 0; at < count; at++)
        {
            if (items.GetItemAt(at, out var item) != 0 || item is null)
            {
                return null;
            }

            var bytes = FileBytes(item);
            Marshal.ReleaseComObject(item);
            if (bytes is null)
            {
                return null;
            }

            total += bytes.Value;
        }

        return (long)total;
    }

    // 폴더는 크기를 내주는 위치(휴지통)에서도 세지 않는다. 압축 파일은 폴더이면서 파일이라 센다.
    private static ulong? FileBytes(object item)
    {
        const uint Kinds = Native.SFGAO_FOLDER | Native.SFGAO_STREAM;
        var size = Native.PKEY_Size;
        return item is IShellItem2 sized
            && sized.GetAttributes(Kinds, out var kinds) >= 0
            && (kinds & Kinds) != Native.SFGAO_FOLDER
            && sized.GetUInt64(ref size, out var bytes) == 0
                ? bytes
                : null;
    }
}
