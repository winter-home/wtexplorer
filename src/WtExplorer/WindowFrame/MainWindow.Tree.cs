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

    // 탭마다 시키는 중인 트리의 고른 이동이다. 셸 비교와 이동이 메시지를 돌리는 사이 온 앞 탐색의 알림은 이것을 가는 중으로 본다(시키기 전에 끝내지 않음).
    // 같은 탭에서 또 고르면 뒤 고르기가 대신한다. 다른 탭의 고르기는 대신하지 않는다.
    private readonly Dictionary<FolderTab, TreeSend> _treeSends = [];

    private sealed class TreeSend(byte[] target)
    {
        public byte[] Target { get; } = target;
    }

    // 포커스는 트리에 둔다. 화살표 키로 선택을 이어 옮길 수 있어야 한다.
    // 트리가 고른 이동을 적은 탭의 뷰로 시킨다. 셸 비교와 안내 상자가 메시지를 돌리는 사이 보이는 탭이 바뀔 수 있어 탭과 뷰를 함께 잡는다.
    private void OnTreeChosen(FolderTab? tab, ShellLocation location, byte[]? target)
    {
        if (tab is not null)
        {
            _treeSends.Remove(tab);
        }

        if (HostOf(tab) is not { } host)
        {
            return;
        }

        if (target is null)
        {
            TellTreeFailure(location, tab, host);
            return;
        }

        // 이미 그곳이면 이동 없이 닿은 것으로 적는다. 가는 중인 곳이면 이동을 다시 시키지 않고, 닿았는지는 그 탐색의 결과로 정한다.
        // 가는 중에 적으면 그 탐색이 실패할 때 탭이 남은 곳의 기억(고정 항목)을 덮어쓴 채 잃는다.
        // 비교하는 사이 그 탭에서 또 골랐거나 탭을 닫았으면 이 고르기는 시키지 않는다(새 고르기가 이어 감).
        // 비교하는 사이 그 탭에 뒤로·위로 등 다른 이동이 시켜졌으면 그것이 뒤에 받은 입력이라 이 고르기는 시키지 않는다.
        var send = _treeSends[tab!] = new TreeSend(target);
        var inputs = host.Inputs;
        var isAt = host.IsAt(target);
        var isCurrent = IsSending(tab!, send) && HostOf(tab) == host && host.Inputs == inputs;
        var failed = isCurrent && !isAt && host.Navigate(new ShellLocation(location.Name, target)).IsFailure();
        if (IsSending(tab!, send))
        {
            _treeSends.Remove(tab!);
        }

        // 시키지 않은 고르기는 판정해 버린다. 남기면 그 탭이 뒤에 다른 탐색으로 그곳에 닿을 때 이 고르기가 닿은 것으로 적힌다.
        if (!isCurrent)
        {
            if (HostOf(tab) == host)
            {
                FollowTree(tab!, host);
            }

            return;
        }

        // 가는 탐색이 남아 있으면 판정은 그 결과에 맡긴다(떠남 알림 중 끼어 시킨 이동이면 시키지 않은 앞 이동이 남아 있다).
        // 없으면 여기서 판정한다. 이미 그곳이었거나, 시킨 탐색이 호출 안에서 끝났거나(그 알림은 이 고른 이동을 가는 중으로 두었다),
        // 비교 중 가던 탐색이 실패했거나, 밀려나 결과가 오지 않는다.
        if (failed)
        {
            TellTreeFailure(location, tab, host);
        }
        else if (!host.IsGoing)
        {
            FollowTree(tab!, host);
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
            var sending = _treeSends.GetValueOrDefault(tab);
            Tree.Follow(tab, host.Place, sending is null ? host.IsGoingTo : target => Native.ILIsEqual(target, sending.Target) || host.IsGoingTo(target));
        }
    }

    private bool IsSending(FolderTab tab, TreeSend send) => _treeSends.TryGetValue(tab, out var sending) && ReferenceEquals(sending, send);

    private ExplorerHost? HostOf(FolderTab? tab) => tab is not null && _workspace.Contains(tab) ? _hosts.GetValueOrDefault(tab) : null;
}
