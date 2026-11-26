using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WtExplorer.Interop;

namespace WtExplorer;

internal sealed class FolderTab(string path) : INotifyPropertyChanged
{
    private string _title = System.IO.Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; set; } = path;

    public ExplorerHost? Host { get; set; }

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }
}

internal sealed class TabGroup(string name, Color color, params string[] paths)
{
    public string Name { get; } = name;

    public Brush Color { get; } = new SolidColorBrush(color);

    public ObservableCollection<FolderTab> Tabs { get; } = new(paths.Select(p => new FolderTab(p)));

    public FolderTab? Active { get; set; }
}

public partial class MainWindow : Window
{
    private readonly bool _dark;
    private readonly bool _frames;
    private readonly List<TabGroup> _groups;
    private FolderTab? _current;

    public MainWindow(bool dark, bool frames)
    {
        _dark = dark;
        _frames = frames;
        InitializeComponent();
        Body.Background = new SolidColorBrush(dark ? Color.FromRgb(0x19, 0x19, 0x19) : Colors.White);

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _groups =
        [
            new TabGroup("공통", Colors.Gray,
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                System.IO.Path.Combine(profile, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            new TabGroup("wtexplorer", Color.FromRgb(0x1D, 0x9E, 0x75), AppContext.BaseDirectory, profile),
            new TabGroup("시스템", Color.FromRgb(0x37, 0x8A, 0xDD), @"C:\", @"C:\Windows"),
        ];

        GroupList.ItemsSource = _groups;
        GroupList.SelectedIndex = 0;
    }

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

    private void OnGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GroupList.SelectedItem is not TabGroup group)
        {
            return;
        }

        TabList.ItemsSource = group.Tabs;
        TabList.SelectedItem = group.Active ?? group.Tabs.FirstOrDefault();
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TabList.SelectedItem is not FolderTab tab || GroupList.SelectedItem is not TabGroup group)
        {
            return;
        }

        group.Active = tab;
        if (_current?.Host is { } previous)
        {
            previous.Visibility = Visibility.Collapsed;
        }

        // 뷰는 탭을 처음 열 때만 만든다. 그룹·탭이 많아도 열지 않은 탭은 자원을 쓰지 않는다.
        if (tab.Host is null)
        {
            var host = new ExplorerHost(tab.Path, _frames, _dark);
            host.Navigated += (path, title) =>
            {
                tab.Path = path;
                tab.Title = title;
                if (_current == tab)
                {
                    PathBox.Text = path;
                }
            };
            tab.Host = host;
            ViewArea.Children.Add(host);
        }

        tab.Host.Visibility = Visibility.Visible;
        _current = tab;
        PathBox.Text = tab.Path;
        Status.Text = $"그룹 {_groups.Count} · 탭 {_groups.Sum(g => g.Tabs.Count)} · 생성된 뷰 {ViewArea.Children.Count}";
    }

    private void OnBack(object sender, RoutedEventArgs e) => _current?.Host?.Go(Native.SBSP_NAVIGATEBACK);

    private void OnForward(object sender, RoutedEventArgs e) => _current?.Host?.Go(Native.SBSP_NAVIGATEFORWARD);

    private void OnUp(object sender, RoutedEventArgs e) => _current?.Host?.Go(Native.SBSP_PARENT);

    private void OnPathKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _current?.Host?.Navigate(PathBox.Text.Trim());
        }
    }
}
