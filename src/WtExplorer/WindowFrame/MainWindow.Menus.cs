using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WtExplorer.Core;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 우클릭은 메뉴만 띄운다. 그대로 두면 목록이 눌린 항목을 선택해 탭이 바뀐다.
    private void OnStripRightButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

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
                        if (_workspace.Groups.Contains(target))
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

    // 메뉴가 떠 있는 동안에도 모델은 바뀔 수 있다. 없어진 탭에 대한 연산은 모델이 예외로 거절하므로 실행 직전에 확인한다.
    private MenuItem TabMenuItem(string header, FolderTab tab, Action action, bool isEnabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = isEnabled };
        item.Click += (_, _) =>
        {
            if (OpenTabs.Contains(tab))
            {
                action();
            }
        };
        return item;
    }

    // 메뉴는 머리글의 밑줄을 액세스 키 표시로 읽는다. 사용자가 지은 이름은 밑줄을 겹쳐 써서 그대로 보이게 한다.
    private static string MenuText(string text) => text.Replace("_", "__");

    private static void Show(ContextMenu menu, FrameworkElement strip, ContextMenuEventArgs e)
    {
        // 줄의 항목은 모델이 바뀌면 다시 만들어지므로 메뉴는 항목이 아니라 줄에 붙인다.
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
