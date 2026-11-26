using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WtExplorer.Core;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private GroupEntry? _renaming;

    public void CommitRename() => EndRename(apply: true);

    private void BeginRename(TabGroup group)
    {
        EndRename(apply: true);
        if (_groupEntries.FirstOrDefault(entry => entry.Group == group) is not { } entry)
        {
            return;
        }

        _renaming = entry;
        entry.EditName = group.Name;
        entry.IsRenaming = true;
    }

    private void EndRename(bool apply)
    {
        if (_renaming is not { } entry)
        {
            return;
        }

        // 칸이 포커스를 잃으면 이 함수가 한 번 더 불린다. 그때는 할 일이 없게 먼저 비운다.
        _renaming = null;

        // 칸이 포커스를 가진 채 숨으면 포커스가 그 그룹 항목으로 넘어가고, 키보드로 넘어간 포커스를 목록이 선택으로 받아 활성 그룹이 바뀐다.
        if (IsNameBox(Keyboard.FocusedElement))
        {
            (GroupList.ItemContainerGenerator.ContainerFromItem(GroupList.SelectedItem) as UIElement)?.Focus();
        }

        entry.IsRenaming = false;

        if (apply && !string.IsNullOrWhiteSpace(entry.EditName) && _workspace.Contains(entry.Group))
        {
            _workspace.RenameGroup(entry.Group, entry.EditName);
        }
    }

    private void OnGroupListKeyDown(object sender, KeyEventArgs e)
    {
        if (IsNameBox(e.OriginalSource) && e.Key is Key.Enter or Key.Escape)
        {
            e.Handled = true;
            EndRename(apply: e.Key == Key.Enter);
        }
    }

    private void OnGroupListLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // 칸 자신의 편집 메뉴(붙여넣기 등)가 포커스를 가져간 것은 편집을 끝낸 것이 아니다.
        if (!IsNameBox(e.OriginalSource) || (e.NewFocus is ContextMenu menu && menu.PlacementTarget == e.OriginalSource))
        {
            return;
        }

        // 다른 곳을 누르면 탐색기의 이름 바꾸기처럼 입력한 이름을 적용한다.
        EndRename(apply: true);
    }

    private static bool IsNameBox(object? element) => element is TextBox box && RenameBox.GetIsActive(box);
}
