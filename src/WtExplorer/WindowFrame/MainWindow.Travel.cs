using System.Windows;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private void OnBack(object sender, RoutedEventArgs e) => Travel(host => host.GoBack());

    private void OnForward(object sender, RoutedEventArgs e) => Travel(host => host.GoForward());

    private void OnUp(object sender, RoutedEventArgs e) => Travel(host => host.GoUp());

    private void OnReload(object sender, RoutedEventArgs e) => Travel(host => host.Reload());

    // 틀에서 이동을 시킨 뒤의 키 입력은 뷰로 간다. 틀의 버튼은 포커스를 받지 않아 포커스가 있던 자리에 남는다.
    // 그룹 이름이나 경로를 고치던 중이면 뒤이은 키 입력이 그 칸에 들어가므로 뷰로 옮긴다.
    private void Travel(Action<ExplorerHost> go)
    {
        if (ActiveHost is { } host)
        {
            go(host);
            host.FocusView();
        }
    }

    private void UpdateTravelButtons()
    {
        var host = ActiveHost;
        BackButton.IsEnabled = host is { CanGoBack: true };
        ForwardButton.IsEnabled = host is { CanGoForward: true };
        UpButton.IsEnabled = host is { CanGoUp: true };
    }

    // 마우스의 뒤로·앞으로 버튼과 키보드의 브라우저 키는 이 알림으로 온다. 뷰 위에서 누른 것도 뷰가 쓰지 않아 여기까지 올라온다.
    private IntPtr TravelProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != Native.WM_APPCOMMAND)
        {
            return IntPtr.Zero;
        }

        // 명령은 lParam의 상위 워드에 있고, 그 위 네 비트는 입력 장치다.
        switch ((int)((long)lParam >> 16) & 0x0FFF)
        {
            case Native.APPCOMMAND_BROWSER_BACKWARD:
                ActiveHost?.GoBack();
                break;
            case Native.APPCOMMAND_BROWSER_FORWARD:
                ActiveHost?.GoForward();
                break;
            case Native.APPCOMMAND_BROWSER_REFRESH:
                ActiveHost?.Reload();
                break;
            default:
                return IntPtr.Zero;
        }

        handled = true;
        return 1;
    }
}
