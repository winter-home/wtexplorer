using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private const double DragScrollStep = 12;
    private static readonly TimeSpan DragScrollInterval = TimeSpan.FromMilliseconds(30);

    // 끄는 항목의 표시를 포인터에서 이만큼 띄운다. 포인터와 놓을 자리의 표시를 가리지 않는다.
    private static readonly Vector GhostOffset = new(12, 16);

    private readonly DispatcherTimer _dragTimer = new() { Interval = DragScrollInterval };
    private (StripList Source, object Item)? _drag;
    private GroupEntry? _dropGroup;

    private void AttachDrag()
    {
        foreach (var strip in new[] { GroupList, TabList })
        {
            strip.DragMoved += item =>
            {
                _drag = (strip, item);
                _dragTimer.Start();
                ShowDrop(strip, item);
            };
            strip.DragEnded += (item, dropped) => EndDrag(strip, item, dropped);
        }

        // 포인터가 멈춰 있어도 줄 끝에서는 스크롤이 이어지고, 그에 따라 놓을 자리가 달라진다.
        _dragTimer.Tick += (_, _) =>
        {
            if (_drag is var (source, item))
            {
                source.ScrollAtEdge(DragScrollStep);
                if (item is TabEntry)
                {
                    GroupList.ScrollAtEdge(DragScrollStep);
                }

                ShowDrop(source, item);
            }
        };
    }

    // 포인터 자리에 놓으면 일어날 일을 찾아 화면에 표시한다. 놓을 때도 이것으로 정해 표시한 대로 옮긴다.
    private (GroupEntry? Group, int? Index) ShowDrop(StripList source, object item)
    {
        var group = item is TabEntry tab && GroupList.ItemUnderPointer() is GroupEntry entry && !entry.Group.Tabs.Contains(tab.Tab)
            ? entry
            : null;
        if (_dropGroup != group)
        {
            _dropGroup?.IsDropTarget = false;
            group?.IsDropTarget = true;
            _dropGroup = group;
        }

        var pointer = Mouse.GetPosition(FrameRoot) + GhostOffset;
        DragGhost.DataContext = item;
        DragGhost.HorizontalOffset = pointer.X;
        DragGhost.VerticalOffset = pointer.Y;
        DragGhost.IsOpen = true;

        return (group, source.ShowDropIndex(item));
    }

    private void EndDrag(StripList source, object item, bool dropped)
    {
        var (group, index) = dropped ? ShowDrop(source, item) : default;

        _drag = null;
        _dragTimer.Stop();
        DragGhost.IsOpen = false;
        DragGhost.DataContext = null;
        source.HideDropMark();
        _dropGroup?.IsDropTarget = false;
        _dropGroup = null;

        // 줄 밖에서 취소한 끌기는 버튼을 놓는 알림이 줄로 오지 않는다. 누를 때 항목이 받은 포커스를 여기서 뷰로 돌려준다.
        if (IsStripItem(Keyboard.FocusedElement))
        {
            FocusViewLater();
        }

        switch (item)
        {
            case TabEntry moved when group is not null:
                _workspace.MoveTabToGroup(moved.Tab, group.Group);
                break;
            case TabEntry moved when index is { } to:
                _workspace.MoveTab(moved.Tab, to);
                break;
            case GroupEntry moved when index is { } to:
                _workspace.MoveGroup(moved.Group, to);
                break;
        }
    }
}
