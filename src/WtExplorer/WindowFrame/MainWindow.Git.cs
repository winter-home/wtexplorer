using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using WtExplorer.Core;

namespace WtExplorer.WindowFrame;

internal enum GitPanelSide
{
    Bottom,
    Right,
}

public partial class MainWindow
{
    private bool _isGitShown;
    private GitPanelSide _gitSide = GitPanelSide.Bottom;

    // 위치마다 크기(아래는 높이, 오른쪽은 너비)를 따로 기억한다. 한 값을 함께 쓰면 오른쪽에 맞춘 너비가 아래로 옮길 때 높이가 된다.
    private readonly Dictionary<GitPanelSide, double> _gitSizes = [];

    private void ShowGitPanel(bool isShown)
    {
        if (isShown == _isGitShown)
        {
            return;
        }

        // 가려지는 목록에 남은 포커스로는 키 입력이 아무 데도 가지 않는다.
        var hadFocus = GitPanel.IsKeyboardFocusWithin;
        _isGitShown = isShown;
        LayoutGitPanel();
        if (hadFocus)
        {
            ActiveHost?.FocusView();
        }
    }

    private void SetGitSide(GitPanelSide side)
    {
        _gitSide = side;
        LayoutGitPanel();
    }

    private void LayoutGitPanel()
    {
        ViewSplit.RowDefinitions.Clear();
        ViewSplit.ColumnDefinitions.Clear();
        GitPanel.Visibility = GitSplitter.Visibility = _isGitShown ? Visibility.Visible : Visibility.Collapsed;

        var isBottom = _gitSide == GitPanelSide.Bottom;
        var splitter = (GridLength)FindResource("Chrome.SplitterWidth");
        var viewMinWidth = (double)FindResource("Chrome.ViewMinWidth");
        var panelMinWidth = (double)FindResource("Chrome.GitPanelMinWidth");

        // 오른쪽 패널의 최소 너비까지 뷰 열이 차지해야 창이 좁아질 때 탐색 창이 먼저 줄어든다.
        ViewColumn.MinWidth = _isGitShown && !isBottom ? viewMinWidth + splitter.Value + panelMinWidth : viewMinWidth;
        if (!_isGitShown)
        {
            return;
        }

        var size = new GridLength(GitSize(_gitSide));
        if (isBottom)
        {
            ViewSplit.RowDefinitions.Add(new RowDefinition());
            ViewSplit.RowDefinitions.Add(new RowDefinition { Height = splitter });
            ViewSplit.RowDefinitions.Add(new RowDefinition { Height = size, MinHeight = (double)FindResource("Chrome.ItemHeight") });
        }
        else
        {
            ViewSplit.ColumnDefinitions.Add(new ColumnDefinition());
            ViewSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = splitter });
            ViewSplit.ColumnDefinitions.Add(new ColumnDefinition { Width = size, MinWidth = panelMinWidth });
        }

        Grid.SetRow(GitSplitter, isBottom ? 1 : 0);
        Grid.SetColumn(GitSplitter, isBottom ? 0 : 1);
        Grid.SetRow(GitPanel, isBottom ? 2 : 0);
        Grid.SetColumn(GitPanel, isBottom ? 0 : 2);
        GitSplitter.ResizeDirection = isBottom ? GridResizeDirection.Rows : GridResizeDirection.Columns;

        var move = isBottom ? "오른쪽으로 옮기기" : "아래로 옮기기";
        GitSideButton.Content = isBottom ? "" : "";
        GitSideButton.ToolTip = move;
        AutomationProperties.SetName(GitSideButton, move);
    }

    private double GitSize(GitPanelSide side) =>
        _gitSizes.TryGetValue(side, out var size) ? size : (double)FindResource(side == GitPanelSide.Bottom ? "Chrome.GitPanelHeight" : "Chrome.GitPanelWidth");

    // 창에 맞춰 줄어 보이는 크기가 아니라 끌어 정한 크기를 적는다. 창이 다시 커지면 그 크기로 돌아온다.
    // 취소된 끌기도 보이는 크기를 적는다. 잡기를 잃어 취소되면 막대는 끌던 크기를 되돌리지 않는다.
    // 끄는 도중 패널을 닫으면 막대가 가려지며 끌기가 취소되어 여기로 오는데, 그때는 행·열을 이미 비웠다.
    private void OnGitSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!_isGitShown)
        {
            return;
        }

        _gitSizes[_gitSide] = _gitSide == GitPanelSide.Bottom ? ViewSplit.RowDefinitions[2].Height.Value : ViewSplit.ColumnDefinitions[2].Width.Value;
    }

    private void OnGitSideClick(object sender, RoutedEventArgs e) =>
        SetGitSide(_gitSide == GitPanelSide.Bottom ? GitPanelSide.Right : GitPanelSide.Bottom);

    private void OnGitCloseClick(object sender, RoutedEventArgs e) => ShowGitPanel(false);

    private void AddGitItems(ContextMenu menu)
    {
        var toggle = new MenuItem { InputGestureText = "Ctrl+Shift+G" };
        Mark(toggle, _isGitShown, "Git 변경 패널", "켜짐", new TextBlock { Text = "Git 변경 패널" });
        toggle.Click += (_, _) => ShowGitPanel(!_isGitShown);

        var sides = new MenuItem();
        Mark(sides, false, "Git 패널 위치", "", new TextBlock { Text = "Git 패널 위치" });
        foreach (var (side, name) in new[] { (GitPanelSide.Bottom, "아래"), (GitPanelSide.Right, "오른쪽") })
        {
            var item = new MenuItem();
            Mark(item, side == _gitSide, name, "현재 위치", new TextBlock { Text = name });

            // 위치를 고른 것은 그 자리에서 보려는 것이라 꺼져 있으면 켠다.
            item.Click += (_, _) =>
            {
                SetGitSide(side);
                ShowGitPanel(true);
            };
            sides.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(toggle);
        menu.Items.Add(sides);
    }

    private void ShowGitRows(IReadOnlyList<GitEntry> entries)
    {
        var rows = new ListCollectionView(entries.Select(entry => new GitRow(entry)).ToList());
        rows.GroupDescriptions.Add(new PropertyGroupDescription(nameof(GitRow.Group)));
        GitList.ItemsSource = rows;
    }

    // 고른 항목이 없거나 가상화로 그 줄이 아직 없으면 목록 자체에 둔다. 키를 누르면 목록이 첫 줄부터 옮겨 간다.
    private void FocusGitList()
    {
        var item = GitList.SelectedItem ?? (GitList.Items.Count > 0 ? GitList.Items[0] : null);
        if (item is not null && GitList.ItemContainerGenerator.ContainerFromItem(item) is ListViewItem container)
        {
            container.Focus();
        }
        else
        {
            GitList.Focus();
        }
    }
}
