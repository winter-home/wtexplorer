using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 탐색 창이다. 탐색기의 탐색 창이 쓰는 트리 컨트롤을 내장한다. 항목의 구성과 갱신은 그 컨트롤이 한다.
internal sealed class TreeHost : HwndHost
{
    // 선택이 일으킨 넣기가 이만큼(ms) 끊기면 끝난 것으로 본다. 트리는 넣기가 끝났다고 알리지 않는다.
    private const int RevealQuiet = 2000;

    // 넣기가 끊기지 않아도 선택을 옮기고 이만큼(ms)이 지나면 끝난 것으로 본다. 다른 프로그램이 펼쳐 둔 폴더에 항목을 계속 만들면 넣기가 끊기지 않는다.
    private const int RevealLimit = 10000;

    // 탐색기의 탐색 창에서 한 줄의 높이다(「간격 좁게 보기」면 좁은 쪽). 그 높이는 컨트롤이 아니라 탐색기의 창이 정한다.
    private const double RowHeight = 32;
    private const double CompactRowHeight = 24;

    private bool _dark;
    private IntPtr _hwnd;
    private IntPtr _control;
    private IntPtr _list;
    private INameSpaceTreeControl2? _tree;
    private uint _cookie;

    // 프로그램이 옮겼거나 받아들인 선택이다. 사용자가 트리를 만진 뒤(_isTouched) 트리의 선택이 이것과 다르면 사용자가 새로 고른 것이다.
    // 선택 알림의 항목으로 가리지 않는다. 트리는 키보드로 옮긴 선택과 프로그램이 옮긴 선택을 얼마 뒤에 알려, 알림이 올 때의 선택은 그 사이 또 바뀌었을 수 있다.
    private byte[]? _settled;

    // 트리는 스스로도 선택을 옮긴다(시작할 때 한 항목을 고른다). 그것은 고른 것으로 알리지 않는다.
    // 선택을 바꾸지 않은 입력이면 거둔다(Unmark). 남기면 그 뒤 트리가 스스로 옮긴 선택이 사용자가 고른 것이 된다.
    private bool _isTouched;

    // 그 선택이 나타내는 폴더다. 즐겨찾기로 고정한 항목이면 가리키는 폴더이고, 그 폴더를 찾지 못했으면 없다.
    private byte[]? _place;

    // 프로그램이 옮긴 선택을 보이는 자리에 두는 때의 끝이다(Environment.TickCount64). 트리는 선택할 항목까지의 경로만 먼저 넣어 선택하고 각 단계의 나머지 항목을 뒤늦게 넣는다.
    // 그 넣기가 트리의 자리 맞추기보다 늦으면 선택이 그 뒤에 들어온 줄 수만큼 아래로 밀려 화면 밖에 남는다.
    // 넣기가 이어지는 동안 늘리고, 사용자가 트리를 만지거나(누름, 굴림, 키) 프로그램이 시키지 않은 펼침이 오면 끝낸다.
    // 끝난 뒤에 들어오는 항목(파일 시스템의 변화, 끌어 온 것이 머물러 펼쳐진 폴더)은 사용자가 보던 자리를 옮기지 않는다.
    private long _revealsUntil;
    private long _revealsNoLaterThan;
    private bool _isRevealQueued;
    private bool _isSelecting;
    private bool _awaitsPlace;

    // 사용자가 트리에서 고른 위치(누름, 키보드로 옮긴 선택)와 그 위치를 열 때 가는 폴더다. 폴더를 찾지 못했으면 null이다.
    public event Action<ShellLocation, byte[]?>? Chosen;

    // 새 탭으로 열라고 한 위치(가운데 버튼, Ctrl+누름, 메뉴의 「새 탭에서 열기」)와 가는 폴더다.
    public event Action<ShellLocation, byte[]?>? Opened;

    public void SetDark(bool dark)
    {
        _dark = dark;
        if (_hwnd != IntPtr.Zero)
        {
            ApplyMode();
        }
    }

    // 키 입력이 트리로 가게 한다. 포커스는 이 창이 받아 트리로 넘긴다.
    public void FocusTree() => Native.SetFocus(_hwnd);

    // 보이는 탭이 바뀌었다. 선택이 그 탭의 폴더를 나타내게 한다. 위치를 아직 모르는 탭이면(place가 null) 지금의 선택을 받아들이기만 한다.
    // 사용자가 옮기고 아직 알려지지 않은 선택은 앞 탭에서 고른 것이라 버린다. 두면 그 알림이 새로 보이는 탭을 옮긴다.
    public void Show(byte[]? place)
    {
        Settle(place, keepsUnnoticed: false);

        // 위치를 아직 모르는 탭이면 첫 위치를 받을 때 한다.
        _awaitsPlace = place is null;
        if (place is not null)
        {
            Reshow(place);
        }
    }

    // 보이는 탭의 위치가 바뀌었다. 사용자가 옮기고 아직 알려지지 않은 선택이 있으면 그것을 둔다. 곧 그 선택으로 탭이 이동한다.
    public void Follow(byte[] place)
    {
        Settle(place, keepsUnnoticed: true);
        if (_awaitsPlace)
        {
            _awaitsPlace = false;
            Reshow(place);
        }
    }

    // 탭을 바꿔 온 폴더다. 선택이 이미 그 폴더를 나타내 옮기지 않았어도 보이는 자리에 두고, 이어지는 넣기도 다시 기다린다.
    // 같은 폴더를 보이던 앞 탭에서 사용자가 굴려 두었거나, 그 굴림이 넣기가 끝나기 전이었을 수 있다.
    private void Reshow(byte[] place)
    {
        if (IsSame(_place, place))
        {
            Arm();
            ShowSelection();
        }
    }

    private void Arm()
    {
        var now = Environment.TickCount64;
        _revealsUntil = now + RevealQuiet;
        _revealsNoLaterThan = now + RevealLimit;
    }

    // 보이는 탭이 다른 곳으로 떠나기 시작했다. 사용자가 옮기고 아직 알려지지 않은 선택은 그보다 앞선 조작이라 버린다.
    // 두면 그 알림이 뒤에 한 이동(뒤로 가기 등)을 되돌린다.
    // 트리에서 고른 이동이면 버릴 것이 없다. 그 이동을 시키는 호출 안에서 알려 오고, 고른 선택은 그 전에 받아들였다.
    public void Leave() => Settle(null, keepsUnnoticed: false);

    private void Settle(byte[]? place, bool keepsUnnoticed)
    {
        var selected = Selected();
        if (!IsSame(selected, _settled))
        {
            if (keepsUnnoticed && _isTouched)
            {
                return;
            }

            _settled = selected;
            _place = null;
        }

        if (!keepsUnnoticed)
        {
            _isTouched = false;
        }

        // 선택이 이미 그 폴더를 나타내면 둔다. 고정한 항목을 골라 간 폴더는 트리의 다른 자리(내 PC 아래)에도 있어, 옮기면 선택이 고른 항목을 떠난다.
        // 트리에 나오지 않는 위치면 선택은 앞서의 자리에 남는다.
        if (place is null || IsSame(_place, place))
        {
            return;
        }

        // 넣기는 선택하는 호출 안에서도 온다. 그 호출이 오래 걸려도(느린 폴더) 뒤의 넣기를 기다리게, 선택한 뒤에 다시 연다.
        Arm();
        if (Select(place))
        {
            _settled = Selected();
            _place = place;
            Arm();
        }
        else
        {
            _revealsUntil = 0;
        }
    }

    private void Reveal()
    {
        _isRevealQueued = false;

        // 때가 지났는지는 보지 않는다. 때 안에 들어온 항목의 몫이고, 기기가 바쁘면 여기까지 오는 데 그보다 오래 걸린다.
        if (_revealsUntil != 0)
        {
            ShowSelection();
        }
    }

    private void ShowSelection()
    {
        var iid = typeof(IShellItem2).GUID;
        if (_tree is null || _settled is null || Native.SHCreateItemFromIDList(_settled, ref iid, out var item) != 0 || item is null)
        {
            return;
        }

        try
        {
            _tree.EnsureItemVisible(item);
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    // 마우스 버튼과 휠(WM_LBUTTONDOWN부터 WM_MOUSEHWHEEL까지), 스크롤 막대를 누름, 키다.
    // WPF의 키 처리보다 먼저 본다(ThreadFilterMessage). 뒤에 보면 트리에 포커스를 두고 누른 창 단축키(탭 전환)가 연 때를 그 키가 끝낸다.
    private void WatchTouch(ref MSG msg, ref bool handled)
    {
        if (_list != IntPtr.Zero && msg.hwnd == _list
            && msg.message is Native.WM_KEYDOWN or Native.WM_NCLBUTTONDOWN or (>= Native.WM_LBUTTONDOWN and <= Native.WM_MOUSEHWHEEL))
        {
            _revealsUntil = 0;

            // 탭의 첫 위치를 기다리는 사이에 굴린 자리도 둔다.
            _awaitsPlace = false;
        }
    }

    // 그 위치의 항목을 선택한다. 트리는 거기까지 펼치고 보이는 자리로 옮긴다.
    private bool Select(byte[] idList)
    {
        var iid = typeof(IShellItem2).GUID;
        if (_tree is null || Native.SHCreateItemFromIDList(idList, ref iid, out var item) != 0 || item is null)
        {
            return false;
        }

        _isSelecting = true;
        try
        {
            return _tree.SetItemState(item, Native.NSTCIS_SELECTED, Native.NSTCIS_SELECTED) == 0;
        }
        finally
        {
            _isSelecting = false;
            Marshal.ReleaseComObject(item);
        }
    }

    private byte[]? Selected()
    {
        if (_tree is null || _tree.GetSelectedItems(out var items) != 0 || items is null)
        {
            return null;
        }

        try
        {
            if (items.GetItemAt(0, out var item) != 0 || item is null)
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
        finally
        {
            Marshal.ReleaseComObject(items);
        }
    }

    private static bool IsSame(byte[]? a, byte[]? b) => a is null || b is null ? a == b : Native.ILIsEqual(a, b);

    // 선택이 바뀌었다고 알려 왔거나 항목(clicked)이 눌렸다. 사용자가 트리를 만진 뒤 선택이 받아들인 것과 달라졌으면 사용자가 고른 것이다.
    // 받아들인 선택 그대로여도 그 항목을 누른 것이면 다시 알린다. 탭이 그 뒤 다른 곳으로 갔으면 눌러서 돌아올 수 있어야 한다.
    private void Notice(byte[]? clicked)
    {
        var isTouched = _isTouched;
        _isTouched = false;
        if (Selected() is not { } selected || (IsSame(selected, _settled) && !IsSame(selected, clicked)))
        {
            return;
        }

        if (!isTouched)
        {
            _settled = selected;
            _place = null;
            return;
        }

        var location = ShellPath.Location(selected);
        var target = ShellPath.Target(location);
        _settled = selected;
        _place = target;
        Chosen?.Invoke(location, target);
    }

    private void Unmark()
    {
        if (IsSame(Selected(), _settled))
        {
            _isTouched = false;
        }
    }

    private void Open(byte[] clicked)
    {
        var location = ShellPath.Location(clicked);
        var target = ShellPath.Target(location);

        // Ctrl을 누른 채 누르면 트리가 선택을 그 항목으로 옮긴다(가운데 버튼은 옮기지 않는다).
        // 그 선택은 지금 탭을 옮기라는 것이 아니라 새 탭이 갈 폴더를 나타낸다.
        if (Selected() is { } selected && IsSame(selected, clicked))
        {
            _settled = selected;
            _place = target;
        }

        Unmark();
        Opened?.Invoke(location, target);
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = Native.CreateWindowEx(0, "static", "",
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPCHILDREN | Native.WS_CLIPSIBLINGS,
            0, 0, 0, 0, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

        _tree = (INameSpaceTreeControl2)Activator.CreateInstance(Type.GetTypeFromCLSID(Native.CLSID_NamespaceTreeControl)!)!;
        var rect = new RECT();
        // 뿌리를 숨겨도 그 바로 아래 항목(내 PC 등)의 펼침 표시와 들여쓰기는 「뿌리의 펼침 표시」가 준다.
        _tree.Initialize(_hwnd, ref rect,
            Native.NSTCS_HASEXPANDOS | Native.NSTCS_ROOTHASEXPANDO | Native.NSTCS_FADEINOUTEXPANDOS | Native.NSTCS_FULLROWSELECT
            | Native.NSTCS_SHOWSELECTIONALWAYS | Native.NSTCS_NOINFOTIP | Native.NSTCS_AUTOHSCROLL | Native.NSTCS_ALLOWJUNCTIONS);

        // 「고정된 것만」은 탐색기의 탐색 창에 나오는 항목만 남긴다. 뿌리(바탕 화면) 아래에서 홈·즐겨찾기로 고정한 폴더·내 PC·네트워크가 그렇게 나온다.
        // 「모든 폴더 표시」를 켠 탐색기는 이 표시 없이 뿌리를 보이고, 바탕 화면에 놓인 폴더가 모두 나온다. 탐색기는 그 설정을 새 창부터 따른다.
        // 「파일 시스템 알림」이 없으면 밖에서 만든 폴더가 트리에 나타나지 않고, 「여백」이 없으면 묶음 사이의 구분선이 항목에 붙는다.
        // 「하나뿐인 자식을 따라 펼치지 않음」이 없으면 하위 폴더가 하나인 폴더를 펼칠 때 그 아래까지 이어서 펼쳐진다.
        var showsAll = Native.ExplorerSetting("NavPaneShowAllFolders");
        const uint Style = Native.NSTCS2_INTERRUPTNOTIFICATIONS | Native.NSTCS2_DISPLAYPADDING | Native.NSTCS2_DISPLAYPINNEDONLY | Native.NTSCS2_NOSINGLETONAUTOEXPAND;
        _tree.SetControlStyle2(Style, showsAll ? Style & ~Native.NSTCS2_DISPLAYPINNEDONLY : Style);

        // 컨트롤의 창 없이 찾으면 화면의 최상위 창 가운데서 찾아, 남의 창에 색과 줄 높이를 보내게 된다.
        if (((IOleWindow)_tree).GetWindow(out _control) == 0 && _control != IntPtr.Zero)
        {
            _list = Native.FindWindowEx(_control, IntPtr.Zero, "SysTreeView32", null);
        }

        ApplyMode();
        FitRows();
        _tree.TreeAdvise(new Sink(this), out _cookie);
        ComponentDispatcher.ThreadFilterMessage += WatchTouch;

        // 뿌리를 넣으면 트리가 그 아래를 열거한다. 열거가 메시지를 펌프하면, 이 메서드는 WPF 레이아웃 도중(디스패처 일시 중단 상태)에 불려 예외가 난다.
        Dispatcher.BeginInvoke(() =>
        {
            var iid = typeof(IShellItem2).GUID;
            if (_tree is null || Native.SHCreateItemFromIDList(ShellPath.Root, ref iid, out var root) != 0 || root is null)
            {
                return;
            }

            try
            {
                // 뿌리를 넣지 못하면 탐색 창은 빈 채로 남는다.
                _tree.AppendRoot(root, Native.SHCONTF_FOLDERS | Native.SHCONTF_NAVIGATION_ENUM | Native.HiddenItemFlags,
                    (showsAll ? Native.NSTCRS_VISIBLE : Native.NSTCRS_HIDDEN) | Native.NSTCRS_EXPANDED, IntPtr.Zero);
            }
            finally
            {
                Marshal.ReleaseComObject(root);
            }
        });

        return new HandleRef(this, _hwnd);
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 트리가 없는데 넘기면 키보드 포커스가 어느 창에도 없게 된다.
        if (msg == Native.WM_SETFOCUS && _list != IntPtr.Zero)
        {
            Native.SetFocus(_list);
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    // 트리는 키를 창 메시지로 받는다. 여기서 넘기지 않으면 WPF가 화살표 키를 틀의 요소 사이를 옮겨 다니는 키로 써서 포커스가 트리를 떠난다.
    // Tab은 트리 밖으로 나가는 키다.
    protected override bool TranslateAcceleratorCore(ref MSG msg, ModifierKeys modifiers)
    {
        if (HostTab.Leave(this, msg, modifiers))
        {
            return true;
        }

        if (msg.message != Native.WM_KEYDOWN || (int)msg.wParam == Native.VK_TAB)
        {
            return false;
        }

        Native.TranslateMessage(ref msg);
        Native.DispatchMessage(ref msg);
        return true;
    }

    protected override bool TabIntoCore(TraversalRequest request)
    {
        if (!HostTab.Enters(request))
        {
            return false;
        }

        FocusTree();
        return true;
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        // 알림을 먼저 끊는다. 창이 없어지는 동안 오는 알림이 닫히는 창에 닿지 않는다.
        ComponentDispatcher.ThreadFilterMessage -= WatchTouch;
        _tree?.TreeUnadvise(_cookie);
        Native.DestroyWindow(hwnd.Handle);
        if (_tree is not null)
        {
            Marshal.ReleaseComObject(_tree);
            _tree = null;
        }
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        if (Native.GetClientRect(_hwnd, out var rect))
        {
            Native.SetWindowPos(_control, IntPtr.Zero, 0, 0, rect.Right, rect.Bottom, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        FitRows();
    }

    // 탐색기는 열린 창에서도 바뀐 「간격 좁게 보기」를 따른다.
    public void FitRows()
    {
        var height = Native.ExplorerSetting("UseCompactMode") ? CompactRowHeight : RowHeight;
        Native.SendMessage(_list, Native.TVM_SETITEMHEIGHT, (int)(height * VisualTreeHelper.GetDpi(this).DpiScaleY), IntPtr.Zero);
    }

    private void ApplyMode()
    {
        Native.SetDarkMode(_hwnd, _dark);

        // 트리는 모드를 따라 선택 표시와 스크롤 막대만 바꾼다. 바탕과 글자의 색은 본문의 것을 넣는다.
        Native.SendMessage(_list, Native.TVM_SETBKCOLOR, IntPtr.Zero, ColorRef("Surface.Body"));
        Native.SendMessage(_list, Native.TVM_SETTEXTCOLOR, IntPtr.Zero, ColorRef("Text.Primary"));
    }

    // 투명도는 버린다. 트리의 글자는 뷰의 글자처럼 불투명하게 그려진다.
    private int ColorRef(string token)
    {
        var color = ((SolidColorBrush)FindResource(token)).Color;
        return color.R | color.G << 8 | color.B << 16;
    }

    // 알림은 메시지 처리로 넘겨 다룬다. 트리의 알림 안에서 난 예외는 COM 경계에서 사라지고, 알림 안에서 탭을 옮기면 트리가 알리는 도중에 다시 불린다.
    private sealed class Sink(TreeHost owner) : INameSpaceTreeControlEvents
    {
        private const int Done = 0;
        private const int NotHandled = 1;
        private const int NotImplemented = unchecked((int)0x80004001);

        public int OnItemClick(object item, uint hit, uint click)
        {
            try
            {
                var button = click & Native.NSTCECT_BUTTON;
                owner._isTouched = true;

                // 펼침 표시를 누른 것과 두 번 누름의 둘째 누름은 고른 것이 아니다. 그 누름으로 접힌 항목 아래에 선택이 있었으면 선택 알림이 따로 온다.
                var idList = (hit & Native.NSTCEHT_ONITEMBUTTON) != 0 || (click & Native.NSTCECT_DBLCLICK) != 0 ? null : Native.IdListOf(item);

                // 누름 알림은 그 누름이 옮긴 선택의 알림보다 먼저 온다. 새 탭으로 여는 누름이 먼저 선택을 받아들여야 그 선택이 지금 탭을 옮기지 않는다.
                if (idList is not null && (button == Native.NSTCECT_MBUTTON || (button == Native.NSTCECT_LBUTTON && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))))
                {
                    owner.Dispatcher.BeginInvoke(() => owner.Open(idList));
                }
                else if (idList is not null && button == Native.NSTCECT_LBUTTON)
                {
                    owner.Dispatcher.BeginInvoke(() => owner.Notice(idList));
                }
                else
                {
                    owner.Dispatcher.BeginInvoke(owner.Unmark);
                }

                return NotHandled;
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }

        public int OnSelectionChanged(IntPtr items)
        {
            owner.Dispatcher.BeginInvoke(() => owner.Notice(null));
            return Done;
        }

        public int OnPropertyItemCommit(IntPtr item) => NotHandled;

        public int OnItemStateChanging(IntPtr item, uint mask, uint state) => Done;

        public int OnItemStateChanged(IntPtr item, uint mask, uint state) => Done;

        // 트리가 키를 처리하기 전에 온다. 그 키가 선택을 옮겼는지는 처리한 뒤에 본다.
        public int OnKeyboardInput(uint msg, IntPtr wParam, IntPtr lParam)
        {
            owner._isTouched = true;
            owner.Dispatcher.BeginInvoke(owner.Unmark);
            return NotHandled;
        }

        public int OnBeforeExpand(IntPtr item)
        {
            if (!owner._isSelecting)
            {
                owner._revealsUntil = 0;
            }

            return Done;
        }

        public int OnAfterExpand(IntPtr item) => Done;

        public int OnBeginLabelEdit(IntPtr item) => Done;

        public int OnEndLabelEdit(IntPtr item) => Done;

        public int OnGetToolTip(IntPtr item, IntPtr tip, int length) => NotImplemented;

        public int OnBeforeItemDelete(IntPtr item) => NotImplemented;

        public int OnItemAdded(IntPtr item, int isRoot)
        {
            var now = Environment.TickCount64;
            if (now <= owner._revealsUntil)
            {
                owner._revealsUntil = Math.Min(now + RevealQuiet, owner._revealsNoLaterThan);

                // 한꺼번에 들어오는 항목마다 옮기지 않고, 들어온 것을 처리한 뒤 한 번 옮긴다.
                if (!owner._isRevealQueued)
                {
                    owner._isRevealQueued = true;
                    owner.Dispatcher.BeginInvoke(owner.Reveal);
                }
            }

            return NotImplemented;
        }

        public int OnItemDeleted(IntPtr item, int isRoot) => NotImplemented;

        public int OnBeforeContextMenu(IntPtr item, IntPtr iid, out IntPtr result)
        {
            result = IntPtr.Zero;
            return NotImplemented;
        }

        public int OnAfterContextMenu(IntPtr item, IntPtr menu, IntPtr iid, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (item == IntPtr.Zero || menu == IntPtr.Zero)
            {
                return NotImplemented;
            }

            var shellItem = Marshal.GetObjectForIUnknown(item);
            byte[]? idList;
            try
            {
                idList = Native.IdListOf(shellItem);
            }
            finally
            {
                Marshal.ReleaseComObject(shellItem);
            }

            if (idList is null)
            {
                return NotImplemented;
            }

            // 감싸지 못하면 트리가 쥔 메뉴만 남긴다.
            var found = Marshal.GetObjectForIUnknown(menu);
            if (found is not IContextMenuPass inner)
            {
                Marshal.ReleaseComObject(found);
                return NotImplemented;
            }

            var wrapped = Marshal.GetIUnknownForObject(new TreeMenu(inner, () => owner.Dispatcher.BeginInvoke(() => owner.Open(idList))));
            try
            {
                var wanted = Marshal.PtrToStructure<Guid>(iid);
                if (Marshal.QueryInterface(wrapped, in wanted, out result) == 0)
                {
                    return Done;
                }

                Marshal.ReleaseComObject(inner);
                return NotImplemented;
            }
            finally
            {
                Marshal.Release(wrapped);
            }
        }

        public int OnBeforeStateImageChange(IntPtr item) => Done;

        public int OnGetDefaultIconIndex(IntPtr item, IntPtr defaultIcon, IntPtr openIcon) => NotImplemented;
    }
}
