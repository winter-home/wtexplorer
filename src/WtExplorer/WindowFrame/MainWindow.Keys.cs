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
    private bool _wasTreeFocused;
    private bool _isFocusFixPending;
    private HwndHost? _pressedHost;
    private (UIElement Target, ExplorerHost Host)? _reclaim;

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

    // 뷰에서 이름을 고치던 중에 틀의 요소가 포커스를 받으면, 이름 칸을 닫은 뷰가 미뤄 두었다가 포커스를 자기 목록으로 되가져간다.
    // 이름을 고치던 중인지는 이 단계에서만 알 수 있다. WPF가 창의 포커스를 옮기기 전이라 뷰의 이름 칸이 아직 포커스를 가진다.
    protected override void OnPreviewGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnPreviewGotKeyboardFocus(e);
        if (e.NewFocus is UIElement target && ActiveHost is { IsEditingName: true } host)
        {
            _reclaim = (target, host);
        }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (_reclaim is not var (target, host) || e.OriginalSource != target)
        {
            return;
        }

        _reclaim = null;
        if (e.NewFocus is not null)
        {
            return;
        }

        // 포커스를 잃는 처리 안에서는 다시 주지 못한다. 그 처리가 끝난 바로 뒤에 준다.
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (IsActive && Keyboard.FocusedElement is null && host == ActiveHost && ((IKeyboardInputSink)host).HasFocusWithin())
            {
                target.Focus();
            }
        });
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
                    ActiveHost?.Run(ViewActions.Create, false);
                }

                return true;
            case (ModifierKeys.Alt, Key.Left):
                GoBack(!isRepeat);
                return true;
            case (ModifierKeys.Alt, Key.Right):
                GoForward(!isRepeat);
                return true;
            case (ModifierKeys.Alt, Key.Up):
                GoUp(!isRepeat);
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
            case (ModifierKeys.None, Key.Back) when ActiveHost is { HasListFocus: true }:
                GoBack(!isRepeat);
                return true;
            case (ModifierKeys.None, Key.F5):
                ActiveHost?.Reload();
                return true;
            case (ModifierKeys.None, Key.F6):
                MovePane(1);
                return true;
            case (ModifierKeys.Shift, Key.F6):
                MovePane(-1);
                return true;
            default:
                return false;
        }
    }

    // 줄의 칸에는 곁의 추가 버튼도 든다.
    private void MovePane(int step)
    {
        (Func<bool> Has, Action Focus)[] panes =
        [
            (() => GroupRow.IsKeyboardFocusWithin, () => FocusSelected(GroupList)),
            (() => TabRow.IsKeyboardFocusWithin, () => FocusSelected(TabList)),
            (() => PathBox.IsKeyboardFocusWithin, _pathInput.Begin),
            (() => SearchBox.IsKeyboardFocusWithin, _searchInput.Begin),
            (() => ((IKeyboardInputSink)Tree).HasFocusWithin(), Tree.FocusTree),
            (() => ProblemPanel.IsKeyboardFocusWithin || ActiveHost is IKeyboardInputSink host && host.HasFocusWithin(), () => ActiveHost?.FocusView()),
        ];
        var at = Array.FindIndex(panes, pane => pane.Has());
        var next = at < 0 ? (step > 0 ? 0 : panes.Length - 1) : (at + step + panes.Length) % panes.Length;
        panes[next].Focus();
    }

    private static void FocusSelected(ListBox list) =>
        (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListBoxItem)?.Focus();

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

    // 최상위 창은 탭을 바꾸는 도중(새 뷰의 첫 탐색 중)과 확인 창을 닫거나 다른 앱에서 돌아올 때 포커스를 받는다.
    // 그때 WPF는 전에 포커스를 넘겨받았던 자식 창으로 되돌리는데, 그 창이 지금은 가려진 탭의 뷰 창일 수 있다. 되돌린 뒤에 보이는 뷰로 다시 옮긴다.
    // WPF가 기억하는 자식 창은 최상위 창에서 포커스를 넘겨받은 것뿐이다. 뷰와 탐색 창 사이를 곧바로 옮긴 포커스는 모르므로, 창을 떠날 때 탐색 창에 있었는지는 따로 적는다.
    // 뷰나 탐색 창을 눌러 돌아와 그 창이 포커스를 가져갔으면 옮기지 않는다. 그 누름은 아래에서 미룬 처리보다 먼저 처리된다.
    // 눌러 돌아온 것인지는 활성화 알림으로 알 수 없다. 탐색 창을 누르면 「눌러서 활성화」가 아니라 보통의 활성화로 온다.
    // 미룬 처리는 하나만 기다린다. 둘이 기다리면 뒤의 것이 앞의 것이 지운 기록을 읽어, 탐색 창으로 돌려준 포커스를 뷰로 옮긴다.
    private IntPtr FocusProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_ACTIVATE && ((long)wParam & 0xFFFF) == Native.WA_INACTIVE)
        {
            _wasTreeFocused = ((IKeyboardInputSink)Tree).HasFocusWithin();
            _pressedHost = null;

            // 하위 폴더를 기다리던 화살표는 메뉴를 열지 않는다. 입력 없이 돌아와도 돌아온 뒤의 키를 늦게 열린 메뉴가 가로챈다.
            _menuTurn++;
        }
        else if (msg == Native.WM_SETFOCUS && !_isFocusFixPending)
        {
            _isFocusFixPending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                _isFocusFixPending = false;
                if (!IsActive)
                {
                    return;
                }

                var toTree = _wasTreeFocused;
                var pressed = _pressedHost;
                _wasTreeFocused = false;
                _pressedHost = null;

                // 입력하던 칸은 창 안에서 다른 곳을 누른 때처럼 입력을 끝낸다. 두면 다음에 돌아올 때 칸이 포커스를 가져간다.
                // 누른 곳이 포커스를 가져가지 않았으면(뷰의 열 머리 등) 누른 칸으로 옮긴다. 창을 떠날 때의 자리로 돌아가지 않는다.
                // 그사이 탭이 바뀌어 누른 뷰가 가려졌으면 누름이 없던 것으로 본다.
                if (pressed is not null && (pressed == Tree || pressed == ActiveHost))
                {
                    EndInputs();
                    var missed = !((IKeyboardInputSink)pressed).HasFocusWithin();
                    if (missed && pressed is ExplorerHost view)
                    {
                        view.FocusView();
                    }
                    else if (missed)
                    {
                        Tree.FocusTree();
                    }

                    return;
                }

                // 경로나 검색어를 입력하다 다른 앱에 다녀온 것이면 입력으로 돌아간다. WPF가 되돌린 곳이 뷰 창이면 칸은 입력 상태인 채 포커스가 없다.
                if (_pathInput.Resume() || _searchInput.Resume() || Keyboard.FocusedElement is not null)
                {
                    return;
                }

                if (toTree)
                {
                    Tree.FocusTree();
                }
                // 열지 못한 탭의 뷰 창은 가려져 있다. WPF가 그 창에 포커스를 되돌렸으면 안내로 옮긴다.
                else if (ActiveHost is { } host && (host.Problem is not null || !((IKeyboardInputSink)host).HasFocusWithin()))
                {
                    host.FocusView();
                }
            });
        }

        return IntPtr.Zero;
    }

    // 포커스를 되돌리기 전에 들어온 누름과 키는 사용자가 포커스를 옮긴 것이다.
    // 키는 꺼낸 뒤의 처리(ThreadPreprocessMessage)에서 이미 창의 단축키로 쓰이므로, 그 앞에서 본다. 되돌리기를 건 그 키를 되돌리기를 거둘 키로 보지 않는다.
    private void WatchInput(ref MSG msg, ref bool handled)
    {
        if (msg.message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN
            or Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN or Native.WM_MBUTTONDOWN or Native.WM_XBUTTONDOWN
            or Native.WM_NCLBUTTONDOWN or Native.WM_NCRBUTTONDOWN or Native.WM_NCMBUTTONDOWN or Native.WM_NCXBUTTONDOWN)
        {
            _reclaim = null;
            WatchDragSource(msg);

            // 하위 폴더를 기다리던 화살표는 메뉴를 열지 않는다. 늦게 열린 메뉴가 그 뒤의 키(Esc, 단축키)나 다른 곳을 누른 뒤의 입력을 가로챈다.
            // 누르고 있는 키의 되풀이는 새 입력이 아니다.
            if (!(msg.message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN && ((long)msg.lParam & Native.KF_PREVIOUSLY_DOWN) != 0))
            {
                _menuTurn++;
            }
        }
    }

    // 보이는 뷰 안의 왼쪽·오른쪽 누르기면 그 탭이 끌기를 시작할 수 있고, 창의 다른 곳(탭 머리글·테두리 등)이나 다른 버튼의 누르기, 키 입력이면 놓는다.
    // 끄는 동안의 키는 끌기 루프가 받아 여기 오지 않는다. 수정 키는 놓지 않는다(누른 채 Ctrl·Shift·Alt를 누르고 끌기를 시작할 수 있다). 메뉴 등 창 밖의 누르기는 보지 않는다(놓은 뒤의 메뉴를 누르는 동안에도 끌기는 이어진다).
    // 키와 누르기만 받는다(WatchInput).
    private void WatchDragSource(MSG msg)
    {
        if (msg.message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN)
        {
            if ((int)msg.wParam is not (Native.VK_SHIFT or Native.VK_CONTROL or Native.VK_MENU))
            {
                _dragSource = null;
            }
        }
        else if (new WindowInteropHelper(this).Handle is var window && (msg.hwnd == window || Native.IsChild(window, msg.hwnd)))
        {
            _dragSource = msg.message is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN && ActiveHost is { } shown && Native.IsChild(shown.Handle, msg.hwnd)
                ? _workspace.ActiveGroup.ActiveTab
                : null;
        }
    }

    // 뷰나 탐색 창의 누름은 최상위 창을 거치지 않으므로 스레드가 메시지를 꺼낼 때 본다.
    // 돌아오는 누름은 창이 아직 뒤에 있을 때(탐색 창은 누름을 처리하면서 창을 앞으로 가져온다)나 보정을 기다리는 동안(뷰는 창이 먼저 앞으로 오고 누름이 뒤따른다) 꺼내진다.
    private void WatchPress(ref MSG msg, ref bool handled)
    {
        if (msg.message is Native.WM_LBUTTONDOWN or Native.WM_RBUTTONDOWN && (_isFocusFixPending || !IsActive))
        {
            if (Native.IsChild(Tree.Handle, msg.hwnd))
            {
                _pressedHost = Tree;
            }
            else if (ActiveHost is { } host && Native.IsChild(host.Handle, msg.hwnd))
            {
                _pressedHost = host;
            }
        }
    }
}
