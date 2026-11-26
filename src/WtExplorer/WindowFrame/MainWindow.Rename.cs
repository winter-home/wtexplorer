using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WtExplorer.Core;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private TabGroup? _renaming;

    public void CommitRename() => EndRename(apply: true);

    private void BeginRename(TabGroup group)
    {
        // 메뉴를 고른 뒤에 줄이 다시 만들어졌으면 항목이 아직 없다. 배치를 마쳐야 항목을 찾는다.
        GroupList.UpdateLayout();
        if (GroupList.ItemContainerGenerator.ContainerFromItem(group) is not ListBoxItem item
            || item.Template.FindName("Label", item) is not FrameworkElement label)
        {
            return;
        }

        // 칸의 글자가 항목의 이름 자리에 오도록 놓는다. 바탕은 항목의 오른쪽 끝까지 덮어 고치기 전의 이름을 가리고,
        // 칸은 그 너비에서 시작하되 한도를 넘지 않는다. 최소 너비가 최대 너비보다 크면 최소 너비가 이기므로 여기서 맞춘다.
        var row = (UIElement)GroupNameEditor.Parent;
        var left = label.TranslatePoint(default, row).X - GroupNameBox.Padding.Left - GroupNameBox.BorderThickness.Left;
        var span = item.TranslatePoint(new Point(item.ActualWidth, 0), row).X - left;
        GroupNameEditor.Margin = new Thickness(left, 0, 0, 0);
        GroupNameEditor.MinWidth = span;
        GroupNameBox.MinWidth = Math.Min(span, GroupNameBox.MaxWidth);

        _renaming = group;

        // 칸 하나를 그룹마다 다시 쓴다. 실행 취소 기록을 비우지 않으면 앞서 다른 그룹에서 입력한 내용이 되살아난다.
        GroupNameBox.IsUndoEnabled = false;
        GroupNameBox.Text = group.Name;
        GroupNameBox.IsUndoEnabled = true;
        GroupNameEditor.Visibility = Visibility.Visible;
        GroupNameBox.SelectAll();
        GroupNameBox.Focus();
    }

    private void EndRename(bool apply)
    {
        if (_renaming is not { } group)
        {
            return;
        }

        // 칸을 숨기면 포커스를 잃어 이 함수가 한 번 더 불린다. 그때는 할 일이 없게 먼저 비운다.
        _renaming = null;
        GroupNameEditor.Visibility = Visibility.Collapsed;

        var name = GroupNameBox.Text;
        if (apply && !string.IsNullOrWhiteSpace(name) && _workspace.Contains(group))
        {
            _workspace.RenameGroup(group, name);
        }
    }

    private void OnGroupNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            EndRename(apply: e.Key == Key.Enter);
        }
    }

    private void OnGroupNameLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // 칸 자신의 편집 메뉴(붙여넣기 등)가 포커스를 가져간 것은 편집을 끝낸 것이 아니다.
        if (e.NewFocus is ContextMenu menu && menu.PlacementTarget == GroupNameBox)
        {
            return;
        }

        // 다른 곳을 누르면 탐색기의 이름 바꾸기처럼 입력한 이름을 적용한다.
        // 누르는 처리 도중에 적용하면 줄의 항목이 다시 만들어져 누른 항목이 선택되지 못하므로 그 처리가 끝난 뒤에 한다.
        Dispatcher.BeginInvoke(() => EndRename(apply: true));
    }
}
