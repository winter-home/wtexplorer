using WtExplorer.Core;
using WtExplorer.Dialogs;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private void AttachTree()
    {
        Tree.Chosen += OnTreeChosen;
        Tree.Opened += OnTreeOpened;
    }

    // 포커스는 트리에 둔다. 화살표 키로 선택을 이어 옮길 수 있어야 한다.
    // 트리가 고른 이동을 적은 탭의 뷰로 시킨다. 셸 비교와 안내 상자가 메시지를 돌리는 사이 보이는 탭이 바뀔 수 있어 탭과 뷰를 함께 잡는다.
    private void OnTreeChosen(FolderTab? tab, ShellLocation location, byte[]? target)
    {
        if (HostOf(tab) is not { } host)
        {
            return;
        }

        // 이미 그곳이면 이동 없이 닿은 것으로 적는다. 가는 중인 곳이면 이동을 다시 시키지 않고, 닿았는지는 그 탐색의 결과로 정한다.
        // 가는 중에 적으면 그 탐색이 실패할 때 탭이 남은 곳의 기억(고정 항목)을 덮어쓴 채 잃는다.
        if (target is not null && host.IsAt(target))
        {
            if (!host.IsGoingTo(target))
            {
                FollowTree(tab!, host);
            }
        }
        else if (target is null || host.Navigate(new ShellLocation(location.Name, target)).IsFailure())
        {
            TellTreeFailure(location, tab, host);
        }
    }

    private void OnTreeOpened(FolderTab? tab, ShellLocation location, byte[]? target)
    {
        var host = HostOf(tab);
        if (OpenTabs([(location.Name, target)]).Count > 0)
        {
            TellTreeFailure(location, tab, host);
        }
    }

    // 열지 못한 항목에 선택이 남아 있다. 그 탭의 위치로 되돌린다(그 탭이 고른 곳으로 가는 중이면 고른 항목으로).
    private void TellTreeFailure(ShellLocation location, FolderTab? tab, ExplorerHost? host)
    {
        ConfirmDialog.Tell(this, "탐색 창", $"이 위치를 열 수 없습니다.\n\n{location.Name}");
        if (tab is not null && host is not null)
        {
            FollowTree(tab, host);
        }
    }

    // 닫힌 탭의 뷰는 해제하는 동안 아직 트리의 보이는 탭으로 남아 있을 수 있어 선택을 옮기지 않는다.
    private void FollowTree(FolderTab tab, ExplorerHost host)
    {
        if (_workspace.Contains(tab))
        {
            Tree.Follow(tab, host.Place, host.IsGoingTo);
        }
    }

    private ExplorerHost? HostOf(FolderTab? tab) => tab is not null && _workspace.Contains(tab) ? _hosts.GetValueOrDefault(tab) : null;
}
