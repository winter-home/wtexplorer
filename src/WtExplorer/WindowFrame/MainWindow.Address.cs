using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WtExplorer.Hosting;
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
        // 하위 폴더를 기다리던 화살표는 메뉴를 열지 않는다. 뿌리의 화살표는 단계 밖에 있어 탭을 바꾼 뒤에도 그 자리에 보인다.
        _menuTurn++;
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
            Move(host => host.Navigate(crumb));
        }
    }

    private IEnumerable<ShellLocation> HiddenCrumbs => CrumbList.Items.OfType<ShellLocation>().Take(CrumbPanel.GetHiddenCount(CrumbList));

    private void OnCrumbOverflowClick(object sender, RoutedEventArgs e)
    {
        _menuTurn++;
        OpenLocationMenu(sender, [.. HiddenCrumbs.Reverse()]);
    }

    // 단계의 메뉴를 열려고 누르거나, 단계를 다시 그리거나, 키나 마우스 단추를 누르거나, 창이 비활성이 될 때마다 바뀐다. 하위 폴더를 기다리는 사이 바뀌면 앞의 화살표는 메뉴를 열지 않는다.
    private int _menuTurn;

    // 접힌 단계를 여는 항목 뒤의 화살표는 접힌 마지막 단계의 것이다.
    // 접힌 단계가 없으면 이 화살표는 가려져 있지만 UI 자동화로는 눌린다. 그때 첫 단계의 앞은 뿌리다.
    private byte[] ArrowParent(FrameworkElement button) => button.DataContext switch
    {
        ShellLocation crumb => crumb.IdList,
        CrumbOverflow => HiddenCrumbs.LastOrDefault()?.IdList ?? ShellPath.Root,
        _ => ShellPath.Root,
    };

    // 하위 폴더는 셸 스레드에서 읽는다. 대개 곧 끝나므로 잠깐 기다렸다가 메뉴를 열어, 「불러오는 중」이 잠깐 보였다 바뀌지 않게 한다.
    // 그보다 오래 걸리면(검색 결과, 응답이 느린 위치) 메뉴를 먼저 열고 읽은 뒤 채운다. 메뉴를 닫으면 기다리기를 그만둔다.
    private async void OnCrumbArrowClick(object sender, RoutedEventArgs e)
    {
        var button = (FrameworkElement)sender;
        var parent = ArrowParent(button);
        var turn = ++_menuTurn;
        ContextMenu? menu = null;
        var closed = new TaskCompletionSource();

        // 다시 읽어도 기다리는 시각은 누른 때부터 센다.
        var shown = Task.Delay(TimeSpan.FromMilliseconds(150));
        while (true)
        {
            IReadOnlyList<ShellLocation>? locations;
            using (var wait = ShellPath.WaitChildren(parent))
            {
                if (menu is null)
                {
                    await Task.WhenAny(wait.Task, shown);

                    // 창이 좁아지면 누른 단계가 접혔거나 「…」 뒤의 화살표가 다른 단계의 것이 됐을 수 있다.
                    // 접힌 단계는 크기 0의 자리에 잘려 놓일 뿐이라 IsVisible과 ActualWidth로는 알 수 없다.
                    if (_isClosed || turn != _menuTurn || !button.IsVisible
                        || button.DataContext is ShellLocation crumb && HiddenCrumbs.Contains(crumb)
                        || !ArrowParent(button).AsSpan().SequenceEqual(parent))
                    {
                        return;
                    }

                    if (!wait.Task.IsCompleted)
                    {
                        menu = OpenLocationMenu(button, null);
                        menu.Closed += (_, _) => closed.TrySetResult();
                    }
                }

                if (await Task.WhenAny(wait.Task, closed.Task) == closed.Task)
                {
                    return;
                }

                locations = wait.Task.Result;
            }

            if (locations is null)
            {
                continue;
            }

            if (menu is null)
            {
                OpenLocationMenu(button, locations);
            }
            else
            {
                menu.ItemsSource = MenuItems(locations);
            }

            return;
        }
    }

    // locations가 null이면 아직 읽는 중이다.
    private ContextMenu OpenLocationMenu(object button, IReadOnlyList<ShellLocation>? locations)
    {
        var menu = (ContextMenu)FindResource("LocationMenu");
        menu.PlacementTarget = (UIElement)button;
        menu.ItemsSource = MenuItems(locations);
        menu.IsOpen = true;
        return menu;
    }

    private static System.Collections.IEnumerable MenuItems(IReadOnlyList<ShellLocation>? locations) =>
        locations is { Count: > 0 } ? locations : (object[])[new MenuItem { Header = locations is null ? "불러오는 중…" : "하위 폴더 없음", IsEnabled = false }];

    private void OnLocationMenuClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { Header: ShellLocation location })
        {
            Move(host => host.Navigate(location));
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
            (host, found) => found is { IsFile: false } ? host.Navigate(found.Folder) : TravelResult.Failed,
            "주소",
            failure);
    }
}
