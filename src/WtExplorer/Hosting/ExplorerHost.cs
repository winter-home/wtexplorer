using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

internal sealed class ExplorerHost : HwndHost
{
    private readonly string _initialPath;
    private readonly Sink _sink;

    // 위치는 PIDL 바이트로 적는다. 경로 문자열이 없는 가상 폴더도 그대로 돌아갈 수 있다.
    private readonly TravelHistory<byte[]> _history = new(Native.ILIsEqual);
    private bool _dark;
    private IntPtr _hwnd;
    private IExplorerBrowser? _browser;
    private uint _cookie;
    private bool _isFirstViewFitted;

    public ExplorerHost(string initialPath, bool dark)
    {
        _initialPath = initialPath;
        _dark = dark;
        _sink = new Sink(this);
    }

    // 탐색이 끝날 때마다 경로와 표시 이름을 알린다. 경로 문자열이 없는 위치에서는 경로가 null이다.
    public event Action<string?, string>? Navigated;

    // 지금 위치의 아이콘과, 뿌리 쪽부터 그 위치까지의 단계다. 첫 탐색을 마치기 전에는 없다.
    public ImageSource? Icon { get; private set; }

    public IReadOnlyList<ShellLocation> Steps { get; private set; } = [];

    public bool CanGoBack => _history.CanGoBack;

    public bool CanGoForward => _history.CanGoForward;

    public bool CanGoUp { get; private set; }

    public void SetDark(bool dark)
    {
        _dark = dark;
        if (_hwnd != IntPtr.Zero)
        {
            Native.AllowDarkModeForWindow(_hwnd, dark);
            ApplyTheme();
        }
    }

    public void Navigate(string path)
    {
        if (_browser is null || Native.SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0)
        {
            return;
        }

        try
        {
            _browser.BrowseToIDList(pidl, Native.SBSP_ABSOLUTE);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    public void Navigate(ShellLocation location)
    {
        // 가리키는 폴더는 열 때 찾는다. 목록을 만들 때 찾으면 끊긴 네트워크 폴더를 가리키는 항목 하나가 목록 전체를 붙잡는다.
        if (location.PointsElsewhere && Native.NameOf(location.IdList, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { } path)
        {
            Navigate(path);
        }
        else
        {
            Browse(location.IdList);
        }
    }

    // 뷰의 목록이 키를 받는 중인지. 뷰 안의 이름 편집 칸에 포커스가 있으면 아니다.
    public bool HasListFocus => HasFocusWithinCore() && Native.ClassNameOf(Native.GetFocus()) != "Edit";

    public void GoBack() => Travel(-1);

    public void GoForward() => Travel(1);

    public void GoUp()
    {
        if (CanGoUp)
        {
            _browser?.BrowseToIDList(IntPtr.Zero, Native.SBSP_PARENT);
        }
    }

    public void Reload()
    {
        var iid = typeof(IShellView).GUID;
        if (_browser is not null && _browser.GetCurrentView(ref iid, out var view) == 0)
        {
            ((IShellView)view!).Refresh();
        }
    }

    private void Travel(int step)
    {
        if (_history.TryTarget(step, out var location) && !Browse(location))
        {
            _history.Abandon();
        }
    }

    private bool Browse(byte[] location)
    {
        if (_browser is null)
        {
            return false;
        }

        var target = GCHandle.Alloc(location, GCHandleType.Pinned);
        try
        {
            return _browser.BrowseToIDList(target.AddrOfPinnedObject(), Native.SBSP_ABSOLUTE) == 0;
        }
        finally
        {
            target.Free();
        }
    }

    // 키 입력이 이 탭의 뷰로 가게 한다. 포커스는 이 창이 받아 뷰로 넘긴다.
    // 뷰가 아직 없으면(첫 탐색이 끝나기 전이거나 탐색에 실패한 탭) 이 창에 맡겨 두고, 뷰가 생길 때 넘긴다.
    public void FocusView()
    {
        if (_hwnd != IntPtr.Zero)
        {
            Native.SetFocus(_hwnd);
        }
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = Native.CreateWindowEx(0, "static", "",
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPCHILDREN | Native.WS_CLIPSIBLINGS,
            0, 0, 0, 0, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Native.AllowDarkModeForWindow(_hwnd, _dark);

        _browser = (IExplorerBrowser)Activator.CreateInstance(Type.GetTypeFromCLSID(Native.CLSID_ExplorerBrowser)!)!;
        _browser.SetOptions(Native.EBO_NOBORDER);

        var rect = new RECT();
        var settings = new FOLDERSETTINGS { ViewMode = Native.FVM_DETAILS };
        _browser.Initialize(_hwnd, ref rect, ref settings);
        _browser.Advise(_sink, out _cookie);
        // 탐색은 메시지를 펌프하는데, 이 메서드는 WPF 레이아웃 도중(디스패처 일시 중단 상태)에 불려 예외가 난다.
        Dispatcher.BeginInvoke(() => Navigate(_initialPath));

        return new HandleRef(this, _hwnd);
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 이 창이 포커스를 받으면 뷰로 넘긴다. FocusView가 그렇게 주고, WPF도 확인 창을 닫고 돌아올 때 뷰가 아니라 이 창에 되돌린다.
        // 가려진 탭이면 넘기지 않는다. MainWindow가 보이는 탭으로 다시 옮긴다.
        if (msg == Native.WM_SETFOCUS && IsVisible)
        {
            ActivateView();
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        if (_browser is not null)
        {
            _browser.Unadvise(_cookie);
            _browser.Destroy();
            Marshal.ReleaseComObject(_browser);
            _browser = null;
        }

        Native.DestroyWindow(hwnd.Handle);
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        FitBrowser();
    }

    // 뷰가 생기기 전에 정한 크기는 뷰에 적용되지 않고, 같은 크기를 다시 주면 무시된다.
    // 창이 뜬 뒤에 만든 탭은 그 뒤로 크기 변경이 없어 뷰가 크기 0으로 남으므로, 첫 뷰가 생기면 크기를 비웠다가 다시 준다.
    private void FitFirstView()
    {
        if (_isFirstViewFitted)
        {
            return;
        }

        _isFirstViewFitted = true;
        _browser?.SetRect(IntPtr.Zero, new RECT());
        FitBrowser();
    }

    private void FitBrowser()
    {
        if (_browser is not null && Native.GetClientRect(_hwnd, out var rect))
        {
            _browser.SetRect(IntPtr.Zero, rect);
        }
    }

    // 뷰에 키를 넘기지 않으면 F2·Delete·Ctrl+C 같은 탐색기 단축키가 동작하지 않는다.
    protected override bool TranslateAcceleratorCore(ref MSG msg, ModifierKeys modifiers)
    {
        return _browser is IInputObject input && input.TranslateAcceleratorIO(ref msg) == 0;
    }

    private void ActivateView()
    {
        var none = default(MSG);
        (_browser as IInputObject)?.UIActivateIO(true, ref none);
    }

    private void ApplyTheme()
    {
        Native.EnumChildWindows(_hwnd, (child, _) =>
        {
            Native.AllowDarkModeForWindow(child, _dark);
            Native.SendMessage(child, Native.WM_THEMECHANGED, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }

    private sealed class Sink(ExplorerHost owner) : IExplorerBrowserEvents
    {
        public int OnNavigationPending(IntPtr pidlFolder) => 0;

        public int OnViewCreated(object psv)
        {
            owner.ApplyTheme();
            return 0;
        }

        public int OnNavigationComplete(IntPtr pidlFolder)
        {
            owner.ApplyTheme();
            owner.FitFirstView();
            if (owner.IsVisible && Native.GetFocus() == owner._hwnd)
            {
                owner.ActivateView();
            }

            var location = new byte[Native.ILGetSize(pidlFolder)];
            Marshal.Copy(pidlFolder, location, 0, location.Length);
            owner._history.Arrive(location);

            // 바탕 화면(이름 공간의 뿌리)의 PIDL은 끝 표시뿐이다.
            owner.CanGoUp = location.Length > sizeof(ushort);

            var path = Native.NameOf(pidlFolder, Native.SIGDN_DESKTOPABSOLUTEPARSING);
            if (string.IsNullOrWhiteSpace(path))
            {
                path = null;
            }

            var title = Native.NameOf(pidlFolder, Native.SIGDN_NORMALDISPLAY) ?? path ?? "";

            // 이 콜백에서 난 예외는 COM 경계에서 사라진다. 구독자의 실패가 묻히지 않도록 창의 메시지 처리로 넘겨 알린다.
            // 아이콘을 구하다 실패해도 경로·제목의 알림은 나가야 한다. 그때는 아이콘이 없는 것으로 알린다.
            ImageSource? icon = null;
            try
            {
                icon = ShellIcons.Of(location);
            }
            finally
            {
                owner.Dispatcher.BeginInvoke(() =>
                {
                    owner.Icon = icon;
                    owner.Steps = ShellPath.Steps(location);
                    owner.Navigated?.Invoke(path, title);
                });
            }

            return 0;
        }

        public int OnNavigationFailed(IntPtr pidlFolder)
        {
            owner._history.Abandon();
            return 0;
        }
    }
}
