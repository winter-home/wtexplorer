using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using WtExplorer.Core;
using WtExplorer.Dialogs;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow : Window
{
    // 탭 줄의 닫기 버튼 전용 명령이다. 범용 닫기 명령을 쓰면 메뉴·단축키의 닫기도 포커스 위치에 따라 이 처리기로 와서 활성 탭이 아닌 탭을 닫는다.
    public static readonly RoutedCommand CloseTabInStrip = new();

    private readonly Workspace _workspace;
    private readonly ObservableCollection<GroupEntry> _groupEntries = [];
    private readonly ObservableCollection<TabEntry> _tabEntries = [];
    private readonly Dictionary<FolderTab, ExplorerHost> _hosts = [];

    // 뷰마다 셸 뷰 창과 폴더 감시를 쥐어 메모리와 핸들을 쓴다.
    private const int MaxViews = 8;

    private readonly List<FolderTab> _shown = [];

    // 끌기를 시작한 뷰는 해제하지 않는다. 끌기가 끝난 것을 창이 알 수 없고(뷰에 놓으면 알림이 없고 놓은 뒤에도 오른쪽 끌기의 메뉴 등으로 이어진다),
    // 끄는 동안 보이는 탭이 바뀔 수 있어 창 안의 다음 누르기나 키 입력에서야 바꾼다.
    private FolderTab? _dragSource;

    // 뷰를 해제해도 남아야 그 탭을 다시 열 때 이력의 지금 위치로 연다.
    private readonly Dictionary<FolderTab, TabTrail> _trails = [];
    private ShellChanges? _shellChanges;
    private readonly Queue<(byte[] From, byte[]? To)> _shellChangeQueue = [];

    private bool _isFollowingChanges;

    // 해제 중인 뷰도 셸 알림을 처리해 이력에 적으므로 따라가기가 기다릴 대상에 든다.
    private readonly HashSet<ExplorerHost> _releasingHosts = [];
    private readonly FrameInput _pathInput;
    private readonly FrameInput _searchInput;
    private bool _isRefreshing;
    private bool _isStripSelection;
    private FolderTab? _shownTab;
    private FolderTab? _middlePressedTab;
    private bool _dark;
    private bool _isClosed;
    private int _trimHolds;

    public MainWindow(bool dark, Workspace workspace, WindowPlacement? placement, int? treeWidth, GitPanelState gitPanel)
    {
        _dark = dark;
        _placement = placement;
        _workspace = workspace;
        InitializeComponent();
        if (treeWidth is { } width)
        {
            TreeColumn.Width = new GridLength(width);
        }

        RestoreGitPanel(gitPanel);

        Tree.SetDark(dark);
        AttachTree();
        _pathInput = new FrameInput(this, PathBox, ShowPathEdit, HidePathEdit);
        _searchInput = new FrameInput(this, SearchBox, null, ShowSearch);
        GroupList.ItemsSource = _groupEntries;
        TabList.ItemsSource = _tabEntries;
        AttachDrag();
        AttachTabDrop();

        _workspace.Changed += OnWorkspaceChanged;
        Refresh();
    }

    private ExplorerHost? ActiveHost => _hosts.GetValueOrDefault(_workspace.ActiveGroup.ActiveTab);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        AttachFrame(hwnd);
        HwndSource.FromHwnd(hwnd)!.AddHook(FocusProc);
        ComponentDispatcher.ThreadPreprocessMessage += WatchPress;
        ComponentDispatcher.ThreadFilterMessage += WatchInput;
        HwndSource.FromHwnd(hwnd)!.AddHook(TravelProc);
        _shellChanges = new ShellChanges(hwnd, ShellChangeMessage);
        HwndSource.FromHwnd(hwnd)!.AddHook(ShellChangeProc);
        HwndSource.FromHwnd(hwnd)!.AddHook(SettingProc);
        AttachClipboard(hwnd);
        RestorePlacement(hwnd);

        // 감시가 놓치는 변경(감시할 수 없는 드라이브, 넘친 알림)은 다른 앱에서 돌아올 때 메운다. 앱 안의 창·확인 창 사이를 오갈 때는 읽지 않는다.
        Application.Current.Activated += OnAppActivated;
    }

    private void OnAppActivated(object? sender, EventArgs e) => ChangeGit();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        // 닫히며 칸이 포커스를 잃는 때에 기대지 않고 여기서 적용해야 고치던 이름이 종료 저장에 들어간다.
        EndRename(apply: true);
        CapturePlacement();
        if (!e.Cancel)
        {
            FollowOnClose();
        }
    }

    // 탐색 완료를 모델에 반영하는 쪽은 끊지 않는다. 닫히는 도중 넘어온 완료도 종료 저장에 들어가야 한다.
    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _workspace.Changed -= OnWorkspaceChanged;
        Application.Current.Activated -= OnAppActivated;

        // 닫힌 창의 결과를 기다리지 않게 읽던 git을 끝낸다. 뒤의 셸 정리가 메시지를 돌리는 사이 끝난 판정이 목록 읽기를 시작하지 않게 먼저 한다.
        StopGit();
        FollowOnClose();
        ComponentDispatcher.ThreadPreprocessMessage -= WatchPress;
        ComponentDispatcher.ThreadFilterMessage -= WatchInput;
        _shellChanges?.Dispose();
        EndTabDrop();
        base.OnClosed(e);
    }

    private void OnWorkspaceChanged(object? sender, EventArgs e) => Refresh();

    // 줄에 남은 이름 바뀜이 종료 저장에 들어가도록 닫기를 시작할 때 처리한다. 마지막 창이면 OnClosed 때는 종료 처리가 이미 넘겨져,
    // 셸 조회가 메시지를 돌리는 사이 종료 저장이 먼저 돈다. 같은 까닭으로 뷰의 알림 처리를 기다리지 않고, 실패해도 닫기는 이어 간다.
    private void FollowOnClose()
    {
        try
        {
            FollowQueued(isClosing: true);
        }
        catch (Exception exception)
        {
            ErrorLog.Write(exception, nameof(FollowOnClose));
        }
    }

    // 설정 변경 알림은 최상위 창에만 와서 내장한 트리는 받지 못한다.
    private IntPtr SettingProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_SETTINGCHANGE)
        {
            Tree.FitRows();
            FitGitRows();
        }

        return IntPtr.Zero;
    }

    private const int ShellChangeMessage = Native.WM_APP + 1;

    // 가려진 탭도 따라가야 돌아왔을 때 없는 위치를 보이지 않는다.
    private IntPtr ShellChangeProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != ShellChangeMessage || ShellChanges.Read(wParam, lParam) is not { } change)
        {
            return IntPtr.Zero;
        }

        // 알림 전에 시작해 진행 중인 조회를 함께 쓰면 바뀌기 전의 결과를 받는다.
        ShellPath.ForgetRunning();
        _shellChangeQueue.Enqueue(change);
        FollowQueued();
        return IntPtr.Zero;
    }

    // 따라가는 탐색이 메시지를 돌려 그 안에서 다음 알림이 올 수 있어 온 차례대로 하나씩 마친다.
    // 뷰가 셸 알림을 처리하는 중이면 끝난 뒤(Settled) 한다. 끼어들면 기록에서 빠졌지만 이력에는 아직 적지 않은 완료가 고쳐 적기에서 빠져 옛 경로로 남는다.
    private void FollowQueued() => FollowQueued(isClosing: false);

    private void FollowQueued(bool isClosing)
    {
        if (_isFollowingChanges)
        {
            return;
        }

        _isFollowingChanges = true;
        try
        {
            while ((isClosing || !_hosts.Values.Concat(_releasingHosts).Any(host => host.IsNotifying)) && _shellChangeQueue.TryPeek(out var next))
            {
                Follow(next.From, next.To);
                _shellChangeQueue.Dequeue();
            }
        }
        catch
        {
            // 실패한 알림이 남아 다음 알림을 막지 않게 비운다.
            _shellChangeQueue.Clear();
            throw;
        }
        finally
        {
            _isFollowingChanges = false;

            // 뷰는 줄이 남았으면 옮긴 위치로 가기·남은 곳 따라가기를 건너뛰므로 줄을 비운 뒤 여기서 다시 본다.
            if (!isClosing && _shellChangeQueue.Count == 0)
            {
                foreach (var host in _hosts.Values.ToList())
                {
                    host.FollowLeftovers();
                }
            }
        }
    }

    // 처리 중 셸 조회가 메시지를 돌리는 사이 뷰의 완료 알림이 끼면 고친 이력에 옛 위치를 적거나 고칠 대상을 놓쳐, 뷰들의 알림을 처리 뒤로 미룬다.
    // 해제 중인 뷰는 잡지 않는다. 미룬 사이 브라우저가 없어지면 그 알림을 버려 닿은 곳을 이력에 적지 못한다.
    // 잡는 사이 메시지가 돌아 뷰가 늘거나 줄 수 있어 처음 목록으로 돈다.
    private void Follow(byte[] from, byte[]? to) => HoldTrim(() => ShellWork.Run(() =>
    {
        List<ExplorerHost> held = [];
        Action? followLate = null;
        try
        {
            foreach (var host in _hosts.Values.ToList())
            {
                if (host.TryHold())
                {
                    held.Add(host);
                }
            }

            followLate = FollowCore(from, to);
        }
        finally
        {
            held.ForEach(host => host.Release());
        }

        // 미룬 알림을 처리하며 메시지가 도는 사이 만든 탭(닫은 탭 다시 열기 등)·뷰도 따라가게 한다.
        followLate();
    }));

    private Action FollowCore(byte[] from, byte[]? to)
    {
        // 모든 이력을 탭 경로·뷰보다 먼저 고친다. 경로를 고치거나 뷰가 따라가는 동안 메시지가 돌아, 아직 고치지 않은 탭의 미뤄 둔 완료 알림이
        // 고친 탭 경로를 옛 위치로 되돌리지 않게 한다(이력을 고치면 그 알림은 버려진다).
        var moves = new List<(FolderTab Tab, ExplorerHost Host, TrailMove Move)>();
        var followed = new Dictionary<TabTrail, TrailMove>();
        foreach (var (tab, trail) in _trails.ToList())
        {
            var host = _hosts.GetValueOrDefault(tab);
            var move = followed[trail] = trail.Move(from, to);
            host?.Note(move);
            trail.Follow(move, isDetached: host is not { IsPlaced: true });
            if (host is not null)
            {
                moves.Add((tab, host, move));
            }
        }

        List<FolderTab> tabs = [.. _workspace.Groups.SelectMany(group => group.Tabs)];
        var pathed = tabs.ToHashSet();
        FollowPaths(tabs, from, to);

        // 앞 탭의 따라가는 탐색이 메시지를 돌리는 사이 탭이 닫혔을 수 있다.
        foreach (var (tab, host, move) in moves)
        {
            if (_workspace.Contains(tab) && _hosts.GetValueOrDefault(tab) == host)
            {
                host.Follow(move);
            }
        }

        // 판정·탐색이 메시지를 돌리는 사이 만든 탭·뷰는 고치기 전의 탭 경로나 이력 위치로 열었을 수 있어 같은 이름 바뀜을 따라가게 한다.
        // 이력은 한 번만 고치고 그 판정을 함께 쓴다. 다시 만든 판정은 고쳐 적기가 뺀 버린 검색을 모른다.
        var hosts = moves.Select(entry => entry.Host).ToHashSet();
        FollowLate();
        return FollowLate;

        void FollowLate()
        {
            while (true)
            {
                var added = _workspace.Groups.SelectMany(group => group.Tabs).Where(tab => !pathed.Contains(tab)).ToList();
                if (added.Count > 0)
                {
                    pathed.UnionWith(added);
                    FollowPaths(added, from, to);
                    continue;
                }

                if (_hosts.FirstOrDefault(pair => !hosts.Contains(pair.Value)) is not { Key: { } lateTab, Value: { } late })
                {
                    break;
                }

                hosts.Add(late);
                if (!_workspace.Contains(lateTab) || !_trails.TryGetValue(lateTab, out var trail))
                {
                    continue;
                }

                var isFollowed = followed.TryGetValue(trail, out var move);
                move ??= followed[trail] = trail.Move(from, to);
                late.Note(move);
                if (!isFollowed)
                {
                    trail.Follow(move, isDetached: !late.IsPlaced);
                }

                if (_workspace.Contains(lateTab) && _hosts.GetValueOrDefault(lateTab) == late)
                {
                    late.Follow(move);
                }
            }
        }
    }

    // 뷰가 닿은 곳이 없는 탭은 이것으로만 따라가고 뷰의 따라가는 탐색은 시작하지 못하거나 끝나기 전에 창이 닫힐 수 있어, 탭 경로를 곧바로 고친다.
    // 갈 곳은 맞는 탭이 있을 때만 구한다. 알림은 컴퓨터 어디의 폴더든 오고, 지워짐의 갈 곳은 디스크를 묻는다.
    // 셸 조회가 메시지를 돌리는 사이 닫힌 탭이나 다른 곳으로 간 탭은 고치지 않는다(닫힌 탭은 그룹이 없어 실패하고, 간 곳을 덮으면 뷰와 탭 경로가 갈린다).
    private void FollowPaths(List<FolderTab> tabs, byte[] from, byte[]? to)
    {
        byte[]? destination = null;
        string? self = null;
        string? title = null;
        foreach (var former in ShellPath.FormerPaths(from))
        {
            var affected = tabs.FindAll(tab => TabPath.IsAtOrBelow(tab.Path, former));
            if (affected.Count == 0)
            {
                continue;
            }

            if (destination is null)
            {
                destination = to ?? ShellPath.Remaining(from);
                if (destination is null || ShellPath.PathOf(destination) is not { } path)
                {
                    return;
                }

                self = path;
                title = Native.NameOf(destination, Native.SIGDN_NORMALDISPLAY) ?? path;
            }

            // 이름이 바뀐 곳 아래의 탭 경로는 새 위치를 맞춘 경로와 같은 꼴로 잇는다.
            var below = to is null ? null : TabPath.IsDisplayPath(former) ? ShellPath.NamedPath(destination) : self;
            foreach (var tab in affected)
            {
                if (!_workspace.Contains(tab) || !TabPath.IsAtOrBelow(tab.Path, former))
                {
                    continue;
                }

                var moved = to is null ? self! : TabPath.Rebase(tab.Path, former, self!, below);
                if (moved is not null)
                {
                    _workspace.UpdateTabLocation(tab, moved, moved == self ? title! : tab.Title);
                    _hosts.GetValueOrDefault(tab)?.NotePathMoved();
                }
            }
        }
    }

    private void ShowProblem()
    {
        var host = ActiveHost;
        var problem = host?.Problem;

        // 가려진 쪽에 남은 포커스로는 키 입력이 아무 데도 가지 않는다.
        var hadFocus = host is not null && (problem is null ? ProblemPanel.IsKeyboardFocusWithin : ((IKeyboardInputSink)host).HasFocusWithin());
        ProblemReason.Text = problem is { } error ? Reason(error) : "";
        ProblemReason.Visibility = ProblemReason.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ProblemPath.Text = _workspace.ActiveGroup.ActiveTab.Path;
        ProblemPanel.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;

        // 열지 못한 탭은 탐색이 없어 경로가 바뀌어도(폴더 이름 바뀜) 주소 줄을 맞출 곳이 없다.
        if (problem is not null)
        {
            ShowAddress();
        }

        if (host is null)
        {
            return;
        }

        host.Visibility = problem is null ? Visibility.Visible : Visibility.Collapsed;
        if (hadFocus)
        {
            host.FocusView();
        }
    }

    // 까닭 없는 실패는 비운다. 제목이 이미 열 수 없다고 말한다.
    private static string Reason(int error) => error == FolderLookup.UnknownFailure ? "" : (uint)error switch
    {
        0x80070005 => "이 폴더에 들어갈 권한이 없습니다.",
        0x80070033 or 0x80070035 or 0x80070043 or 0x800704CF => "네트워크 위치에 연결할 수 없습니다.",
        0x80070015 => "드라이브가 준비되지 않았습니다.",
        0x8007000F => "드라이브를 찾을 수 없습니다.",
        0x80070002 or 0x80070003 => "폴더를 찾을 수 없습니다.",
        _ => $"오류 코드 0x{error:X8}",
    };

    private void OnRetryClick(object sender, RoutedEventArgs e) => ActiveHost?.Retry();

    public void ApplyMode(bool dark)
    {
        _dark = dark;
        ApplyFrameMode();
        Tree.SetDark(dark);
        foreach (var host in _hosts.Values)
        {
            host.SetDark(dark);
        }
    }

    // 모델은 속성·목록 단위 알림을 내지 않아 변경 알림마다 화면 전체를 모델에 맞춘다.
    private void Refresh() => HoldTrim(RefreshCore);

    // 뷰 해제는 갱신·따라가기가 모두 끝난 뒤에 한다. 둘 안의 셸 호출도 메시지를 돌려 예약한 해제가 그 안에서 돌 수 있다.
    // 갱신 중이면 뷰를 지우는 사이 끼어든 갱신이 보이는 탭을 바꾼 것을 바깥 갱신이 되돌리고, 따라가기 중이면 맡긴 뷰가 없어져 이력이 지워진 곳에 남는다.
    private void HoldTrim(Action action)
    {
        _trimHolds++;
        try
        {
            action();
        }
        finally
        {
            _trimHolds--;
        }

        if (_trimHolds == 0 && _hosts.Count > MaxViews)
        {
            Dispatcher.BeginInvoke(TrimViews);
        }
    }

    private void RefreshCore()
    {
        _isRefreshing = true;
        try
        {
            // 뒤의 셸 호출(뷰 해제·생성, 포커스 옮기기, 트리 맞추기)이 메시지를 돌리는 사이 앞 탭 위치의 읽기가 끝나 새 탭 옆에 보이지 않게 먼저 한다.
            // 아직 뷰가 없는 탭은 뷰를 만든 뒤에도 알리기 전이라 판단이 같다.
            ReadGit(force: false);

            // 줄에서 빠진 칸이 포커스를 잃는 일은 그룹 줄까지 오지 않는다.
            if (_renaming is { } renaming && !_workspace.Contains(renaming.Group))
            {
                EndRename(apply: false);
            }

            CheckDropTab();
            ListSync.Apply(_groupEntries, _workspace.Groups, entry => entry.Group, group => new GroupEntry(group));
            ListSync.Apply(_tabEntries, _workspace.ActiveGroup.Tabs, entry => entry.Tab, tab => new TabEntry(tab));
            foreach (var entry in _groupEntries)
            {
                entry.Update();
            }

            UpdateTabEntries();

            GroupList.SelectedItem = _groupEntries.First(entry => entry.Group == _workspace.ActiveGroup);
            TabList.SelectedItem = _tabEntries.First(entry => entry.Tab == _workspace.ActiveGroup.ActiveTab);
        }
        finally
        {
            _isRefreshing = false;
        }

        // 그룹 간 이동은 닫기가 아니므로 해제할지는 작업 공간의 전체 탭과 비교한다.
        var open = _workspace.Groups.SelectMany(group => group.Tabs).ToHashSet();

        // 뷰를 지우는 동안 메시지가 돌아 새 탭이 열릴 수 있어 지울 탭을 먼저 정한다.
        var closed = _trails.Keys.Where(tab => !open.Contains(tab)).ToList();
        if (_dragSource is not null && !open.Contains(_dragSource))
        {
            _dragSource = null;
        }

        foreach (var tab in _hosts.Keys.Where(tab => !open.Contains(tab)).ToList())
        {
            ReleaseHost(tab);
        }

        foreach (var tab in closed)
        {
            _trails.Remove(tab);
        }

        var active = _workspace.ActiveGroup.ActiveTab;
        if (!_hosts.TryGetValue(active, out var current))
        {
            current = CreateHost(active);
        }

        _shown.Remove(active);
        _shown.Add(active);

        foreach (var host in _hosts.Values.Where(host => host != current))
        {
            host.Visibility = Visibility.Collapsed;
        }

        ShowProblem();

        if (_shownTab != active)
        {
            _shownTab = active;

            // 창이 비활성인 동안 탭이 바뀌면 칸이 포커스를 잃지 않아 앞 탭의 입력이 끝나지 않는다.
            EndInputs();

            // 창을 떠날 때 탐색 창에 있던 포커스는 앞 탭에서의 것이라 돌아오면 뷰로 간다.
            _wasTreeFocused = false;
            ShowAddress();
            ShowSearch();
            Tree.Show(active, current.Place, current.IsGoingTo);

            // 줄에서 고른 것이면 화살표 키로 줄 안을 옮겨 다니도록 포커스를 둔다. 포인터로 고른 항목의 포커스는 버튼을 놓을 때 옮긴다.
            // 줄 밖에서 바꾼 것은 포커스가 줄에 있었어도 옮긴다. 그대로 두면 선택되지 않은 항목에 남는다.
            if (!(_isStripSelection && IsStripItem(Keyboard.FocusedElement)))
            {
                FocusViewLater();
            }
        }

        UpdateTravelButtons();
        ShowStatus();
    }

    private void UpdateTabEntries()
    {
        foreach (var entry in _tabEntries)
        {
            entry.Update(_workspace.CanCloseTab(entry.Tab), _trails.GetValueOrDefault(entry.Tab)?.Icon);
        }
    }

    // 끌기를 시작한 뷰가 끌기·놓기 도중에 없어지면 안 된다. 셸 알림을 처리 중인 뷰를 지우면 닿은 곳을 이력에 적지 못해 다시 열 때 앞 위치로 돌아간다.
    // 지우는 동안 메시지가 돌아 탭이나 보인 순서가 바뀔 수 있어 해제할 때마다 다음 후보를 다시 고른다.
    private void TrimViews()
    {
        var released = false;
        while (!_isClosed && _trimHolds == 0 && _hosts.Count > MaxViews
            && _shown.Find(tab => tab != _workspace.ActiveGroup.ActiveTab && tab != _dragSource && _hosts.GetValueOrDefault(tab)?.IsNotifying != true) is { } oldest)
        {
            ReleaseHost(oldest);
            released = true;
        }

        // 해제하며 이력에 따라가던 곳을 적으면 지워진 곳의 아이콘을 비워야 한다.
        if (released && !_isClosed)
        {
            UpdateTabEntries();
        }
    }

    private void ReleaseHost(FolderTab tab)
    {
        _shown.Remove(tab);
        if (_hosts.Remove(tab, out var host))
        {
            _releasingHosts.Add(host);
            try
            {
                ViewArea.Children.Remove(host);
                host.Dispose();
            }
            finally
            {
                _releasingHosts.Remove(host);
            }
        }
    }

    private ExplorerHost CreateHost(FolderTab tab)
    {
        if (!_trails.TryGetValue(tab, out var trail))
        {
            trail = new TabTrail();
            _trails.Add(tab, trail);
        }

        var host = new ExplorerHost(() => tab.Path, trail, _dark, tab.View, tab.Sort) { HasQueuedChanges = () => _shellChangeQueue.Count > 0, OpensInNewTab = () => tab.IsPinned };
        host.Navigated += (path, title) =>
        {
            // 알림이 메시지 처리로 넘어오는 사이 탭이 닫혔을 수 있다. 그룹을 지우면 탭이 먼저 빠지고 뷰는 하나씩 지워진다.
            if (!_workspace.Contains(tab))
            {
                return;
            }

            // 경로 문자열이 없는 위치는 적어도 다음 실행에서 다시 열 수 없다.
            if (path is not null)
            {
                _workspace.UpdateTabLocation(tab, path, title);
            }

            // 모델이 달라지지 않는 탐색(되살린 탭의 첫 탐색 등)에는 변경 알림이 없어 아이콘을 여기서 맞춘다.
            UpdateTabEntries();

            // 모델이 달라지지 않는 탐색(경로 문자열이 없는 위치, 되살린 탭의 첫 탐색 등)에는 변경 알림이 없어 갱신에서 따라가지 못한다. 트리 따라가기의 셸 호출보다 먼저 한다(갱신과 같음).
            if (tab == _workspace.ActiveGroup.ActiveTab)
            {
                ReadGit(force: false);
            }

            FollowTree(tab, host);
            if (tab == _workspace.ActiveGroup.ActiveTab)
            {
                ShowAddress();
                UpdateTravelButtons();

                // 앞서 시킨 탐색이 검색어를 입력하는 동안 끝날 수 있다.
                if (!_searchInput.IsEditing)
                {
                    ShowSearch();
                }
            }
        };
        host.ProblemChanged += () =>
        {
            if (host == ActiveHost)
            {
                ShowProblem();
                ReadGit(force: false);
            }
        };
        host.ProblemFocused += () =>
        {
            if (host == ActiveHost)
            {
                RetryButton.Focus();
            }
        };
        host.Settled += TrimViews;
        host.Settled += FollowQueued;
        host.Leaving += isRequested =>
        {
            if (host == ActiveHost)
            {
                Tree.Leave(isRequested);
            }
        };
        host.Failed += () =>
        {
            // 떠난다고 들은 트리에 떠나지 않았음을 알린다. 알리지 않으면 트리 선택이 가지 못한 곳이나 떠날 때 받아들인 선택에 남는다.
            FollowTree(tab, host);
        };
        // 셸이 메시지를 돌리는 사이 보이는 탭이 바뀌었거나 이 탭에 다른 이동이 시켜졌으면 그것이 뒤에 받은 입력이라 이 탭은 옮기지 않고 here도 새 탭으로 연다.
        // 새 탭은 시작한 그룹에 더한다. 셸을 부르는 사이 그룹이 바뀔 수 있다.
        host.Opened += (here, folders) =>
        {
            if (host != ActiveHost)
            {
                return;
            }

            var group = _workspace.ActiveGroup;
            var inputs = host.Inputs;
            var opening = folders.Select(folder => (folder.Name, ShellPath.TabPathOf(folder))).ToList();
            if (here is not null)
            {
                var path = ShellPath.TabPathOf(here);
                if (path is null || host.Inputs != inputs || host.Navigate(here).IsFailure())
                {
                    opening.Insert(0, (here.Name, path));
                }
            }

            if (AddFolderTabs(opening, group) is { Count: > 0 } failed)
            {
                ConfirmDialog.Tell(this, "새 탭에서 열기", $"이 위치를 열 수 없습니다.\n\n{string.Join('\n', failed)}");
            }
        };
        host.StatusChanged += () =>
        {
            if (host == ActiveHost)
            {
                ShowStatus();
            }
        };
        host.ViewChanged += () =>
        {
            if (_hosts.GetValueOrDefault(tab) == host && _workspace.Contains(tab))
            {
                _workspace.SetTabView(tab, host.View, host.Sort);
            }
        };
        _hosts.Add(tab, host);
        ViewArea.Children.Add(host);
        return host;
    }

    private IReadOnlyList<string> OpenTabs(IReadOnlyList<(string Name, byte[]? Target)> folders) =>
        AddFolderTabs([.. folders.Select(folder => (folder.Name, folder.Target is null ? null : ShellPath.PathOf(folder.Target)))], _workspace.ActiveGroup);

    private IReadOnlyList<string> AddFolderTabs(IReadOnlyList<(string Name, string? Path)> folders, TabGroup group)
    {
        var tabs = folders.Where(folder => folder.Path is not null).Select(folder => (folder.Path!, folder.Name)).ToList();
        if (_workspace.Groups.Contains(group))
        {
            _workspace.AddTabs(group, tabs);
        }

        return [.. folders.Where(folder => folder.Path is null).Select(folder => folder.Name)];
    }

    private void OnGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing)
        {
            return;
        }

        if (GroupList.SelectedItem is GroupEntry entry)
        {
            SelectFromStrip(() => _workspace.ActivateGroup(entry.Group));
        }
        else
        {
            // Ctrl+클릭은 목록의 선택을 풀지만 모델에는 활성 그룹이 항상 있다.
            Refresh();
        }
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshing)
        {
            return;
        }

        if (TabList.SelectedItem is TabEntry entry)
        {
            SelectFromStrip(() => _workspace.ActivateTab(entry.Tab));
        }
        else
        {
            Refresh();
        }
    }

    private void SelectFromStrip(Action activate)
    {
        _isStripSelection = true;
        try
        {
            activate();
        }
        finally
        {
            _isStripSelection = false;
        }
    }

    private void OnAddGroup(object sender, RoutedEventArgs e) => _workspace.AddGroup();

    private void OnAddTab(object sender, RoutedEventArgs e) => _workspace.AddTab(_workspace.ActiveGroup);

    private void OnTabCloseCommand(object sender, ExecutedRoutedEventArgs e)
    {
        if (TabAt(e.OriginalSource) is { } tab)
        {
            _workspace.CloseTab(tab);
        }
    }

    private void OnTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            _middlePressedTab = TabAt(e.OriginalSource);
        }
    }

    private void OnTabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
        {
            return;
        }

        // 놓은 자리만 보면 누른 채 옮겨 간 다른 탭이 닫힌다.
        var pressed = _middlePressedTab;
        _middlePressedTab = null;
        if (pressed is not null && pressed == TabAt(e.OriginalSource))
        {
            _workspace.CloseTab(pressed);
        }
    }

    private FolderTab? TabAt(object source) => ItemAt<TabEntry>(TabList, source)?.Tab;

    // 데이터 컨텍스트로 찾으면 안 된다. 닫기 버튼의 글리프처럼 자기 내용을 데이터 컨텍스트로 갖는 요소가 있다.
    private static T? ItemAt<T>(ListBox strip, object source)
        where T : class =>
        source is DependencyObject element && ItemsControl.ContainerFromElement(strip, element) is ListBoxItem { Content: T item }
            ? item
            : null;

    // 탭 줄 밖에서 놓은 가운데 버튼은 여기로 오지 않는다. 누른 탭을 남겨 두면 나중에 밖에서 누르고 그 탭에서 놓을 때 닫힌다.
    private void OnTabMouseLeave(object sender, MouseEventArgs e) => _middlePressedTab = null;
}
