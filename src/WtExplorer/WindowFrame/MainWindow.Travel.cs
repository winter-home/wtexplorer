using System.Windows;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private void OnBack(object sender, RoutedEventArgs e) => ActiveHost?.GoBack();

    private void OnForward(object sender, RoutedEventArgs e) => ActiveHost?.GoForward();

    private void OnUp(object sender, RoutedEventArgs e) => ActiveHost?.GoUp();

    private void OnReload(object sender, RoutedEventArgs e) => ActiveHost?.Reload();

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
