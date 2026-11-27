using WtExplorer.Dialogs;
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
    private bool OnTreeChosen(ShellLocation location, byte[]? target)
    {
        if (ActiveHost is not { } host || (target is not null && host.IsAt(target)))
        {
            return false;
        }

        if (target is not null && host.Navigate(new ShellLocation(location.Name, target)))
        {
            return true;
        }

        TellTreeFailure(location);
        return false;
    }

    private void OnTreeOpened(ShellLocation location, byte[]? target)
    {
        if (target is not null && ShellPath.PathOf(target) is { } path)
        {
            _workspace.AddTab(_workspace.ActiveGroup, path, location.Name);
        }
        else
        {
            TellTreeFailure(location);
        }
    }

    // 열지 못한 항목에 선택이 남아 있다. 보이는 탭의 위치로 되돌린다.
    private void TellTreeFailure(ShellLocation location)
    {
        ConfirmDialog.Tell(this, "탐색 창", $"이 위치를 열 수 없습니다.\n\n{location.Name}");
        FollowTree();
    }

    private void FollowTree()
    {
        if (ActiveHost?.Place is { } place)
        {
            Tree.Follow(place);
        }
    }
}
