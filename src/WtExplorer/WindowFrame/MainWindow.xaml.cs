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
    // 탭 줄의 닫기 버튼만 내는 명령이다. 처리기는 명령을 낸 버튼이 속한 탭을 닫는다.
    // 범용 닫기 명령을 쓰면 메뉴·단축키의 닫기도 포커스 위치에 따라 이 처리기로 와서 활성 탭이 아닌 탭을 닫는다.
    public static readonly RoutedCommand CloseTabInStrip = new();

    private readonly Workspace _workspace;
    private readonly ObservableCollection<GroupEntry> _groupEntries = [];
    private readonly ObservableCollection<TabEntry> _tabEntries = [];
    private readonly Dictionary<FolderTab, ExplorerHost> _hosts = [];

    // 살아 있는 뷰 수의 상한이다. 뷰마다 셸 뷰 창과 폴더 감시를 쥐어, 열어 본 탭이 많으면 메모리와 핸들이 그만큼 는다.
    private const int MaxViews = 8;

    // 뷰가 있는 탭을 보인 순서다(오래된 것부터). 상한을 넘으면 앞에서부터 해제한다.
    private readonly List<FolderTab> _shown = [];

    // 마지막으로 뷰 안에서 버튼을 누를 때 보이던 탭이다. 뷰에서 시작한 끌기는 그 누르기로 시작하므로 끌기를 시작한 뷰가 이 탭에 있다.
    // 그 뷰는 해제하지 않는다. 끌기가 끝난 것은 창이 알 수 없고(뷰에 놓으면 알림이 없다) 놓기가 끝나도(오른쪽 끌기의 메뉴 등) 끌기는 이어질 수 있으며,
    // 끄는 동안 탭에 머물거나 다른 탭이 저절로 열려(경로 인자) 보이는 탭이 바뀐다. 그래서 창 안의 다음 누르기나 키 입력에서야 바꾼다.
    private FolderTab? _dragSource;

    // 탭의 이력·검색·아이콘이다. 뷰를 해제해도 남고 탭을 닫으면 지운다.
    private readonly Dictionary<FolderTab, TabTrail> _trails = [];
    private ShellChanges? _shellChanges;
    private readonly Queue<(byte[] From, byte[]? To)> _shellChangeQueue = [];

    // 이름 바뀜 알림을 처리하는 중이다.
    private bool _isFollowingChanges;

    // 뷰 수 상한 등으로 해제하는 중인 뷰다(_hosts에서 뺀 뒤 Dispose가 끝날 때까지). 해제 중에도 알림을 받아 이력에 적는다.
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

    public MainWindow(bool dark, Workspace workspace, WindowPlacement? placement, int? treeWidth)
    {
        _dark = dark;
        _placement = placement;
        _workspace = workspace;
        InitializeComponent();
        if (treeWidth is { } width)
        {
            TreeColumn.Width = new GridLength(width);
        }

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
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        // 고치던 이름이 종료할 때 저장되도록 여기서 적용한다. 닫히면서 칸이 포커스를 잃는 때에 기대지 않는다.
        EndRename(apply: true);
        CapturePlacement();
        if (!e.Cancel)
        {
            FollowOnClose();
        }
    }

    // 닫힌 창의 화면은 더 맞추지 않는다. 탐색 완료를 모델에 반영하는 쪽은 끊지 않는다.
    // 닫히는 도중에 넘어온 완료가 종료 시 저장에 들어갈 수 있게 하기 위해서다.
    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _workspace.Changed -= OnWorkspaceChanged;

        FollowOnClose();
        ComponentDispatcher.ThreadPreprocessMessage -= WatchPress;
        ComponentDispatcher.ThreadFilterMessage -= WatchInput;
        _shellChanges?.Dispose();
        EndTabDrop();
        base.OnClosed(e);
    }

    private void OnWorkspaceChanged(object? sender, EventArgs e) => Refresh();

    // 줄에 남은 이름 바뀜도 모델(탭 경로·이력)에 반영해 종료 저장에 들어가게 한다. 닫기를 시작할 때 한다. 마지막 창이면 닫힌 뒤(OnClosed)에는 종료 처리가
    // 이미 넘겨져 있어, 처리 중 셸 조회가 메시지를 돌리는 사이 종료 저장이 먼저 돈다. OnClosed에서는 그 사이 들어온 것만 남는다.
    // 뷰가 알림 처리 중이어도 기다리지 않는다(그 처리 뒤로 미룬 일보다 종료 저장이 먼저 돈다). 실패해도 닫기는 이어 간다.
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

    // 설정이 바뀌었다는 알림은 최상위 창에만 온다. 내장한 트리는 그 알림을 받지 못한다.
    private IntPtr SettingProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_SETTINGCHANGE)
        {
            Tree.FitRows();
        }

        return IntPtr.Zero;
    }

    private const int ShellChangeMessage = Native.WM_APP + 1;

    // 열어 둔 탭은 가려져 있어도 따라간다. 돌아왔을 때 없는 위치를 보이지 않게 한다.
    private IntPtr ShellChangeProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != ShellChangeMessage || ShellChanges.Read(wParam, lParam) is not { } change)
        {
            return IntPtr.Zero;
        }

        // 알림을 받은 뒤 시작하는 조회는 바뀐 디스크를 보지만, 그 전에 시작해 진행 중인 조회를 함께 쓰면 바뀌기 전의 결과를 받는다.
        ShellPath.ForgetRunning();
        _shellChangeQueue.Enqueue(change);
        FollowQueued();
        return IntPtr.Zero;
    }

    // 따라가는 탐색은 메시지를 돌려 그 안에서 다음 알림이 올 수 있다. 알림이 온 차례대로 하나씩 마친다.
    // 이 창의 뷰가 셸 알림을 처리하는 중이면(완료를 적용해 이력에 적는 셸 비교 중 포함) 그 처리가 끝난 뒤 한다(Settled).
    // 끼어들면 기록에서 빠졌지만 이력에는 아직 적지 않은 완료가 고쳐 적기에서 빠져 옛 경로로 남는다.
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
            // 처리하다 실패해도 다음 알림은 받도록 비운다.
            _shellChangeQueue.Clear();
            throw;
        }
        finally
        {
            _isFollowingChanges = false;

            // 뷰의 옮긴 위치로 가기·남은 곳 따라가기는 줄이 남았으면 건너뛴다. 줄을 처리하는 동안 끝난 다른 뷰의 알림 처리에서 건너뛴 것도 여기서 다시 본다.
            if (!isClosing && _shellChangeQueue.Count == 0)
            {
                foreach (var host in _hosts.Values.ToList())
                {
                    host.FollowLeftovers();
                }
            }
        }
    }

    // 처리하는 동안 이 창 뷰들의 셸 알림(완료·실패)은 처리 뒤로 미룬다. 이력·탭 경로·뷰를 고치는 셸 조회가 메시지를 돌리는 사이
    // 완료가 끼면 고친 이력에 옛 위치를 적거나 고칠 대상을 놓친다. 미룬 알림은 처리를 마친 뒤 뷰마다 들어온 차례대로 처리한다.
    // 해제 중인 뷰는 잡지 않는다. 미룬 사이 브라우저가 없어지면 그 알림을 버려 닿은 곳을 이력에 적지 못한다. 처리 중 새로 만든 뷰도 잡지 않는다.
    // 뷰마다 잡는 사이 메시지가 돌아 뷰가 늘거나 줄 수 있어 처음 목록으로 돈다.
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

        // 미룬 알림을 처리하는 동안(메시지를 돎) 만든 탭(닫은 탭 다시 열기 등)·뷰도 본다.
        followLate();
    }));

    private Action FollowCore(byte[] from, byte[]? to)
    {
        // 이력은 열어 본 탭에만 있다. 탭 경로와 뷰보다 모든 이력을 먼저 고친다. 경로를 고치거나 뷰가 따라가는 동안 셸 조회·탐색이
        // 메시지를 돌려, 그사이 아직 고치지 않은 탭의 미뤄 둔 완료 알림이 고친 탭 경로를 옛 위치로 되돌리지 않게 한다(이력을 고치면 그 알림은 버려진다).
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

        // 앞 탭의 따라가는 탐색이 메시지를 돌리는 사이에 탭이 닫혔을 수 있다.
        foreach (var (tab, host, move) in moves)
        {
            if (_workspace.Contains(tab) && _hosts.GetValueOrDefault(tab) == host)
            {
                host.Follow(move);
            }
        }

        // 판정·탐색이 메시지를 돌리는 사이 만든 탭(복제 등)은 고치기 전의 탭 경로를 받았을 수 있고, 그사이 만든 뷰는 고치기 전의 탭 경로나 이력 위치로 열었을 수 있다.
        // 그 탭 경로를 먼저 고치고 그 뷰도 같은 이름 바뀜을 따라가게 한다. 이력은 한 번만 고치고 그 판정을 함께 쓴다(다시 만든 판정은 고쳐 적기가 뺀 버린 검색을 모름).
        // 따라가는 동안 또 만든 탭·뷰도 본다.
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

    // 탭의 경로 글자를 곧바로 고친다. 뷰가 닿은 곳이 없는 탭(연 적이 없는 탭 등)은 이것으로만 따라가고,
    // 뷰가 따라가는 탐색은 시작하지 못하거나 끝나기 전에 창이 닫힐 수 있다. 옛 경로로 남으면 다음에 열 때 갈 곳이 없다.
    // 갈 곳은 맞는 탭이 있을 때만 구한다. 알림은 컴퓨터 어디의 폴더든 오고, 지워짐의 갈 곳은 디스크를 묻는다.
    // 셸 조회가 메시지를 돌리는 사이 닫힌 탭이나 다른 곳으로 간 탭은 고치지 않는다(닫힌 탭은 그룹이 없어 고치다 실패하고, 간 곳을 덮으면 뷰와 탭 경로가 갈림).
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

            // 지워졌으면 그 아래의 탭도 남은 상위로 간다. 이름이 바뀌었으면 그 아래는 새 위치를 맞춘 글자와 같은 꼴로 적어 잇는다(TabPath.Rebase).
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

    // 보이는 탭의 뷰 창과, 열지 못한 탭이면 그 대신 안내를 보인다. 다시 여는 동안에도 안내를 둔다.
    private void ShowProblem()
    {
        var host = ActiveHost;
        var problem = host?.Problem;

        // 둘 가운데 포커스를 가진 쪽이 가려지면 보이게 되는 쪽으로 넘긴다. 가려진 쪽에 남은 포커스로는 키 입력이 아무 데도 가지 않는다.
        var hadFocus = host is not null && (problem is null ? ProblemPanel.IsKeyboardFocusWithin : ((IKeyboardInputSink)host).HasFocusWithin());
        ProblemReason.Text = problem is { } error ? Reason(error) : "";
        ProblemReason.Visibility = ProblemReason.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ProblemPath.Text = _workspace.ActiveGroup.ActiveTab.Path;
        ProblemPanel.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;

        // 열지 못한 탭의 경로가 바뀌어도(그 폴더의 이름이 바뀜) 탐색이 없어 주소 줄을 맞출 곳이 없다.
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

    // 열지 못한 까닭(셸의 실패 코드)을 보일 문구다. 셸이 까닭 없이 실패를 알렸으면 비운다. 제목이 이미 열 수 없다고 말한다.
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

    // 모델은 속성·목록 단위 알림을 내지 않으므로 변경 알림마다 화면 전체를 모델에 맞춘다.
    private void Refresh() => HoldTrim(RefreshCore);

    // 뷰 해제는 갱신·폴더 변경 따라가기가 모두 끝난 뒤에 한다. 둘 안의 셸 호출(트리 선택, 셸 조회, 따라가는 탐색)도 메시지를 돌려 예약한 해제가 그 안에서 돌 수 있다.
    // 갱신 중이면 뷰를 지우는 동안 끼어든 갱신이 보이는 탭을 바꾸고 바깥 갱신이 정한 탭·뷰·트리 선택으로 되돌린다.
    // 따라가기 중이면 따라가기를 맡긴 뷰가 없어져 이력이 지워진 곳에 남는다.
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
        // 목록을 맞추는 동안의 선택 변경은 사용자의 선택이 아니다.
        _isRefreshing = true;
        try
        {
            // 줄에서 빠진 칸이 포커스를 잃는 일은 그룹 줄까지 오지 않는다. 고치던 그룹이 없어졌으면 빠지기 전에 편집을 끝낸다.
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

        // 그룹 간 이동은 닫기가 아니므로, 뷰를 해제할지는 작업 공간의 전체 탭과 비교해 정한다.
        var open = _workspace.Groups.SelectMany(group => group.Tabs).ToHashSet();

        // 뷰가 없는 탭도 닫으면 지운다. 뷰를 지우는 동안 메시지가 돌아 새 탭이 열릴 수 있어 지울 탭을 먼저 정한다.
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

        // 뷰는 탭을 처음 열 때만 만든다. 그룹·탭이 많아도 열지 않은 탭은 자원을 쓰지 않는다.
        // 상한을 넘으면 오래 보지 않은 탭의 뷰를 해제한다. 그 탭을 다시 보면 이력의 지금 위치로 다시 연다.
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

            // 입력하던 경로와 검색어는 앞서 보이던 탭의 것이다. 창이 비활성인 동안 탭이 바뀌면 칸이 포커스를 잃는 일로는 입력이 끝나지 않는다.
            EndInputs();

            // 창을 떠날 때 탐색 창에 있던 포커스도 앞서 보이던 탭에서의 것이다. 떠나 있는 동안 탭이 바뀌었으면 돌아와서 뷰로 간다.
            _wasTreeFocused = false;
            ShowAddress();
            ShowSearch();
            Tree.Show(active, current.Place, current.IsGoingTo);

            // 줄에서 고른 것이면 포커스를 줄에 둔다. 화살표 키로 줄 안을 옮겨 다닐 수 있어야 하고, 포인터로 고른 항목의 포커스는 버튼을 놓을 때 옮긴다.
            // 줄 밖에서 바꾼 것(단축키·메뉴)은 포커스가 줄에 있었더라도 옮긴다. 그대로 두면 포커스가 선택되지 않은 항목에 남는다.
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

    // 보이는 탭과 끌기를 시작한 탭은 두고 그 밖의 오래된 뷰를 해제한다. 끌기를 시작한 뷰가 끌기·놓기 도중에 없어지면 안 된다.
    // 뷰를 지우는 동안 메시지가 돌아 탭이 바뀌거나 보인 순서가 바뀔 수 있어, 해제할 때마다 지금 상태에서 다음 후보를 고른다.
    // 셸 알림을 처리하는 중인 뷰는 지우지 않는다. 지우면 처리 중인 알림이 닿은 곳을 이력에 적지 못해, 그 탭을 다시 열 때 앞 위치로 돌아간다.
    private void TrimViews()
    {
        var released = false;
        while (!_isClosed && _trimHolds == 0 && _hosts.Count > MaxViews
            && _shown.Find(tab => tab != _workspace.ActiveGroup.ActiveTab && tab != _dragSource && _hosts.GetValueOrDefault(tab)?.IsNotifying != true) is { } oldest)
        {
            ReleaseHost(oldest);
            released = true;
        }

        // 해제하며 이력이 따라가던 곳을 적으면 지워진 곳의 아이콘을 비운다.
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

        var host = new ExplorerHost(() => tab.Path, trail, _dark, tab.View, tab.Sort) { HasQueuedChanges = () => _shellChangeQueue.Count > 0 };
        host.Navigated += (path, title) =>
        {
            // 알림이 메시지 처리로 넘어오는 사이에 탭이 닫혔을 수 있다. 그룹을 지우면 탭이 먼저 빠지고 뷰는 하나씩 지워져, 아직 지우지 않은 뷰의 알림도 온다.
            if (!_workspace.Contains(tab))
            {
                return;
            }

            // 경로 문자열이 없는 위치는 모델에 적지 않는다. 적어도 다음 실행에서 그 탭을 다시 열 수 없다.
            if (path is not null)
            {
                _workspace.UpdateTabLocation(tab, path, title);
            }

            // 세션에서 되살린 탭의 첫 탐색처럼 모델이 달라지지 않는 탐색에는 변경 알림이 없다. 아이콘은 여기서 맞춘다.
            UpdateTabEntries();

            FollowTree(tab, host);
            if (tab == _workspace.ActiveGroup.ActiveTab)
            {
                ShowAddress();
                UpdateTravelButtons();

                // 검색어를 넣는 중이면 그 글자를 둔다. 앞서 시킨 탐색이 입력하는 동안 끝날 수 있다.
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
            // 떠난다고 들은 탐색 창이 떠나지 않은 것을 알게 한다. 트리에서 고른 곳으로 가지 못했으면 선택이 그 항목에 남아 있고,
            // 다른 탐색이었으면 떠날 때 받아들인(알려지지 않았던) 선택이 남아 있다. 보이지 않는 탭이면 그 탭에서 고른 이동만 끝낸다.
            FollowTree(tab, host);
        };
        // 탭 경로는 here와 새 탭 모두 ShellPath.TabPathOf로 정한다. here는 탭 경로가 있고 옮길 수 있을 때만 이 탭을 옮기고,
        // 아니면 새 탭으로 넘겨 열지 못한 것과 함께 알린다. 셸이 메시지를 돌리는 사이 보이는 탭이 바뀌었으면 이 탭도 옮기지 않는다.
        // 새 탭은 시작한 그룹에 더한다. 셸을 부르는 사이 그룹이 바뀔 수 있다.
        // 탭 경로를 정하는 사이 이 탭에 다른 이동이 시켜졌으면 그것이 뒤에 받은 입력이라 이 탭은 옮기지 않고 here도 새 탭으로 연다.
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

    // 폴더들을 보이는 그룹의 새 탭으로 열고, 열지 못한 것의 이름을 돌려준다. 갈 곳(Target)을 찾지 못했거나 경로 문자열이 없는 위치는 탭으로 둘 수 없다.
    private IReadOnlyList<string> OpenTabs(IReadOnlyList<(string Name, byte[]? Target)> folders) =>
        AddFolderTabs([.. folders.Select(folder => (folder.Name, folder.Target is null ? null : ShellPath.PathOf(folder.Target)))], _workspace.ActiveGroup);

    // 경로가 없는 것은 열지 못한 것으로 돌려준다. 그룹이 그새 지워졌으면 아무것도 더하지 않는다.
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

        // 누른 탭 위에서 놓았을 때만 닫는다. 놓은 자리만 보면 누른 채 옮겨 간 다른 탭이 닫힌다.
        var pressed = _middlePressedTab;
        _middlePressedTab = null;
        if (pressed is not null && pressed == TabAt(e.OriginalSource))
        {
            _workspace.CloseTab(pressed);
        }
    }

    private FolderTab? TabAt(object source) => ItemAt<TabEntry>(TabList, source)?.Tab;

    // 요소의 데이터 컨텍스트로 찾으면 안 된다. 닫기 버튼의 글리프처럼 자기 내용을 데이터 컨텍스트로 갖는 요소가 있다.
    private static T? ItemAt<T>(ListBox strip, object source)
        where T : class =>
        source is DependencyObject element && ItemsControl.ContainerFromElement(strip, element) is ListBoxItem { Content: T item }
            ? item
            : null;

    // 탭 줄 밖에서 놓은 가운데 버튼은 여기로 오지 않는다. 누른 탭을 남겨 두면 나중에 밖에서 누르고 그 탭에서 놓을 때 닫힌다.
    private void OnTabMouseLeave(object sender, MouseEventArgs e) => _middlePressedTab = null;
}
