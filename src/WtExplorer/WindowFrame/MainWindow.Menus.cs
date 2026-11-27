using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WtExplorer.Core;
using WtExplorer.Dialogs;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 우클릭은 메뉴만 띄운다. 그대로 두면 목록이 눌린 항목을 선택해 탭이 바뀐다.
    private void OnStripRightButtonDown(object sender, MouseButtonEventArgs e) =>
        e.Handled = !HasOwnMenu(e.OriginalSource, (FrameworkElement)sender);

    // 줄 안의 요소가 자기 메뉴를 갖고 있으면(이름을 고치는 칸의 편집 메뉴) 그 메뉴가 뜨게 줄의 메뉴는 물러난다.
    private static bool HasOwnMenu(object source, FrameworkElement strip)
    {
        for (var element = source as DependencyObject; element is not null && element != strip; element = VisualTreeHelper.GetParent(element))
        {
            if (element is FrameworkElement { ContextMenu: not null })
            {
                return true;
            }
        }

        return false;
    }

    private void OnTabMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // 항목의 이름과 켜짐 상태가 누른 탭에 따라 달라 열 때마다 만든다.
        e.Handled = true;
        if (TabAt(e.OriginalSource) is not { } tab)
        {
            return;
        }

        var menu = new ContextMenu();
        menu.Items.Add(TabMenuItem("복제", tab, () => _workspace.DuplicateTab(tab)));
        menu.Items.Add(TabMenuItem(tab.IsPinned ? "고정 해제" : "고정", tab, () => _workspace.SetTabPinned(tab, !tab.IsPinned)));
        menu.Items.Add(new Separator());
        menu.Items.Add(TabMenuItem("닫기", tab, () => _workspace.CloseTab(tab), _workspace.CanCloseTab(tab)));
        menu.Items.Add(TabMenuItem("다른 탭 닫기", tab, () => _workspace.CloseOtherTabs(tab), _workspace.CanCloseOtherTabs(tab)));
        menu.Items.Add(TabMenuItem("오른쪽 탭 닫기", tab, () => _workspace.CloseTabsToRight(tab), _workspace.CanCloseTabsToRight(tab)));

        var targets = _workspace.Groups.Where(group => !group.Tabs.Contains(tab)).ToList();
        if (targets.Count > 0)
        {
            var move = new MenuItem { Header = "다른 그룹으로 이동" };
            foreach (var target in targets)
            {
                move.Items.Add(TabMenuItem(
                    MenuText(target.Name),
                    tab,
                    () =>
                    {
                        if (_workspace.Contains(target))
                        {
                            _workspace.MoveTabToGroup(tab, target);
                        }
                    }));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(move);
        }

        Show(menu, (FrameworkElement)sender, e);
    }

    private void OnGroupMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (HasOwnMenu(e.OriginalSource, GroupList))
        {
            return;
        }

        e.Handled = true;
        if (ItemAt<GroupEntry>(GroupList, e.OriginalSource)?.Group is not { } group)
        {
            return;
        }

        var colors = new MenuItem { Header = "색" };
        foreach (var color in Enum.GetValues<GroupColor>())
        {
            var dot = new Ellipse { Style = (Style)FindResource("Chrome.GroupDot") };
            GroupFill.SetColor(dot, color);
            var name = GroupFill.NameOf(color);

            var item = GroupMenuItem(name, group, () => _workspace.SetGroupColor(group, color));
            Mark(item, group.Color == color, name, "현재 색", dot, new TextBlock { Text = name });
            colors.Items.Add(item);
        }

        var menu = new ContextMenu();
        menu.Items.Add(GroupMenuItem("이름 바꾸기", group, () => BeginRename(group)));
        menu.Items.Add(colors);
        menu.Items.Add(GroupMenuItem(group.IsPinned ? "고정 해제" : "고정", group, () => _workspace.SetGroupPinned(group, !group.IsPinned)));
        menu.Items.Add(new Separator());
        menu.Items.Add(GroupMenuItem("삭제", group, () => RemoveGroup(group), _workspace.CanRemoveGroup(group)));
        Show(menu, (FrameworkElement)sender, e);
    }

    private void RemoveGroup(TabGroup group)
    {
        // 메뉴를 연 뒤에 삭제할 수 없게 된 그룹은 확인을 묻지 않고 그만둔다.
        if (!_workspace.CanRemoveGroup(group))
        {
            return;
        }

        if (group.Tabs.Count > 1
            && !ConfirmDialog.Ask(this, "그룹 삭제", $"이 그룹과 그 안의 탭 {group.Tabs.Count}개를 삭제할까요?\n\n{group.Name}", "삭제"))
        {
            return;
        }

        // 확인을 기다리는 동안에도 모델은 바뀔 수 있다.
        if (_workspace.Contains(group))
        {
            _workspace.RemoveGroup(group);
        }
    }

    private MenuItem TabMenuItem(string header, FolderTab tab, Action action, bool isEnabled = true) =>
        Item(header, () => _workspace.Contains(tab), action, isEnabled);

    private MenuItem GroupMenuItem(string header, TabGroup group, Action action, bool isEnabled = true) =>
        Item(header, () => _workspace.Contains(group), action, isEnabled);

    // 메뉴가 떠 있는 동안에도 모델은 바뀔 수 있다. 없어진 탭·그룹에 대한 연산은 모델이 예외로 거절하므로 실행 직전에 확인한다.
    private static MenuItem Item(string header, Func<bool> isPresent, Action action, bool isEnabled)
    {
        var item = new MenuItem { Header = header, IsEnabled = isEnabled };
        item.Click += (_, _) =>
        {
            if (isPresent())
            {
                action();
            }
        };
        return item;
    }

    // 지금 값을 고르는 메뉴의 항목에 표시 자리를 두고, 지금 값이면 표시한다.
    // 표시는 머리글 안에 직접 그린다. 체크할 수 있는 항목으로 만들면 UI 자동화가 토글로 내보내, 토글로 고르면 체크만 바뀌고 명령은 실행되지 않는다.
    // 머리글 안의 표시는 화면에만 보인다. 화면을 읽어 주는 도구에는 이름과 상태로 알린다.
    private void Mark(MenuItem item, bool isCurrent, string name, string status, params UIElement[] label)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Chrome.CheckMark"),
            Visibility = isCurrent ? Visibility.Visible : Visibility.Hidden,
        });
        foreach (var part in label)
        {
            header.Children.Add(part);
        }

        item.Header = header;
        AutomationProperties.SetName(item, name);
        if (isCurrent)
        {
            AutomationProperties.SetItemStatus(item, status);
        }
    }

    // 메뉴는 머리글의 밑줄을 액세스 키 표시로 읽는다. 사용자가 지은 이름은 밑줄을 겹쳐 써서 그대로 보이게 한다.
    private static string MenuText(string text) => text.Replace("_", "__");

    private static void Show(ContextMenu menu, FrameworkElement strip, ContextMenuEventArgs e)
    {
        // 메뉴가 떠 있는 동안 항목이 없어질 수 있으므로 메뉴는 항목이 아니라 줄에 붙인다.
        menu.PlacementTarget = strip;

        // 키보드로 연 메뉴는 포인터 위치가 없으므로 항목 아래에 둔다.
        if (e.CursorLeft < 0 && e.OriginalSource is FrameworkElement item)
        {
            menu.Placement = PlacementMode.Bottom;
            menu.PlacementRectangle = item.TransformToAncestor(strip).TransformBounds(new Rect(item.RenderSize));
        }

        menu.IsOpen = true;
    }
}
