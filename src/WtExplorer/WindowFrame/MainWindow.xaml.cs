using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using WtExplorer.Core;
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
    private bool _isRefreshing;
    private FolderTab? _shownTab;
    private FolderTab? _middlePressedTab;
    private bool _dark;

    public MainWindow(bool dark, Workspace workspace, WindowPlacement? placement)
    {
        _dark = dark;
        _placement = placement;
        _workspace = workspace;
        InitializeComponent();
        GroupList.ItemsSource = _groupEntries;
        TabList.ItemsSource = _tabEntries;

        _workspace.Changed += OnWorkspaceChanged;
        Refresh();
    }

    private ExplorerHost? ActiveHost => _hosts.GetValueOrDefault(_workspace.ActiveGroup.ActiveTab);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        AttachFrame(hwnd);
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
        base.OnClosed(e);
    }

    private void OnWorkspaceChanged(object? sender, EventArgs e) => Refresh();

    public void ApplyMode(bool dark)
    {
        _dark = dark;
        ApplyFrameMode();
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

            Sync(_groupEntries, _workspace.Groups, entry => entry.Group, group => new GroupEntry(group));
            Sync(_tabEntries, _workspace.ActiveGroup.Tabs, entry => entry.Tab, tab => new TabEntry(tab));
            foreach (var entry in _groupEntries)
            {
                entry.Update();
            }

            foreach (var entry in _tabEntries)
            {
                entry.Update(_workspace.CanCloseTab(entry.Tab));
            }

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

        // 주소는 표시하는 탭이 바뀔 때와 그 탭의 탐색이 끝날 때만 쓴다. 다른 탭의 변경 알림에 다시 쓰면 입력 중인 주소가 지워진다.
        if (_shownTab != active)
        {
            _shownTab = active;
            PathBox.Text = active.Path;
        }

        Status.Text = $"그룹 {_workspace.Groups.Count} · 탭 {open.Count} · 생성된 뷰 {_hosts.Count}";
    }

    // 목록을 통째로 바꾸지 않고 모델의 순서에 맞게 빼고 넣고 옮긴다. 남는 항목은 그대로 있어 항목의 화면 상태가 유지된다.
    private static void Sync<TModel, TEntry>(
        ObservableCollection<TEntry> entries, IReadOnlyList<TModel> models, Func<TEntry, TModel> modelOf, Func<TModel, TEntry> create)
        where TModel : class
    {
        var live = models.ToHashSet();
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            if (!live.Contains(modelOf(entries[i])))
            {
                entries.RemoveAt(i);
            }
        }

        for (var i = 0; i < models.Count; i++)
        {
            var at = i;
            while (at < entries.Count && modelOf(entries[at]) != models[i])
            {
                at++;
            }

            if (at == entries.Count)
            {
                entries.Insert(i, create(models[i]));
            }
            else if (at != i)
            {
                entries.Move(at, i);
            }
        }
    }

    private ExplorerHost CreateHost(FolderTab tab)
    {
        var host = new ExplorerHost(tab.Path, _dark);
        host.Navigated += (path, title) =>
        {
            // 알림이 메시지 처리로 넘어오는 사이에 탭이 닫혔을 수 있다.
            if (!_workspace.Contains(tab))
            {
                return;
            }

            _workspace.UpdateTabLocation(tab, path, title);

            // 같은 위치로 다시 이동하면 변경 알림이 없으므로, 제출한 주소를 확정된 경로로 바꾸려면 여기서 써야 한다.
            if (tab == _workspace.ActiveGroup.ActiveTab)
            {
                PathBox.Text = path;
            }
        };
        _hosts.Add(tab, host);
        ViewArea.Children.Add(host);
        return host;
    }

    private void OnGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing)
        {
            return;
        }

        if (GroupList.SelectedItem is GroupEntry entry)
        {
            _workspace.ActivateGroup(entry.Group);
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
            _workspace.ActivateTab(entry.Tab);
        }
        else
        {
            Refresh();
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

    private void OnBack(object sender, RoutedEventArgs e) => ActiveHost?.Go(Native.SBSP_NAVIGATEBACK);

    private void OnForward(object sender, RoutedEventArgs e) => ActiveHost?.Go(Native.SBSP_NAVIGATEFORWARD);

    private void OnUp(object sender, RoutedEventArgs e) => ActiveHost?.Go(Native.SBSP_PARENT);

    private void OnPathKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ActiveHost?.Navigate(PathBox.Text.Trim());
        }
    }
}
