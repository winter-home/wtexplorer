using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WtExplorer.Core;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow : Window
{
    private readonly bool _dark;
    private readonly Workspace _workspace;
    private readonly Dictionary<FolderTab, ExplorerHost> _hosts = [];
    private bool _isRefreshing;
    private FolderTab? _shownTab;

    public MainWindow(bool dark, Workspace workspace)
    {
        _dark = dark;
        _workspace = workspace;
        InitializeComponent();

        _workspace.Changed += OnWorkspaceChanged;
        Refresh();
    }

    private IEnumerable<FolderTab> OpenTabs => _workspace.Groups.SelectMany(group => group.Tabs);

    private ExplorerHost? ActiveHost => _hosts.GetValueOrDefault(_workspace.ActiveGroup.ActiveTab);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)!.CompositionTarget!.BackgroundColor = Colors.Transparent;

        var darkFlag = _dark ? 1 : 0;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkFlag, sizeof(int));
        var backdrop = Native.DWMSBT_MAINWINDOW;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        ExtendBackdropOverChrome();
    }

    // 닫힌 창의 화면은 더 맞추지 않는다. 탐색 완료를 모델에 반영하는 쪽은 끊지 않는다.
    // 닫히는 도중에 넘어온 완료가 종료 시 저장에 들어갈 수 있게 하기 위해서다.
    protected override void OnClosed(EventArgs e)
    {
        _workspace.Changed -= OnWorkspaceChanged;
        base.OnClosed(e);
    }

    private void OnWorkspaceChanged(object? sender, EventArgs e) => Refresh();

    private void OnChromeSizeChanged(object sender, SizeChangedEventArgs e) => ExtendBackdropOverChrome();

    // Mica는 그룹·탭 띠까지만 확장한다. 내장 뷰 영역까지 확장하면 뷰의 글자가 투명하게 합성되어 보이지 않는다.
    private void ExtendBackdropOverChrome()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var top = (int)Math.Ceiling(ChromeRows.ActualHeight * VisualTreeHelper.GetDpi(this).DpiScaleY);
        var margins = new Native.MARGINS { Top = top };
        Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
    }

    // 모델은 속성·목록 단위 알림을 내지 않으므로 변경 알림마다 화면 전체를 모델에 맞춘다.
    private void Refresh()
    {
        // 목록을 다시 채우는 동안의 선택 변경은 사용자의 선택이 아니다.
        _isRefreshing = true;
        try
        {
            GroupList.ItemsSource = _workspace.Groups.ToList();
            GroupList.SelectedItem = _workspace.ActiveGroup;
            TabList.ItemsSource = _workspace.ActiveGroup.Tabs.ToList();
            TabList.SelectedItem = _workspace.ActiveGroup.ActiveTab;
        }
        finally
        {
            _isRefreshing = false;
        }

        // 그룹 간 이동은 닫기가 아니므로, 뷰를 해제할지는 작업 공간의 전체 탭과 비교해 정한다.
        var open = OpenTabs.ToHashSet();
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

    private ExplorerHost CreateHost(FolderTab tab)
    {
        var host = new ExplorerHost(tab.Path, _dark);
        host.Navigated += (path, title) =>
        {
            // 알림이 메시지 처리로 넘어오는 사이에 탭이 닫혔을 수 있다.
            if (!OpenTabs.Contains(tab))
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
        if (!_isRefreshing && GroupList.SelectedItem is TabGroup group)
        {
            _workspace.ActivateGroup(group);
        }
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isRefreshing && TabList.SelectedItem is FolderTab tab)
        {
            _workspace.ActivateTab(tab);
        }
    }

    private void OnAddGroup(object sender, RoutedEventArgs e)
    {
        var colors = Enum.GetValues<GroupColor>();
        _workspace.AddGroup($"그룹 {_workspace.Groups.Count + 1}", colors[_workspace.Groups.Count % colors.Length]);
    }

    private void OnRemoveGroup(object sender, RoutedEventArgs e) => _workspace.RemoveGroup(_workspace.ActiveGroup);

    private void OnAddTab(object sender, RoutedEventArgs e) => _workspace.AddTab(_workspace.ActiveGroup);

    private void OnCloseTab(object sender, RoutedEventArgs e) => _workspace.CloseTab(_workspace.ActiveGroup.ActiveTab);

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
