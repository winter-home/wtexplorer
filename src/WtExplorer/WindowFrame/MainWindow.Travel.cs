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

    private void Reload()
    {
        ReadGit(force: true);
        ActiveHost?.Reload();
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        ReadGit(force: true);
        Travel(host =>
        {
            host.Reload();
            return TravelResult.Started;
        }, ownInputs: 0);
    }

    private void GoBack(bool tells = true) => Step(host => host.GoBack(), tells);

    private void GoForward(bool tells = true) => Step(host => host.GoForward(), tells);

    private void GoUp(bool tells = true) => Step(host => host.GoUp(), tells);

    // 단축키와 마우스 버튼은 꺼진 버튼과 달리 고정 탭에서도 온다.
    private void Step(Func<ExplorerHost, TravelResult> go, bool tells)
    {
        if (!_workspace.ActiveGroup.ActiveTab.IsPinned)
        {
            Move(go, tells);
        }
    }

    // 경로를 구하는 셸 호출이 메시지를 돌리는 사이 그룹이 바뀔 수 있어 그룹을 먼저 잡는다.
    private TravelResult Go(ExplorerHost host, ShellLocation location)
    {
        var group = _workspace.ActiveGroup;
        if (!group.ActiveTab.IsPinned || !LeavesPin(host, location.IdList))
        {
            return host.Navigate(location);
        }

        return AddFolderTabs([(location.Name, ShellPath.TabPathOf(location))], group).Count > 0 ? TravelResult.Failed : TravelResult.Started;
    }

    // 검색 결과를 보는 동안 Place는 검색한 폴더라 보이는 곳도 견준다.
    private static bool LeavesPin(ExplorerHost host, byte[] target) =>
        !(host.Place is { } place && Native.ILIsEqual(place, target))
        && !(host.Steps is [.., var shown] && Native.ILIsEqual(shown.IdList, target));

    // 단축키와 마우스 버튼은 버튼처럼 꺼져 있지 않아 갈 수 없을 때도 오므로, 갈 곳이 있는데 시작하지 못했을 때만 알린다.
    private void Move(Func<ExplorerHost, TravelResult> go, bool tells = true)
    {
        var host = ActiveHost;
        if (Travel(go) == TravelResult.Failed && tells && host == ActiveHost && !_isClosed)
        {
            ConfirmDialog.Tell(this, "이동", "이동하지 못했습니다.");
        }
    }

    // 틀의 버튼은 포커스를 받지 않아 포커스가 있던 자리(고치던 그룹 이름·경로 칸 등)에 남으므로 시작한 뒤의 키 입력이 뷰로 가게 옮긴다.
    // 시작하지 않았으면 옮기지 않는다. 옮기면 고치던 이름이 이동 없이 끝나고, 대신한 탐색(트리에서 고름)을 시킨 곳의 포커스를 빼앗는다.
    private TravelResult Travel(Func<ExplorerHost, TravelResult> go, int ownInputs = 1)
    {
        _travelTurn++;
        if (ActiveHost is not { } host)
        {
            return TravelResult.Unavailable;
        }

        // 셸 호출이 메시지를 돌리는 사이 탭이 바뀌었거나 창이 닫혔거나 그 탭에 다른 이동이 시켜졌으면(트리에서 고름) 그 입력을 시킨 곳의 포커스를 빼앗지 않는다.
        // 이 이동이 세는 입력은 많아야 ownInputs개다.
        var inputs = host.Inputs;
        var result = go(host);
        if (result != TravelResult.Started || host != ActiveHost || _isClosed || host.Inputs > inputs + ownInputs)
        {
            return result;
        }

        // 이동하는 사이 셸이 창을 띄워 이 창이 비활성이 됐으면 칸은 포커스를 잃고도 입력 상태로 남아, 포커스를 옮기는 것만으로는 입력이 끝나지 않는다.
        EndInputs();
        host.FocusView();
        return result;
    }

    private void EndInputs()
    {
        _pathInput.End();
        _searchInput.End();
    }

    private void Submit(FrameInput input, Func<ExplorerHost, TravelResult>? go, string title, string failure)
    {
        // 넣은 글자를 푸는 동안 창이 비활성이 되면 칸이 포커스를 잃어도 입력이 끝나지 않아 이동보다 먼저 끝낸다.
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

    // 이동은 성공한 뒤에야 입력을 끝내므로, 셸이 이동을 시작하며 메시지를 돌리는 사이 끝난 찾기가 그 이동에 끼어들지 않게 가지 못한 시도도 센다.
    private int _travelTurn;

    // 없는 네트워크 경로는 찾는 데 몇 초 걸려 셸 스레드에서 찾는다. 찾는 동안 칸을 입력 중으로 두지 않으면 뒤이은 키(다시 누른 Enter)가 옛 뷰의 선택 항목을 연다.
    // 입력이 끝났거나 글자를 고쳤으면 사용자가 떠난 입력이라 결과를 버린다. 탭을 닫으면 활성 탭이 먼저 바뀌고 입력은 뷰를 놓은 뒤(셸이 메시지를 돌림)에 끝나 활성 탭도 따로 견준다.
    // 뷰가 스스로 시작한 탐색(첫 탐색, 이름 바뀜 따라가기)으로는 버리지 않는다. 사용자가 그사이 고른 것이 아니다.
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
        var host = _workspace.ActiveGroup.ActiveTab.IsPinned ? null : ActiveHost;
        BackButton.IsEnabled = host is { CanGoBack: true };
        ForwardButton.IsEnabled = host is { CanGoForward: true };
        UpButton.IsEnabled = host is { CanGoUp: true };
    }

    // 마우스의 뒤로·앞으로 버튼과 브라우저 키는 이 알림으로 온다. 뷰 위에서 누른 것도 뷰가 쓰지 않아 여기까지 올라온다.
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
                Reload();
                break;
            default:
                return IntPtr.Zero;
        }

        handled = true;
        return 1;
    }
}
