using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using WtExplorer.Core;
using WtExplorer.Dialogs;
using WtExplorer.Git;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private bool _isGitShown;
    private GitPanelSide _gitSide = GitPanelSide.Bottom;

    // 위치마다 크기(아래는 높이, 오른쪽은 너비)를 따로 기억한다. 한 값을 함께 쓰면 오른쪽에 맞춘 너비가 아래로 옮길 때 높이가 된다.
    private readonly Dictionary<GitPanelSide, double> _gitSizes = [];

    private readonly GitReads _gitReads = new();
    private IReadOnlyList<GitEntry>? _gitShownEntries;
    private (int Read, CancellationTokenSource Source)? _gitReading;
    private GitWatcher? _gitWatcher;

    // 창에 맞춰 줄어 보이는 크기가 아니라 정해 둔 크기를 돌려준다.
    public GitPanelState ReadGitPanel()
    {
        int? Size(GitPanelSide side) => _gitSizes.TryGetValue(side, out var size) ? (int)Math.Round(size) : null;
        return new GitPanelState(_isGitShown, _gitSide, Size(GitPanelSide.Bottom), Size(GitPanelSide.Right));
    }

    // 탐색기 자세히 보기의 줄은 「간격 좁게 보기」에서 간격 21·강조 22로 줄어 강조가 다음 줄과 1 겹치고, 첫 줄은 2 내려가고 묶음 이름은 제자리에 남는다.
    // 묶음 이름은 탐색기보다 작은 글자라 위아래를 2씩 더 띄워 탐색기의 묶음 줄 높이를 지킨다.
    // 그래서 첫 줄을 내리는 2는 묶음 이름 아래에 더해야 강조의 위끝이 두 간격에서 같은 자리에 남는다.
    // 행의 칸 영역은 마지막 열 뒤로 2 더 넓어 강조의 오른쪽은 6을 띄워야 마지막 열 끝 4 앞에서 끝난다.
    // 키보드 포커스 테두리는 꾸밈 층에 그려져 목록의 리소스를 찾지 못하므로 창의 리소스에 둔다.
    private void FitGitRows()
    {
        var isCompact = Native.ExplorerSetting("UseCompactMode");
        Resources["GitItemHeight"] = isCompact ? 21d : 28d;
        Resources["GitItemFill"] = isCompact ? new Thickness(14, 0, 6, -1) : new Thickness(14, 2, 6, 2);
        Resources["GitGroupMargin"] = new Thickness(22, 6, 8, isCompact ? 9 : 7);
    }

    // 목록 읽기는 생성자 끝의 모델 갱신이 시작한다.
    private void RestoreGitPanel(GitPanelState panel)
    {
        FitGitRows();
        _gitSide = panel.Side;
        if (panel.BottomHeight is { } height)
        {
            _gitSizes[GitPanelSide.Bottom] = height;
        }

        if (panel.RightWidth is { } width)
        {
            _gitSizes[GitPanelSide.Right] = width;
        }

        _isGitShown = panel.IsShown;
        LayoutGitPanel();
    }

    private void ShowGitPanel(bool isShown)
    {
        if (isShown == _isGitShown)
        {
            return;
        }

        // 포커스를 옮기는 셸 호출이 메시지를 돌리는 사이 끝난 판정이 꺼진 패널의 목록 읽기를 시작하지 않게 먼저 멈춘다.
        if (!isShown)
        {
            StopGit();
            _gitMenuTurn++;
        }

        // 가려지는 목록에 남은 포커스로는 키 입력이 아무 데도 가지 않는다.
        var hadFocus = GitPanel.IsKeyboardFocusWithin;
        _isGitShown = isShown;
        LayoutGitPanel();
        if (hadFocus)
        {
            ActiveHost?.FocusView();
        }

        if (isShown)
        {
            ReadGit(force: true);
        }
    }

    // 모델 변경마다(탭 제목 등) 불려 같은 폴더면 force가 아닌 한 다시 읽지 않는다.
    // 닫힌 창에도 탐색 완료가 오므로(종료 저장) 닫힌 뒤에는 읽지 않는다. 시작한 읽기를 취소할 곳이 없다.
    private void ReadGit(bool force)
    {
        if (!_isGitShown || _isClosed)
        {
            return;
        }

        var host = ActiveHost;
        var notice = host switch
        {
            { Problem: not null } => "이 위치를 열 수 없어 Git 변경을 읽지 않습니다.",
            null or { IsAnnounced: false } => "위치를 여는 중입니다.",
            { AnnouncedFolder: null } => "파일 시스템 폴더가 아니어서 Git 변경을 볼 수 없습니다.",
            _ => null,
        };

        var folder = notice is null ? host!.AnnouncedFolder : null;
        var starts = _gitReads.Locate(folder, force, notice);
        CancelStaleGit();
        if (starts)
        {
            ReadGitAsync(_gitReads.Read, folder!);
        }

        ShowGitState();
    }

    private void StopGit()
    {
        _gitReads.Stop();
        CancelStaleGit();
        WatchGit();
    }

    private void ChangeGit()
    {
        if (_gitReads.Change())
        {
            ReadGit(force: true);
        }
    }

    // 목록 읽기가 실패해도 판정한 저장소를 보므로 다음 변경에 스스로 다시 읽는다.
    // 멈춘 감시(끊긴 네트워크 폴더 등)는 목록을 읽을 때 다시 연다. 화면을 맞출 때마다 열면 감시할 수 없는 곳에서 계속 연다.
    private GitWatcher? WatchGit(bool renews = false)
    {
        var repository = _gitReads.Found;
        if (_gitWatcher is { } watcher && watcher.Repository == repository && !(renews && watcher.IsBroken))
        {
            return watcher;
        }

        _gitWatcher?.Dispose();
        _gitWatcher = repository is null ? null : new GitWatcher(repository, ChangeGit);
        return _gitWatcher;
    }

    // 읽기의 실패 처리는 취소된 읽기라면 번호가 이미 바뀌었다고 본다. 번호가 바뀐 뒤에만 취소한다.
    private void CancelStaleGit()
    {
        if (_gitReading is { } reading && reading.Read != _gitReads.Read)
        {
            reading.Source.Cancel();
            _gitReading = null;
        }
    }

    // 버려진 읽기는 취소돼 어떻게 끝났든 결과를 쓰지 않는다. 늦게 끝난 앞 결과가 뒤 결과를 덮지 않는다.
    // 예상한 실패(git 없음·저장소 아님·git 오류·출력 형식) 밖의 예외는 패널이 읽는 중에 멈추지 않게 실패로 보인 뒤 창의 처리되지 않은 예외로 넘긴다.
    private async void ReadGitAsync(int read, string folder)
    {
        using var reading = new CancellationTokenSource();
        _gitReading = (read, reading);
        var token = reading.Token;
        try
        {
            var repository = await GitRunner.FindAsync(folder, token);
            if (_gitReads.Find(read, repository))
            {
                ShowGitState();
                if (WatchGit(renews: true) is { } watcher)
                {
                    await watcher.WaitOpenedAsync(token);
                }

                _gitReads.List(read, await GitRunner.ReadAsync(repository, GitUntrackedButton.IsChecked == true, token));
            }
        }
        catch (Exception) when (read != _gitReads.Read)
        {
        }
        catch (GitException exception)
        {
            _gitReads.Fail(read, exception.Problem switch
            {
                GitProblem.NotInstalled => "Git을 찾을 수 없습니다. Git을 설치하고 PATH에 넣은 뒤 앱을 다시 시작하세요.",
                GitProblem.NotRepository => "Git 저장소가 아닙니다.",
                GitProblem.TimedOut => "Git이 제한 시간 안에 끝나지 않았습니다. F5로 다시 읽을 수 있습니다.",
                _ => $"Git이 저장소를 읽지 못했습니다.\n{exception.Message.Trim()}",
            });
        }
        catch (FormatException exception)
        {
            ErrorLog.Write(exception, nameof(ReadGitAsync));
            _gitReads.Fail(read, "Git 출력을 읽지 못했습니다.");
        }
        catch (Exception)
        {
            _gitReads.Fail(read, "Git 변경을 읽지 못했습니다.");
            ShowGitState();
            throw;
        }
        finally
        {
            if (_gitReading?.Source == reading)
            {
                _gitReading = null;
            }
        }

        if (read != _gitReads.Read)
        {
            return;
        }

        if (_gitReads.TakeChange())
        {
            ReadGit(force: true);
        }
        else
        {
            ShowGitState();
        }
    }

    private int _gitMenuTurn;
    private bool _wasGitListUsable;

    private bool IsGitListUsable => _isGitShown && _gitReads.IsListShown && _gitReads.Entries.Count > 0;

    private void ShowGitState()
    {
        WatchGit();

        // 목록이 가려지면 조회를 기다리던 메뉴는 목록이 다시 보여도 띄우지 않는다. 가려진 동안의 갱신마다 올리지 않는다.
        if (_wasGitListUsable && !IsGitListUsable)
        {
            _gitMenuTurn++;
        }

        _wasGitListUsable = IsGitListUsable;

        // 안내 글을 보이면(목록을 가리거나 비우면) 목록에 남은 포커스로는 키 입력이 아무 데도 가지 않는다.
        // 뷰로 옮기는 셸 호출은 메시지를 돌려, 탭 전환 갱신 중에 부르면 그 사이 끼어든 갱신을 바깥 갱신이 되돌리므로 미뤄 옮긴다(갱신과 같음).
        if (!IsGitListUsable && GitList.IsKeyboardFocusWithin)
        {
            FocusViewLater();
        }

        var reads = _gitReads;
        if (reads.IsListShown && reads.Listed is { } repository)
        {
            // 다시 읽어도 내용이 같으면 줄을 다시 만들지 않는다. 자동 갱신마다 고른 줄·스크롤·포커스 줄이 처음으로 돌아간다.
            if (!ReferenceEquals(_gitShownEntries, reads.Entries) && _gitShownEntries?.SequenceEqual(reads.Entries) != true)
            {
                // 목록을 바꾸면 포커스가 있던 줄이 없어져 키 입력이 갈 곳을 잃는다.
                // 조회를 기다리던 메뉴의 줄이 사라졌을 수 있다.
                _gitMenuTurn++;
                var hadFocus = GitList.IsKeyboardFocusWithin;
                ShowGitRows(reads.Entries);
                if (hadFocus)
                {
                    FocusGitList();
                }
            }

            _gitShownEntries = reads.Entries;

            GitList.Visibility = Visibility.Visible;
            var changed = reads.Entries.Count(entry => entry.Change != GitChange.Untracked);
            GitTitle.Text = $"{RepositoryName(repository)} · 변경 {changed:N0}개{(reads.IsReading ? " · 읽는 중…" : "")}";
            GitMessage.Text = reads.IsReading ? "읽는 중…" : "변경된 파일이 없습니다.";
            // 스크롤 영역은 투명해도 제 영역의 입력을 받으므로 안내 글이 없을 때 함께 접어야 목록을 누르고 굴릴 수 있다.
            GitMessageArea.Visibility = reads.Entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        GitList.Visibility = Visibility.Hidden;
        if (reads.Listed is null && _gitShownEntries is not null)
        {
            GitList.ItemsSource = null;
            _gitShownEntries = null;
        }

        GitTitle.Text = "Git 변경";
        GitMessage.Text = reads.IsReading ? "읽는 중…" : reads.Notice;
        GitMessageArea.Visibility = Visibility.Visible;
    }

    private static string RepositoryName(GitRepository repository) =>
        Path.GetFileName(repository.Root) is { Length: > 0 } name ? name : repository.Root;

    // 클릭만 받으면 접근성 도구가 바꾼 체크(자동화의 토글)로는 다시 읽지 않는다.
    private void OnGitUntrackedToggled(object sender, RoutedEventArgs e) => ReadGit(force: true);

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

    private void OnGitListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left
            && e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(GitList, source) is ListViewItem { DataContext: GitRow row })
        {
            e.Handled = true;
            OpenGitRow(row.Entry);
        }
    }

    private void OnGitListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && GitList.SelectedItem is GitRow row)
        {
            e.Handled = true;
            OpenGitRow(row.Entry);
        }
    }

    // 경로를 다듬고 셸 항목을 푸는 것은 네트워크 폴더에서 멈출 수 있어 UI 스레드 밖에서 한다.
    // 그사이 다시 열었거나 저장소가 바뀌었으면 버린다. 메뉴를 연 누름은 이 처리보다 먼저 번호를 올린다.
    // 키 되풀이로 온 요청은 받지 않는다. 되풀이는 번호를 올리지 않아, 누르고 있는 사이 다른 줄로 옮기면 그 줄의 메뉴가 다시 요청된다.
    // Shift는 조회 뒤가 아니라 연 때의 상태로 확장 동작을 정한다.
    // 키로 열면 고른 줄이 아니라 포커스 줄이다. Ctrl+화살표는 고르지 않고 포커스만 옮긴다.
    private async void OnGitListContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var isKey = e.CursorLeft < 0;
        if (isKey && IsKeyRepeat(ComponentDispatcher.CurrentKeyboardMessage))
        {
            e.Handled = true;
            return;
        }

        var isExtended = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var source = isKey ? Keyboard.FocusedElement as DependencyObject : e.OriginalSource as DependencyObject;
        var container = source is null ? null : ItemsControl.ContainerFromElement(GitList, source) as ListViewItem;
        if (container is not { DataContext: GitRow row } || _gitReads.Listed is not { } repository)
        {
            return;
        }

        e.Handled = true;
        POINT at;
        if (isKey)
        {
            var corner = container.PointToScreen(new Point(0, container.ActualHeight));
            at = new POINT { X = (int)corner.X, Y = (int)corner.Y };
        }
        else
        {
            Native.GetCursorPos(out at);
        }

        var turn = ++_gitMenuTurn;
        var entry = row.Entry;

        // 지워진 파일 자리에 생긴 같은 이름의 다른 항목(폴더 등)의 메뉴로 지우기 등을 하면 엉뚱한 것에 하므로 FindGitPath가 없다고 준다.
        var (path, exists, _) = await FindGitPath(repository, entry);
        var item = exists ? await ShellPath.FindItemAsync(path) : null;

        // 창 안의 다른 곳으로 옮겨 가 하던 입력을 늦게 뜬 메뉴가 가로채지 않게 포커스가 목록에 남아 있어야 한다.
        bool IsWanted() => !_isClosed && turn == _gitMenuTurn && IsActive && IsGitListUsable && GitList.IsKeyboardFocusWithin && _gitReads.Listed == repository;
        if (!IsWanted() || PresentationSource.FromVisual(this) is not HwndSource owner)
        {
            return;
        }

        if (await ItemMenu.ShowAsync(owner, item is null ? null : ShellPath.Join(item.Folder.IdList, item.Item), at, isExtended, "파일 위치 열기", IsWanted))
        {
            OpenGitLocation(repository, entry);
        }
    }

    // 접근성 도구처럼 입력 없이 포커스가 나갔다 돌아와도 조회를 기다리던 메뉴를 띄우지 않는다.
    private void OnGitListFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            _gitMenuTurn++;
        }
    }

    private void OpenGitRow(GitEntry entry)
    {
        if (entry.Change == GitChange.Untracked)
        {
            if (_gitReads.Listed is { } repository)
            {
                OpenGitLocation(repository, entry);
            }
        }
        else
        {
            ShowGitDiff(entry);
        }
    }

    // 비교 도구가 떠 있는 동안 기다려 실패는 늦게 올 수 있다.
    private async void ShowGitDiff(GitEntry entry)
    {
        if (_gitReads.Listed is not { } repository)
        {
            return;
        }

        if (await GitDiff.ShowAsync(repository, entry) is { } problem && !_isClosed)
        {
            ConfirmDialog.Tell(this, "차이 보기", problem);
        }
    }

    private int _gitLocating;
    private readonly Dictionary<string, Task<(string Path, bool Exists, string? Remaining)>> _gitFindings = new(StringComparer.Ordinal);

    // 경로를 다듬고 있는지 확인하고 위치를 푸는 것은 네트워크 폴더에서 멈출 수 있어 UI 스레드 밖에서 한다(「~」가 든 이름은 다듬기도 긴 이름을 묻는다).
    // 그사이 다른 항목을 열었거나, 탭을 바꿨거나, 그 탭에 다른 이동(탐색 창·뷰에서 시작한 것 포함)이 있었으면 버린다.
    // 메뉴가 떠 있는 동안 목록을 다시 읽어 저장소가 바뀔 수 있어 그 줄을 읽은 저장소를 받는다.
    private async void OpenGitLocation(GitRepository repository, GitEntry entry)
    {
        if (ActiveHost is not { } host)
        {
            return;
        }

        // 앞서 연 항목이 아직 목록에 나오지 않아 남은 고르기가 새 항목을 찾는 사이 그 항목을 고르지 않게 한다.
        host.ForgetReveal();
        var locating = ++_gitLocating;
        var travels = host.Travels;

        var (path, exists, remaining) = await FindGitPath(repository, entry);
        var item = exists ? await ShellPath.FindItemAsync(path) : null;

        // 있다고 확인한 뒤 셸이 풀기 전에 지워질 수 있다. 지워지기 전에 시작한 확인을 함께 쓰지 않는다.
        if (exists && item is null)
        {
            (_, _, remaining) = await FindGitPath(repository, entry, isFresh: true);
        }

        var folder = item?.Folder ?? (remaining is null ? null : (await ShellPath.FindNewTabAsync(remaining))?.Folder);
        if (_isClosed || locating != _gitLocating || host != ActiveHost || host.Travels != travels)
        {
            return;
        }

        // 셸 호출이 메시지를 돌리는 사이 다른 항목을 열었거나 보이는 탭이 바뀌었으면 고르기를 걸지 않는다. 고정 탭에서 연 새 탭만 이동한 탭과 다른 탭이다.
        // 뷰를 아직 만들지 않은 기존 탭으로 바뀌면 그 호스트도 새로 생기므로 호스트가 아니라 탭으로 가린다.
        var known = _workspace.Groups.SelectMany(group => group.Tabs).ToHashSet();
        var tab = _workspace.ActiveGroup.ActiveTab;
        var result = folder is null ? TravelResult.Failed : Travel(shown => shown.IsAt(folder.IdList) ? TravelResult.Started : Go(shown, folder));
        var shownTab = _workspace.ActiveGroup.ActiveTab;
        if (result == TravelResult.Started && item is not null && locating == _gitLocating
            && (shownTab == tab || tab.IsPinned && !known.Contains(shownTab)) && HostOf(shownTab) is { } target)
        {
            target.Reveal(item.Folder.IdList, item.Item);
        }
        else if (result.IsFailure() && host == ActiveHost && !_isClosed)
        {
            ConfirmDialog.Tell(this, "파일 위치 열기", "이 위치를 열 수 없습니다.");
        }
    }

    // 응답 없는 네트워크 폴더에서 Enter·메뉴 키를 누르고 있거나 여러 줄을 오가도 확인 작업이 쌓이지 않게 진행 중인 같은 항목의 확인을 함께 쓴다.
    // 지워진 줄은 같은 경로에 새 항목이 생겼어도 그것을 그 파일로 보지 않고 남은 폴더를 준다. 같은 경로를 다른 줄(그 자리의 안쪽 저장소 등)도 함께 쓰므로 결과를 받은 뒤 가린다.
    private async Task<(string Path, bool Exists, string? Remaining)> FindGitPath(GitRepository repository, GitEntry entry, bool isFresh = false)
    {
        foreach (var done in _gitFindings.Where(pair => pair.Value.IsCompleted).Select(pair => pair.Key).ToList())
        {
            _gitFindings.Remove(done);
        }

        // git은 추적하지 않는 안쪽 저장소를 끝에 「/」를 붙여 낸다.
        var relative = entry.Path.TrimEnd('/');
        var key = Path.Combine(repository.Root, relative);
        if (isFresh || !_gitFindings.TryGetValue(key, out var finding))
        {
            finding = Task.Run(() => GitLocation(repository.Root, relative));
            _gitFindings[key] = finding;
        }

        var (path, exists, remaining) = await finding;
        return entry.Change == GitChange.Deleted && exists ? (path, false, Path.GetDirectoryName(path)) : (path, exists, remaining);
    }

    private static (string Path, bool Exists, string? Remaining) GitLocation(string root, string relative)
    {
        var path = Path.GetFullPath(Path.Combine(root, relative));
        if (Path.Exists(path))
        {
            return (path, true, null);
        }

        for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Directory.Exists(folder))
            {
                return (path, false, folder);
            }
        }

        return (path, false, null);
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
