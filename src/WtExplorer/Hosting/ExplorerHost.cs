using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

internal sealed class ExplorerHost : HwndHost
{
    private static readonly int[] ShiftKeys = [Native.VK_SHIFT, Native.VK_LSHIFT, Native.VK_RSHIFT];

    // 첫 탐색 때 읽는다. 뷰를 만든 뒤 첫 탐색 전에 그 폴더의 이름이 바뀌면 창이 탭의 경로를 고친다.
    private readonly Func<string> _initialPath;
    private readonly Sink _sink;

    // 이력·검색 목록·아이콘은 탭의 것이다. 뷰를 해제해도 남는다.
    private readonly TabTrail _trail;

    // 이번 시도에서 이력의 지금 위치로 가 보았다(다시 만든 뷰). 그 뒤의 첫 탐색은 탭 경로로 한다. 사용자가 다시 시도하면 지운다.
    private bool _isResumeTried;

    // 이력의 위치로 시킨 탐색이다. 셸이 그 탐색의 실패를 알리면 탭 경로로 한 번 연다. 다른 탐색의 결과는 이 판정을 바꾸지 않는다.
    private NavigationLog<byte[]>.Navigation? _resume;

    // 이력의 위치로 가는 탐색을 시키는 중이다. 셸이 호출 안에서 실패 알림을 처리하면 그 처리는 열지 않고 시킨 쪽이 연다(둘이 열면 탐색이 겹친다).
    private bool _isResumeStarting;
    private byte[]? _location;

    // 시킨 탐색과 셸이 시작한 탐색이다. 셸 알림이 어느 탐색의 것인지 가리고, 가장 뒤의 것이 가는 곳이다.
    private readonly NavigationLog<byte[]> _log = new(Native.ILIsEqual);

    private byte[]? Pending => _log.Pending;

    // 셸이 앞 탐색 때문에 받지 않아(ERROR_BUSY) 다시 시킬 따라가기(기록의 Retry)를 그만 시킬 때다(Environment.TickCount64).
    private long _retryUntil;

    // 셸이 받은 가장 뒤의 따라가기와 그것을 시킬 때 이미 있던 상자, 그 뒤 닫으려 했는데 아직 닫히지 않은 상자다. 그 따라가기가 띄운 오류 상자만 닫는다(CloseFollowBoxes).
    private NavigationLog<byte[]>.Navigation? _takenFollow;

    // 마지막으로 시킨 따라가기다(다시 시킬 곳을 바꾸면 바꾼 항목).
    private NavigationLog<byte[]>.Navigation? _follow;

    // 해제를 시작하며 이력에 넘긴 곳(Location)과, 그때 가장 뒤였던 그곳으로 가는 따라가기다. 그 뒤 들어온 밀려난 완료와 그 따라가기의 완료는 적지 않는다.
    // 밀려난 완료는 넘긴 곳보다 앞 탐색의 것이고, 따라가기의 완료를 적으면 그사이 뷰 없는 탭으로 따라가 고쳐 적은 이력(넘긴 곳의 이름 바뀜·지워짐)을 옛 위치로 덮는다.
    // 해제 중인 뷰는 창의 판정을 받지 않아 그 완료를 옮겨 적지 못한다. 셸이 알리는 위치는 시킨 배열과 바이트가 다를 수 있어 기록의 항목으로 가리고,
    // 짝은 위치 비교로 찾은 것만 본다(시작 알림 없이 다른 곳의 완료가 오면 그 앞 항목이 짝이 됨).
    // 다른 탐색(다른 곳을 따라가는 이름 바뀜, 사용자 탐색)이 가장 뒤였거나 셸이 다른 곳으로 바꿔 갔으면(해제 중 포함) 그 완료는 넘긴 곳 뒤에 적는다.
    private (NavigationLog<byte[]>.Navigation Follow, byte[] Location)? _handedOver;

    // 이력의 뒤로·앞으로(다시 열기의 이력 위치 포함)를 시킨 탐색이다. 그 탐색이 가는 중에 다른 탐색이 끝나도 그 이동을 버리지 않는다.
    private NavigationLog<byte[]>.Navigation? _travel;
    private HashSet<IntPtr> _knownBoxes = [];
    private readonly HashSet<IntPtr> _closingBoxes = [];

    // 새 상자마다 닫을 수 있는지 작업 스레드에서 가리는 일이다(결과는 닫을 단추 창, 닫을 수 없으면 0). 끝난 것은 다음 차례에 받는다.
    private readonly Dictionary<IntPtr, Task<IntPtr>> _boxChecks = [];

    // 이름 바뀜·지워짐의 판정과, 받을 때 아직 끝날 수 있던 탐색 중 그 판정이 옮기는 것이다(Note). 그 탐색이 뒤에 끝나면 셸은 옛 위치를 알려, 그 판정으로 옮긴 위치로 적는다(MovedWhileGoing).
    private readonly List<(TrailMove Move, List<NavigationLog<byte[]>.Navigation> Going)> _movesWhileGoing = [];

    // 옮긴 위치로 적은 가장 뒤 탐색의 완료의 그 위치다. 알림 처리를 모두 마친 뒤 그리로 간다(BrowseMoved).
    private byte[]? _movedLocation;

    // 다른 곳으로 가는 중에 닿은 곳을 옮긴 판정이다. 가는 탐색이 모두 끝나 뷰가 닿은 곳에 남으면 그 판정으로 한 번 따라간다(FollowLeftBehind).
    private readonly List<TrailMove> _unfollowed = [];

    // 가장 뒤 탐색의 실패를 알린 수다. 거절의 실패 알림을 미루는 사이 다른 실패를 알렸으면 겹친 실패라 다시 알리지 않는다.
    private long _failuresNotified;

    // 다시 시키는 루프가 돈다. 루프는 하나다.
    private bool _isRetrying;

    // 앱이 시킨 탐색 입력(Browse, 위로 가기)의 차례다. 셸에 시키기 전 메시지가 도는 사이(떠남 알림, 뷰 조회) 뒤 입력이 끼었는지 본다.
    private int _requests;

    // 그 가운데 앱이 받은 입력으로 시킨 탐색(저절로 시키는 따라가기·여는 탐색·이력 위치 탐색을 뺌)의 차례다.
    // 셸 조회 뒤에 시킬 입력(트리 고르기, 검색)은 그 사이 다른 입력이 시켜졌으면 시키지 않는다. 저절로 시킨 탐색에는 물러나지 않는다.
    private int _inputs;

    // 이 뷰의 브라우저에 탐색을 시키는 호출 안이다. 셸이 그 안에서 메시지를 돌려도 다시 시키기는 다음 차례로 미룬다.
    private bool _isSending;

    // 셸이 그 호출 안에서 알림을 보내는 호출(호출 안에서 알림이 오는 탐색, HandlesNoticesInCall)이 진행 중인 수다.
    private int _noticeCalls;

    private readonly Queue<(Action Handle, string Where)> _deferred = new();

    // 창이 이름 바뀜 처리를 위해 이 뷰의 알림을 미루는 중이다(TryHold).
    private bool _isHeld;

    // 첫 탐색(Open)의 이력 위치를 확인하거나 경로를 푸는 중이다.
    private bool _isResolving;

    // 받은 열기 요청(다시 시도, 바뀐 탭 경로 등)을 아직 셸에 시키거나 안내로 끝내지 않았다. 경로를 푸는 중에 받은 요청도 여기 남아,
    // 끝내 실패로 뺀 앞 탐색의 결과를 기다리거나 그 사이 다른 탐색이 가는 중이어서 열지 않았으면 그것이 끝난 뒤 연다(열지 못한 안내가 떠 있어도).
    private bool _isOpenDeferred;

    // 조회를 시작한 열기(Open)의 차례다. 탐색 호출이 메시지를 돌리는 사이 다시 시도를 또 받으면 뒤 열기가 조회를 시작한다.
    // 앞 열기는 돌아온 뒤 탭 경로로 열거나 까닭을 적지 않고 뒤 열기에 맡긴다. 그대로 열면 뒤 열기의 결과가 버려진다.
    // 뒤 열기가 시키지 않고 가는 탐색(앞 열기의 것일 수 있음)에 맡기고 끝나면 차례를 돌려 앞 열기가 이어 맡는다.
    private int _openTurn;

    // 탭 경로로 시킨 첫 탐색(_opening)의 열기 차례다. 그 실패 알림은 뒤 열기가 차례를 받은 뒤에 올 수 있어 알린 때의 차례로는 가리지 못한다.
    private int _openingTurn;

    // 뷰가 끝나면 첫 탐색의 셸 조회 기다림을 그만둔다. 조회는 같은 위치·경로의 다른 뷰와 함께 쓰여, 응답 없는 위치에서
    // 해제했다 다시 열기를 거듭하면 끝난 뷰가 조회가 끝날 때까지 쌓인다.
    private readonly CancellationTokenSource _closing = new();

    // 첫 탐색(Open)이 마지막으로 푼 탭의 경로다. 푸는 동안 창이 이 탭의 경로를 고치면 비운다(NotePathMoved).
    // 이름이 돌아오면(A → B → A) 경로 글자는 같아도 푼 결과는 폴더가 없던 때의 상위일 수 있다.
    private string? _openedPath;

    // 창이 이름 바뀜을 처리하는 동안 풀어 시키지 않은 결과와 그 열기의 시도 횟수다. 처리가 끝나 열 때 그 사이 이 탭의 경로가 고쳐지지 않았으면
    // 다시 풀지 않고 쓴다(느린 경로를 푸는 동안 무관한 폴더 알림이 올 때마다 다시 풀면 첫 열기가 계속 밀림).
    private (string Path, ShellPath.Resolution Resolution, int Attempt)? _heldResolution;

    // 첫 탐색(Open)으로 시켰고 셸의 알림을 기다린다. 다른 탐색을 시키거나 밀려나면 지운다. 셸이 이 탐색의 실패를 알리면 그 까닭을 탭의 것으로 적는다.
    private NavigationLog<byte[]>.Navigation? _opening;
    private FolderSearch? _search;
    private bool _dark;
    private IntPtr _hwnd;
    private IExplorerBrowser? _browser;
    private uint _cookie;
    private bool _isFirstViewFitted;
    private ViewWatch? _watch;
    private int _watchGeneration;

    // 연결을 마지막으로 시도한 뷰다(이을 수 없는 뷰 포함). 같은 COM 객체는 같은 RCW라 참조로 비교한다.
    private object? _watchedView;
    private bool _isEnteringAtEnd;
    private ViewActions _placeActions;
    private ViewStatus? _status;
    private bool _isStatusStale;
    private bool _isStatusQueued;

    private readonly ViewTracker _tracker;

    // 창이 아직 처리하지 않은 이름 바뀜이 있다. 그동안은 옮긴 위치로 가거나 남은 곳을 따라가지 않는다(그 처리가 지금 위치를 옮기거나 판정을 더 적음).
    // 창은 줄을 비운 뒤 모든 뷰의 FollowLeftovers를 부른다.
    public Func<bool> HasQueuedChanges { get; init; } = () => false;

    public ExplorerHost(Func<string> initialPath, TabTrail trail, bool dark, ViewKind view, SortOrder? sort)
    {
        _initialPath = initialPath;
        _trail = trail;
        trail.Attach(this);
        _dark = dark;
        _tracker = new ViewTracker(view, sort);
        _sink = new Sink(this);
    }

    // 탭의 보기 종류와 정렬이다. 뷰 안에서(메뉴, 단축키, 열 머리) 바뀌면 따라 바뀌고 알린다.
    public ViewKind View => _tracker.View;

    public SortOrder? Sort => _tracker.Sort;

    public event Action? ViewChanged;

    // 탐색이 끝날 때마다 경로와 표시 이름을 알린다. 경로 문자열이 없는 위치에서는 경로가 null이다.
    // 검색 결과에서는 검색한 폴더의 것을 알린다. 검색 결과는 경로로 다시 열 수 없고, 탭의 위치는 검색한 폴더다.
    public event Action<string?, string>? Navigated;

    // 검색 결과를 보는 중이면 그 검색어다. Steps와 같은 때에 바뀐다.
    public string? SearchQuery { get; private set; }

    // 지금 위치의 아이콘이다. 탭의 것이라 뷰를 해제했다 다시 만들어도 첫 탐색 전부터 앞 아이콘이 있다.
    public ImageSource? Icon
    {
        get => _trail.Icon;
        private set => _trail.Icon = value;
    }

    // 뿌리 쪽부터 지금 위치까지의 단계다. 첫 탐색을 마치기 전에는 없다.
    public IReadOnlyList<ShellLocation> Steps { get; private set; } = [];

    // 탭의 위치(검색 결과에서는 검색한 폴더)까지의 단계다.
    public IReadOnlyList<ShellLocation> PlaceSteps { get; private set; } = [];

    // 탭의 위치(검색 결과에서는 검색한 폴더)다. 첫 탐색을 마치기 전에는 없다.
    public byte[]? Place => _search?.Origin ?? _location;

    // 뷰가 그 폴더를 보이고 있는지다. 다른 곳으로 가는 중이면 가는 곳으로 답한다. 그 폴더에서 검색한 결과를 보는 중이면 아니다.
    public bool IsAt(byte[] idList) => (Pending ?? (_search is null ? _location : null)) is { } place && Native.ILIsEqual(place, idList);

    public bool IsGoingTo(byte[] idList) => Pending is { } pending && Native.ILIsEqual(pending, idList);

    public bool IsGoing => Pending is not null;

    public int Inputs => _inputs;

    // 다른 곳으로 떠나기 시작했다. Browse로 시킨 탐색은 시키는 때에, 위로 가기는 셸이 받은 때에, 그 밖의 탐색(뷰 안에서 시작한 것,
    // 가는 곳이 빈 뒤 셸이 늦게 시작을 알린 탐색)은 셸이 알리는 때에 알린다. 다시 시킬 따라가기의 갈 곳만 바꾸면 알리지 않는다. 해제를 시작한 뒤에는 알리지 않는다.
    // 인자는 앱이 지금 받은 입력으로 시킨 탐색인지다(_inputs). 저절로 시킨 탐색과 셸이 알린 탐색은 앞서 시작한 것일 수 있어 아니다.
    public event Action<bool>? Leaving;

    // 가장 뒤의 탐색을 시작하지 못했거나 그 탐색이 실패했다(따라가기는 다시 시키기가 끝내 실패한 때). 그 뒤 앞 탐색의 늦은 실패는 다시 알리지 않고,
    // 늦은 완료는 떠남 없이 Navigated로 알린다. 해제를 시작한 뒤에는 알리지 않는다.
    public event Action? Failed;

    // 셸 알림을 처리하는 중이다(알림 처리 안의 셸 호출이 메시지를 돌리는 사이, 미룬 알림이 남은 동안, 그 알림을 호출 뒤로 미루는 셸 탐색 호출 중,
    // 알림 처리처럼 차례대로 하는 일(AsNotice, 검색 되돌리기) 포함).
    public bool IsNotifying { get; private set; }

    // 셸 알림 처리를 미룬 알림까지 마쳤다(IsNotifying이 거짓이 됨). 다른 이벤트처럼 넘겨서 알려 구독자의 실패가 셸 알림의 결과가 되지 않게 한다. 받을 때는 다시 처리 중일 수 있다.
    public event Action? Settled;

    // 탭의 위치를 열지 못했으면 그 까닭(셸의 실패 코드)이다(닿은 곳이 아직 없는 탭). 그동안 창은 뷰 대신 안내를 보인다. 바뀌면 ProblemChanged로 알린다.
    // 다시 여는 동안에도 두고, 열면 지운다.
    public int? Problem { get; private set; }

    public event Action? ProblemChanged;

    // 열지 못한 탭에 포커스를 주려 했다. 뷰 창은 가려져 있어 창이 안내에 준다.
    public event Action? ProblemFocused;

    // 뷰에서 폴더를 새 탭으로 열라고 했다(Ctrl을 누른 채 열기, 가운데 버튼, 메뉴의 「새 탭에서 열기」, 폴더 여럿을 고른 열기). 새 탭으로 열 폴더들을 알린다.
    // 폴더 여럿을 고른 열기면 here가 이 탭이 갈 폴더다. 받은 쪽이 이 탭을 옮긴다(Navigate).
    public event Action<ShellLocation?, IReadOnlyList<ShellLocation>>? Opened;

    public bool CanGoBack => _trail.CanGoBack;

    public bool CanGoForward => _trail.CanGoForward;

    // 아직 닿은 곳이 없을 때 첫 탐색이 가는 이력의 위치다. 다시 만든 뷰가 그 위치를 확인하는 중(다른 탐색이 없음)이거나
    // 그리로 시킨 탐색이 지금 가는 곳일 때만 있다. 탭 경로로 여는 중이거나 다른 탐색이 대신했으면 그 탐색이 닿을 때까지 없다.
    public byte[]? ResumePlace =>
        !_isResumeTried && Pending is null ? _trail.Place
        : _resume is { } resume && _log.IsLatest(resume) ? _trail.Place
        : null;

    // 닿은 곳이나 가는 곳이 있다. 없으면(다시 만들어 첫 탐색 전, 열지 못함) 이름 바뀜·지워짐을 이력이 스스로 따라간다.
    public bool IsPlaced => _location is not null || Pending is not null;

    public bool CanGoUp { get; private set; }

    public bool CanSort { get; private set; }

    // 뷰의 항목 수·선택·보기 모드가 바뀌면 알린다.
    public event Action? StatusChanged;

    // 뷰가 없거나 상태를 읽을 수 없는 뷰이면 null이다.
    // 바뀐 뒤 처음 읽을 때 뷰에서 읽는다. 가려진 탭은 읽는 곳이 없어, 큰 선택의 크기를 알림마다 다시 세지 않는다.
    public ViewStatus? Status
    {
        get
        {
            if (_isStatusStale)
            {
                _isStatusStale = false;
                _status = _watch?.Read();
            }

            return _status;
        }
    }

    public void Show(ViewKind kind) => _watch?.Show(kind);

    // 지금 할 수 있는 편집 명령이다. 붙여넣기는 위치가 받을 수 있는지만 본다. 붙여넣을 것이 있는지는 여기서 모른다.
    public ViewActions Actions => Status is { } status ? status.Actions | _placeActions : ViewActions.None;

    // 삭제를 isShiftDown으로 시키면 휴지통을 거치지 않는다.
    public void Run(ViewActions action, bool isShiftDown)
    {
        if (_watch is not { } watch || !Actions.HasFlag(action))
        {
            return;
        }

        // 이름을 고치는 칸은 뷰 안에 생긴다. 포커스가 틀에 있으면(주소 칸, 방금 닫힌 메뉴) 뷰로 옮겨야 그 칸이 입력을 받는다. Create도 같다.
        if (action is ViewActions.Rename or ViewActions.Create)
        {
            FocusView();
        }

        watch.Run(action, _hwnd, isShiftDown);
    }

    // 셸의 「새로 만들기」 항목을 읽을 메뉴다. 만들 수 없는 위치이면 null이다. 쓰고 나면 닫아야 한다.
    public ShellMenu? OpenNewMenu() =>
        Actions.HasFlag(ViewActions.Create) ? _watch?.OpenMenu(_hwnd) : null;

    // 셸의 「정렬 기준」 항목을 읽을 메뉴다. 정렬할 수 없는 위치이면 null이다. 쓰고 나면 닫아야 한다.
    public ShellMenu? OpenSortMenu() => CanSort ? _watch?.OpenMenu(_hwnd) : null;

    // 그 메뉴에서 고른 항목을 실행한다. 메뉴를 연 뒤 뷰가 바뀌었으면 하지 않는다. 그 메뉴는 앞 뷰의 것이라 앞 폴더에 걸린다.
    public void Run(ShellMenu menu, ShellMenuItem item)
    {
        if (_watch is { } watch && watch.Shows(menu))
        {
            FocusView();
            menu.Invoke(item);
        }
    }

    public void SetDark(bool dark)
    {
        _dark = dark;
        Native.SetDarkMode(_hwnd, dark);
    }

    // 탐색을 시키는 공개 연산(이동, 뒤로·앞으로·위로, 검색)은 시킨 결과를 돌려준다(TravelResult). 이동은 가리키는 폴더를 찾지 못했거나 셸이 받지 않으면 실패다.
    // 가리키는 곳을 푸는 셸 조회가 메시지를 돌리는 사이 다른 입력이 시켜졌으면 그것이 뒤에 받은 입력이라 시키지 않는다.
    public TravelResult Navigate(ShellLocation location)
    {
        var inputs = _inputs;
        var idList = ShellPath.Target(location);
        return inputs != _inputs ? TravelResult.Overtaken : idList is not null ? Browse(idList) : TravelResult.Failed;
    }

    // 뷰의 목록이 키를 받는 중인지. 뷰 안의 이름 편집 칸에 포커스가 있으면 아니다.
    public bool HasListFocus => HasFocusWithinCore() && !IsEditingName;

    public bool IsEditingName => HasFocusWithinCore() && Native.ClassNameOf(Native.GetFocus()) == "Edit";

    // 뒤로·앞으로는 갈 곳이 있어도 앞선 뒤로·앞으로가 끝나지 않았으면 시작하지 않는다(Busy).
    public TravelResult GoBack() => Travel(-1);

    public TravelResult GoForward() => Travel(1);

    // 검색 결과의 위는 검색한 폴더다. 셸에서 검색 결과의 상위는 바탕 화면이다.
    public TravelResult GoUp() => _search is { } search ? Browse(search.Origin) : GoToParent();

    // 앱이 아는 지금 위치의 바로 위로 시킨다. 셸의 상위(SBSP_PARENT)는 셸이 이미 닿은 곳의 상위라, 완료 판정의 위치 비교 중에 받으면 앱이 아는 곳과 다르다.
    // 상위로 가면 셸이 지나온 폴더를 고르는 것은 절대 위치로 시켜도 같다(실행으로 확인). 시작하지 못하면 실패는 알리지 않아, 떠남도 셸이 받은 뒤에 알린다.
    private TravelResult GoToParent()
    {
        if (!CanGoUp || _browser is null || _location is null || ShellPath.Parent(_location) is not { } parent)
        {
            return TravelResult.Unavailable;
        }

        _inputs++;
        var sent = Send(_log.Prepare(parent), hasLeft: false, out _, request: ++_requests);
        if (sent == TravelResult.Started)
        {
            Leaving?.Invoke(true);
        }

        return sent;
    }

    // 검색 칸의 검색어로 찾는다. 빈 검색어면 검색한 폴더로 돌아가고, 지금 검색어와 같으면 그대로 둔다(시작한 것으로 봄).
    // SearchQuery는 닿은 뒤 미뤄 알려 그 사이 앞 위치의 것이라, 시킬지는 이 뷰가 아는 지금 검색으로 가린다.
    public TravelResult Search(string query) =>
        query == (_search?.Query ?? "") ? TravelResult.Started : query.Length == 0 ? LeaveSearch() : SearchFor(query);

    // 지금 폴더와 그 아래에서 찾는다. 검색 결과에서 다시 찾으면 범위는 처음 검색한 폴더다.
    private TravelResult SearchFor(string query)
    {
        if ((_search?.Origin ?? _location) is not { } origin)
        {
            return TravelResult.Failed;
        }

        // 검색 폴더를 만들고 견주는 셸 호출이 메시지를 돌리는 사이 다른 입력이 시켜졌으면 그것이 뒤에 받은 입력이라 찾지 않는다.
        var inputs = _inputs;

        // 셸은 검색 폴더를 표시 이름으로만 가린다. 이름이 같은 다른 폴더에서 한 같은 검색어의 검색은 번호로 이름을 갈라야
        // 다시 닿았을 때 어느 폴더의 검색인지 알 수 있다.
        var folder = Native.NameOf(origin, Native.SIGDN_NORMALDISPLAY);
        for (var number = 1; ; number++)
        {
            var name = $"{query} - {folder}의 검색 결과" + (number > 1 ? $" ({number})" : "");
            if (ShellSearch.Folder(origin, query, name) is not { } results)
            {
                return inputs != _inputs ? TravelResult.Overtaken : TravelResult.Failed;
            }

            // 같은 폴더의 같은 검색이면 새로 만든 것으로 바꾼다. 앞서 만든 것은 「오늘」 같은 상대 날짜가 그때의 시각으로 풀려 있다.
            // 검색한 폴더를 견주는 비교도 메시지를 돌려, 그 사이 다른 검색이 그 이름을 바꾸거나 비웠으면 같은 번호로 다시 찾는다.
            // 그대로 적으면 같은 이름이 둘 남거나 빈 이름을 두고 번호를 받는다. 다시 찾은 뒤 적기까지는 메시지를 돌리지 않는다.
            var named = _trail.SearchAt(results);
            var isOther = named is not null && !(named.Query == query && Native.ILIsEqual(named.Origin, origin));
            if (named is not null && !ReferenceEquals(_trail.SearchAt(results), named))
            {
                number--;
                continue;
            }

            if (isOther)
            {
                continue;
            }

            if (inputs != _inputs)
            {
                return TravelResult.Overtaken;
            }

            // 탐색이 Browse 안에서 끝날 수도 있어 먼저 적는다. 시작하지 못했으면(다른 탐색이 대신함 포함) 되돌린다. 남기면 다음 검색이 그 이름을 피해 번호를 받는다.
            var search = new FolderSearch(query, origin, results);
            _trail.AddSearch(this, search, named);
            var sent = Browse(results);
            if (sent != TravelResult.Started)
            {
                _trail.RevertSearch(this, search, named);
                AsNotice(() => _trail.PruneSearches(this, MayArrive));
            }

            return sent;
        }
    }

    private TravelResult LeaveSearch() => _search is { } search ? Browse(search.Origin) : TravelResult.Failed;

    public void Reload() => CurrentView()?.Refresh();

    private IShellView? CurrentView()
    {
        var iid = typeof(IShellView).GUID;
        return _browser is not null && _browser.GetCurrentView(ref iid, out var view) == 0 ? (IShellView)view! : null;
    }

    private TravelResult Travel(int step)
    {
        if (!_trail.TryTarget(this, step, out var location))
        {
            return (step < 0 ? CanGoBack : CanGoForward) ? TravelResult.Busy : TravelResult.Unavailable;
        }

        var sent = Browse(location, isOpening: false, out _, travels: true);
        AbandonTravel();
        return sent;
    }

    private bool IsTraveling => _travel is { } travel && _log.Remains(travel);

    private bool MayArrive(byte[] location) => _log.MayArrive(going => TrailCompare.Same(going, location));

    // 뒤로·앞으로 예약은 그것을 시킨 탐색의 것이라 그 탐색이 끝났을 때만 버린다.
    private void AbandonTravel()
    {
        if (!IsTraveling)
        {
            _trail.Abandon(this);
        }
    }

    // 폴더의 이름이 바뀌었거나 지워졌다(move). 보던 곳이 그 폴더나 그 아래이면 새 위치로 가고,
    // 지워졌으면 탐색기처럼 남아 있는 가장 가까운 상위로 간다. 지나온 위치는 창이 이력에서 먼저 고쳐 적는다(TabTrail.Follow).
    public void Follow(TrailMove move)
    {
        var to = move.To;

        // 열지 못한 탭(다시 푸는 중 포함)은 뷰가 닿은 곳이 없다. 창이 탭의 경로를 먼저 고쳤으면 그 경로로 다시 연다.
        // 다시 연 탐색이 가는 중이거나 끝났는데 그 알림이 아직 처리되지 않았으면 보던 탭처럼 따라간다.
        // 다시 풀기만 하면 옛 경로의 탐색이 먼저 끝나 그 경로를 탭에 다시 적는다.
        if (Problem is not null && !IsPlaced)
        {
            if (_initialPath() != _openedPath)
            {
                Open();
            }

            return;
        }

        // 버린 검색은 뷰도 버리고 닿은 곳을 그 검색한 폴더로 본다(이력과 같음, 뷰는 결과를 그대로 보임). 남기면 검색한 폴더가 다시 생겨 따라가지 않을 때
        // 같은 검색어를 다시 찾지 않거나 결과 폴더를 범위로 찾고, 위로 가기가 결과 폴더의 상위로 간다. 가리는 셸 조회 중 다른 곳에 닿았으면 두지 않는다.
        if (_location is { } here && _search is { } known && move.Unsearched(here, known, isKnown: true) is var origin && !ReferenceEquals(origin, here)
            && ReferenceEquals(_location, here) && ReferenceEquals(_search, known))
        {
            _location = origin;
            _search = null;
        }

        // 가는 중이면 가는 곳으로 판정한다. 앞서 따라간 탐색이 끝나기 전에 다음 변경이 올 수 있다.
        // 판정의 셸 조회(검색 결과 위치, 남은 상위)가 메시지를 돌리는 사이 가는 곳·닿은 곳·다시 시키기가 바뀌면(사용자 입력, 셸이 다시 시킬 곳으로 바로 가 끝남)
        // 구한 곳은 앞 위치의 것이라 지금 위치로 다시 판정한다. 그대로 쓰면 닿은 다른 곳을 새 이름으로 고쳐 적거나, 밀려난 곳으로 가거나 가지 않는다.
        var isNoted = false;
        while ((Pending ?? _location) is { } current)
        {
            // 미루는 때면 닿은 곳의 판정을 한 번 적고, 가는 곳이 없으면 남은 곳 따라가기에 맡긴다. 판정 중에 다른 곳으로 가기 시작하거나 가는 곳이 비어도 같다
            // (그 탐색이 실패하면 뷰는 닿은 곳에 남고, 곧바로 가면 끝내 실패로 뺀 탐색을 덮거나 적은 판정을 따로 따라감).
            if (DefersLeftBehind)
            {
                if (!isNoted)
                {
                    isNoted = true;
                    NoteLeftBehind(move);
                    continue;
                }

                if (Pending is null)
                {
                    return;
                }
            }

            // 뷰가 아는 검색이 있으면 그것으로 가린다. 가는 곳과 검색을 모르는 닿은 곳(완료를 적용하는 중 포함)은 위치 비교로 가린다.
            var basis = _log.Retry;
            var search = Pending is null ? _search : null;
            var place = move.Unsearched(current, search, isKnown: search is not null);
            var destination = to is not null ? move.Moved(place) : move.Remaining(place);
            if (!ReferenceEquals(Pending ?? _location, current) || _log.Retry != basis)
            {
                continue;
            }

            if (destination is null)
            {
                return;
            }

            // 뷰는 이름이 바뀌거나 지워진 폴더를 옛 PIDL로 계속 보인다. 따라가는 탐색이 시작하지 못하거나 끝나기 전에 다음 변경(이어진 이름 바꿈, 남은 상위의 이름 바꿈)이 와도
            // 따라간 곳으로 판정하도록 먼저 고쳐 적는다(옛 위치로 판정하면 지워진 폴더의 새 경로로 감). 가는 중이면 따라가는 탐색이 가는 곳이 된다.
            if (Pending is null)
            {
                _location = destination;
                _search = null;
            }

            // 다시 시키기를 기다리는 중이면 다시 시킬 곳만 바꾼다(떠남은 처음 시킬 때 알렸다).
            if (basis is not null && _log.Redirect(basis, destination) is { } redirected)
            {
                _follow = redirected;
                KeepRetrying(resetsDeadline: true);
                return;
            }

            Browse(destination, isOpening: false, out _, isFollow: true);
            return;
        }
    }

    // 닿은 곳의 따라가기를 미루는 때다. 가는 탐색이나 끝내 실패로 뺀 탐색의 결과가 남았으면 뷰가 닿은 곳에 남을지 아직 모른다(먼저 시키면 늦게 성공한 그 탐색을 덮음).
    // 적어 둔 판정이 있으면 _location은 그 판정 전 위치라, 뒤 판정도 적어 두고 차례로 따라간다.
    private bool DefersLeftBehind => Pending is not null || _log.AwaitsGivenUp || _unfollowed.Count > 0;

    // 닿은 곳(뷰가 보이는 곳)이 옮겨지면 판정을 적어 둔다(FollowLeftBehind).
    // 닿은 곳은 앞서 적은 판정으로 옮긴 뒤 본다(이어진 이름 바꿈 A → B → C의 뒤 판정은 옛 위치 A로는 옮기지 않음).
    private void NoteLeftBehind(TrailMove move)
    {
        if (_location is not { } here)
        {
            return;
        }

        var search = _search;
        foreach (var earlier in _unfollowed.ToList())
        {
            var earlierPlace = earlier.Unsearched(here, search, isKnown: search is not null);
            here = earlier.Moved(earlierPlace) ?? earlier.Remaining(earlierPlace) ?? earlierPlace;
            search = null;
        }

        if (move.IsAffected(move.Unsearched(here, search, isKnown: search is not null)))
        {
            _unfollowed.Add(move);
        }
    }

    // 창이 이름 바뀜 줄을 비운 뒤(뷰의 알림 처리가 끝날 때 포함) 모든 뷰에서 부른다. 줄이 남아 건너뛴 뷰는 그 줄을 처리한 뒤 다시 본다.
    public void FollowLeftovers()
    {
        // 처리 중 미룬 첫 탐색을 연다. 열지 못하면(그사이 다른 곳으로 감) 풀어 둔 결과는 버린다. 나중 열기가 쓰면 그 사이 바뀐 디스크를 보지 못한다.
        if (!HasQueuedChanges())
        {
            ReopenIfBlank();
            _heldResolution = null;
        }

        BrowseMoved();
        FollowLeftBehind();
        Reannounce();
    }

    // 이력이 고쳐 적은 지금 위치의 완료 알림을 버렸는데 그것을 대신할 닿음이 없었다(따라가기가 시작하지 못하거나 실패함, 이력과 뷰가 따라갈지를 다르게 판정함,
    // 지워진 검색 폴더가 다시 생겨 뷰는 그대로 둠). 가는 탐색·남은 곳 따라가기가 모두 끝난 뒤 이력의 지금 위치를 알린다. 남기면 주소 단계·아이콘이 앞 위치에 남는다.
    private void Reannounce()
    {
        // 닿은 곳이 없는 뷰(여는 중, 열지 못함)는 여는 탐색의 완료가 알린다. 닿은 곳을 적으면 그 열기가 이미 닿은 것으로 보고 끝난다.
        if (IsNotifying || HasQueuedChanges() || DefersLeftBehind || _location is null || _closing.IsCancellationRequested)
        {
            return;
        }

        // 이력의 지금 위치가 지워졌는데 따라가는 탐색이 닿지 못하고 끝났으면 남은 상위(해제 때 넘길 곳)에 닿은 것으로 적고 알린다. 그대로 알리면 탭 경로가 지워진 곳이 된다.
        // 뷰가 가는 곳만 지워졌으면 이력은 넘길 곳을 두지 않아 지금 위치(뷰가 보이는 앞 폴더)를 그대로 둔다.
        // 적으며 잘린 앞으로 가기 칸에만 있던 검색은 뺀다. 남기면 다음 검색이 닿기 전에 그 이름을 차지한다.
        if (_trail.HandOver(this, out var handed) is { } remaining)
        {
            _location = remaining;
            _search = null;
            AsNotice(() => _trail.PruneSearches(this, MayArrive));
            Announce(remaining, null, handed, completes: false);
            return;
        }

        // 뷰는 고쳐 적은 폴더를 옛 PIDL로 보인다(지워진 폴더도 같음). 닿은 곳도 알린 위치로 적어 트리·위로 가기·검색이 그곳을 기준으로 한다(이력과 뷰의 판정이 갈렸을 때 포함).
        if (_trail.TakeRewritten(this, out var version) is { } location)
        {
            _location = location;
            _search = null;
            Announce(location, null, version, completes: false);
        }
    }

    // 닿은 곳(location, 그곳의 검색 search)의 주소 단계·검색어·탭 경로·아이콘을 알린다. version은 이력의 지금 위치를 적은 차례다. completes는 탐색이 끝나 알리는 것이다.
    private void Announce(byte[] location, FolderSearch? search, int version, bool completes)
    {
        var place = search?.Origin ?? location;
        var path = ShellPath.PathOf(place);
        var title = Native.NameOf(place, Native.SIGDN_NORMALDISPLAY) ?? path ?? "";

        // 구독자의 실패는 셸 알림의 경계가 아니라 창의 메시지 처리에서 나도록 넘겨 알린다.
        // 아이콘을 구하다 실패해도 경로·제목의 알림은 나가야 한다. 그때는 아이콘이 없는 것으로 알린다.
        ImageSource? icon = null;
        try
        {
            icon = ShellIcons.Of(location);
        }
        finally
        {
            Dispatcher.BeginInvoke(() =>
            {
                // 닿은 곳이 생겼으니 어느 탐색의 완료든(밀려난 앞 탐색 포함) 첫 탐색의 까닭을 적을 일이 없다.
                if (completes)
                {
                    _opening = null;
                    SetProblem(null);
                }

                // 주소 단계·검색어·탭 경로·아이콘은 그 뒤로 이력의 지금 위치가 그대로일 때만 알린다. 미룬 사이(셸 조회·알림 처리 중에도 메시지가 돎)
                // 이름 바뀜·지워짐을 따라갔거나 다음 탐색이 닿았거나 새 뷰가 이력을 이어받았으면 옛 위치로 되돌린다. 단계를 구하는 셸 조회 뒤에 다시 본다.
                if (!_trail.IsLatest(version))
                {
                    return;
                }

                var steps = ShellPath.Steps(location);
                var placeSteps = search is null ? steps : ShellPath.Steps(search.Origin);
                if (!_trail.IsLatest(version))
                {
                    return;
                }

                Steps = steps;
                PlaceSteps = placeSteps;
                SearchQuery = search?.Query;

                // 경로를 정하지 못한 위치는 탭에 적지 않아 탭 이름이 앞 위치의 것으로 남는다. 아이콘도 앞 위치의 것을 둔다.
                if (path is not null)
                {
                    Icon = icon;
                }

                Navigated?.Invoke(path, title);
            });
        }
    }

    // 가는 탐색이 모두 끝났는데(끝내 실패로 뺀 탐색의 결과도 옴) 뷰가 닿은 곳에 남았고 그곳이 그사이 옮겨졌으면 적은 판정을 차례로 적용한 마지막 위치로 한 번 간다.
    // 판정마다 따라가면 이미 없어진 중간 위치로 보내 셸이 오류 상자를 띄우고, 그 탐색이 곧바로 거절되면 다음 판정을 옛 위치로 본다.
    // 알림 처리 차례에 넣어 셸 조회 중 온 이름 바뀜은 창의 줄에 남긴다. 조회 뒤 줄이 남았거나 가는 곳·닿은 곳이 바뀌었으면 판정을 그대로 두고 그쪽에 맡긴다
    // (줄을 처리하면 판정을 더 적고 다시 봄, 다른 곳으로 가면 그 결과 뒤 다시 봄). 간 뒤에는 실패해도 되풀이하지 않는다.
    private void FollowLeftBehind()
    {
        if (IsNotifying || HasQueuedChanges() || _unfollowed.Count == 0 || Pending is not null || _log.AwaitsGivenUp || _closing.IsCancellationRequested
            || _location is not { } here)
        {
            return;
        }

        var moves = _unfollowed.ToList();
        AsNotice(() =>
        {
            // 새 위치를 풀지 못한 판정이 있으면(없는 것이 아닌 실패) Follow처럼 따라가지 않는다. 옛 위치로 시키면 셸이 상자를 띄운다.
            byte[]? place = here;
            var search = _search;
            foreach (var move in moves)
            {
                var moved = move.Unsearched(place, search, isKnown: search is not null);
                place = move.Moved(moved) ?? move.Remaining(moved);
                search = null;
                if (place is null)
                {
                    break;
                }
            }

            if (HasQueuedChanges() || Pending is not null || _log.AwaitsGivenUp || !ReferenceEquals(_location, here) || _closing.IsCancellationRequested)
            {
                return;
            }

            _unfollowed.Clear();
            if (place is null)
            {
                return;
            }

            // 따라가는 탐색이 시작하지 못해도 다음 변경을 따라간 곳으로 판정하게 고쳐 적는다(Follow와 같음).
            _location = place;
            _search = null;
            Browse(place, isOpening: false, out _, isFollow: true);
        });
    }

    // 이력을 고치기 전에 판정을 받는다. 판정이 옮기는 곳으로 가던 탐색만 적는다(결과가 오지 않는 무관한 탐색이 판정을 붙잡지 않게). 가던 탐색의 위치는
    // 앞서 적은 판정으로 옮긴 뒤 본다(이어진 이름 바꿈 A → B → C의 뒤 판정은 옛 위치 A로는 옮기지 않음).
    public void Note(TrailMove move)
    {
        PruneMoves();
        var going = _log.Unended().FindAll(navigation => move.IsAffected(move.Unsearched(MovedWhileGoing(navigation, navigation.Location), null, isKnown: false)));
        if (going.Count > 0)
        {
            _movesWhileGoing.Add((move, going));
        }
    }

    // 이름 바뀜·지워짐을 받을 때 가던 탐색(ended, 셸이 바꿔 간 항목 포함)이 끝났으면 적어 둔 판정을 차례로 적용한 위치다. 버린 검색의 결과는 이력·뷰처럼
    // 검색한 폴더로 본다(Unsearched). 판정 목록은 복사해 돈다(셸 조회가 메시지를 돌림).
    private byte[] MovedWhileGoing(NavigationLog<byte[]>.Navigation ended, byte[] location)
    {
        foreach (var (move, going) in _movesWhileGoing.ToList())
        {
            if (going.Exists(navigation => NavigationLog<byte[]>.Represents(ended, navigation)))
            {
                var place = move.Unsearched(location, null, isKnown: false);
                location = move.Moved(place) ?? move.Remaining(place) ?? place;
            }
        }

        return location;
    }

    // 끝날 수 있는 탐색이 남지 않은 판정은 버린다(성공한 완료가 없어도 쌓이지 않게).
    private void PruneMoves()
    {
        var going = _log.Unended();
        _movesWhileGoing.RemoveAll(record => !record.Going.Exists(navigation => going.Exists(entry => NavigationLog<byte[]>.Represents(entry, navigation))));
    }

    // 옮긴 위치로 적은 가장 뒤 탐색의 완료가 있었다. 뷰는 옛 PIDL을 보인다. 그 이름 바뀜의 따라가기는 이 탐색을 옮겨 시켰으나 셸이 받지 않았다(받았으면 이 완료는 가장 뒤가 아님).
    // 알림 처리를 모두 마친 뒤 간다. 처리 중에 시키면 미룬 알림(셸이 시작한 다음 탐색 등)이 가는 곳을 정하기 전이라 그 탐색을 덮는다.
    // 그사이 다른 곳으로 가기 시작했으면 그 결과를 기다린다(닿으면 완료가 버리고, 실패하면 뷰는 옛 PIDL에 남아 다시 봄).
    // 다른 곳에 닿았거나 따라갔으면 그쪽에 맡기고, 닿은 곳이 다시 옮겨졌으면 남은 곳 따라가기가 옮긴 위치에서 이어 간다.
    private void BrowseMoved()
    {
        if (IsNotifying || HasQueuedChanges() || Pending is not null || _log.AwaitsGivenUp || _movedLocation is not { } location)
        {
            return;
        }

        _movedLocation = null;
        if (_unfollowed.Count == 0 && ReferenceEquals(_location, location) && !_closing.IsCancellationRequested)
        {
            Browse(location, isOpening: false, out _, isFollow: true);
        }
    }

    private TravelResult Browse(byte[] location) => Browse(location, isOpening: false, out _);

    // isOpening은 첫 탐색(Open)인지다. 시키기 전에 적는다. 셸은 첫 탐색의 실패 알림을 호출 안에서 보낼 수 있다.
    // isFollow는 이름 바뀜·지워짐을 따라가는 탐색이다. 앞서 따라간 탐색이 끝나기 전이면 셸이 받지 않아 잠시 뒤 다시 시킨다(RetryFollow).
    // travels는 이력의 뒤로·앞으로를 잡아 두고 시키는 탐색이다. resumes는 다시 만든 뷰가 이력의 위치로 시키는 탐색이다(시키기 전에 적어, 호출 안에서 메시지가 돌 때 오는 놓기도 이 탐색으로 알아본다).
    private TravelResult Browse(byte[] location, bool isOpening, out int error, bool isFollow = false, bool travels = false, bool resumes = false) =>
        Browse(location, isOpening, out error, out _, isFollow, travels, resumes);

    // prepared는 이 호출이 적은 탐색이다. 호출 안에서 메시지가 돌면 다른 호출이 _opening·_resume을 바꿀 수 있어, 돌아온 뒤 남은 것이 이 탐색인지 견준다.
    private TravelResult Browse(byte[] location, bool isOpening, out int error, out NavigationLog<byte[]>.Navigation? prepared, bool isFollow = false, bool travels = false, bool resumes = false)
    {
        error = 0;
        prepared = null;
        if (_browser is null)
        {
            return TravelResult.Failed;
        }

        // 가는 곳은 시키기 전에 적고 알린다. 셸의 시작 알림은 호출이 돌아온 뒤에 온다(호출 안에서 알림이 오는 탐색만 호출 안에서 온다).
        // 그때까지 IsAt이 떠나는 폴더로 답하고, 그때 알리면 그 사이에 처리된 입력과 순서가 어긋난다.
        // 떠남을 받은 쪽의 셸 조회가 메시지를 돌리는 사이 들어온 알림은 아직 시키지 않은 이 탐색과 짝짓지 않는다(Prepare).
        // 시작하지 못했으면 기록에서 빼고 알린다. 실패 알림 없이 돌아오면 떠난다고 들은 쪽은 떠나지 않은 것을 모른다.
        var navigation = prepared = _log.Prepare(location);
        _opening = isOpening ? navigation : null;
        _openingTurn = _openTurn;
        if (resumes)
        {
            _resume = navigation;
        }

        if (travels)
        {
            _travel = navigation;
        }

        if (isFollow)
        {
            _follow = navigation;
        }

        // 여는 탐색과 다시 만든 뷰의 이력 위치 탐색은 앞서 받은 입력(탭 열기, 뒤로)에 이어 저절로 시키는 것이라 받은 입력으로 알리지 않는다.
        var isInput = !isFollow && !isOpening && !resumes;
        _inputs += isInput ? 1 : 0;
        var request = ++_requests;
        try
        {
            Leaving?.Invoke(isInput);
        }
        catch
        {
            // 받은 쪽이 실패해도 시키지 않은 탐색이 가는 곳으로 남지 않게 한다.
            _log.Cancel(navigation);
            throw;
        }

        // 떠남을 받은 쪽이 메시지를 돌리는 사이 또 시켰으면 뒤에 받은 그 입력이 이긴다(Yield).
        var sent = request != _requests ? Yield(navigation) : Send(navigation, hasLeft: true, out error, isFollow, request);

        // 첫 탐색이 밀려났으면 대신한 탐색은 첫 탐색이 아니라 그 결과를 탭의 까닭으로 적지 않는다. 그 사이 시킨 다른 첫 탐색의 표시는 두고,
        // 대신한 탐색이 호출 안에서 이미 실패했으면 그 실패의 처리는 이 탐색이 남아 다시 열지 않았으니 여기서 본다.
        if (sent == TravelResult.Overtaken && _opening == navigation)
        {
            _opening = null;
            ReopenIfBlank();
        }

        return sent;
    }

    // 앞 탐색이 끝나지 않아 셸이 받지 않았다.
    private const int ERROR_BUSY = unchecked((int)0x800700AA);

    // 다시 시킬 곳을 정한 때부터 다시 시키는 동안이다(밀리초). 앞서 따라간 탐색은 곧 끝나거나, 가던 곳이 없어졌으면 셸이 상자를 띄우고 닫힐 때까지 끝내지 않는다(CloseFollowBoxes가 닫음).
    private const long RetryLimit = 1000;

    // 뒤에 받은 입력이 끼었다. 이것을 뒤에 시키면 셸이 받아 그것을 덮거나 받지 않아 실패로 알리므로 시키지 않는다.
    // 끼어 시킨 탐색이 그 사이 이미 실패했으면 그 실패는 이 탐색에 밀린 것으로 판정되어 알리지 않았고 다시 열기도 건너뛰었을 수 있다.
    // 가는 탐색이 남지 않으면 실패를 알린다(떠남을 들은 쪽이 떠나지 않은 것을 알고, 끼어든 탐색의 실패를 들어야 했던 쪽도 판정한다. NotifyFailed가 다시 열기도 본다).
    private TravelResult Yield(NavigationLog<byte[]>.Navigation navigation)
    {
        _log.Cancel(navigation);
        if (Pending is null)
        {
            NotifyFailed();

            // 셸 알림 없이 가는 곳이 비었다. 그 사이 끝난 알림 처리는 이 탐색이 가는 중이라 미룬 따라가기를 건너뛰었다.
            Dispatcher.BeginInvoke(FollowLeftovers);
        }

        return TravelResult.Overtaken;
    }

    // 셸에 시키고 그 결과를 적는다. hasLeft는 떠남을 이미 알렸는지다.
    // 시키지 않았거나 거절됐으면 기록에서 뺀다. error는 셸이 돌려준 결과다(시키지 않음을 셸의 결과 코드로 나타내면 셸이 같은 코드로 거절한 것과 갈리지 않음).
    // 호출 안에서 들어온 알림은 호출 결과를 적은 뒤에 처리한다(알림 처리 중에 부른 호출이면 그 처리가 끝난 뒤). 먼저 처리하면 호출 안에서 셸이 시작한 탐색의 결과를
    // 그 호출이 받아질지 모른 채 판정한다. 호출 안에서 알림이 오는 탐색만 그 알림을 호출 안에서 처리한다(그 탐색 자신의 알림이라 호출 뒤 확인이 그 결과를 봄).
    // request는 시킨 입력의 차례다(_requests). 따라가기를 다시 시키는 것은 입력이 아니라 없다.
    private TravelResult Send(NavigationLog<byte[]>.Navigation navigation, bool hasLeft, out int error, bool isFollow = false, int? request = null)
    {
        // 거절이 밀려났는지는 Reject가 정한다(Rejection). 다른 탐색 없이 기록에서 빠진 거절은 호출 안에서 알림이 오는 탐색이 호출 안에서 알린 자신의 실패라, 시킨 쪽이 결과 코드로 까닭을 적게 실패로 둔다.
        var rejection = new Rejection();
        var sent = SendCore(navigation, hasLeft, out error, isFollow, rejection, request);
        return sent != TravelResult.Failed ? sent
            : rejection.IsOvertaken ? TravelResult.Overtaken
            : error == ERROR_BUSY ? TravelResult.Busy
            : sent;
    }

    // 거절이 밀려난 것으로 정해졌는지다. Reject가 한 번 정해 시킨 쪽 결과와 탭의 실패 처리가 같이 쓴다.
    private sealed class Rejection
    {
        public bool IsOvertaken { get; set; }
    }

    private TravelResult SendCore(NavigationLog<byte[]>.Navigation navigation, bool hasLeft, out int error, bool isFollow, Rejection rejection, int? request)
    {
        error = 0;
        var target = GCHandle.Alloc(navigation.Location, GCHandleType.Pinned);
        var wasSending = _isSending;
        var defersNotices = false;
        _isSending = true;
        ShellWork.Enter();
        try
        {
            // 뷰가 아직 없으면 셸이 그 탐색의 알림을 호출 안에서 보낸다. 그런 호출 안에서 겹쳐 시킨 탐색(첫 탐색이 끝난 뒤 그 알림 처리 중에 시킴)도
            // 뷰가 생겼어도 셸이 받아 그 알림을 그 호출 안에서 보낸다(실행으로 확인). 뷰를 묻는 사이 탭이 닫혔거나 기록에서 빠졌거나(갈 곳을 바꾼 다시 시키기)
            // 셸이 그리로 갔으면(기록을 그대로 둠) 시키지 않는다.
            // 뒤 입력이 끼었으면 그 사이 탭이 닫혔어도 밀려남으로 돌려준다. 실패로 돌려주면 부른 쪽이 밀려난 입력의 실패를 알린다.
            var noticesInCall = CurrentView() is null || _noticeCalls > 0;
            if (request is not null && request != _requests)
            {
                return Yield(navigation);
            }

            if (_browser is null)
            {
                if (_log.IsUnstarted(navigation))
                {
                    _log.Cancel(navigation);
                }

                return TravelResult.Failed;
            }

            // 시작을 알린 항목은 셸이 이미 그리로 간 것이고, 기록에 없으면 다른 탐색이 대신한 것이다.
            if (!_log.Send(navigation, noticesInCall))
            {
                return _log.Contains(navigation) ? TravelResult.Started : TravelResult.Overtaken;
            }

            var handlesNoticesInCall = _log.HandlesNoticesInCall(navigation);
            var isUndecided = IsNotifying;
            defersNotices = !IsNotifying && !handlesNoticesInCall;
            IsNotifying |= defersNotices;
            var boxes = isFollow ? FindBoxes() : null;
            _noticeCalls += handlesNoticesInCall ? 1 : 0;
            try
            {
                error = _browser.BrowseToIDList(target.AddrOfPinnedObject(), Native.SBSP_ABSOLUTE);
            }
            finally
            {
                _noticeCalls -= handlesNoticesInCall ? 1 : 0;
            }

            if (error == 0)
            {
                if (boxes is not null)
                {
                    _takenFollow = navigation;
                    _knownBoxes = [.. boxes];
                    _closingBoxes.Clear();
                    _boxChecks.Clear();
                }

                _log.Accept(navigation, _log.Arrive());
                return TravelResult.Started;
            }

            return Reject(navigation, error, hasLeft, isFollow, isUndecided, rejection);
        }
        finally
        {
            _isSending = wasSending;
            target.Free();
            try
            {
                if (defersNotices)
                {
                    HandleDeferred();
                }
            }
            finally
            {
                ShellWork.Exit();
            }
        }
    }

    // 시키는 호출이 거절됐다. 호출 안에서 셸이 다른 탐색을 시작했거나 받았거나 겹쳐 시킨 따라가기가 기다리게 됐거나 거절됐으면(기록에서 빠졌어도)
    // 밀려난 것이라 기록에서만 뺀다. 가는 곳은 뒤 탐색의 것이고 실패도 알리지 않는다.
    // 바쁜 따라가기는 셸이 받을 때까지 가는 곳으로 두고 다시 시킨다. 앞서 다시 시키던 따라가기(그 호출 중이라 갈 곳을 바꾸지 못함)는 이 탐색이 대신한다(Wait).
    // 그 밖에는 기록에서 빼고, 호출 안에서 온 알림을 처리한 뒤에도 밀려나지 않았으면 다시 시키던(대신하려던 것 포함) 따라가기는 끝내 실패로,
    // 그 밖의 탐색은 떠남을 알렸으면 실패로 알린다. 그 알림 처리가 앞 탐색의 실패를 가장 뒤의 실패로 알렸으면(이 탐색을 뺀 뒤라) 기록만 바꾼다.
    // isUndecided는 알림 처리 중에 시킨 호출이라 그 안의 알림이 이 처리 뒤로 미뤄진 것이다. 시킨 쪽은 결과를 곧바로 받아야 해 실패로 정하고(밀려났는지 모름),
    // 그 알림 뒤에도 실패로 처리해 시킨 쪽과 판정이 갈리지 않게 한다. 그 밖에는 그 알림을 처리한 뒤 정한 판정을 시킨 쪽 결과에도 쓴다(Rejection).
    // 그 판정 뒤에 처리한 알림(호출 뒤에 들어온 셸의 새 탐색)은 이 거절을 밀어내지 않는다.
    private TravelResult Reject(NavigationLog<byte[]>.Navigation navigation, int error, bool hasLeft, bool isFollow, bool isUndecided, Rejection rejection)
    {
        // 기록에서 빠졌으면 실패는 그 일을 한 알림이 알린다.
        if (_log.IsOvertaken(navigation))
        {
            rejection.IsOvertaken = _log.HasLater(navigation);
            _log.Cancel(navigation);
            return TravelResult.Failed;
        }

        if (isFollow && error == ERROR_BUSY)
        {
            KeepRetrying(resetsDeadline: _log.Wait(navigation));
            return TravelResult.Started;
        }

        var givesUp = isFollow && _log.Retry is not null;
        var notified = _failuresNotified;
        _log.Cancel(navigation);
        AfterNotices(() =>
        {
            // 끝내 실패는 시킨 쪽에 돌려주는 결과가 아니라(따라가기) 그 뒤 기다리게 된 다시 시키기를 지우지 않게 늘 미룬 알림 뒤의 판정을 쓴다.
            var isOvertaken = _log.HasLater(navigation);
            rejection.IsOvertaken = !isUndecided && isOvertaken;
            var notifies = _failuresNotified == notified;
            if (givesUp)
            {
                if (!isOvertaken)
                {
                    GiveUpFollow(navigation, notifies);
                }
            }
            else if (hasLeft && notifies && !rejection.IsOvertaken)
            {
                NotifyFailed();
            }
        });
        return TravelResult.Failed;
    }

    // 다시 시킬 따라가기가 바뀌었으면 그만 시킬 때를 새로 잡는다(다시 시킬 곳을 정한 때부터). 다시 시키는 루프는 하나다.
    private void KeepRetrying(bool resetsDeadline)
    {
        if (resetsDeadline)
        {
            _retryUntil = Environment.TickCount64 + RetryLimit;
        }

        if (!_isRetrying)
        {
            RetryFollow();
        }
    }

    // 알림 처리 중이면 미룬 알림(지금 셸 호출 안에서 온 것 포함)을 처리한 뒤에 한다.
    private void AfterNotices(Action action, [CallerMemberName] string where = "")
    {
        if (IsNotifying)
        {
            _deferred.Enqueue((action, where));
        }
        else
        {
            action();
        }
    }

    // 창의 이름 바뀜 처리를 이 뷰의 알림 처리처럼 차례에 넣는다. 그동안 들어온 이 뷰의 알림은 Release까지 미룬다(이력을 고치는 사이 완료가 끼지 않게).
    // 그동안 시킨 탐색(따라가기, 그 사이 받은 사용자 이동)은 알림 처리 중에 시킨 호출로 다뤄진다. 사용자 이동을 위해 풀면 그 탐색의 호출 안이나
    // 남은 처리 중에 미룬 알림이 끼어 차례가 어긋난다. 창은 그 처리(ShellWork 안) 안에서 부른다.
    // 알림 처리 중이거나 셸이 알림을 호출 안에서 보내는 탐색(첫 탐색 등)을 할 수 있는 뷰는 잡지 않는다. 그 알림을 호출 뒤로 미루면 판정이 달라진다.
    // 뷰 조회가 메시지를 돌릴 수 있어, 조회한 뒤에 알림 처리 상태를 본다.
    public bool TryHold()
    {
        if (CurrentView() is null || IsNotifying || _noticeCalls > 0)
        {
            return false;
        }

        IsNotifying = true;
        _isHeld = true;
        return true;
    }

    // TryHold로 미룬 알림을 들어온 차례대로 처리한다.
    public void Release()
    {
        _isHeld = false;
        HandleDeferred();
    }

    // 알림 처리처럼 차례대로 한다. 셸 비교가 메시지를 돌리는 사이 들어온 이 뷰의 알림은 이 일 뒤로 미룬다(이력·검색 목록을 함께 고치지 않게).
    private void AsNotice(Action action, [CallerMemberName] string where = "")
    {
        if (IsNotifying)
        {
            _deferred.Enqueue((action, where));
            return;
        }

        IsNotifying = true;
        ShellWork.Enter();
        try
        {
            action();
        }
        finally
        {
            try
            {
                HandleDeferred();
            }
            finally
            {
                ShellWork.Exit();
            }
        }
    }

    // 미룬 알림과 일을 들어온 차례대로 처리하고 알림 처리를 마친다. 브라우저를 없앤 뒤에 남은 것은 버린다.
    private void HandleDeferred()
    {
        while (_browser is not null && _deferred.TryDequeue(out var next))
        {
            try
            {
                next.Handle();
            }
            catch (Exception exception)
            {
                ErrorLog.Write(exception, next.Where);
            }
        }

        _deferred.Clear();
        IsNotifying = false;
        // 옮긴 위치로 가기·남은 곳 따라가기는 창이 줄에 남긴 이름 바뀜을 처리한 뒤 창이 부른다(FollowLeftovers). 먼저 가면 이미 다시 바뀐 곳으로 보낸다.
        Dispatcher.BeginInvoke(() => Settled?.Invoke());
    }

    // 가장 뒤의 탐색이 실패했다(셸이 알림, 시키는 호출이 거절됨, 따라가기가 끝내 실패함). 넘겨서 알려 부른 쪽이 이력과 검색 목록을 되돌린 뒤에 받게 한다.
    // 그 사이 뷰를 해제하기 시작했으면 알리지 않는다. isReported는 셸이 알린 실패이고 reported는 그 짝으로 본 탐색이다(없을 수 있음). 첫 탐색이면 그 까닭을 탭의 것으로 적고(결과 코드로 돌아온 실패는 시킨 쪽이 먼저 적음),
    // 이력의 위치로 간 탐색이면 열지 못한 안내가 떠 있어도(다시 시도) 탭 경로로 연다. 그 밖에는 닿은 곳이 없는 탭을 다시 연다.
    // 어느 탐색의 실패인지는 판정한 때 정한다. 넘긴 뒤에는 그 사이 다른 결과로 기록이 바뀌어 있다.
    // 첫 탐색이 끝났는데 다른 탐색의 실패가 가장 뒤이면(밀려난 첫 탐색) 그 까닭은 적지 않고 닿은 곳이 없는 탭을 다시 연다.
    private void NotifyFailed(bool isReported = false, NavigationLog<byte[]>.Navigation? reported = null)
    {
        _failuresNotified++;
        var opening = isReported ? _opening : null;
        var failsOpening = opening is not null && reported is not null && NavigationLog<byte[]>.Represents(reported, opening);
        var endsOpening = failsOpening || opening is not null && !_log.Remains(opening);
        var resume = reported is not null && _resume is { } resuming && NavigationLog<byte[]>.Represents(reported, resuming) ? resuming : null;
        var turn = _openingTurn;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing.IsCancellationRequested)
            {
                return;
            }

            // 그 사이 다른 열기가 조회를 시작했으면 까닭은 그 열기가 적는다.
            if (endsOpening && _opening == opening)
            {
                _opening = null;
                if (failsOpening && turn == _openTurn)
                {
                    SetProblem(FolderLookup.UnknownFailure);
                }
            }

            if (resume is not null && _resume == resume)
            {
                _resume = null;
                if (!_isResumeStarting && _location is null)
                {
                    Open();
                }
            }
            else
            {
                ReopenIfBlank();
            }

            Failed?.Invoke();
        });
    }

    // 결과를 판정한다. 끝내 실패로 뺀 앞 탐색의 결과를 기다리느라 미룬 다시 열기는 그 기다림이 끝나면 한다.
    // 셸이 다른 탐색을 받아 끝난 기다림은 그 탐색이 가는 중이라, 그 탐색의 결과(실패면 NotifyFailed)가 다시 열기를 맡는다.
    private NavigationEnd End(byte[]? location, long arrival, bool isCompleted, out NavigationLog<byte[]>.Navigation? ended, out bool isRequested)
    {
        var awaited = _log.AwaitsGivenUp;
        var end = _log.End(location, arrival, isCompleted, out ended, out isRequested);
        if (awaited && !_log.AwaitsGivenUp)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_closing.IsCancellationRequested)
                {
                    ReopenIfBlank();
                }
            });
        }

        return end;
    }

    // 기록에 다시 시킬 따라가기가 남은 동안 다시 시킨다(셸이 받음, 다른 탐색이 대신함, 그만 시킬 때가 지남, 다른 오류로 거절되어 끝내 실패함까지).
    // 다시 시킬 따라가기는 그 호출 안에서 새 따라가기가 대신할 수 있어 차례마다 기록에서 다시 읽는다. 끝내 실패를 알리는 사이 새 다시 시키기가 생길 수 있어
    // 다음 차례에 끝낸다. 루프 표시는 루프가 끝나는 때 곧바로 내린다(다른 메서드를 기다리면 그 사이 새 다시 시키기가 루프 없이 남음).
    private async void RetryFollow()
    {
        _isRetrying = true;
        try
        {
            while (true)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), _closing.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (_browser is null || _closing.IsCancellationRequested || _log.Retry is not { } retry)
                {
                    return;
                }

                // 이 뷰의 셸 호출 안이거나 알림 처리 중이거나(그 알림이 다시 시키기를 그만두게 할 수 있음) 뒤에 시킬 탐색이 떠남을 알리는 중이면
                // (셸이 받으면 그것이 대신함) 이 차례는 건너뛴다. 창의 이름 바뀜 처리가 알림을 미루는 중이면 상자는 닫는다. 앞 따라가기의 오류 상자가
                // 그 처리 안(셸 조회가 돌리는 메시지)에서 뜨면 닫혀야 처리가 끝난다. 그동안은 다른 셸 작업 중이라 다시 시키지 않는다.
                if (_isSending || IsNotifying && !_isHeld || !_log.IsLatest(retry))
                {
                    continue;
                }

                // 상자를 닫았으면 다음 차례에 다시 시킨다.
                if (CloseFollowBoxes())
                {
                    continue;
                }

                // 다른 뷰·창의 셸 호출·알림 처리·따라가기 판정 안이면 옛 곳을 시키지 않는다(셸이 상자를 또 띄움). 기다린 동안은 그만 시킬 때에 세지 않는다.
                if (ShellWork.IsBusy)
                {
                    _retryUntil = Environment.TickCount64 + RetryLimit;
                    continue;
                }

                if (Environment.TickCount64 >= _retryUntil)
                {
                    GiveUpFollow(retry);
                    continue;
                }

                Send(retry, hasLeft: true, out _, isFollow: true);
            }
        }
        finally
        {
            _isRetrying = false;
        }
    }

    // 앞서 셸이 받은 따라가기가 끝나기 전에 새로 뜬 상자 중 닫을 수 있는 것을 닫는다. 그 탐색의 오류 상자이면 셸은 그것이 닫혀야 그 탐색을 끝내고 다음 탐색을 받는다.
    // 닫으려 한 상자가 실제로 없어지면 그만 시킬 때를 그때부터 다시 잡는다(닫히기를 기다린 동안은 세지 않음. 닫히지 않으면 닫으려 한 때부터 잡은 시간 뒤 끝내 실패).
    // 닫을 수 있는지는 상자마다 작업 스레드에서 가리고(UI 자동화는 상자의 스레드가 답함) 그동안에도 다시 시키기와 그만 시킬 때는 그대로 간다. 끝난 결과는 다음 차례에 받아,
    // 그 따라가기가 아직 가장 뒤에 받은 탐색이면 그 사이 바뀌었을 수 있는 창 모양(가린 단추 창이 그대로인지 포함)을 다시 보고 닫는다. 같은 상자는 한 번만 닫으려 하고,
    // 닫을 수 없다고 본 상자는 단추가 늦게 생길 수 있어 다시 가린다. 같은 창의 다른 셸 작업(다른 탭의 탐색, 트리, 파일 작업)이 띄운 상자도 가리지 못하고,
    // 다른 뷰가 닫은 상자는 이 뷰의 그만 시킬 때를 늘리지 않는다.
    private bool CloseFollowBoxes()
    {
        if (_closingBoxes.RemoveWhere(box => !Native.IsWindow(box)) > 0)
        {
            _retryUntil = Environment.TickCount64 + RetryLimit;
        }

        if (_takenFollow is not { } follow || !_log.IsLatestTaken(follow))
        {
            return false;
        }

        var owner = Native.GetAncestor(_hwnd, Native.GA_ROOT);
        var uiThread = Native.GetCurrentThreadId();
        var closing = new List<IntPtr>();
        foreach (var (box, check) in _boxChecks.Where(pair => pair.Value.IsCompleted).ToList())
        {
            _boxChecks.Remove(box);
            if (check.IsCompletedSuccessfully && check.Result != IntPtr.Zero && IsNewBox(box) && ShellBoxes.IsBox(box, owner, uiThread)
                && ShellBoxes.HasCloseButton(box, out var button, out _) && button == check.Result && ShellBoxes.Press(button))
            {
                closing.Add(box);
            }
        }

        if (closing.Count > 0)
        {
            _closingBoxes.UnionWith(closing);
            _retryUntil = Environment.TickCount64 + RetryLimit;
            return true;
        }

        foreach (var box in ShellBoxes.Find(owner, uiThread).Where(box => IsNewBox(box) && !_boxChecks.ContainsKey(box)))
        {
            _boxChecks[box] = Task.Run(() => ShellBoxes.ClosableButton(box));
        }

        return false;
    }

    private bool IsNewBox(IntPtr box) => !_knownBoxes.Contains(box) && !_closingBoxes.Contains(box);

    private List<IntPtr> FindBoxes() => ShellBoxes.Find(Native.GetAncestor(_hwnd, Native.GA_ROOT), Native.GetCurrentThreadId());

    // 따라가기가 끝내 실패했다(그만 시킬 때가 지남, 다른 오류, 다시 시키던 것을 대신한 새 따라가기가 거절됨). 결과를 기다리던 앞 탐색과 함께 가는 곳에서 빼고
    // 예약을 시킨 탐색이 끝났으면 예약을 버리고 한 번 알린다. 뷰를 해제하기 시작했으면 아무것도 하지 않고, 겹친 실패를 이미 알렸으면(notifies가 거짓) 알리지 않는다.
    private void GiveUpFollow(NavigationLog<byte[]>.Navigation navigation, bool notifies = true)
    {
        _log.GiveUp(navigation);
        if (_browser is null || _closing.IsCancellationRequested)
        {
            return;
        }

        // 셸 알림 없이 가는 곳이 비었을 수 있다(다시 시키던 따라가기만 남았음).
        Dispatcher.BeginInvoke(FollowLeftovers);
        AbandonTravel();
        if (notifies)
        {
            NotifyFailed();
        }
    }

    // 키 입력이 이 탭의 뷰로 가게 한다. 포커스는 이 창이 받아 뷰로 넘긴다.
    // 뷰가 아직 없으면(첫 탐색이 끝나기 전) 이 창에 맡겨 두고, 뷰가 생길 때 넘긴다. 열지 못한 탭이면 안내로 넘긴다.
    public void FocusView()
    {
        if (Problem is not null)
        {
            ProblemFocused?.Invoke();
        }
        else if (_hwnd != IntPtr.Zero)
        {
            Native.SetFocus(_hwnd);
        }
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        _hwnd = Native.CreateWindowEx(0, "static", "",
            Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPCHILDREN | Native.WS_CLIPSIBLINGS,
            0, 0, 0, 0, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Native.SetDarkMode(_hwnd, _dark);

        _browser = (IExplorerBrowser)Activator.CreateInstance(Type.GetTypeFromCLSID(Native.CLSID_ExplorerBrowser)!)!;
        (_browser as IObjectWithSite)?.SetSite(_sink);
        _browser.SetOptions(Native.EBO_NOBORDER);

        var rect = new RECT();
        // 열 머리글은 탐색기처럼 자세히 보기에서만 보인다. 이 표시가 없으면 내장 뷰는 아이콘 보기에도 머리글을 둔다.
        // 아이콘은 탐색기처럼 늘 정렬된 자리에 선다. 자동 정렬이 아닌 아이콘 보기는 정렬을 한 번의 동작으로만 다뤄,
        // 셸의 정렬 메뉴가 지금 기준을 표시하지 않고 방향 항목도 꺼 둔다.
        var settings = new FOLDERSETTINGS { ViewMode = View.ShellValue().Mode, Flags = Native.FWF_AUTOARRANGE | Native.FWF_NOHEADERINALLVIEWS };
        _browser.Initialize(_hwnd, ref rect, ref settings);
        _browser.Advise(_sink, out _cookie);
        // 탐색은 메시지를 펌프하는데, 이 메서드는 WPF 레이아웃 도중(디스패처 일시 중단 상태)에 불려 예외가 난다.
        Dispatcher.BeginInvoke(() => Open());

        return new HandleRef(this, _hwnd);
    }

    // 첫 탐색을 다시 한다(다시 만든 뷰면 이력의 지금 위치부터). 열지 못했던 탭의 드라이브·네트워크가 돌아왔을 때 쓴다.
    // 들고 있던 결과는 쓰지 않는다. 그 결과는 다시 시도하기 전의 실패일 수 있다.
    public void Retry()
    {
        _isResumeTried = false;
        _heldResolution = null;
        Open();
    }

    // attempt는 탐색이 「없음」으로 실패해 다시 푼 횟수다. 푼 뒤 탐색하기 전에 폴더가 지워지면 다시 풀어 상위로 간다.
    private async void Open(int attempt = 0)
    {
        // 그 사이 탭이 닫혔으면 경로를 풀지도 않는다. 푸는 중이면 그 결과를 쓴다(다시 시도를 거듭 누름).
        if (_browser is null)
        {
            return;
        }

        _isOpenDeferred = true;
        if (_isResolving)
        {
            return;
        }

        var turn = ++_openTurn;
        void GiveBack()
        {
            if (turn == _openTurn)
            {
                _openTurn--;
            }
        }

        // 해제했다 다시 만든 뷰는 이력의 지금 위치로 간다(검색 결과, 경로 문자열이 없는 위치 포함). 가지 못하면 탭의 경로로 연다.
        // 그 위치가 아직 있는지 먼저 UI 스레드 밖에서 본다. 뷰가 없는 동안 셸 밖에서 지워진 폴더는 알림이 오지 않고(감시하는 뷰가 없음),
        // 지워진 폴더로 바로 가면 셸이 오류 창을 띄운다. 끊긴 네트워크로 바로 가면 UI 스레드가 멈춘다.
        // 보는 동안 이름 바뀜·지워짐으로 이력의 위치가 바뀌면 새 위치를 다시 본다.
        byte[]? checkedPlace = null;
        var exists = false;
        while (!_isResumeTried && _trail.Place is { } last && !ReferenceEquals(last, checkedPlace))
        {
            checkedPlace = last;
            _isResolving = true;
            try
            {
                exists = await ShellPath.ExistsAsync(last).WaitAsync(_closing.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _isResolving = false;

            if (_browser is null || IsPlaced)
            {
                GiveBack();
                return;
            }

            // 따라가기가 끝내 실패해 셸이 앞 탐색을 아직 끝내지 않았으면 첫 탐색을 시키지 않는다(거절됨). 받은 요청은 남아 그 기다림이 끝나면 연다.
            if (_log.AwaitsGivenUp)
            {
                GiveBack();
                return;
            }
        }

        if (checkedPlace is not null)
        {
            _isResumeTried = true;
            if (exists && _trail.TryTarget(this, 0, out var here))
            {
                _isResumeStarting = true;
                var sent = Browse(here, isOpening: false, out _, out var resumed, travels: true, resumes: true);
                _isResumeStarting = false;
                AbandonTravel();

                // 호출 안에서 닿았거나(첫 탐색은 알림이 호출 안에서 올 수 있음) 이 탐색이나 대신한 탐색이 가는 중이면 탭 경로를 풀지 않고 그 결과에 맡긴다.
                // 그 밖에는(호출 안에서 가장 뒤의 실패, 대신한 탐색도 이미 실패) 여기서 탭 경로로 연다(그 실패의 처리는 이 탐색을 지운 뒤라 열지 않음).
                // 뒤 열기에 맡길 때도 남은 것이 이 탐색이면 지운다. 남기면 그 실패 알림이 뒤 열기 뒤에 다시 연다.
                if ((turn == _openTurn || _resume == resumed)
                    && (sent != TravelResult.Started || _resume is not { } resume || !_log.Remains(resume)))
                {
                    _resume = null;
                }

                if (turn != _openTurn)
                {
                    return;
                }

                if (sent is TravelResult.Started or TravelResult.Overtaken && (_location is not null || Pending is not null))
                {
                    _isOpenDeferred = false;
                    return;
                }
            }
        }

        var path = _initialPath();
        _openedPath = path;
        ShellPath.Resolution resolution;
        if (_heldResolution is { } held && held.Path == path)
        {
            resolution = held.Resolution;
            attempt = held.Attempt;
        }
        else
        {
            _isResolving = true;
            try
            {
                resolution = await ShellPath.ResolveAsync(path).WaitAsync(_closing.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _isResolving = false;
        }

        _heldResolution = null;

        // 푸는 동안 탭이 닫혔거나 다른 곳으로 갔으면(탐색 창·주소 입력) 버린다. 탭의 경로가 바뀌었으면(그 폴더의 이름이 바뀜) 새 경로로 다시 푼다.
        // 가는 중인 곳이 앞서 시킨 첫 탐색(옛 경로를 다시 시도함)이면 버리지 않는다. 새 경로가 그것을 대신한다.
        if (_browser is null || _location is not null || Pending is not null && !(_opening is { } opening && _log.Leads(opening)))
        {
            GiveBack();
            return;
        }

        if (_log.AwaitsGivenUp)
        {
            GiveBack();
            return;
        }

        // 창이 이름 바뀜을 처리하는 중이면 시키지 않는다. 푼 경로는 처리가 고치기 전의 탭 경로일 수 있고, 이름이 이미 바뀐 폴더는 없어 남은 상위로 풀린다.
        // 상위로 가는 탐색은 그 이름 바뀜에 걸리지 않아 상위에 닿고 그 경로를 탭에 적는다. 받은 요청은 남아 처리가 끝나면 고친 탭 경로로 연다(FollowLeftovers).
        if (HasQueuedChanges() && _initialPath() == _openedPath)
        {
            _heldResolution = (path, resolution, attempt);
            GiveBack();
            return;
        }

        _isOpenDeferred = false;

        // 열지 못한 까닭은 이 탐색의 것만 적는다. 결과 코드가 셸의 실패 알림보다 까닭을 더 잘 말해 준다(권한 없음 등).
        // 다른 탐색(탐색 창·주소 입력)의 실패는 그것을 시킨 곳이 알린다.
        if (_initialPath() != _openedPath)
        {
            Open();
        }
        else if (resolution.IdList is null)
        {
            SetProblem(resolution.Error);
        }
        else if (!Browse(resolution.IdList, isOpening: true, out var error, out var opened).IsFailure())
        {
            return;
        }
        else if (turn != _openTurn)
        {
            // 남은 표시가 실패한 이 탐색이면(뒤 열기가 아직 조회 중) 지운다. 남기면 그 실패 알림이 뒤 열기가 적은 까닭을 덮는다.
            if (_opening == opened)
            {
                _opening = null;
            }
        }
        else
        {
            _opening = null;
            if (FolderLookup.IsMissing(error) && attempt == 0)
            {
                Open(attempt + 1);
            }
            else
            {
                SetProblem(error);
            }
        }
    }

    // 창이 이름 바뀜·지워짐으로 이 탭의 경로를 고쳤다(MainWindow.FollowPaths). 푸는 중이거나 풀어 둔 결과는 고치기 전 경로의 것이라 다시 푼다.
    public void NotePathMoved()
    {
        _heldResolution = null;
        if (_isResolving)
        {
            _openedPath = null;
        }
    }

    // 경로를 푸는 동안 시킨 다른 탐색(탐색 창·주소 입력)이 실패하면 탭이 닿은 곳도 까닭도 없이 빈 채로 남는다. 탭의 경로로 다시 연다.
    // 끝내 실패로 뺀 앞 탐색을 셸이 끝내지 않았으면 열지 않는다(또 거절됨). 그 결과가 오면(End), 셸이 다른 탐색을 받았으면 그 탐색의 결과가 연다.
    // 받았지만 아직 끝내지 않은 열기 요청이 있으면 열지 못한 안내가 떠 있어도 연다.
    private void ReopenIfBlank()
    {
        if (_log.AwaitsGivenUp)
        {
            return;
        }

        if (_browser is not null && _location is null && Pending is null && !_isResolving && _opening is null && (_isOpenDeferred || Problem is null))
        {
            Open();
        }
    }

    private void SetProblem(int? problem)
    {
        if (Problem != problem)
        {
            Problem = problem;
            ProblemChanged?.Invoke();
        }
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 이 창이 포커스를 받으면 뷰로 넘긴다. FocusView가 그렇게 주고, WPF도 확인 창을 닫고 돌아올 때 뷰가 아니라 이 창에 되돌린다.
        // 가려진 탭이면 넘기지 않는다. MainWindow가 보이는 탭으로 다시 옮긴다.
        if (msg == Native.WM_SETFOCUS && IsVisible)
        {
            ActivateView();
        }

        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        // 넘긴 곳과 따라가기의 갈 곳은 같은 판정의 남은 상위(같은 배열)이거나 같은 이름 바뀜으로 옮긴 것이라 바이트로 견준다(메시지를 돌리지 않음).
        // 갈 곳은 셸이 바꿔 간 곳을 포함한 기록의 지금 항목으로 본다.
        _handedOver = _trail.Release(this) is { } handed && _follow is { } follow && _log.Leads(follow) && Pending is { } going && going.AsSpan().SequenceEqual(handed) ? (follow, handed) : null;

        _closing.Cancel();
        Watch(null, isNew: false);
        if (_browser is not null)
        {
            _browser.Unadvise(_cookie);
            (_browser as IObjectWithSite)?.SetSite(null);
            _browser.Destroy();
            Marshal.ReleaseComObject(_browser);
            _browser = null;
        }

        // 마지막 알림이 지난 뒤에 정리한다.
        _trail.Detach(this);

        Native.DestroyWindow(hwnd.Handle);
    }

    // 창을 만들기 전에 지운 뷰는 DestroyWindowCore가 불리지 않는다. 이력이 이 뷰를 주인으로 쥐고 남지 않게 한다.
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _trail.Detach(this);
        }
    }

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        base.OnWindowPositionChanged(rcBoundingBox);
        FitBrowser();
    }

    // 뷰가 생기기 전에 정한 크기는 뷰에 적용되지 않고, 같은 크기를 다시 주면 무시된다.
    // 창이 뜬 뒤에 만든 탭은 그 뒤로 크기 변경이 없어 뷰가 크기 0으로 남으므로, 첫 뷰가 생기면 크기를 비웠다가 다시 준다.
    private void FitFirstView()
    {
        if (_isFirstViewFitted)
        {
            return;
        }

        _isFirstViewFitted = true;
        _browser?.SetRect(IntPtr.Zero, new RECT());
        FitBrowser();
    }

    private void FitBrowser()
    {
        if (_browser is not null && Native.GetClientRect(_hwnd, out var rect))
        {
            _browser.SetRect(IntPtr.Zero, rect);
        }
    }

    // 뷰에 키를 넘기지 않으면 F2·Delete·Ctrl+C 같은 탐색기 단축키가 동작하지 않는다.
    // 뷰 안의 Tab(항목과 열 머리 사이)은 뷰가 한다. 뷰가 받지 않은 Tab은 틀로 넘긴다.
    protected override bool TranslateAcceleratorCore(ref MSG msg, ModifierKeys modifiers)
    {
        if (_browser is IInputObject input && input.TranslateAcceleratorIO(ref msg) == 0)
        {
            return true;
        }

        return HostTab.Leave(this, msg, modifiers);
    }

    protected override bool TabIntoCore(TraversalRequest request)
    {
        if (!HostTab.Enters(request))
        {
            return false;
        }

        _isEnteringAtEnd = request.FocusNavigationDirection is FocusNavigationDirection.Previous or FocusNavigationDirection.Last;
        try
        {
            FocusView();
        }
        finally
        {
            _isEnteringAtEnd = false;
        }

        return true;
    }

    // 뷰는 활성이 될 때 Shift가 눌려 있으면 Shift+Tab으로 들어온 것으로 보고 끝 요소(열 머리)에 포커스를 둔다.
    // Shift+F6·Ctrl+Shift+Tab 같은 다른 길로 올 때는 항목에 두도록, Shift+Tab으로 들어올 때가 아니면 그동안만 Shift를 뗀 것으로 한다.
    // 되돌릴 때는 Shift를 아직 누르고 있을 때만 되돌린다. 그사이 놓은 입력이 처리됐는데 되돌리면 Shift가 눌린 채 남는다.
    private void ActivateView()
    {
        var held = new byte[256];
        var release = !_isEnteringAtEnd && Native.GetKeyboardState(held) && (held[Native.VK_SHIFT] & 0x80) != 0;
        if (release)
        {
            SetShift(held.Select(key => (byte)(key & 0x7f)).ToArray());
        }

        try
        {
            var none = default(MSG);
            (_browser as IInputObject)?.UIActivateIO(true, ref none);
        }
        finally
        {
            if (release && Native.GetAsyncKeyState(Native.VK_SHIFT) < 0)
            {
                SetShift(held);
            }
        }
    }

    // 그사이 처리된 다른 키의 상태를 덮지 않게 Shift 키만 바꾼다.
    private static void SetShift(byte[] from)
    {
        var keys = new byte[256];
        if (Native.GetKeyboardState(keys))
        {
            foreach (var key in ShiftKeys)
            {
                keys[key] = from[key];
            }

            Native.SetKeyboardState(keys);
        }
    }

    // isNew는 방금 생긴 뷰인지다. 보던 뷰에 다시 잇는 것이면 뷰가 가진 보기와 정렬을 건드리지 않는다.
    private void Watch(object? view, bool isNew)
    {
        // 앞 뷰의 연결과 위치 명령을 먼저 비운다. 끊거나 새로 잇다가 실패하면 없어진 뷰를 계속 가리키게 되고, 잇는 셸 호출 중 읽은 상태에 앞 폴더의 켜짐이 섞인다.
        var generation = ++_watchGeneration;
        var previous = _watch;
        _watch = null;
        _placeActions = ViewActions.None;
        CanSort = false;
        QueueStatus();
        previous?.Dispose();
        // 해제가 시작된 뒤에는 잇지 않는다(알림 처리 중의 셸 호출 사이에 해제됨). 이으면 그 연결을 거둘 곳이 없다.
        var attached = view is null || _closing.IsCancellationRequested ? null : ViewWatch.Attach(view, QueueStatus, Open);

        // 끊고 잇는 셸 호출 동안 메시지가 돌아 다시 불렸으면(알림 처리 중의 뷰 해제) 뒤의 호출이 이은 것을 두고 이것은 끊는다.
        // 두면 뷰 창에 건 서브클래스가 아무도 쥐지 않는 연결에 남아, 수거된 뒤 그 창의 메시지에서 앱이 끝난다.
        if (generation != _watchGeneration)
        {
            attached?.Dispose();
            return;
        }

        _watchedView = view;
        _watch = attached;
        if (attached is not { } watch)
        {
            SetPlace(generation, null);
            return;
        }

        // 뷰는 탐색할 때마다 새로 생기고, 브라우저를 만들 때 준 보기 모드와 폴더의 기본 정렬로 돌아가 있다. 셸은 내장 뷰의 보기를 기억하지 않는다.
        if (isNew)
        {
            watch.Show(View);
            if (Sort is { } sort)
            {
                watch.Sort(sort);
            }
        }

        var shown = watch.ReadView();
        _tracker.Start(shown.Kind, shown.Sort);

        SetPlace(generation, watch.Folder());
    }

    // 위치에 달린 명령은 이은 뷰의 폴더로만 켠다(완료 알림의 위치로 정하지 않음). 새 뷰는 탐색을 마치기 전에 보이고, 그 탐색이 실패하면 앞 뷰가 다시 보이며,
    // 미뤄 처리한 앞 완료의 위치는 보이는 뷰의 것이 아닐 수 있다. 폴더를 읽지 못한 뷰는 끈다. 폴더를 묻는 셸 호출 중 다시 이었으면 뒤의 연결이 정한다.
    private void SetPlace(int generation, byte[]? folder)
    {
        var actions = folder is null ? ViewActions.None : PlaceActions(folder);
        var canSort = folder is not null && !ShellPath.SortsItself(folder);
        if (generation == _watchGeneration)
        {
            _placeActions = actions;
            CanSort = canSort;
            QueueStatus();
        }
    }

    // 뷰의 콜백 안에서 불린다. 탭을 만드는 일은 메시지 처리로 넘긴다.
    private void Open(IReadOnlyList<ShellLocation> folders) => Open(null, folders);

    private void Open(ShellLocation? here, IReadOnlyList<ShellLocation> folders) => Dispatcher.BeginInvoke(() => Opened?.Invoke(here, folders));

    private void TrackView()
    {
        if (_watch?.ReadView() is { } shown && _tracker.Observe(shown.Kind, shown.Sort))
        {
            ViewChanged?.Invoke();
        }
    }

    private void QueueStatus()
    {
        // 한 번의 변화에 알림이 여럿 겹쳐 온다(선택과 포커스, 보기 모드와 내용). 한 번만 알린다.
        _isStatusStale = true;
        if (_isStatusQueued)
        {
            return;
        }

        _isStatusQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _isStatusQueued = false;
            TrackView();
            StatusChanged?.Invoke();
        });
    }

    // 파일 시스템의 폴더이면 새로 만들기가, 그 가운데 받을 수 있는 위치이면 붙여넣기가 된다.
    // 압축 파일은 폴더로 열려 붙여넣기는 받지만 그 안에 새로 만들 수는 없다. 내 PC는 받는 위치로 나오지만 파일 시스템이 아니다.
    // 라이브러리는 파일 시스템의 폴더가 아니지만 기본 저장 위치에 새로 만들고 붙여넣는다. 저장 위치가 없는 라이브러리는 탐색기도 둘을 끈다.
    private static ViewActions PlaceActions(byte[] location)
    {
        if (ShellPath.IsSavingLibrary(location))
        {
            return ViewActions.Create | ViewActions.Paste;
        }

        const uint Folder = Native.SFGAO_FILESYSTEM | Native.SFGAO_FOLDER;
        var kinds = Native.AttributesOf(location, Folder | Native.SFGAO_DROPTARGET | Native.SFGAO_STREAM);
        return (kinds & Folder) != Folder ? ViewActions.None
            : ((kinds & Native.SFGAO_DROPTARGET) != 0 ? ViewActions.Paste : 0) | ((kinds & Native.SFGAO_STREAM) == 0 ? ViewActions.Create : 0);
    }

    private sealed class Sink(ExplorerHost owner) : IExplorerBrowserEvents, IShellServiceProvider, ICommDlgBrowser, ICommDlgBrowser2
    {
        public int QueryService(ref Guid service, ref Guid iid, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (service != typeof(ICommDlgBrowser).GUID)
            {
                return Native.E_NOINTERFACE;
            }

            var unknown = Marshal.GetIUnknownForObject(this);
            try
            {
                return Marshal.QueryInterface(unknown, in iid, out result);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }

        // 뷰가 항목을 열려고 할 때마다(두 번 누름, Enter, 가운데 버튼) 먼저 온다. 0을 돌려주면 뷰는 열지 않는다.
        // Ctrl을 누른 채 열거나 가운데 버튼으로 누른 폴더는 새 탭으로 연다. 뷰에 맡기면 Ctrl은 탐색기 창을 띄우고 가운데 버튼은 이 탭을 옮긴다.
        // 폴더를 여럿 골라 열면 포커스 항목으로 가고 나머지는 새 탭으로 연다. 뷰에 맡기면(탐색기도) 나머지를 탐색기 창으로 연다.
        // 가운데 버튼은 시스템에 묻는다. WPF에 물으면 내장 창 위에서 누른 버튼이 눌린 것으로 나오지 않는다.
        // 선택은 알린 뷰에서 읽는다. 호스트가 붙은 뷰(_watch)는 탐색 중 새 뷰가 보이기 전에 바뀐다.
        public int OnDefaultCommand(IntPtr view) => ErrorLog.Guard(() => DefaultCommand(view), failed: 1);

        private int DefaultCommand(IntPtr view)
        {
            if (view == IntPtr.Zero)
            {
                return 1;
            }

            // 여는 동작이 아니면 뷰에 맡긴다. 휴지통의 지운 폴더는 폴더로 나오지만 기본 항목이 속성이다(탐색기와 같음).
            // 새 탭은 포커스 항목(선택 밖이면 첫 폴더) 하나로 본다. 선택의 메뉴로 보면 16개부터 셸이 여는 항목을 빼, Ctrl 열기가 개수에 막힌다.
            // 여럿을 고른 열기는 선택의 메뉴로 본다. 16개부터는 탐색기도 열지 않는다.
            var shown = Marshal.GetObjectForIUnknown(view);
            var isNewTab = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Native.GetKeyState(Native.VK_MBUTTON) < 0;
            // 여럿을 고른 열기는 선택의 판정을 먼저 한다. 뷰에 맡길 선택이면 항목을 하나씩 읽지 않는다.
            if (!isNewTab && (ViewWatch.SelectedCount(shown) < 2 || !ViewWatch.SelectsFolders(shown) || !ViewWatch.OpensSelection(shown))
                || ViewWatch.SelectedFolders(shown) is not { Count: > 0 } folders)
            {
                return 1;
            }

            var focused = ViewWatch.FocusedItem(shown);
            var here = folders.FirstOrDefault(folder => focused is not null && Native.ILIsEqual(folder.IdList, focused)) ?? folders[0];
            if (isNewTab && !ShellMenu.Opens(here.IdList))
            {
                return 1;
            }

            owner.Open(isNewTab ? null : here, isNewTab ? folders : [.. folders.Where(folder => !ReferenceEquals(folder, here))]);
            return 0;
        }

        public int OnStateChange(IntPtr view, uint change) => 0;

        public int IncludeObject(IntPtr view, IntPtr pidl) => 0;

        public int Notify(IntPtr view, uint type) => 0;

        // 1은 뷰의 글자를 그대로 쓰라는 답이다.
        public int GetDefaultMenuText(IntPtr view, IntPtr text, int size) => 1;

        // 이 인터페이스를 주면 뷰는 파일 대화 상자 안에 있는 것으로 보고 메뉴 맨 위에 「선택」을 넣고 항목마다 보일지 묻는다. 둘 다 끈다.
        public int GetViewFlags(out uint flags)
        {
            flags = Native.CDB2GVF_NOSELECTVERB | Native.CDB2GVF_NOINCLUDEITEM;
            return 0;
        }

        public int OnNavigationPending(IntPtr pidlFolder) => Receive(arrival =>
        {
            var pending = Copy(pidlFolder);
            return () => NavigationPending(pending, arrival);
        });

        public int OnViewCreated(object psv) => Receive(_ => () =>
        {
            Native.SetDarkMode(owner._hwnd, owner._dark);
            owner.Watch(psv, isNew: true);
        });

        public int OnNavigationComplete(IntPtr pidlFolder) => Receive(arrival =>
        {
            var location = Copy(pidlFolder);
            return () => NavigationComplete(location, arrival);
        });

        public int OnNavigationFailed(IntPtr pidlFolder) => Receive(arrival =>
        {
            var location = pidlFolder == IntPtr.Zero ? null : Copy(pidlFolder);
            return () => NavigationFailed(location, arrival);
        });

        // 알림 처리 중의 셸 호출(이력 기록 안의 비교·조회, 뷰 꾸미기, 위치 조회)은 메시지를 돌려 그 사이 다음 알림이 들어올 수 있다.
        // 끼어든 알림이 앞 알림의 판정과 적용 사이에 끼면 앞 알림이 뒤 알림의 결과를 덮어(뷰 연결도 실패 알림과 뷰 생성 알림이 함께 고침) 들어온 차례대로 하나씩 끝까지 처리한다.
        // 셸이 넘긴 위치는 콜백 안에서만 쓸 수 있어 들어올 때 복사한다. 들어온 차례도 이때 받는다(그 뒤에 시킨 탐색은 이 알림의 짝이 아니다).
        // 브라우저를 없앤 뒤에 남은 알림은 버린다. 이력도 곧바로 정리되어 적을 곳이 없고, 처리하면 없앤 브라우저를 부른다.
        // 해제가 시작된 뒤 브라우저를 없애기 전까지(해제 중의 셸 호출이 메시지를 돌림) 들어온 알림은 처리한다. 상한 정리로 해제돼도 탭은 열려 있고 이 뷰가 아직 이력의 주인이라 닿은 곳을 적어야 한다.
        private int Receive(Func<long, Action> receive, [CallerMemberName] string where = "") => ErrorLog.Guard(
            () =>
            {
                if (owner._browser is null)
                {
                    return 0;
                }

                owner.AsNotice(receive(owner._log.Arrive()), where);
                return 0;
            },
            Native.E_FAIL,
            where);

        private static byte[] Copy(IntPtr pidl)
        {
            var idList = new byte[Native.ILGetSize(pidl)];
            Marshal.Copy(pidl, idList, 0, idList.Length);
            return idList;
        }

        private void NavigationPending(byte[] pending, long arrival)
        {
            // 시킨 탐색은 시킬 때 적고 알렸다. 셸이 받았던 탐색의 늦은 시작 알림도 그 뒤 시킨 탐색의 가는 곳을 덮지 않는다. 셸이 시작한 새 가는 곳만 여기서 적고 알린다.
            if (owner._log.Start(pending, arrival))
            {
                owner.Dispatcher.BeginInvoke(() =>
                {
                    if (!owner._closing.IsCancellationRequested)
                    {
                        owner.Leaving?.Invoke(false);
                    }
                });
            }
        }

        private void NavigationComplete(byte[] location, long arrival)
        {
            // 판정(가는 곳도 고침)과 닿은 곳의 적용은 메시지를 돌리는 셸 호출(이력 기록, 뷰 꾸미기)보다 먼저 해, 그 사이 처리된 입력이 닿은 곳으로 판정하게 한다.
            // 늦은 완료는 이미 지난 곳이라 아무것도 고치지 않는다. 밀려난 완료는 뷰가 닿은 곳이라 적되 뒤 탐색의 가는 곳은 둔다.
            // 뒤로·앞으로는 그것을 시킨 탐색이 아직 가는 중이면 둔다(판정 뒤 셸 호출 중에 시킨 것 포함).
            var end = owner.End(location, arrival, isCompleted: true, out var ended, out var isRequested);
            if (end == NavigationEnd.Late || owner._handedOver is { } handed
                && (end == NavigationEnd.Superseded
                    || isRequested && ended is not null && NavigationLog<byte[]>.Represents(ended, handed.Follow) && ended.Location.AsSpan().SequenceEqual(handed.Location)))
            {
                owner.PruneMoves();
                return;
            }

            // 이름 바뀜을 받기 전에 시킨 탐색이면 이력이 이미 새 위치로 고쳐 적혔다. 옛 위치로 적으면 옛 경로가 이력에 남는다.
            // 옮길 때만 셸 조회(메시지를 돎)가 닿은 곳의 적용보다 앞선다.
            var reached = location;
            if (ended is not null)
            {
                location = owner.MovedWhileGoing(ended, location);
            }

            owner.PruneMoves();
            var isMoved = !ReferenceEquals(location, reached);

            // 시킨 곳이 이 탭의 검색 결과나 이력 칸이면(검색을 시킴, 뒤로·앞으로, 위로 가기·주소 단계) 셸 비교 없이 그곳의 검색을 알아,
            // 완료를 적용하는 동안(메시지를 돌리는 셸 호출 중) 처리된 입력·놓기도 그 검색으로 판정한다. 셸이 시작했거나 바꿔 간 곳은 이력이 찾는 동안 검색으로 보지 않는다.
            // 옮긴 위치에는 시킨 곳의 검색이 맞지 않는다.
            FolderSearch? known = null;
            var isKnown = !isMoved && isRequested && ended is not null && owner._trail.TryKnow(ended.Location, out known);
            owner._location = location;
            owner._search = isKnown ? known : null;

            // 바탕 화면(이름 공간의 뿌리)의 PIDL은 끝 표시뿐이다.
            owner.CanGoUp = location.Length > sizeof(ushort);

            Native.SetDarkMode(owner._hwnd, owner._dark);
            owner.FitFirstView();
            if (owner.IsVisible && Native.GetFocus() == owner._hwnd)
            {
                owner.ActivateView();
            }

            // 이력 정리는 닿을 수 있는 곳(떠남 알림 중인 새 검색 포함)의 검색을 남긴다.
            var traveler = ended is not null && owner._travel is { } travel && NavigationLog<byte[]>.Represents(ended, travel) ? Traveler.Arrived
                : owner.IsTraveling ? Traveler.Going
                : Traveler.None;
            var search = owner._trail.Arrive(owner, location, owner.MayArrive, traveler, isKnown, known, out var version);

            // 그 사이 처리된 따라가기가 닿은 곳을 고쳐 적었으면 그 위치와 맞지 않는 검색을 적지 않는다(같은 뷰의 다음 완료는 이 처리 뒤로 미뤄짐).
            if (ReferenceEquals(owner._location, location))
            {
                owner._search = search;
            }

            owner._movedLocation = isMoved && end == NavigationEnd.Latest ? location : null;

            // 뷰가 다른 곳에 닿아 앞서 닿은 곳을 따라갈 일이 없다(늦게 끝난 탐색의 위치는 적어 둔 판정이 옮김).
            owner._unfollowed.Clear();

            // 셸에 묻는 이 일은 이력을 적은 뒤에 한다(그 사이 처리된 뒤로·앞으로가 적기 전의 이력을 보지 않게).
            // 앞 탐색의 실패가 이 탐색의 뷰가 생긴 뒤에 와 그때의 현재 뷰(앞 뷰)에 다시 이었으면 연결이 없어질 뷰에 남는다. 보이는 뷰에 다시 잇는다
            // (그 뷰는 생길 때 탭의 보기·정렬을 넣었다). 이은 뷰 그대로이면 그 뷰의 폴더로 위치 명령을 다시 정한다(뷰가 생길 때 폴더를 읽지 못했을 수 있음).
            if (owner.CurrentView() is { } current)
            {
                if (!ReferenceEquals(current, owner._watchedView))
                {
                    owner.Watch(current, isNew: false);
                }
                else if (owner._watch is { } watch)
                {
                    owner.SetPlace(owner._watchGeneration, watch.Folder());
                }
            }

            owner.QueueStatus();
            owner.Announce(location, search, version, completes: true);
        }

        // 밀려난·늦은 실패는 뒤 탐색의 가는 곳을 버리지 않고 바깥에 알리지 않는다. 뒤로·앞으로는 그것을 시킨 탐색이 끝났을 때만 버린다.
        private void NavigationFailed(byte[]? location, long arrival)
        {
            var end = owner.End(location, arrival, isCompleted: false, out var ended, out _);
            owner.PruneMoves();
            if (end != NavigationEnd.Late)
            {
                owner.AbandonTravel();
            }

            // 뷰를 만든 뒤에 실패했으면 연결이 보이지 않는 뷰에 가 있다. 브라우저가 보이는 뷰에 다시 잇는다.
            owner.Watch(owner.CurrentView(), isNew: false);
            if (end == NavigationEnd.Latest)
            {
                owner.NotifyFailed(isReported: true, ended);
            }
        }
    }
}
