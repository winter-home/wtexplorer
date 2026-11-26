using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private bool IsEditingPath => CrumbLayer.Visibility != Visibility.Visible;

    private void ShowAddress()
    {
        var host = ActiveHost;

        // 탐색을 마치지 못한 탭은 지나온 단계를 알 수 없다. 탭의 경로를 글자로만 보인다.
        // 접힌 단계를 여는 항목은 매번 새로 만든다. 같은 객체를 다시 넣으면 UI 자동화가 앞선 목록에서 만든 항목 정보를 그대로 써서 버튼을 내놓지 않는다.
        CrumbList.ItemsSource = host is { Steps.Count: > 0 } ? (object[])[new CrumbOverflow(), .. host.Steps] : null;
        PlainPath.Text = CrumbList.ItemsSource is null ? _workspace.ActiveGroup.ActiveTab.Path : "";
        AddressIcon.Source = host?.Icon ?? ShellIcons.Folder;
    }

    private void OnCrumbClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ShellLocation crumb })
        {
            Travel(host => host.Navigate(crumb));
        }
    }

    private void OnCrumbOverflowClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom };
        foreach (var crumb in CrumbList.Items.OfType<ShellLocation>().Take(CrumbPanel.GetHiddenCount(CrumbList)).Reverse())
        {
            var item = new MenuItem { Header = MenuText(crumb.Name) };
            item.Click += (_, _) => Travel(host => host.Navigate(crumb));
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void OnCrumbLayerMouseDown(object sender, MouseButtonEventArgs e) => PathBox.Focus();

    private void OnPathGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // 칸의 편집 메뉴를 닫았거나 다른 앱에서 돌아온 것이면 입력하던 글자를 그대로 둔다.
        if (IsEditingPath)
        {
            return;
        }

        CrumbLayer.Visibility = Visibility.Collapsed;
        PathBox.Text = _workspace.ActiveGroup.ActiveTab.Path;

        // 칸은 입력할 때마다 다시 쓰인다. 실행 취소 기록을 비우지 않으면 Ctrl+Z가 방금 채운 경로를 지우고 앞선 입력을 되살린다.
        PathBox.IsUndoEnabled = false;
        PathBox.IsUndoEnabled = true;
        PathBox.SelectAll();
    }

    private void OnPathLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // 칸 자신의 편집 메뉴(붙여넣기 등)가 포커스를 가져간 것과 창이 비활성이 된 것(다른 앱으로 감)은 입력을 끝낸 것이 아니다.
        if (IsActive && !(e.NewFocus is ContextMenu menu && menu.PlacementTarget == PathBox))
        {
            EndPathEdit();
        }
    }

    private void EndPathEdit()
    {
        if (!IsEditingPath)
        {
            return;
        }

        PathBox.Text = "";
        CrumbLayer.Visibility = Visibility.Visible;

        // 포커스가 뷰(다른 창)로 가면 칸은 창 안에서 마지막으로 포커스를 가졌던 요소로 남는다.
        // 그대로 두면 칸이 포커스를 가진 모양으로 그려지고, 창이 포커스를 되찾을 때 칸이 다시 입력 상태가 된다.
        if (FocusManager.GetFocusedElement(this) == PathBox)
        {
            FocusManager.SetFocusedElement(this, null);
        }
    }

    private void OnPathKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        e.Handled = true;
        var path = PathBox.Text.Trim();

        // 이동보다 먼저 입력을 끝낸다. 경로를 해석하는 동안 창이 비활성이 되면 칸이 포커스를 잃어도 입력이 끝나지 않고,
        // 돌아올 때 제출한 글자를 든 채 다시 입력 상태가 된다.
        EndPathEdit();
        if (e.Key == Key.Enter)
        {
            Travel(host => host.Navigate(path));
        }
        else
        {
            ActiveHost?.FocusView();
        }
    }
}
