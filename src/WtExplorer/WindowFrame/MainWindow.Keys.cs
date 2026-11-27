using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 내장 뷰에 포커스가 있을 때도 키는 뷰보다 먼저 여기를 지난다. 뷰가 같은 키를 쓰더라도 창의 단축키가 앞선다.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled)
        {
            // 되풀이는 키 메시지의 이전 키 상태로 본다. e.IsRepeat는 다른 키를 놓으면 풀려서,
            // Ctrl+Shift+T를 누른 채 Shift만 놓으면 되풀이되는 T가 새로 누른 Ctrl+T가 된다.
            var isRepeat = ((long)ComponentDispatcher.CurrentKeyboardMessage.lParam & Native.KF_PREVIOUSLY_DOWN) != 0;
            e.Handled = RunShortcut(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, isRepeat);
        }
    }

    private bool RunShortcut(Key key, ModifierKeys modifiers, bool isRepeat)
    {
        const ModifierKeys ControlShift = ModifierKeys.Control | ModifierKeys.Shift;
        var group = _workspace.ActiveGroup;
        switch (modifiers, key)
        {
            case (ModifierKeys.Control, Key.Tab):
                Step(group.Tabs, group.ActiveTab, 1, _workspace.ActivateTab);
                return true;
            case (ControlShift, Key.Tab):
                Step(group.Tabs, group.ActiveTab, -1, _workspace.ActivateTab);
                return true;
            case (ModifierKeys.Control, Key.PageDown):
                Step(_workspace.Groups, group, 1, _workspace.ActivateGroup);
                return true;
            case (ModifierKeys.Control, Key.PageUp):
                Step(_workspace.Groups, group, -1, _workspace.ActivateGroup);
                return true;
            case (ModifierKeys.Control, >= Key.D1 and <= Key.D9):
                // 브라우저와 같이 9는 탭 수와 상관없이 마지막 탭이다.
                var index = key == Key.D9 ? group.Tabs.Count - 1 : key - Key.D1;
                if (index < group.Tabs.Count)
                {
                    _workspace.ActivateTab(group.Tabs[index]);
                }

                return true;
            // 탭을 만들고 없애는 키는 누르고 있어도 한 번만 한다. 되풀이하면 뷰가 줄줄이 생기거나 탭이 연달아 닫힌다.
            case (ModifierKeys.Control, Key.T):
                if (!isRepeat)
                {
                    _workspace.AddTab(group);
                }

                return true;
            case (ModifierKeys.Control, Key.W):
                if (!isRepeat)
                {
                    _workspace.CloseTab(group.ActiveTab);
                }

                return true;
            case (ControlShift, Key.T):
                if (!isRepeat)
                {
                    _workspace.ReopenClosedTab();
                }

                return true;
            // 내장 뷰는 새 폴더 단축키를 받지 않는다. 탐색기에서는 창이 받는다.
            case (ControlShift, Key.N):
                if (!isRepeat)
                {
                    ActiveHost?.Run(ViewActions.Create);
                }

                return true;
            case (ModifierKeys.Alt, Key.Left):
                GoBack();
                return true;
            case (ModifierKeys.Alt, Key.Right):
                GoForward();
                return true;
            case (ModifierKeys.Alt, Key.Up):
                GoUp();
                return true;
            case (ModifierKeys.Alt, Key.D):
            case (ModifierKeys.Control, Key.L):
                _pathInput.Begin();
                return true;
            case (ModifierKeys.Control, Key.E):
            case (ModifierKeys.Control, Key.F):
            case (ModifierKeys.None, Key.F3):
                _searchInput.Begin();
                return true;
            // 내장 뷰는 Backspace로 상위 폴더에 간다. 탐색기에서는 뒤로다. 뷰 안에서 이름을 고치는 중이면 글자를 지우는 키라 받지 않는다.
            case (ModifierKeys.None, Key.Back) when ActiveHost is { HasListFocus: true } host:
                host.GoBack();
                return true;
            case (ModifierKeys.None, Key.F5):
                ActiveHost?.Reload();
                return true;
            default:
                return false;
        }
    }

    private static void Step<T>(IReadOnlyList<T> items, T current, int step, Action<T> activate)
        where T : class
    {
        var at = items.Index().First(item => item.Item == current).Index;
        activate(items[(at + step + items.Count) % items.Count]);
    }

    // 줄의 항목은 누를 때 포커스를 받는다. 포인터로 고르거나 끈 뒤에는 키 입력이 뷰로 가게 한다.
    private void OnStripMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (IsStripItem(Keyboard.FocusedElement))
        {
            FocusViewLater();
        }
    }

    private static bool IsStripItem(IInputElement? element) =>
        element is ListBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) is StripList;

    // 방금 만든 탭의 뷰 창은 다음 배치에서 생기므로 그 뒤에 옮기도록 미룬다.
    // 입력보다는 먼저 처리되는 순서여야 한다. 더 늦추면 그 사이 사용자가 누른 자리의 포커스를 빼앗는다.
    // 그 사이 창이 비활성이 됐으면(확인 창이 뜬 경우 등) 옮기지 않는다. 돌아올 때 아래의 보정이 옮긴다.
    private void FocusViewLater() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (IsActive)
        {
            ActiveHost?.FocusView();
        }
    });

    // 최상위 창은 탭을 바꾸는 도중(새 뷰의 첫 탐색 중)과 확인 창을 닫고 돌아올 때 포커스를 받는다.
    // 그때 WPF는 전에 포커스를 넘겨받았던 자식 창으로 되돌리는데, 그 창이 지금은 가려진 탭의 뷰 창일 수 있다. 되돌린 뒤에 보이는 뷰로 다시 옮긴다.
    private IntPtr FocusProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_SETFOCUS)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (!IsActive)
                {
                    return;
                }

                // 경로나 검색어를 입력하다 다른 앱에 다녀온 것이면 입력으로 돌아간다. WPF가 되돌린 곳이 뷰 창이면 칸은 입력 상태인 채 포커스가 없다.
                if (!_pathInput.Resume()
                    && !_searchInput.Resume()
                    && Keyboard.FocusedElement is null
                    && ActiveHost is { } host
                    && !((IKeyboardInputSink)host).HasFocusWithin())
                {
                    host.FocusView();
                }
            });
        }

        return IntPtr.Zero;
    }
}
