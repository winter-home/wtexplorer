using System.Windows;
using WtExplorer.Dialogs;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private void OnBack(object sender, RoutedEventArgs e) => GoBack();

    private void OnForward(object sender, RoutedEventArgs e) => GoForward();

    private void OnUp(object sender, RoutedEventArgs e) => GoUp();

    private void OnReload(object sender, RoutedEventArgs e) =>
        Travel(host =>
        {
            host.Reload();
            return true;
        });

    private void GoBack() => Travel(host => host.GoBack());

    private void GoForward() => Travel(host => host.GoForward());

    private void GoUp() => Travel(host => host.GoUp());

    // 틀에서 이동을 시킨 뒤의 키 입력은 뷰로 간다. 틀의 버튼은 포커스를 받지 않아 포커스가 있던 자리에 남는다.
    // 그룹 이름이나 경로를 고치던 중이면 뒤이은 키 입력이 그 칸에 들어가므로 뷰로 옮긴다.
    // 이동을 시작하지 못했으면(go가 false) 아무것도 하지 않는다. 단축키와 마우스 버튼은 버튼처럼 꺼져 있지 않아 갈 수 없을 때도 온다.
    // 그때 포커스만 옮기면 고치던 경로나 그룹 이름, 뷰 안에서 고치던 파일 이름이 이동 없이 끝난다.
    private bool Travel(Func<ExplorerHost, bool> go)
    {
        if (ActiveHost is not { } host || !go(host))
        {
            return false;
        }

        // 포커스를 옮기는 것만으로는 경로나 검색어의 입력이 끝나지 않을 수 있다. 이동하는 사이 셸이 창을 띄워 이 창이 비활성이 됐으면
        // 칸은 포커스를 잃고도 입력 상태로 남고, 창이 돌아올 때 이동 전의 글자를 든 채 다시 입력을 받는다.
        EndInputs();
        host.FocusView();
        return true;
    }

    private void EndInputs()
    {
        _pathInput.End();
        _searchInput.End();
    }

    // Enter·Esc로 입력을 끝낸 뒤의 키 입력은 뷰로 간다. go가 null이면 이동 없이 끝낸다(Esc, 고치지 않은 글자).
    private void Submit(FrameInput input, Func<ExplorerHost, bool>? go, string title, string failure)
    {
        // 이동보다 먼저 입력을 끝낸다. 넣은 글자를 푸는 동안 창이 비활성이 되면 칸이 포커스를 잃어도 입력이 끝나지 않고,
        // 돌아올 때 제출한 글자를 든 채 다시 입력을 받는다.
        input.End();
        if (go is not null && Travel(go))
        {
            return;
        }

        ActiveHost?.FocusView();
        if (go is not null)
        {
            ConfirmDialog.Tell(this, title, failure);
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
                GoBack();
                break;
            case Native.APPCOMMAND_BROWSER_FORWARD:
                GoForward();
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
