using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 한 탭이 지나온 위치와 그 탭에서 만든 검색이다. 뷰(ExplorerHost)와 따로 두어 뷰를 해제해도 탭에 남고, 다시 만든 뷰가 이어받는다.
// 이력과 검색 목록은 이 클래스를 거쳐서만 바꾼다. 검색 목록을 이력과 맞추는 정리가 빠지면 사라진 검색이 이름을 차지한다.
internal sealed class TabTrail
{
    // 닿은 저장된 검색(.search-ms)의 결과 위치다. 그 아래도 이 탭이 만든 검색처럼 이름 바뀜을 파싱 경로로 따라간다.
    // 닿을 때 적어 두어, 알림마다 위치의 상위를 거슬러 오르며 셸에 묻지 않는다.
    private readonly List<byte[]> _savedSearches = [];

    // 위치는 PIDL 바이트로 적는다. 경로 문자열이 없는 가상 폴더도 그대로 돌아갈 수 있다.
    // 검색 폴더도 PIDL만 적힌다. 그것이 어느 검색인지는 _searches가 안다.
    private readonly TravelHistory<byte[]> _history = new(TrailCompare.Same);

    // 이 탭에서 만든 검색 폴더다. 닿은 곳이 검색 결과인지와 어느 검색인지를 여기서 찾는다.
    // 뒤로·앞으로나 주소 줄의 단계로 다시 닿을 수 있고, 탐색은 요청한 순서대로 끝난다는 보장이 없다.
    // 셸의 비교로 찾는다. 뷰가 알리는 PIDL은 만든 것과 바이트가 다르다.
    private readonly List<FolderSearch> _searches = [];

    // 이력을 쓰는 뷰다. 뷰를 해제하는 동안 메시지가 돌아 같은 탭의 새 뷰가 이어받을 수 있다. 그 뒤 앞 뷰의 알림·조작은 이력에 쓰지 않는다.
    private object? _owner;

    // 뷰가 지워진 지금 위치를 따라가는 동안 해제되면 적을 남은 상위다(Release). 뷰의 위치가 아니라 이력의 지금 위치로 정한다(다시 여는 중이거나 이름이 바뀐 곳이 지워져도 같은 기준).
    // 이어진 변경은 그곳도 따라 옮기고, 닿거나 주인이 바뀌면 비운다.
    private byte[]? _handover;

    // 이력의 지금 위치가 바뀐 차례다. 미뤄 둔 완료 알림을 낸 뒤에 위치가 바뀌었는지 본다.
    // 위치로는 가리지 못한다. 같은 이름의 검색 폴더는 셸 비교로 같고, 지워진 곳은 뷰가 상위에 닿을 때까지 지금 위치로 남는다.
    private int _version;

    // 마지막으로 닿은 위치의 아이콘이다. 뷰를 해제해도 탭 줄에 남는다.
    public ImageSource? Icon { get; set; }

    public bool CanGoBack => _history.CanGoBack;

    public bool CanGoForward => _history.CanGoForward;

    public bool TryTarget(object owner, int step, [MaybeNullWhen(false)] out byte[] location)
    {
        location = null;
        return owner == _owner && _history.TryTarget(step, out location);
    }

    // 지금 위치(검색 결과면 검색한 폴더)다. 닿은 곳이 없으면 null이다.
    // 고쳐 적기 전까지 같은 배열이고 고쳐 적은 칸은 새 배열이다. 다시 열기와 놓기는 배열로 위치가 바뀌었는지 가린다(복사해 내놓지 않는다).
    public byte[]? Place => _history.Current is { } current ? SearchAt(current)?.Origin ?? current : null;

    // 완료 알림을 낸 뒤로 이력의 지금 위치가 그대로다.
    public bool IsLatest(int version) => version == _version;

    // 막 닿은 곳은 대개 마지막에 만든 검색이라 뒤에서부터 찾는다. 이름이 같은 검색은 함께 두지 않아 찾는 순서가 결과를 바꾸지 않는다.
    public FolderSearch? SearchAt(byte[] location) => _searches.FindLast(search => TrailCompare.Same(search.Results, location));

    // 새 검색을 적는다. 같은 이름의 앞 검색(replaced)은 뺀다. 탐색을 시작하지 못하면 RevertSearch로 되돌린다.
    public void AddSearch(object owner, FolderSearch search, FolderSearch? replaced)
    {
        if (owner == _owner)
        {
            _searches.RemoveAll(other => other == replaced);
            _searches.Add(search);
        }
    }

    // 목록만 곧바로 되돌린다(메시지를 돌리지 않음). 되살린 앞 검색은 뒤이어 PruneSearches로 정리 규칙을 거친다.
    // 시키는 호출이 메시지를 돌리는 사이 이력이 갈라져 그 검색이 이력에서 사라졌을 수 있다.
    public void RevertSearch(object owner, FolderSearch search, FolderSearch? replaced)
    {
        if (owner == _owner)
        {
            _searches.Remove(search);
            if (replaced is not null)
            {
                _searches.Add(replaced);
            }
        }
    }

    public void PruneSearches(object owner, Predicate<byte[]> mayArrive)
    {
        if (owner == _owner)
        {
            Prune(mayArrive);
        }
    }

    // 앞 뷰가 끝나기 전에 이어받으면 앞 뷰의 끝나지 않은 뒤로·앞으로와 가는 중이던 검색을 여기서 버리고 앞 뷰의 미룬 알림을 막는다.
    public void Attach(object owner)
    {
        if (_owner is not null)
        {
            _history.Abandon();
            Prune(_ => false);
            _version++;
        }

        _owner = owner;
        _handover = null;
    }

    public void Abandon(object owner)
    {
        if (owner == _owner)
        {
            _history.Abandon();
        }
    }

    // 닿은 곳이 이 탭에서 만든 검색이면 그 검색을 돌려준다. version은 미룬 알림을 낼지 볼 차례다(주인이 아니면 낼 일이 없다).
    // mayArrive는 그곳에 닿을 수 있는 탐색이 있는지다(Prune).
    public FolderSearch? Arrive(object owner, byte[] location, Predicate<byte[]> mayArrive, Traveler traveler, out int version)
    {
        if (owner != _owner)
        {
            version = -1;
            return SearchAt(location);
        }

        return Arrive(location, mayArrive, traveler, out version);
    }

    // 차례는 올린 때의 것을 돌려준다. 저장된 검색인지 셸에 묻는 동안 메시지가 돌아 다음 완료가 차례를 올릴 수 있다.
    private FolderSearch? Arrive(byte[] location, Predicate<byte[]> mayArrive, Traveler traveler, out int version)
    {
        version = ++_version;
        _handover = null;
        if (_history.Arrive(location, traveler))
        {
            Prune(mayArrive);
        }

        // 뒤로·앞으로나 같은 곳이면 이력의 칸(앞서 견준 배열)으로 찾는다. 알림의 위치는 매번 새 배열이라 견준 결과를 다시 쓰지 못한다.
        var search = SearchAt(_history.Current ?? location);
        if (search is null && ShellPath.IsSavedSearch(location) && !_savedSearches.Exists(saved => Native.ILIsEqual(saved, location)))
        {
            _savedSearches.Add(location);
        }

        return search;
    }

    // 폴더 from의 이름이 to로 바뀌었거나(to가 null이면) 지워졌다. 이름이 바뀌면 지나온 위치를 고쳐 적어 뒤로·앞으로 그곳에 갈 수 있게 한다.
    // 뷰가 지금 위치를 옮길 때 쓸 판정을 돌려준다.
    // 따라갈 뷰가 없으면(isDetached) 지워진 곳에 있었을 때 남은 상위에 닿은 것으로 적는다. 뷰가 그리로 가서 남기는 이력과 같다.
    public TrailMove Follow(byte[] from, byte[]? to, bool isDetached)
    {
        var owner = _owner;
        var move = new TrailMove(from, to, _searches, _savedSearches);

        // 지워졌으면 남은 상위를 판정 전에 묻는다. 셸 조회는 메시지를 돌려 그사이 다음 완료가 닿거나 새 뷰가 이어받을 수 있다.
        // 판정·차례 올리기·뷰 없는 탭의 기록은 조회 뒤의 지금 위치로 한다. 묻는 동안 닿은 무관한 완료를 버리거나 새 주인의 이력을 덮지 않게 한다.
        if (_history.Current is { } before)
        {
            move.Remaining(before);
        }

        // 지금 위치가 이름이 바뀌었거나 지워진 곳 아래이면 그 앞의 완료 알림을 버린다(뷰가 따라가 새로 닿는다).
        if (_history.Current is { } current && move.IsAffected(current))
        {
            _version++;
        }

        _searches.RemoveAll(move.Stale.Contains);
        _history.Rewrite(entry => move.Unsearched(entry) is var place && move.Moved(place) is { } moved ? moved : place);

        // 저장된 검색 파일이 든 폴더의 이름이 바뀌면 고쳐 적은 이력이 새 이름 아래를 가리키므로, 그 아래를 알아보도록 결과 위치도 고친다.
        for (var at = 0; at < _savedSearches.Count; at++)
        {
            if (to is not null && ShellPath.Below(from, _savedSearches[at]) is { } below)
            {
                _savedSearches[at] = ShellPath.Join(to, below);
            }
        }

        // 아이콘은 뷰가 닿아야 구한다. 지워진 폴더의 것을 남기지 않고 보통 폴더의 것으로 둔다(다시 보면 뷰가 구함).
        // 닿기 전에 비운다. 닿을 때 저장된 검색인지 셸에 묻는 동안 새 뷰가 닿아 아이콘을 적을 수 있다.
        // 주인과 지금 위치는 판정(검색 결과 아래면 셸에 경로를 물음) 뒤에 본다. 그사이 새 뷰가 이어받아 다른 곳에 닿았으면 덮지 않는다.
        if (isDetached && _history.Current is { } gone && move.Remaining(gone) is { } remaining
            && owner == _owner && ReferenceEquals(gone, _history.Current))
        {
            Icon = null;
            Arrive(remaining, _ => false, Traveler.None, out _);
        }
        else if (!isDetached && _history.Current is { } place)
        {
            // 판정이 셸에 물으며 메시지를 돌린 사이 닿았거나 새 뷰가 이어받았으면 적지 않는다(닿음·이어받기가 비움).
            var previous = _handover;
            var handover = move.Remaining(place) ?? (previous is not null ? move.Moved(previous) ?? move.Remaining(previous) ?? previous : null);
            if (owner == _owner && ReferenceEquals(place, _history.Current) && _handover == previous)
            {
                _handover = handover;
            }
        }

        return move;
    }

    // 뷰를 해제하기 시작했다. 뷰가 지워진 지금 위치를 따라가는 중이면(followLeads, 그 따라가기가 아직 가장 뒤) 남은 상위에 닿은 것으로 적는다(뷰 없이 따라갈 때와 같음).
    // 남기면 이력은 지워진 곳에 남아 다시 열 때 그사이 같은 이름으로 만든 폴더로 간다.
    // 해제 중의 셸 호출이 메시지를 돌리기 전에, 메시지를 돌리지 않고 적는다(견주지 않음). 그 사이 새 뷰가 이어받거나 뷰 없는 탭으로 따라간 기록을 앞 뷰의 옛 갈 곳이 덮지 않게 한다.
    // 저장된 검색 조회와 검색 목록의 정리는 하지 않는다(뒤이은 Detach가 정리). 이미 그곳에 있으면 적지 않는다.
    public bool Release(object owner, bool followLeads)
    {
        var remaining = _handover;
        _handover = null;
        if (!followLeads || owner != _owner || remaining is null || _history.Current is not { } current || current.AsSpan().SequenceEqual(remaining))
        {
            return false;
        }

        _version++;
        _history.Push(remaining);
        Icon = null;
        return true;
    }

    // 뷰가 끝났다. 끝나지 않은 뒤로·앞으로와 가는 중이던 검색은 알림 없이 끝난 것이다.
    // 남기면 다음 뷰의 뒤로·앞으로가 막히고, 검색이 이름을 차지한다. 이미 새 뷰가 이어받았으면 그 뷰의 것이라 둔다.
    public void Detach(object owner)
    {
        if (owner != _owner)
        {
            return;
        }

        _owner = null;
        _handover = null;
        _history.Abandon();
        Prune(_ => false);
    }

    // 닿을 수 있는 곳(mayArrive)의 검색은 아직 이력에 없어 둔다.
    // 이력에 없는 검색은 이력이 갈라져 사라졌거나 닿지 못하고 끝난 검색이다. 남기면 그 이름을 차지해 이름이 같은 다른 폴더의 검색이 번호를 받는다.
    // 뒤로·앞으로는 이력을 바꾸지 않아 부르지 않는다. 닿지 못한 검색은 다음 새 이동에서 지운다.
    // 저장된 검색은 그 결과나 그 아래가 이력에 있을 때만 둔다.
    // 비교는 메시지를 돌려 그 사이 목록이 바뀔 수 있어(이름 바뀜 따라가기) 뺄 것을 복사본에서 정한 뒤 뺀다.
    // 이력과 두 목록은 첫 비교 전에 함께 복사한다(비교 중 이름 바뀜이 셋을 함께 고침).
    private void Prune(Predicate<byte[]> mayArrive)
    {
        var entries = _history.Snapshot();
        var searches = _searches.ToList();
        var savedSearches = _savedSearches.ToList();
        var stale = searches.FindAll(search => !entries.Exists(entry => TrailCompare.Same(entry, search.Results)) && !mayArrive(search.Results));
        var staleSaved = savedSearches.FindAll(saved => !entries.Exists(entry => TrailCompare.IsAtOrBelow(saved, entry)));
        _searches.RemoveAll(stale.Contains);
        _savedSearches.RemoveAll(staleSaved.Contains);
    }
}

// 검색 폴더끼리의 셸 비교는 한 번에 2 ms쯤 걸린다(셸이 검색 폴더를 열어 이름을 견줌). 정리·놓기·이름 바뀜 따라가기는
// 검색 수 × 이력 길이만큼 견주어, 검색이 쌓인 탭에서는 이동·알림마다 몇 초씩 멈춘다. 그래서 같은 두 배열을 견준 결과를 기억한다.
// 위치 배열은 고쳐 쓰지 않고 새로 만들고, 셸 비교의 결과는 두 위치로 정해진다고 본다. 셸이 잠깐 실패해 다르다고 답하면
// 그 결과도 배열이 사는 동안 남는다(기억이 없어도 그때의 정리는 그 결과를 따른다). 기억은 배열이 수거될 때 함께 없어진다.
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

// 폴더 From의 이름 바뀜·지워짐에 따라 위치를 옮기는 판정이다.
// 검색 결과에서 연 폴더는 PIDL로는 그 폴더의 아래로 보이지 않고, 셸도 검색 폴더 쪽으로는 알리지 않는다. 탭의 경로는 파싱 경로로 따라가므로(창의 FollowPaths)
// 검색 결과 아래의 위치는 파싱 경로로 판정한다. 라이브러리 등은 셸이 그 이름 공간으로도 알려 PIDL로 따라가며 그 이름 공간에 남는다(탐색기와 같다).
// 파싱 경로로 먼저 옮기면 그 알림을 놓쳐 실제 폴더 쪽 이름 공간으로 바뀐다.
internal sealed class TrailMove
{
    private readonly byte[] _from;
    private byte[]? _remaining;
    private bool _isRemainingKnown;
    private readonly List<byte[]> _searches;
    private readonly string? _fromPath;
    private readonly string? _toPath;

    public TrailMove(byte[] from, byte[]? to, List<FolderSearch> searches, List<byte[]> savedSearches)
    {
        _from = from;
        To = to;
        _searches = [.. searches.Select(search => search.Results), .. savedSearches];
        _fromPath = _searches.Count > 0 ? ShellPath.FileSystemPathOf(from) : null;
        _toPath = _fromPath is null || to is null ? null : ShellPath.FileSystemPathOf(to);

        // 검색 폴더는 만들 때의 폴더가 범위로 박혀 있어 고쳐 적지 못한다. 그 검색은 버리고, 그 결과를 가리키던 곳은 검색한 폴더로 본다.
        Stale = searches.FindAll(search => IsBelow(search.Origin));
    }

    // 지워졌으면 null이다.
    public byte[]? To { get; }

    // 버린 검색이다(검색한 폴더가 옮겨짐).
    public List<FolderSearch> Stale { get; }

    private bool IsBelow(byte[] location) =>
        ShellPath.Below(_from, location) is not null || SearchedPath(location) is { } path && TabPath.IsAtOrBelow(path, _fromPath!);

    // 이름이 바뀐 뒤의 위치다. 지워졌거나 옮겨지지 않는 위치면 null이다.
    public byte[]? Moved(byte[] location) =>
        To is null ? null
        : ShellPath.Below(_from, location) is { } below ? ShellPath.Join(To, below)
        : _toPath is not null && SearchedPath(location) is { } path ? ShellPath.Moved(location, path, _fromPath!, To, _toPath)
        : null;

    // location(검색 결과면 검색한 폴더)이 옮겨질 곳이다. 지워졌으면 남은 상위로 옮겨질 때만이다(그사이 다시 만들어졌으면 그대로 둠).
    public bool IsAffected(byte[] location) => To is null ? Remaining(location) is not null : IsBelow(Unsearched(location));

    // location(검색 결과면 검색한 폴더)이 지워진 폴더나 그 아래이면 남아 있는 가장 가까운 상위다. 디스크를 물어 한 번만 구한다.
    public byte[]? Remaining(byte[] location)
    {
        if (To is not null || !IsBelow(Unsearched(location)))
        {
            return null;
        }

        if (!_isRemainingKnown)
        {
            _remaining = ShellPath.Remaining(_from);
            _isRemainingKnown = true;
        }

        return _remaining;
    }

    // 버린 검색의 결과이면 그 검색한 폴더다.
    public byte[] Unsearched(byte[] location) => Stale.Find(search => TrailCompare.Same(search.Results, location))?.Origin ?? location;

    private string? SearchedPath(byte[] location) =>
        _fromPath is not null && _searches.Exists(results => TrailCompare.IsAtOrBelow(results, location)) ? ShellPath.FileSystemPathOf(location) : null;
}

// 폴더(Origin)와 그 아래에서 글자(Query)로 찾은 검색이다. Results는 그 결과를 보이는 검색 폴더다.
internal sealed record FolderSearch(string Query, byte[] Origin, byte[] Results);
