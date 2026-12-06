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
            return TravelResult.Started;
        }, ownInputs: 0);

    private void GoBack(bool tells = true) => Move(host => host.GoBack(), tells);

    private void GoForward(bool tells = true) => Move(host => host.GoForward(), tells);

    private void GoUp(bool tells = true) => Move(host => host.GoUp(), tells);

    // 틀의 이동(버튼·단축키·마우스 버튼의 뒤로·앞으로·위로, 경로 단계와 그 메뉴)이다. 갈 곳이 있는데 시작하지 못했으면(셸이 받지 않음, 가리키는 곳을 찾지 못함)
    // 한 번 알린다. 갈 곳이 없거나 앞 이동이 끝나지 않았으면(Busy: 거듭 누름, 더블클릭) 알리지 않는다. 단축키와 마우스 버튼은 버튼처럼 꺼져 있지 않아 갈 수 없을 때도 온다.
    // 누르고 있어 되풀이된 단축키(tells가 거짓)도 알리지 않는다. 시킨 탭이 그사이 닫혔거나 바뀌었거나 창이 닫혔으면 알리지 않는다.
    private void Move(Func<ExplorerHost, TravelResult> go, bool tells = true)
    {
        var host = ActiveHost;
        if (Travel(go) == TravelResult.Failed && tells && host == ActiveHost && !_isClosed)
        {
            ConfirmDialog.Tell(this, "이동", "이동하지 못했습니다.");
        }
    }

    // 틀에서 이동을 시작한 뒤의 키 입력은 뷰로 간다. 틀의 버튼은 포커스를 받지 않아 포커스가 있던 자리에 남는다.
    // 그룹 이름이나 경로를 고치던 중이면 뒤이은 키 입력이 그 칸에 들어가므로 뷰로 옮긴다.
    // 시작하지 않았으면(갈 곳 없음, 실패, 다른 탐색이 대신함) 포커스를 옮기지 않는다. 포커스만 옮기면 고치던 경로나 그룹 이름,
    // 뷰 안에서 고치던 파일 이름이 이동 없이 끝나고, 대신한 탐색(트리에서 고름)을 시킨 곳의 포커스를 빼앗는다.
    private TravelResult Travel(Func<ExplorerHost, TravelResult> go, int ownInputs = 1)
    {
        _travelTurn++;
        if (ActiveHost is not { } host)
        {
            return TravelResult.Unavailable;
        }

        // 셸 호출이 메시지를 돌리는 사이 탭을 바꿨거나 창을 닫았으면 바뀐 탭의 입력과 포커스는 그대로 둔다.
        // 그 사이 그 탭에 다른 이동이 시켜졌어도(트리에서 고름) 그 입력을 시킨 곳의 포커스를 빼앗지 않는다. 이 이동이 세는 입력은 많아야 ownInputs개다.
        var inputs = host.Inputs;
        var result = go(host);
        if (result != TravelResult.Started || host != ActiveHost || _isClosed || host.Inputs > inputs + ownInputs)
        {
            return result;
        }

        // 포커스를 옮기는 것만으로는 경로나 검색어의 입력이 끝나지 않을 수 있다. 이동하는 사이 셸이 창을 띄워 이 창이 비활성이 됐으면
        // 칸은 포커스를 잃고도 입력 상태로 남고, 창이 돌아올 때 이동 전의 글자를 든 채 다시 입력을 받는다.
        EndInputs();
        host.FocusView();
        return result;
    }

    private void EndInputs()
    {
        _pathInput.End();
        _searchInput.End();
    }

    // Enter·Esc로 입력을 끝낸 뒤의 키 입력은 뷰로 간다(시작하기 전에 다른 탐색이 대신했어도). 시작한 뒤 다른 이동이 시켜졌으면 Travel이 포커스를 둔다. go가 null이면 이동 없이 끝낸다(Esc, 고치지 않은 글자).
    // 셸 호출이 메시지를 돌리는 사이 탭을 바꿨거나 창을 닫았으면 바뀐 탭의 포커스를 옮기거나 알리지 않는다.
    private void Submit(FrameInput input, Func<ExplorerHost, TravelResult>? go, string title, string failure)
    {
        // 이동보다 먼저 입력을 끝낸다. 넣은 글자를 푸는 동안 창이 비활성이 되면 칸이 포커스를 잃어도 입력이 끝나지 않고,
        // 돌아올 때 제출한 글자를 든 채 다시 입력을 받는다.
        input.End();
        var host = ActiveHost;
        var result = go is null ? TravelResult.Unavailable : Travel(go);
        if (result == TravelResult.Started || host != ActiveHost || _isClosed)
        {
            return;
        }

        // 포커스를 옮기는 셸 활성화도 메시지를 돌린다. 그 사이 탭을 바꿨거나 창을 닫았으면 알리지 않는다.
        host?.FocusView();
        if (result.IsFailure() && host == ActiveHost && !_isClosed)
        {
            ConfirmDialog.Tell(this, title, failure);
        }
    }

    // 틀에서 이동을 시도할 때마다(가지 못해도) 바뀐다. 이동은 성공한 뒤에야 입력을 끝내는데, 셸이 이동을 시작하며 메시지를 돌리는 사이 끝난 찾기가 그 이동에 끼어들지 않게 한다.
    private int _travelTurn;

    // 넣은 글자를 셸 스레드에서 찾은 뒤 Submit하는 제출이다. 없는 네트워크 경로는 찾는 데 몇 초 걸리고, UI 스레드에서 찾으면 그동안 창이 멈춘다.
    // 찾는 동안 칸은 입력 중으로 남아 아직 가지 않았음을 보인다. 먼저 끝내면 뒤이은 키(다시 누른 Enter)가 옛 뷰의 선택 항목을 연다.
    // 입력이 끝났거나(다른 곳을 누름, Esc, 탭을 바꿈, 틀에서 시킨 이동) 글자를 고쳤으면 사용자가 떠난 입력이라 결과를 버린다(이동도 알림도 없다).
    // 활성 탭도 따로 견준다. 탭을 닫으면 활성 탭이 먼저 바뀌고, 입력은 닫힌 탭의 뷰를 놓은 뒤에 끝난다. 뷰를 놓는 동안 셸이 메시지를 돌릴 수 있다.
    // 뷰가 스스로 시작한 탐색(탭을 열 때의 첫 탐색, 이름 바뀜 따라가기)으로는 버리지 않는다. 사용자가 그사이 고른 것이 아니다.
    // 같은 글자로 Enter를 거듭 누르면 같은 조회를 기다리고, 먼저 이어진 쪽이 입력을 끝내 이동이나 알림은 한 번이다.
    private async void Submit<T>(FrameInput input, Func<Task<T>> find, Func<ExplorerHost, T, TravelResult> go, string title, string failure)
    {
        var edit = input.Edit;
        var travel = _travelTurn;
        var tab = _workspace.ActiveGroup.ActiveTab;
        var found = await find();
        if (_isClosed || !input.IsEditing || input.Edit != edit || travel != _travelTurn || tab != _workspace.ActiveGroup.ActiveTab)
        {
            return;
        }

        Submit(input, shown => go(shown, found), title, failure);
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
