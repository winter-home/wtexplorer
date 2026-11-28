using System.Windows.Input;
using System.Windows.Interop;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 내장한 창(뷰, 탐색 창)과 틀 사이를 오가는 키보드 이동이다.
// 내장한 창에서 나가는 Tab을 틀에 넘기지 않으면 WPF는 포커스가 틀에 없는 것으로 보고 창의 첫 요소로 보낸다.
internal static class HostTab
{
    // 틀의 다음(Shift면 앞) 요소로 넘긴다. Ctrl·Alt를 함께 누른 Tab은 창의 단축키다.
    public static bool Leave(IKeyboardInputSink host, MSG msg, ModifierKeys modifiers) =>
        msg.message == Native.WM_KEYDOWN && (int)msg.wParam == Native.VK_TAB && (modifiers & ~ModifierKeys.Shift) == 0
        && host.KeyboardInputSite?.OnNoMoreTabStops(new(modifiers.HasFlag(ModifierKeys.Shift) ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next)) == true;

    // 화살표 키의 방향 이동으로는 들어오지 않는다. 틀의 칸에서 누른 화살표 키가 포커스를 탐색 창이나 뷰로 옮기면 안 된다.
    public static bool Enters(TraversalRequest request) =>
        request.FocusNavigationDirection is FocusNavigationDirection.Next or FocusNavigationDirection.Previous
            or FocusNavigationDirection.First or FocusNavigationDirection.Last;
}
