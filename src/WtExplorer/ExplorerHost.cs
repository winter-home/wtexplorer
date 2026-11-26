using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using WtExplorer.Interop;

namespace WtExplorer;

internal sealed class ExplorerHost : HwndHost
{
    private readonly string _initialPath;
    private readonly bool _showFrames;
    private readonly bool _dark;
    private readonly Sink _sink;
    private IntPtr _hwnd;
    private IExplorerBrowser? _browser;
    private uint _cookie;

    public ExplorerHost(string initialPath, bool showFrames, bool dark)
    {
        _initialPath = initialPath;
        _showFrames = showFrames;
        _dark = dark;
        _sink = new Sink(this);
    }

    public event Action<string, string>? Navigated;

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
        catch (COMException)
        {
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    public void Go(uint sbsp)
    {
        try
        {
            _browser?.BrowseToIDList(IntPtr.Zero, sbsp);
        }
        catch (COMException)
        {
        }
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = Native.CreateWindowEx(0, "static", "",
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPCHILDREN | Native.WS_CLIPSIBLINGS,
            0, 0, 0, 0, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Native.AllowDarkModeForWindow(_hwnd, _dark);

        _browser = (IExplorerBrowser)Activator.CreateInstance(Type.GetTypeFromCLSID(Native.CLSID_ExplorerBrowser)!)!;
        _browser.SetOptions(_showFrames ? Native.EBO_SHOWFRAMES : Native.EBO_NOBORDER);

        var rect = new RECT();
        var settings = new FOLDERSETTINGS { ViewMode = Native.FVM_DETAILS };
        _browser.Initialize(_hwnd, ref rect, ref settings);
        _browser.Advise(_sink, out _cookie);
        // 탐색은 메시지를 펌프하는데, 이 메서드는 WPF 레이아웃 도중(디스패처 일시 중단 상태)에 불려 예외가 난다.
        Dispatcher.BeginInvoke(() => Navigate(_initialPath));

        return new HandleRef(this, _hwnd);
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
            var path = Native.NameOf(pidlFolder, Native.SIGDN_DESKTOPABSOLUTEPARSING) ?? "";
            var title = Native.NameOf(pidlFolder, Native.SIGDN_NORMALDISPLAY) ?? path;
            owner.Navigated?.Invoke(path, title);
            return 0;
        }

        public int OnNavigationFailed(IntPtr pidlFolder) => 0;
    }
}
