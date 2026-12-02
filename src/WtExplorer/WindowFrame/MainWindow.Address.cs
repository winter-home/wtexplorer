using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 입력을 시작할 때 칸에 보인 글자다. 그대로인지는 이것과 견준다. 입력하는 동안 앞서 시킨 탐색이 끝나 탭의 위치가 바뀔 수 있다.
    private string _pathShown = "";

    // 그때 검색 결과를 보고 있었으면 그 글자가 가리키는 검색한 폴더다. 칸의 글자는 뷰가 보이는 곳이 아니라 이곳이다.
    private ShellLocation? _pathShownFolder;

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

    private IEnumerable<ShellLocation> HiddenCrumbs => CrumbList.Items.OfType<ShellLocation>().Take(CrumbPanel.GetHiddenCount(CrumbList));

    private void OnCrumbOverflowClick(object sender, RoutedEventArgs e) => OpenLocationMenu(sender, [.. HiddenCrumbs.Reverse()]);

    private void OnCrumbArrowClick(object sender, RoutedEventArgs e)
    {
        var parent = ((FrameworkElement)sender).DataContext switch
        {
            ShellLocation crumb => crumb.IdList,

            // 접힌 단계를 여는 항목 뒤의 화살표는 접힌 마지막 단계의 것이다.
            // 접힌 단계가 없으면 이 화살표는 가려져 있지만 UI 자동화로는 눌린다. 그때 첫 단계의 앞은 뿌리다.
            CrumbOverflow => HiddenCrumbs.LastOrDefault()?.IdList ?? ShellPath.Root,
            _ => ShellPath.Root,
        };
        OpenLocationMenu(sender, ShellPath.Children(parent));
    }

    private void OpenLocationMenu(object button, IReadOnlyList<ShellLocation> locations)
    {
        var menu = (ContextMenu)FindResource("LocationMenu");
        menu.PlacementTarget = (UIElement)button;
        menu.ItemsSource = locations.Count > 0 ? locations : (object[])[new MenuItem { Header = "하위 폴더 없음", IsEnabled = false }];
        menu.IsOpen = true;
    }

    private void OnLocationMenuClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { Header: ShellLocation location })
        {
            Travel(host => host.Navigate(location));
        }
    }

    private void OnCrumbLayerMouseDown(object sender, MouseButtonEventArgs e) => _pathInput.Begin();

    private void ShowPathEdit()
    {
        CrumbLayer.Visibility = Visibility.Collapsed;

        // 파일 시스템 밖의 위치는 경로 이름이 「::{…}」 꼴이라, 탐색기처럼 표시 이름을 이어 보인다.
        var path = _workspace.ActiveGroup.ActiveTab.Path;
        var steps = ActiveHost?.PlaceSteps ?? [];
        _pathShown = path.StartsWith("::", StringComparison.Ordinal) && steps.Count > 0 ? ShellPath.DisplayPath(steps) : path;
        _pathShownFolder = ActiveHost?.SearchQuery is null ? null : steps.LastOrDefault();
        PathBox.Text = _pathShown;
        FrameInput.ForgetUndo(PathBox);
        PathBox.SelectAll();
    }

    private void HidePathEdit()
    {
        PathBox.Text = "";
        CrumbLayer.Visibility = Visibility.Visible;
    }

    private void OnPathKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        e.Handled = true;
        var text = PathBox.Text;
        var failure = $"이 위치를 열 수 없습니다.\n\n{text.Trim()}";

        // 고치지 않은 글자는 입력을 시작할 때의 탭의 위치다. 표시 이름을 이은 글자는 다시 찾지 못할 수 있어(뿌리의 목록에 없는 위치) 찾지 않는다.
        // 그때 검색 결과를 보고 있었으면 뷰가 보이는 곳과 달라 그 폴더로 간다. 지금의 검색 상태로 정하지 않는다. 입력하는 동안 달라졌을 수 있다.
        // 빈 글자도 이동하지 않는다. 셸은 빈 글자를 내 PC로 푼다. 파일 경로는 열 수 없는 위치로 알린다.
        var shownFolder = text == _pathShown ? _pathShownFolder : null;
        var stays = e.Key == Key.Escape || string.IsNullOrWhiteSpace(text) || (text == _pathShown && shownFolder is null);
        if (stays || shownFolder is not null)
        {
            Submit(_pathInput, stays ? null : host => host.Navigate(shownFolder!), "주소", failure);
            return;
        }

        Submit(
            _pathInput,
            () => ShellPath.FindAsync(text),
            (host, found) => found is { IsFile: false } && host.Navigate(found.Folder),
            "주소",
            failure);
    }
}
