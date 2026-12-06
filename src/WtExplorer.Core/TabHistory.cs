using System.Diagnostics.CodeAnalysis;

namespace WtExplorer.Core;

// 폴더(Origin)와 그 아래에서 글자(Query)로 찾은 검색이다. Results는 그 결과를 보이는 검색 폴더다.
public sealed record FolderSearch(string Query, byte[] Origin, byte[] Results);

// 이력의 한 칸이다. 그곳이 이 탭의 검색 결과이면 Search가 그 검색이다. IsKnown이 거짓이면 그곳의 검색을 아직 위치 비교로 찾는 중이다.
// 칸은 고쳐 쓰지 않고 새로 만든다. 비교가 메시지를 돌리는 사이 바뀐 칸을 같은 객체인지로 가린다.
public sealed class TabVisit(byte[] location, FolderSearch? search, bool isKnown)
{
    public byte[] Location { get; } = location;

    public FolderSearch? Search { get; } = search;

    public bool IsKnown { get; } = isKnown;
}

// 한 탭이 지나온 위치와 그 탭에서 만든 검색의 규칙이다. 위치 비교는 주입받는다(앱은 셸 비교라 메시지를 돌림).
// 비교가 메시지를 돌리는 사이 다른 닿음·고쳐 적기·검색 바꾸기가 끼어들 수 있어, 비교는 복사본에서 끝내고 쓰기는 비교 뒤에 한다.
// isAtOrBelow는 앞 위치가 뒤 위치이거나 그 상위인지, isSavedSearch는 저장된 검색(.search-ms)의 결과인지다.
public sealed class TabHistory(Func<byte[], byte[], bool> isSame, Func<byte[], byte[], bool> isAtOrBelow, Predicate<byte[]> isSavedSearch)
{
    // 위치는 PIDL 바이트로 적는다. 경로 문자열이 없는 가상 폴더도 그대로 돌아갈 수 있다.
    // 칸의 검색은 늘 _searches에 있다. 검색을 바꾸거나 버리면 그 검색을 적은 칸도 함께 고친다.
    private readonly TravelHistory<TabVisit> _history = new((first, second) => isSame(first.Location, second.Location));

    // 이 탭에서 만든 검색 폴더다. 닿은 곳이 검색 결과인지와 어느 검색인지를 여기서 찾는다.
    // 뒤로·앞으로나 주소 줄의 단계로 다시 닿을 수 있고, 탐색은 요청한 순서대로 끝난다는 보장이 없다.
    // 위치 비교로 찾는다. 뷰가 알리는 PIDL은 만든 것과 바이트가 다르다.
    private readonly List<FolderSearch> _searches = [];

    // _searches를 바꾼 차례다. 찾는 비교 사이 목록이 바뀌었으면 다시 찾는다.
    private int _searchChanges;

    // 닿은 저장된 검색의 결과 위치다. 그 아래도 이 탭이 만든 검색처럼 이름 바뀜을 파싱 경로로 따라간다.
    // 닿을 때 적어 두어, 알림마다 위치의 상위를 거슬러 오르며 셸에 묻지 않는다.
    private readonly List<byte[]> _savedSearches = [];

    public bool CanGoBack => _history.CanGoBack;

    public bool CanGoForward => _history.CanGoForward;

    // 마지막으로 닿은 위치다. 닿은 곳이 없으면 null이다.
    public byte[]? Current => _history.Current?.Location;

    public TabVisit? CurrentVisit => _history.Current;

    // 지금 위치(검색 결과면 검색한 폴더)다. 닿은 곳이 없으면 null이다. 칸의 검색을 아직 찾는 중이면 위치 비교로 찾는다.
    // 칸을 바꾸기 전까지 같은 배열이고 고쳐 적은 칸은 새 배열이다. 부르는 쪽은 배열로 위치가 바뀌었는지 가린다(복사해 내놓지 않는다).
    public byte[]? Place =>
        _history.Current is not { } current ? null
        : current.IsKnown ? current.Search?.Origin ?? current.Location
        : SearchAt(current.Location)?.Origin ?? current.Location;

    // 목록의 복사본이다. 칸마다 셸에 묻는 판정이 메시지를 돌리는 사이 목록이 바뀔 수 있다.
    public List<FolderSearch> Searches => [.. _searches];

    public List<byte[]> SavedSearches => [.. _savedSearches];

    public bool TryTarget(int step, [MaybeNullWhen(false)] out byte[] location)
    {
        var found = _history.TryTarget(step, out var visit);
        location = visit?.Location;
        return found;
    }

    public void Abandon() => _history.Abandon();

    // 버린 검색(stale)의 결과이면 그 검색한 폴더다. 검색으로 안 칸·뷰는 그 검색으로 가리고, 아직 찾는 중이거나 검색이 아니라고 안 칸은 위치 비교로 견준다.
    // 고쳐 적는 동안 버린 검색의 결과에 닿은 칸은 그 검색을 알아보지 못해 검색이 아니라고 적힌다.
    // 아는 검색이 그 이름 바뀜을 판정하기 시작할 때의 목록(listed, stale 포함)에 없으면(되돌린 검색, 그 뒤 만들거나 바꾼 검색) 그 검색으로는 버렸는지 가리지 못해
    // 검색한 폴더로 버린 검색과 견준다. 결과 폴더로 견주면 셸이 표시 이름으로 비교해 다른 폴더에서 같은 이름으로 만든 검색도 같다고 답한다. 세 판정은 같은 목록을 받는다.
    // 이력의 고쳐 적기·이름 바뀜의 영향 판정·뷰의 따라가기가 함께 쓴다. 셋이 같은 곳을 다르게 판정하면 이력·탭 경로·뷰가 어긋난다.
    public static byte[] Unsearched(
        IReadOnlyCollection<FolderSearch> listed, IReadOnlyCollection<FolderSearch> stale, byte[] location, FolderSearch? search, bool isKnown, Func<byte[], byte[], bool> isSame) =>
        isKnown && search is not null
            ? listed.Contains(search) ? stale.Contains(search) ? search.Origin : location
            : stale.FirstOrDefault(other => isSame(other.Origin, search.Origin))?.Origin ?? location
        : stale.FirstOrDefault(other => isSame(other.Results, location))?.Origin ?? location;

    // 막 닿은 곳은 대개 마지막에 만든 검색이라 뒤에서부터 찾는다. 이름이 같은 검색은 함께 두지 않아 찾는 순서가 결과를 바꾸지 않는다.
    // 비교가 메시지를 돌리는 사이 목록이 바뀔 수 있어 복사본에서 찾고, 그 사이 바뀌었으면 지금 목록으로 다시 찾는다(같은 이름을 다른 검색이 차지했을 수 있음).
    public FolderSearch? SearchAt(byte[] location)
    {
        while (true)
        {
            var changes = _searchChanges;
            var found = _searches.ToList().FindLast(search => isSame(search.Results, location));
            if (changes == _searchChanges)
            {
                return found;
            }
        }
    }

    // 시킨 곳(target)이 이 탭의 검색 결과이거나 검색을 정한 칸과 배열·바이트가 같으면 비교 없이 그곳의 검색을 안다(검색 아님 포함).
    // 목록에 없는 검색(버린 검색)은 알아보지 않는다. 뷰가 알리는 위치는 만든 것과 바이트가 달라, 닿은 곳이 아니라 시킨 곳으로 찾는다.
    public bool TryKnow(byte[] target, out FolderSearch? search)
    {
        search = _searches.FindLast(other => IsEqual(other.Results, target));
        if (search is not null)
        {
            return true;
        }

        var visit = _history.Snapshot().FindLast(entry => entry.IsKnown && IsEqual(entry.Location, target) && (entry.Search is null || _searches.Contains(entry.Search)));
        search = visit?.Search;
        return visit is not null;
    }

    private static bool IsEqual(byte[] first, byte[] second) => ReferenceEquals(first, second) || first.AsSpan().SequenceEqual(second);

    // 새 검색을 적는다. 같은 이름의 앞 검색(replaced)은 빼고 그 검색을 적은 칸은 새 검색으로 바꾼다. 탐색을 시작하지 못하면 RevertSearch로 되돌린다.
    public void AddSearch(FolderSearch search, FolderSearch? replaced)
    {
        _searches.RemoveAll(other => other == replaced);
        _searches.Add(search);
        _searchChanges++;
        if (replaced is not null)
        {
            _history.Update(visit => visit.Search == replaced ? new TabVisit(visit.Location, search, isKnown: true) : visit);
        }
    }

    // 목록과 칸을 곧바로 되돌린다(메시지를 돌리지 않음). 되살린 앞 검색은 뒤이어 Prune으로 정리 규칙을 거친다.
    // 시키는 호출이 메시지를 돌리는 사이 이력이 갈라져 그 검색이 이력에서 사라졌을 수 있다.
    // 그 사이 닿아 새 검색을 적은 칸은 앞 검색으로 돌리고, 앞 검색이 없으면 그곳의 검색을 다시 찾을 칸으로 둔다.
    public void RevertSearch(FolderSearch search, FolderSearch? replaced)
    {
        _searches.Remove(search);
        if (replaced is not null)
        {
            _searches.Add(replaced);
        }

        _searchChanges++;
        _history.Update(visit => visit.Search == search ? new TabVisit(visit.Location, replaced, isKnown: replaced is not null) : visit);
    }

    // 닿은 곳을 적고, 이 탭에서 만든 검색이면 그 검색을 돌려준다. mayArrive는 그곳에 닿을 수 있는 탐색이 있는지다(Prune).
    // isKnown이면 known이 시킨 곳으로 안 그곳의 검색이다(TryKnow). 그 검색이 아직 목록에 있으면 비교 없이 칸에 적는다.
    // 견주는 사이 뒤의 닿음이 먼저 적혀 밀려난 닿음은 검색을 찾거나 칸에 적거나 저장된 검색으로 적지 않는다(지금 위치가 아님).
    public FolderSearch? Arrive(byte[] location, Predicate<byte[]> mayArrive, Traveler traveler, bool isKnown, FolderSearch? known)
    {
        // 닿아 지금 위치가 된 칸을 잡아 둔다. 뒤의 비교 사이 뒤의 닿음·밀어 넣기·고쳐 적기·다른 닿음의 검색 적기가 있으면 지금 칸이 다른 객체가 된다.
        var kind = _history.Arrive(new TabVisit(location, null, isKnown: false), traveler);
        if (kind == TravelArrival.Superseded || _history.Current is not { } visit)
        {
            return null;
        }

        if (!visit.IsKnown && isKnown && (known is null || _searches.Contains(known)))
        {
            var decided = new TabVisit(visit.Location, known, isKnown: true);
            _history.Update(entry => ReferenceEquals(entry, visit) ? decided : entry);
            visit = decided;
        }

        if (kind == TravelArrival.Appended)
        {
            Prune(mayArrive);
        }

        // 뒤로·앞으로나 같은 곳이면 이력의 칸(앞서 정한 검색)으로 안다. 칸의 검색을 아직 모르면 찾아서 그 칸에 적는다.
        // 칸에 적는 것은 그 칸이 그사이 고쳐 적히거나 바뀌지 않았을 때만이다(찾은 검색은 목록에 있음).
        // 칸의 검색이 목록에 없으면 검색 아님으로 돌려준다. 이름 바뀜은 버린 검색을 먼저 빼고 그 칸은 비교 뒤에 고쳐 적는다.
        if (!ReferenceEquals(_history.Current, visit))
        {
            return null;
        }

        var search = !visit.IsKnown ? SearchAt(visit.Location) : visit.Search is { } written && !_searches.Contains(written) ? null : visit.Search;
        if (!ReferenceEquals(_history.Current, visit))
        {
            return null;
        }

        if (!visit.IsKnown)
        {
            _history.Update(entry => ReferenceEquals(entry, visit) ? new TabVisit(visit.Location, search, isKnown: true) : entry);
        }

        // 저장된 검색인지는 복사본에서 판정하고, 그 칸이 그 사이 고쳐 적히거나 지금 위치에서 밀려나지 않았을 때만 적는다.
        var place = visit.Location;
        if (search is null && isSavedSearch(place) && !_savedSearches.ToList().Exists(saved => isSame(saved, place))
            && ReferenceEquals(_history.Current?.Location, place) && !_savedSearches.Contains(place))
        {
            _savedSearches.Add(place);
        }

        return search;
    }

    // 견주지 않고 새 이동으로 적는다(TravelHistory.Push). 지워진 곳의 남은 상위라 검색 결과가 아니다.
    public void Push(byte[] location) => _history.Push(new TabVisit(location, null, isKnown: true));

    // 폴더의 이름 바뀜·지워짐을 적는다. listed는 그 판정을 시작할 때의 목록이다(Unsearched).
    // 검색한 폴더가 옮겨져 버린 검색(stale)을 빼고, 지나온 위치를 고쳐 적으며(moved, 옮기지 않으면 null),
    // 저장된 검색의 결과 위치도 옮긴다(movedSaved, 옮기지 않으면 null). 버린 검색을 적은 칸은 검색한 폴더(옮긴 곳)로 고친다(Unsearched).
    // 버린 검색은 참조로 곧바로 뺀다(메시지를 돌리지 않음). 고쳐 적는 동안 닿은 곳을 버린 검색으로 알아보지 않게 한다.
    // 옮길 곳은 복사본에서 정하고(셸 판정이 메시지를 돌림), 적용은 그 사이 빠지지 않은 것에만 한다.
    // 저장된 검색은 이력을 고쳐 적은 뒤에 옮긴다. 먼저 옮기면 이력을 고쳐 적는 동안 닿은 탐색의 정리(Prune)가 아직 옛 위치인 칸과 맞지 않는 새 위치의 저장된 검색을 지우고,
    // 그동안 옛 위치로 더한 저장된 검색은 옮기지 못한다.
    // 시작할 때의 지금 칸을 어떻게 고쳐 적었는지 돌려준다(옮길 곳은 셸이 다시 물으면 다르게 답할 수 있어 부른 쪽이 따로 판정하지 않게 함).
    public VisitRewrite Rewrite(
        IReadOnlyCollection<FolderSearch> listed, IReadOnlyCollection<FolderSearch> stale, Func<byte[], byte[]?> moved, Func<byte[], byte[]?> movedSaved)
    {
        if (_searches.RemoveAll(stale.Contains) > 0)
        {
            _searchChanges++;
        }

        var current = _history.Current;
        var rewrite = VisitRewrite.None;
        _history.Rewrite(visit =>
        {
            var place = Unsearched(listed, stale, visit.Location, visit.Search, visit.IsKnown, isSame);
            var to = moved(place);
            if (ReferenceEquals(visit, current))
            {
                rewrite = to is not null ? VisitRewrite.Moved : ReferenceEquals(place, visit.Location) ? VisitRewrite.None : VisitRewrite.Unsearched;
            }

            return to is null && ReferenceEquals(place, visit.Location) ? visit : new TabVisit(to ?? place, null, isKnown: true);
        });

        var savedMoves = new List<(byte[] From, byte[] To)>();
        foreach (var saved in _savedSearches.ToList())
        {
            if (movedSaved(saved) is { } to)
            {
                savedMoves.Add((saved, to));
            }
        }

        foreach (var (from, to) in savedMoves)
        {
            if (_savedSearches.IndexOf(from) is var at and >= 0)
            {
                _savedSearches[at] = to;
            }
        }

        return rewrite;
    }

    // 닿을 수 있는 곳(mayArrive)의 검색은 아직 이력에 없어 둔다.
    // 이력에 없는 검색은 이력이 갈라져 사라졌거나 닿지 못하고 끝난 검색이다. 남기면 그 이름을 차지해 이름이 같은 다른 폴더의 검색이 번호를 받는다.
    // 뒤로·앞으로는 이력을 바꾸지 않아 부르지 않는다. 닿지 못한 검색은 다음 새 이동에서 지운다.
    // 칸에 적힌 검색으로 판정하고, 검색을 아직 찾는 중인 칸만 위치 비교로 견준다. 저장된 검색은 그 결과나 그 아래가 이력에 있을 때만 둔다.
    // 비교는 메시지를 돌려 그 사이 목록이 바뀔 수 있어(이름 바뀜 따라가기) 뺄 것을 복사본에서 정한 뒤 뺀다.
    // 이력과 두 목록은 첫 비교 전에 함께 복사한다(비교 중 이름 바뀜이 셋을 함께 고침). 그 사이 다른 닿음이 칸에 적은 검색은 빼지 않는다.
    public void Prune(Predicate<byte[]> mayArrive)
    {
        var entries = _history.Snapshot();
        var searches = _searches.ToList();
        var savedSearches = _savedSearches.ToList();
        var stale = searches.FindAll(search =>
            !entries.Exists(entry => entry.IsKnown ? entry.Search == search : isSame(entry.Location, search.Results)) && !mayArrive(search.Results));
        var staleSaved = savedSearches.FindAll(saved => !entries.Exists(entry => isAtOrBelow(saved, entry.Location)));
        var kept = _history.Snapshot();
        if (_searches.RemoveAll(search => stale.Contains(search) && !kept.Exists(entry => entry.Search == search)) > 0)
        {
            _searchChanges++;
        }

        _savedSearches.RemoveAll(staleSaved.Contains);
    }
}

// 이름 바뀜·지워짐이 지금 칸을 고쳐 적은 결과다. Unsearched는 버린 검색의 결과라 검색한 폴더로만 적은 것이다.
public enum VisitRewrite
{
    None,
    Unsearched,
    Moved,
}
