using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using WtExplorer.Core;
using WtExplorer.Dialogs;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow : Window
{
    // 탭 줄의 닫기 버튼만 내는 명령이다. 처리기는 명령을 낸 버튼이 속한 탭을 닫는다.
    // 범용 닫기 명령을 쓰면 메뉴·단축키의 닫기도 포커스 위치에 따라 이 처리기로 와서 활성 탭이 아닌 탭을 닫는다.
    public static readonly RoutedCommand CloseTabInStrip = new();

    private readonly Workspace _workspace;
    private readonly ObservableCollection<GroupEntry> _groupEntries = [];
    private readonly ObservableCollection<TabEntry> _tabEntries = [];
    private readonly Dictionary<FolderTab, ExplorerHost> _hosts = [];
    private readonly FrameInput _pathInput;
    private readonly FrameInput _searchInput;
    private bool _isRefreshing;
    private bool _isStripSelection;
    private FolderTab? _shownTab;
    private FolderTab? _middlePressedTab;
    private bool _dark;

    public MainWindow(bool dark, Workspace workspace, WindowPlacement? placement, int? treeWidth)
    {
        _dark = dark;
        _placement = placement;
        _workspace = workspace;
        InitializeComponent();
        if (treeWidth is { } width)
        {
            TreeColumn.Width = new GridLength(width);
        }

        Tree.SetDark(dark);
        AttachTree();
        _pathInput = new FrameInput(this, PathBox, ShowPathEdit, HidePathEdit);
        _searchInput = new FrameInput(this, SearchBox, null, ShowSearch);
        GroupList.ItemsSource = _groupEntries;
        TabList.ItemsSource = _tabEntries;
        AttachDrag();

        _workspace.Changed += OnWorkspaceChanged;
        Refresh();
    }

    private ExplorerHost? ActiveHost => _hosts.GetValueOrDefault(_workspace.ActiveGroup.ActiveTab);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        AttachFrame(hwnd);
        HwndSource.FromHwnd(hwnd)!.AddHook(FocusProc);
        ComponentDispatcher.ThreadPreprocessMessage += WatchPress;
        ComponentDispatcher.ThreadFilterMessage += WatchInput;
        HwndSource.FromHwnd(hwnd)!.AddHook(TravelProc);
        AttachClipboard(hwnd);
        RestorePlacement(hwnd);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        // 고치던 이름이 종료할 때 저장되도록 여기서 적용한다. 닫히면서 칸이 포커스를 잃는 때에 기대지 않는다.
        EndRename(apply: true);
        CapturePlacement();
    }

    // 닫힌 창의 화면은 더 맞추지 않는다. 탐색 완료를 모델에 반영하는 쪽은 끊지 않는다.
    // 닫히는 도중에 넘어온 완료가 종료 시 저장에 들어갈 수 있게 하기 위해서다.
    protected override void OnClosed(EventArgs e)
    {
        _workspace.Changed -= OnWorkspaceChanged;
        ComponentDispatcher.ThreadPreprocessMessage -= WatchPress;
        ComponentDispatcher.ThreadFilterMessage -= WatchInput;
        base.OnClosed(e);
    }

    private void OnWorkspaceChanged(object? sender, EventArgs e) => Refresh();

    public void ApplyMode(bool dark)
    {
        _dark = dark;
        ApplyFrameMode();
        Tree.SetDark(dark);
        foreach (var host in _hosts.Values)
        {
            host.SetDark(dark);
        }
    }

    // 모델은 속성·목록 단위 알림을 내지 않으므로 변경 알림마다 화면 전체를 모델에 맞춘다.
    private void Refresh()
    {
        // 목록을 맞추는 동안의 선택 변경은 사용자의 선택이 아니다.
        _isRefreshing = true;
        try
        {
            // 줄에서 빠진 칸이 포커스를 잃는 일은 그룹 줄까지 오지 않는다. 고치던 그룹이 없어졌으면 빠지기 전에 편집을 끝낸다.
            if (_renaming is { } renaming && !_workspace.Contains(renaming.Group))
            {
                EndRename(apply: false);
            }

            ListSync.Apply(_groupEntries, _workspace.Groups, entry => entry.Group, group => new GroupEntry(group));
            ListSync.Apply(_tabEntries, _workspace.ActiveGroup.Tabs, entry => entry.Tab, tab => new TabEntry(tab));
            foreach (var entry in _groupEntries)
            {
                entry.Update();
            }

            UpdateTabEntries();

            GroupList.SelectedItem = _groupEntries.First(entry => entry.Group == _workspace.ActiveGroup);
            TabList.SelectedItem = _tabEntries.First(entry => entry.Tab == _workspace.ActiveGroup.ActiveTab);
        }
        finally
        {
            _isRefreshing = false;
        }

        // 그룹 간 이동은 닫기가 아니므로, 뷰를 해제할지는 작업 공간의 전체 탭과 비교해 정한다.
        var open = _workspace.Groups.SelectMany(group => group.Tabs).ToHashSet();
        foreach (var (tab, host) in _hosts.Where(pair => !open.Contains(pair.Key)).ToList())
        {
            _hosts.Remove(tab);
            ViewArea.Children.Remove(host);
            host.Dispose();
        }

        // 뷰는 탭을 처음 열 때만 만든다. 그룹·탭이 많아도 열지 않은 탭은 자원을 쓰지 않는다.
        var active = _workspace.ActiveGroup.ActiveTab;
        if (!_hosts.TryGetValue(active, out var current))
        {
            current = CreateHost(active);
        }

        foreach (var host in _hosts.Values)
        {
            host.Visibility = host == current ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_shownTab != active)
        {
            _shownTab = active;

            // 입력하던 경로와 검색어는 앞서 보이던 탭의 것이다. 창이 비활성인 동안 탭이 바뀌면 칸이 포커스를 잃는 일로는 입력이 끝나지 않는다.
            EndInputs();

            // 창을 떠날 때 탐색 창에 있던 포커스도 앞서 보이던 탭에서의 것이다. 떠나 있는 동안 탭이 바뀌었으면 돌아와서 뷰로 간다.
            _wasTreeFocused = false;
            ShowAddress();
            ShowSearch();
            Tree.Show(current.Place);

            // 줄에서 고른 것이면 포커스를 줄에 둔다. 화살표 키로 줄 안을 옮겨 다닐 수 있어야 하고, 포인터로 고른 항목의 포커스는 버튼을 놓을 때 옮긴다.
            // 줄 밖에서 바꾼 것(단축키·메뉴)은 포커스가 줄에 있었더라도 옮긴다. 그대로 두면 포커스가 선택되지 않은 항목에 남는다.
            if (!(_isStripSelection && IsStripItem(Keyboard.FocusedElement)))
            {
                FocusViewLater();
            }
        }

        UpdateTravelButtons();
        ShowStatus();
    }

    private void UpdateTabEntries()
    {
        foreach (var entry in _tabEntries)
        {
            entry.Update(_workspace.CanCloseTab(entry.Tab), _hosts.GetValueOrDefault(entry.Tab)?.Icon);
        }
    }

    private ExplorerHost CreateHost(FolderTab tab)
    {
        var host = new ExplorerHost(tab.Path, _dark, tab.View, tab.Sort);
        host.Navigated += (path, title) =>
        {
            // 알림이 메시지 처리로 넘어오는 사이에 탭이 닫혔을 수 있다.
            if (!_workspace.Contains(tab))
            {
                return;
            }

            // 경로 문자열이 없는 위치는 모델에 적지 않는다. 적어도 다음 실행에서 그 탭을 다시 열 수 없다.
            if (path is not null)
            {
                _workspace.UpdateTabLocation(tab, path, title);
            }

            // 세션에서 되살린 탭의 첫 탐색처럼 모델이 달라지지 않는 탐색에는 변경 알림이 없다. 아이콘은 여기서 맞춘다.
            UpdateTabEntries();

            if (tab == _workspace.ActiveGroup.ActiveTab)
            {
                ShowAddress();
                UpdateTravelButtons();
                FollowTree();

                // 검색어를 넣는 중이면 그 글자를 둔다. 앞서 시킨 탐색이 입력하는 동안 끝날 수 있다.
                if (!_searchInput.IsEditing)
                {
                    ShowSearch();
                }
            }
        };
        host.Leaving += () =>
        {
            if (host == ActiveHost)
            {
                Tree.Leave();
            }
        };
        host.Failed += () =>
        {
            // 떠난다고 들은 탐색 창이 떠나지 않은 것을 알게 한다. 트리에서 고른 곳으로 가지 못했으면 선택이 그 항목에 남아 있고,
            // 다른 탐색이었으면 떠날 때 받아들인(알려지지 않았던) 선택이 남아 있다.
            if (host == ActiveHost)
            {
                FollowTree();
            }
        };
        host.Opened += folders =>
        {
            if (host == ActiveHost && OpenTabs([.. folders.Select(folder => (folder.Name, (byte[]?)folder.IdList))]) is { Count: > 0 } failed)
            {
                ConfirmDialog.Tell(this, "새 탭에서 열기", $"이 위치를 열 수 없습니다.\n\n{string.Join('\n', failed)}");
            }
        };
        host.StatusChanged += () =>
        {
            if (host == ActiveHost)
            {
                ShowStatus();
            }
        };
        host.ViewChanged += () =>
        {
            if (_workspace.Contains(tab))
            {
                _workspace.SetTabView(tab, host.View, host.Sort);
            }
        };
        _hosts.Add(tab, host);
        ViewArea.Children.Add(host);
        return host;
    }

    // 폴더들을 보이는 그룹의 새 탭으로 열고, 열지 못한 것의 이름을 돌려준다. 갈 곳(Target)을 찾지 못했거나 경로 문자열이 없는 위치는 탭으로 둘 수 없다.
    private IReadOnlyList<string> OpenTabs(IReadOnlyList<(string Name, byte[]? Target)> folders)
    {
        var tabs = new List<(string Path, string Title)>();
        var failed = new List<string>();
        foreach (var (name, target) in folders)
        {
            if (target is not null && ShellPath.PathOf(target) is { } path)
            {
                tabs.Add((path, name));
            }
            else
            {
                failed.Add(name);
            }
        }

        _workspace.AddTabs(_workspace.ActiveGroup, tabs);
        return failed;
    }

    private void OnGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing)
        {
            return;
        }

        if (GroupList.SelectedItem is GroupEntry entry)
        {
            SelectFromStrip(() => _workspace.ActivateGroup(entry.Group));
        }
        else
        {
            // Ctrl+클릭은 목록의 선택을 풀지만 모델에는 활성 그룹이 항상 있다.
            Refresh();
        }
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing)
        {
            return;
        }

        if (TabList.SelectedItem is TabEntry entry)
        {
            SelectFromStrip(() => _workspace.ActivateTab(entry.Tab));
        }
        else
        {
            Refresh();
        }
    }

    private void SelectFromStrip(Action activate)
    {
        _isStripSelection = true;
        try
        {
            activate();
        }
        finally
        {
            _isStripSelection = false;
        }
    }

    private void OnAddGroup(object sender, RoutedEventArgs e) => _workspace.AddGroup();

    private void OnAddTab(object sender, RoutedEventArgs e) => _workspace.AddTab(_workspace.ActiveGroup);

    private void OnTabCloseCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (TabAt(e.OriginalSource) is { } tab)
        {
            _workspace.CloseTab(tab);
        }
    }

    private void OnTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            _middlePressedTab = TabAt(e.OriginalSource);
        }
    }

    private void OnTabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
        {
            return;
        }

        // 누른 탭 위에서 놓았을 때만 닫는다. 놓은 자리만 보면 누른 채 옮겨 간 다른 탭이 닫힌다.
        var pressed = _middlePressedTab;
        _middlePressedTab = null;
        if (pressed is not null && pressed == TabAt(e.OriginalSource))
        {
            _workspace.CloseTab(pressed);
        }
    }

    private FolderTab? TabAt(object source) => ItemAt<TabEntry>(TabList, source)?.Tab;

    // 요소의 데이터 컨텍스트로 찾으면 안 된다. 닫기 버튼의 글리프처럼 자기 내용을 데이터 컨텍스트로 갖는 요소가 있다.
    private static T? ItemAt<T>(ListBox strip, object source)
        where T : class =>
        source is DependencyObject element && ItemsControl.ContainerFromElement(strip, element) is ListBoxItem { Content: T item }
            ? item
            : null;

    // 탭 줄 밖에서 놓은 가운데 버튼은 여기로 오지 않는다. 누른 탭을 남겨 두면 나중에 밖에서 누르고 그 탭에서 놓을 때 닫힌다.
    private void OnTabMouseLeave(object sender, MouseEventArgs e) => _middlePressedTab = null;
}
