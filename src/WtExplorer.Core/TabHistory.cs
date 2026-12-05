using System.Diagnostics.CodeAnalysis;

namespace WtExplorer.Core;

// 폴더(Origin)와 그 아래에서 글자(Query)로 찾은 검색이다. Results는 그 결과를 보이는 검색 폴더다.
public sealed record FolderSearch(string Query, byte[] Origin, byte[] Results);

// 한 탭이 지나온 위치와 그 탭에서 만든 검색의 규칙이다. 위치 비교는 주입받는다(앱은 셸 비교라 메시지를 돌림).
// 비교가 메시지를 돌리는 사이 다른 닿음·고쳐 적기·검색 바꾸기가 끼어들 수 있어, 비교는 복사본에서 끝내고 쓰기는 비교 뒤에 한다.
// isAtOrBelow는 앞 위치가 뒤 위치이거나 그 상위인지, isSavedSearch는 저장된 검색(.search-ms)의 결과인지다.
public sealed class TabHistory(Func<byte[], byte[], bool> isSame, Func<byte[], byte[], bool> isAtOrBelow, Predicate<byte[]> isSavedSearch)
{
    // 위치는 PIDL 바이트로 적는다. 경로 문자열이 없는 가상 폴더도 그대로 돌아갈 수 있다.
    // 검색 폴더도 PIDL만 적힌다. 그것이 어느 검색인지는 _searches가 안다.
    private readonly TravelHistory<byte[]> _history = new(isSame);

    // 이 탭에서 만든 검색 폴더다. 닿은 곳이 검색 결과인지와 어느 검색인지를 여기서 찾는다.
    // 뒤로·앞으로나 주소 줄의 단계로 다시 닿을 수 있고, 탐색은 요청한 순서대로 끝난다는 보장이 없다.
    // 위치 비교로 찾는다. 뷰가 알리는 PIDL은 만든 것과 바이트가 다르다.
    private readonly List<FolderSearch> _searches = [];

    // 닿은 저장된 검색의 결과 위치다. 그 아래도 이 탭이 만든 검색처럼 이름 바뀜을 파싱 경로로 따라간다.
    // 닿을 때 적어 두어, 알림마다 위치의 상위를 거슬러 오르며 셸에 묻지 않는다.
    private readonly List<byte[]> _savedSearches = [];

    public bool CanGoBack => _history.CanGoBack;

    public bool CanGoForward => _history.CanGoForward;

    // 마지막으로 닿은 위치다. 닿은 곳이 없으면 null이다.
    public byte[]? Current => _history.Current;

    // 지금 위치(검색 결과면 검색한 폴더)다. 닿은 곳이 없으면 null이다.
    // 고쳐 적기 전까지 같은 배열이고 고쳐 적은 칸은 새 배열이다. 부르는 쪽은 배열로 위치가 바뀌었는지 가린다(복사해 내놓지 않는다).
    public byte[]? Place => Current is { } current ? SearchAt(current)?.Origin ?? current : null;

    // 목록의 복사본이다. 칸마다 셸에 묻는 판정이 메시지를 돌리는 사이 목록이 바뀔 수 있다.
    public List<FolderSearch> Searches => [.. _searches];

    public List<byte[]> SavedSearches => [.. _savedSearches];

    public bool TryTarget(int step, [MaybeNullWhen(false)] out byte[] location) => _history.TryTarget(step, out location);

    public void Abandon() => _history.Abandon();

    // 막 닿은 곳은 대개 마지막에 만든 검색이라 뒤에서부터 찾는다. 이름이 같은 검색은 함께 두지 않아 찾는 순서가 결과를 바꾸지 않는다.
    // 비교가 메시지를 돌리는 사이 이름 바뀜이 목록을 바꿀 수 있어 복사본에서 찾고, 그 사이 빠진 검색은 돌려주지 않는다.
    public FolderSearch? SearchAt(byte[] location) =>
        _searches.ToList().FindLast(search => isSame(search.Results, location)) is { } found && _searches.Contains(found) ? found : null;

    // 새 검색을 적는다. 같은 이름의 앞 검색(replaced)은 뺀다. 탐색을 시작하지 못하면 RevertSearch로 되돌린다.
    public void AddSearch(FolderSearch search, FolderSearch? replaced)
    {
        _searches.RemoveAll(other => other == replaced);
        _searches.Add(search);
    }

    // 목록만 곧바로 되돌린다(메시지를 돌리지 않음). 되살린 앞 검색은 뒤이어 Prune으로 정리 규칙을 거친다.
    // 시키는 호출이 메시지를 돌리는 사이 이력이 갈라져 그 검색이 이력에서 사라졌을 수 있다.
    public void RevertSearch(FolderSearch search, FolderSearch? replaced)
    {
        _searches.Remove(search);
        if (replaced is not null)
        {
            _searches.Add(replaced);
        }
    }

    // 닿은 곳을 적고, 이 탭에서 만든 검색이면 그 검색을 돌려준다. mayArrive는 그곳에 닿을 수 있는 탐색이 있는지다(Prune).
    public FolderSearch? Arrive(byte[] location, Predicate<byte[]> mayArrive, Traveler traveler)
    {
        if (_history.Arrive(location, traveler))
        {
            Prune(mayArrive);
        }

        // 뒤로·앞으로나 같은 곳이면 이력의 칸(앞서 견준 배열)으로 찾는다. 알림의 위치는 매번 새 배열이라 견준 결과를 다시 쓰지 못한다.
        // 저장된 검색인지는 복사본에서 판정하고, 그 칸이 그 사이 고쳐 적히거나 지금 위치에서 밀려나지 않았을 때만 적는다.
        var place = _history.Current ?? location;
        var search = SearchAt(place);
        if (search is null && isSavedSearch(place) && !_savedSearches.ToList().Exists(saved => isSame(saved, place))
            && ReferenceEquals(_history.Current, place) && !_savedSearches.Contains(place))
        {
            _savedSearches.Add(place);
        }

        return search;
    }

    // 견주지 않고 새 이동으로 적는다(TravelHistory.Push).
    public void Push(byte[] location) => _history.Push(location);

    // 폴더의 이름 바뀜·지워짐을 적는다. 검색한 폴더가 옮겨져 버린 검색(stale)을 빼고, 지나온 위치를 고쳐 적으며(map),
    // 저장된 검색의 결과 위치도 옮긴다(movedSaved, 옮기지 않으면 null).
    // 버린 검색은 참조로 곧바로 뺀다(메시지를 돌리지 않음). 고쳐 적는 동안 닿은 곳을 버린 검색으로 알아보지 않게 한다.
    // 옮길 곳은 복사본에서 정하고(셸 판정이 메시지를 돌림), 적용은 그 사이 빠지지 않은 것에만 한다.
    // 저장된 검색은 이력을 고쳐 적은 뒤에 판정한다. 먼저 하면 그 판정 중 닿은 칸까지 이력의 고쳐 적기에 들어간다.
    public void Rewrite(IReadOnlyCollection<FolderSearch> stale, Func<byte[], byte[]> map, Func<byte[], byte[]?> movedSaved)
    {
        _searches.RemoveAll(stale.Contains);
        _history.Rewrite(map);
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
    }

    // 닿을 수 있는 곳(mayArrive)의 검색은 아직 이력에 없어 둔다.
    // 이력에 없는 검색은 이력이 갈라져 사라졌거나 닿지 못하고 끝난 검색이다. 남기면 그 이름을 차지해 이름이 같은 다른 폴더의 검색이 번호를 받는다.
    // 뒤로·앞으로는 이력을 바꾸지 않아 부르지 않는다. 닿지 못한 검색은 다음 새 이동에서 지운다.
    // 저장된 검색은 그 결과나 그 아래가 이력에 있을 때만 둔다.
    // 비교는 메시지를 돌려 그 사이 목록이 바뀔 수 있어(이름 바뀜 따라가기) 뺄 것을 복사본에서 정한 뒤 뺀다.
    // 이력과 두 목록은 첫 비교 전에 함께 복사한다(비교 중 이름 바뀜이 셋을 함께 고침).
    public void Prune(Predicate<byte[]> mayArrive)
    {
        var entries = _history.Snapshot();
        var searches = _searches.ToList();
        var savedSearches = _savedSearches.ToList();
        var stale = searches.FindAll(search => !entries.Exists(entry => isSame(entry, search.Results)) && !mayArrive(search.Results));
        var staleSaved = savedSearches.FindAll(saved => !entries.Exists(entry => isAtOrBelow(saved, entry)));
        _searches.RemoveAll(stale.Contains);
        _savedSearches.RemoveAll(staleSaved.Contains);
    }
}
