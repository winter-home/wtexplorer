using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 뷰와 따로 두어 뷰를 해제해도 탭에 남고, 다시 만든 뷰가 이어받는다.
// 이력과 검색 목록은 이 클래스를 거쳐서만 바꾼다. 검색 목록을 이력과 맞추는 정리가 빠지면 사라진 검색이 이름을 차지한다.
internal sealed class TabTrail
{
    private readonly TabHistory _history = new(TrailCompare.Same, TrailCompare.IsAtOrBelow, ShellPath.IsSavedSearch);

    // 뷰를 해제하는 동안 메시지가 돌아 같은 탭의 새 뷰가 이어받을 수 있어, 그 뒤 앞 뷰의 알림·조작은 이력에 쓰지 않는다.
    private object? _owner;

    // 지워진 지금 위치의 남은 상위다. 뷰의 위치·따라가기가 아니라 이력의 지금 위치로 정해야 창이 탭 경로를 고치는 기준과 같아, 해제 뒤 이력과 탭 경로(세션)가 갈리지 않는다.
    private byte[]? _handover;

    // 위치로는 바뀌었는지 가리지 못한다. 같은 이름의 검색 폴더는 셸 비교로 같고, 지워진 곳은 뷰가 상위에 닿을 때까지 지금 위치로 남는다.
    private int _version;

    private int _rewritten = -1;

    // 뷰를 해제해도 탭 줄에 남도록 여기 둔다.
    public ImageSource? Icon { get; set; }

    public bool CanGoBack => _history.CanGoBack;

    public bool CanGoForward => _history.CanGoForward;

    public bool TryTarget(object owner, int step, [MaybeNullWhen(false)] out byte[] location)
    {
        location = null;
        return owner == _owner && _history.TryTarget(step, out location);
    }

    public byte[]? Place => _history.Place;

    public bool IsLatest(int version) => version == _version;

    public byte[]? TakeRewritten(object owner, out int version)
    {
        version = _version;
        if (owner != _owner || _rewritten != _version || _history.Current is not { } current)
        {
            return null;
        }

        _rewritten = -1;
        return current;
    }

    public FolderSearch? SearchAt(byte[] location) => _history.SearchAt(location);

    public bool TryKnow(byte[] target, out FolderSearch? search) => _history.TryKnow(target, out search);

    public void AddSearch(object owner, FolderSearch search, FolderSearch? replaced)
    {
        if (owner == _owner)
        {
            _history.AddSearch(search, replaced);
        }
    }

    public void RevertSearch(object owner, FolderSearch search, FolderSearch? replaced)
    {
        if (owner == _owner)
        {
            _history.RevertSearch(search, replaced);
        }
    }

    public void PruneSearches(object owner, Predicate<byte[]> mayArrive)
    {
        if (owner == _owner)
        {
            _history.Prune(mayArrive);
        }
    }

    // 앞 뷰가 끝나기 전에 이어받으면 앞 뷰의 Detach는 주인이 아니라 무시되므로, 그 정리를 여기서 하고 앞 뷰의 미룬 알림을 막는다.
    public void Attach(object owner)
    {
        if (_owner is not null)
        {
            _history.Abandon();
            _history.Prune(_ => false);
            _version++;
        }

        _owner = owner;
        _handover = null;
        _rewritten = -1;
    }

    public void Abandon(object owner)
    {
        if (owner == _owner)
        {
            _history.Abandon();
        }
    }

    public FolderSearch? Arrive(object owner, byte[] location, Predicate<byte[]> mayArrive, Traveler traveler, bool isKnown, FolderSearch? known, out int version)
    {
        if (owner != _owner)
        {
            version = -1;
            return isKnown && (known is null || _history.Searches.Contains(known)) ? known : _history.SearchAt(location);
        }

        return Arrive(location, mayArrive, traveler, isKnown, known, out version);
    }

    // 저장된 검색인지 셸에 묻는 동안 메시지가 돌아 다음 완료가 차례를 올릴 수 있어, 차례는 올린 때의 것을 돌려준다.
    private FolderSearch? Arrive(byte[] location, Predicate<byte[]> mayArrive, Traveler traveler, bool isKnown, FolderSearch? known, out int version)
    {
        version = ++_version;
        _handover = null;
        return _history.Arrive(location, mayArrive, traveler, isKnown, known);
    }

    // 뷰가 지금 위치와 가던 탐색을 옮길 때도 이 판정을 써 이력과 어긋나지 않게 한다.
    public TrailMove Move(byte[] from, byte[]? to) => new(from, to, _history.Searches, _history.SavedSearches);

    // 따라갈 뷰가 없으면(isDetached) 뷰가 따라갔을 때와 같은 이력이 남도록 지워진 곳의 남은 상위에 닿은 것으로 적는다.
    public void Follow(TrailMove move, bool isDetached)
    {
        var owner = _owner;
        var from = move.From;
        var to = move.To;

        // 셸 조회는 메시지를 돌려 그사이 다음 완료가 닿거나 새 뷰가 이어받을 수 있어, 판정·차례 올리기·뷰 없는 탭의 기록은 조회 뒤의 지금 위치로 한다.
        // 묻는 동안 닿은 무관한 완료를 버리거나 새 주인의 이력을 덮지 않게 한다.
        int version;
        bool follows;
        do
        {
            version = _version;
            follows = _history.CurrentVisit is { } current && move.Remaining(move.Unsearched(current)) is not null;
        }
        while (version != _version);

        // 저장된 검색 파일이 든 폴더의 이름이 바뀌면 고쳐 적은 이력이 새 이름 아래를 가리키므로, 그 아래를 알아보도록 결과 위치도 고친다.
        var rewrite = _history.Rewrite(
            move.Listed,
            move.Stale,
            move.Moved,
            saved => to is not null && ShellPath.Below(from, saved) is { } below ? ShellPath.Join(to, below) : null);

        // 지금 칸을 고쳐 적었거나 뷰가 남은 상위로 따라가면 그 앞의 완료 알림은 뷰가 새로 닿아 대신하므로 버린다.
        // 고쳐 적었는지는 이력에 적은 결과로 본다(옮길 곳은 셸이 다시 물으면 다르게 답할 수 있음). 고친 앞 칸과 합치기만 했거나 관계없는 이름 바뀜이면
        // 그 알림이 지금 위치를 알리므로 버리지 않는다. 버리면 주소 단계·아이콘이 앞 위치에 남는다.
        // 옮겨 적은 위치는 따라가기가 닿지 못하면 뷰가 다시 알린다(TakeRewritten). 옮길 곳을 풀지 못해 옛 위치로 적은 곳은 다시 알리면 창이 고친 탭 경로를 그 경로로 덮는다.
        // 지워졌는데 검색만 버린 곳은 지운 상위만 다시 생겼으면 검색한 폴더가 없어, 검색한 폴더가 실제로 있을 때만 다시 알린다.
        if (version == _version && (rewrite != VisitRewrite.None || follows))
        {
            var dropped = ++_version;
            if (!follows && (rewrite == VisitRewrite.Moved
                || to is null && rewrite == VisitRewrite.Unsearched && _history.Current is { } searched && ShellPath.Remaining(searched) is null))
            {
                _rewritten = dropped;
            }
        }

        // 아이콘은 뷰가 닿아야 구해 지워진 폴더의 것을 남기지 않고 비운다. 닿을 때 저장된 검색인지 셸에 묻는 동안 새 뷰가 닿아 아이콘을 적을 수 있어 닿기 전에 비운다.
        // 판정이 셸에 물어 그사이 새 뷰가 이어받아 다른 곳에 닿을 수 있어, 주인과 지금 위치는 판정 뒤에 본다.
        if (isDetached && _history.CurrentVisit is { } gone && move.Remaining(move.Unsearched(gone)) is { } remaining
            && owner == _owner && ReferenceEquals(gone.Location, _history.Current))
        {
            Icon = null;
            Arrive(remaining, _ => false, Traveler.None, isKnown: false, known: null, out _);
        }
        else
        {
            // 판정이 메시지를 돌린 사이 닿았거나 새 뷰가 이어받았으면(뷰 없던 탭을 그사이 연 경우 포함) 그 뒤의 지금 칸·주인으로 다시 정한다.
            // 창은 고친 이력을 다시 따라가지 않아, 적지 않으면 새 뷰가 남은 상위에 닿기 전에 해제될 때 이력이 지워진 곳에 남는다.
            while (_owner is { } holder && _history.CurrentVisit is { } visit)
            {
                var place = visit.Location;
                var previous = _handover;
                var handover = move.Remaining(move.Unsearched(visit)) ?? (previous is not null ? move.Moved(previous) ?? move.Remaining(previous) ?? previous : null);
                if (holder == _owner && ReferenceEquals(place, _history.Current) && _handover == previous)
                {
                    _handover = handover;
                    break;
                }
            }
        }
    }

    // 지워진 곳을 이력에 남기면 다시 열 때 그사이 같은 이름으로 만든 폴더로 간다.
    // 해제 중의 셸 호출이 메시지를 돌리기 전에 견주지 않고 적어, 그 사이 새 뷰가 이어받거나 뷰 없는 탭으로 따라간 기록을 앞 뷰의 옛 갈 곳이 덮지 않게 한다.
    // 검색 목록의 정리는 뒤이은 Detach가 맡는다.
    public byte[]? Release(object owner)
    {
        var remaining = HandOver(owner, out _);
        _handover = null;
        return remaining;
    }

    // 메시지를 돌리지 않고 적는다. 검색 목록의 정리는 부르는 쪽이 맡는다.
    public byte[]? HandOver(object owner, out int version)
    {
        version = _version;
        if (owner != _owner || _handover is not { } remaining || _history.Current is not { } current || current.AsSpan().SequenceEqual(remaining))
        {
            return null;
        }

        _handover = null;
        version = ++_version;
        _history.Push(remaining);
        Icon = null;
        return remaining;
    }

    // 끝나지 않은 뒤로·앞으로와 가는 중이던 검색은 알림 없이 끝난 것이다. 남기면 다음 뷰의 뒤로·앞으로가 막히고 검색이 이름을 차지한다.
    // 이미 새 뷰가 이어받았으면 그 뷰의 것이라 둔다.
    public void Detach(object owner)
    {
        if (owner != _owner)
        {
            return;
        }

        _owner = null;
        _handover = null;
        _history.Abandon();
        _history.Prune(_ => false);
    }
}

// 검색 폴더끼리의 셸 비교는 한 번에 2 ms쯤 걸린다(셸이 검색 폴더를 열어 이름을 견줌). 정리·놓기·이름 바뀜 따라가기는
// 검색 수 × 이력 길이만큼 견주어, 검색이 쌓인 탭에서는 이동·알림마다 몇 초씩 멈춘다. 그래서 같은 두 배열을 견준 결과를 기억한다.
// 위치 배열은 고쳐 쓰지 않고 새로 만들고, 셸 비교의 결과는 두 위치로 정해진다고 본다. 셸이 잠깐 실패해 다르다고 답하면
// 그 결과도 배열이 사는 동안 남는다(기억이 없어도 그때의 정리는 그 결과를 따른다).
internal static class TrailCompare
{
    private static readonly ConditionalWeakTable<byte[], ConditionalWeakTable<byte[], object>> Equal = new();
    private static readonly ConditionalWeakTable<byte[], ConditionalWeakTable<byte[], object>> Under = new();

    // 부르는 곳마다 인자 순서가 달라 반대 순서로 기억한 것도 쓴다.
    public static bool Same(byte[] first, byte[] second) =>
        Equal.TryGetValue(second, out var known) && known.TryGetValue(first, out var result) ? (bool)result : Remembered(Equal, first, second, Native.ILIsEqual);

    public static bool IsAtOrBelow(byte[] ancestor, byte[] location) =>
        Remembered(Under, ancestor, location, (first, second) => ShellPath.Below(first, second) is not null);

    private static bool Remembered(ConditionalWeakTable<byte[], ConditionalWeakTable<byte[], object>> table, byte[] first, byte[] second, Func<byte[], byte[], bool> compare)
    {
        var known = table.GetValue(first, _ => new());
        if (known.TryGetValue(second, out var result))
        {
            return (bool)result;
        }

        var answer = compare(first, second);
        known.AddOrUpdate(second, answer);
        return answer;
    }
}

// 검색 결과에서 연 폴더는 PIDL로는 그 폴더의 아래로 보이지 않고, 셸도 검색 폴더 쪽으로는 알리지 않는다. 탭의 경로는 파싱 경로로 따라가므로(창의 FollowPaths)
// 검색 결과 아래의 위치는 파싱 경로로 판정한다. 라이브러리 등은 셸이 그 이름 공간으로도 알려 PIDL로 따라가며 그 이름 공간에 남는다(탐색기와 같다).
// 파싱 경로로 먼저 옮기면 그 알림을 놓쳐 실제 폴더 쪽 이름 공간으로 바뀐다.
internal sealed class TrailMove
{
    private byte[]? _remaining;
    private bool _isRemainingKnown;
    private readonly List<byte[]> _searches;
    private readonly string? _fromPath;
    private readonly string? _toPath;

    public TrailMove(byte[] from, byte[]? to, List<FolderSearch> searches, List<byte[]> savedSearches)
    {
        From = from;
        To = to;
        Listed = searches;
        _searches = [.. searches.Select(search => search.Results), .. savedSearches];
        _fromPath = _searches.Count > 0 ? ShellPath.FileSystemPathOf(from) : null;
        _toPath = _fromPath is null || to is null ? null : ShellPath.FileSystemPathOf(to);

        // 검색 폴더는 만들 때의 폴더가 범위로 박혀 있어 고쳐 적지 못해 버린다.
        Stale = searches.FindAll(search => IsBelow(search.Origin));
    }

    public byte[] From { get; }

    // 지워졌으면 null이다.
    public byte[]? To { get; }

    public List<FolderSearch> Listed { get; }

    public List<FolderSearch> Stale { get; }

    private bool IsBelow(byte[] location) =>
        ShellPath.Below(From, location) is not null || SearchedPath(location) is { } path && TabPath.IsAtOrBelow(path, _fromPath!);

    public byte[]? Moved(byte[] location) =>
        To is null ? null
        : ShellPath.Below(From, location) is { } below ? ShellPath.Join(To, below)
        : _toPath is not null && SearchedPath(location) is { } path ? ShellPath.Moved(location, path, _fromPath!, To, _toPath)
        : null;

    // 지워진 폴더가 그사이 다시 만들어졌으면 남은 상위가 없어 그대로 둔다.
    public bool IsAffected(byte[] place) => To is null ? Remaining(place) is not null : IsBelow(place);

    // 디스크를 물어 한 번만 구한다.
    public byte[]? Remaining(byte[] place)
    {
        if (To is not null || !IsBelow(place))
        {
            return null;
        }

        if (!_isRemainingKnown)
        {
            _remaining = ShellPath.Remaining(From);
            _isRemainingKnown = true;
        }

        return _remaining;
    }

    public byte[] Unsearched(byte[] location, FolderSearch? search, bool isKnown) => TabHistory.Unsearched(Listed, Stale, location, search, isKnown, TrailCompare.Same);

    public byte[] Unsearched(TabVisit visit) => Unsearched(visit.Location, visit.Search, visit.IsKnown);

    private string? SearchedPath(byte[] location) =>
        _fromPath is not null && _searches.Exists(results => TrailCompare.IsAtOrBelow(results, location)) ? ShellPath.FileSystemPathOf(location) : null;
}
