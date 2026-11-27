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
    // 뷰의 자세히 보기에서 한 줄의 높이다. 탐색기는 탐색 창의 줄도 그만큼 높이는데, 그 일은 컨트롤이 아니라 탐색기의 창이 한다.
    private const double RowHeight = 28;

    private bool _dark;
    private IntPtr _hwnd;
    private IntPtr _control;
    private IntPtr _list;
    private INameSpaceTreeControl2? _tree;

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
        // 이 표시가 없으면 바탕 화면에 놓인 폴더가 모두 나온다.
        // 「파일 시스템 알림」이 없으면 밖에서 만든 폴더가 트리에 나타나지 않고, 「여백」이 없으면 묶음 사이의 구분선이 항목에 붙는다.
        // 「하나뿐인 자식을 따라 펼치지 않음」이 없으면 하위 폴더가 하나인 폴더를 펼칠 때 그 아래까지 이어서 펼쳐진다.
        const uint Style = Native.NSTCS2_INTERRUPTNOTIFICATIONS | Native.NSTCS2_DISPLAYPADDING | Native.NSTCS2_DISPLAYPINNEDONLY | Native.NTSCS2_NOSINGLETONAUTOEXPAND;
        _tree.SetControlStyle2(Style, Style);

        // 컨트롤의 창 없이 찾으면 화면의 최상위 창 가운데서 찾아, 남의 창에 색과 줄 높이를 보내게 된다.
        if (((IOleWindow)_tree).GetWindow(out _control) == 0 && _control != IntPtr.Zero)
        {
            _list = Native.FindWindowEx(_control, IntPtr.Zero, "SysTreeView32", null);
        }

        ApplyMode();
        FitRows();

        var iid = typeof(IShellItem2).GUID;
        if (Native.SHCreateItemFromIDList(ShellPath.Root, ref iid, out var root) == 0 && root is not null)
        {
            try
            {
                // 뿌리를 넣지 못하면 탐색 창은 빈 채로 남는다.
                _tree.AppendRoot(root, Native.SHCONTF_FOLDERS | Native.SHCONTF_NAVIGATION_ENUM | Native.HiddenItemFlags,
                    Native.NSTCRS_HIDDEN | Native.NSTCRS_EXPANDED, IntPtr.Zero);
            }
            finally
            {
                Marshal.ReleaseComObject(root);
            }
        }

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
    // Tab은 WPF에 둔다. 트리 밖으로 나가는 키다.
    protected override bool TranslateAcceleratorCore(ref MSG msg, ModifierKeys modifiers)
    {
        if (msg.message != Native.WM_KEYDOWN || (int)msg.wParam == Native.VK_TAB)
        {
            return false;
        }

        Native.TranslateMessage(ref msg);
        Native.DispatchMessage(ref msg);
        return true;
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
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

    private void FitRows() =>
        Native.SendMessage(_list, Native.TVM_SETITEMHEIGHT, (int)(RowHeight * VisualTreeHelper.GetDpi(this).DpiScaleY), IntPtr.Zero);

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
}
