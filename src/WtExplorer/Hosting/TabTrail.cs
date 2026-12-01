using System.Windows.Media;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 한 탭이 지나온 위치와 그 탭에서 만든 검색이다. 뷰(ExplorerHost)와 따로 두어 뷰를 해제해도 탭에 남는다.
internal sealed class TabTrail
{
    // 닿은 저장된 검색(.search-ms)의 결과 위치다. 그 아래도 이 탭이 만든 검색처럼 이름 바뀜을 파싱 경로로 따라간다.
    // 닿을 때 적어 두어, 알림마다 위치의 상위를 거슬러 오르며 셸에 묻지 않는다.
    private readonly List<byte[]> _savedSearches = [];

    // 위치는 PIDL 바이트로 적는다. 경로 문자열이 없는 가상 폴더도 그대로 돌아갈 수 있다.
    // 검색 폴더도 PIDL만 적힌다. 그것이 어느 검색인지는 Searches가 안다.
    public TravelHistory<byte[]> History { get; } = new(Native.ILIsEqual);

    // 이 탭에서 만든 검색 폴더다. 닿은 곳이 검색 결과인지와 어느 검색인지를 여기서 찾는다.
    // 뒤로·앞으로나 주소 줄의 단계로 다시 닿을 수 있고, 탐색은 요청한 순서대로 끝난다는 보장이 없다.
    // 셸의 비교로 찾는다. 뷰가 알리는 PIDL은 만든 것과 바이트가 다르다.
    public List<FolderSearch> Searches { get; } = [];

    // 마지막으로 닿은 위치의 아이콘이다.
    public ImageSource? Icon { get; set; }

    public FolderSearch? SearchAt(byte[] location) => Searches.Find(search => Native.ILIsEqual(search.Results, location));

    // 닿은 곳이 이 탭에서 만든 검색이면 그 검색을 돌려준다.
    public FolderSearch? Arrive(byte[] location, byte[]? pending)
    {
        if (History.Arrive(location))
        {
            Prune(pending);
        }

        var search = SearchAt(location);
        if (search is null && ShellPath.IsSavedSearch(location) && !_savedSearches.Exists(saved => Native.ILIsEqual(saved, location)))
        {
            _savedSearches.Add(location);
        }

        return search;
    }

    // 폴더 from의 이름이 to로 바뀌었거나(to가 null이면) 지워졌다. 이름이 바뀌면 지나온 위치를 고쳐 적어 뒤로·앞으로 그곳에 갈 수 있게 한다.
    // 뷰가 지금 위치를 옮길 때 쓸 판정을 돌려준다.
    public TrailMove Follow(byte[] from, byte[]? to)
    {
        var move = new TrailMove(from, to, Searches, _savedSearches);
        Searches.RemoveAll(move.Stale.Contains);
        History.Rewrite(entry => move.Unsearched(entry) is var place && move.Moved(place) is { } moved ? moved : place);

        // 저장된 검색 파일이 든 폴더의 이름이 바뀌면 고쳐 적은 이력이 새 이름 아래를 가리키므로, 그 아래를 알아보도록 결과 위치도 고친다.
        for (var at = 0; at < _savedSearches.Count; at++)
        {
            if (to is not null && ShellPath.Below(from, _savedSearches[at]) is { } below)
            {
                _savedSearches[at] = ShellPath.Join(to, below);
            }
        }

        return move;
    }

    // 뷰가 끝났다. 끝나지 않은 뒤로·앞으로와 가는 중이던 검색은 알림 없이 끝난 것이다.
    // 남기면 다음 뷰의 뒤로·앞으로가 막히고, 검색이 이름을 차지한다.
    public void Detach()
    {
        History.Abandon();
        Prune(pending: null);
    }

    // 가는 중인 곳(pending)은 아직 이력에 없어 둔다.
    // 이력에 없는 검색은 이력이 갈라져 사라졌거나 닿지 못하고 끝난 검색이다. 남기면 그 이름을 차지해 이름이 같은 다른 폴더의 검색이 번호를 받는다.
    // 뒤로·앞으로는 이력을 바꾸지 않아 부르지 않는다. 닿지 못한 검색은 다음 새 이동에서 지운다.
    // 저장된 검색은 그 결과나 그 아래가 이력에 있을 때만 둔다.
    private void Prune(byte[]? pending)
    {
        Searches.RemoveAll(search => !History.Exists(entry => Native.ILIsEqual(entry, search.Results)) && !(pending is not null && Native.ILIsEqual(pending, search.Results)));
        _savedSearches.RemoveAll(saved => !History.Exists(entry => ShellPath.Below(saved, entry) is not null));
    }
}

// 폴더 From의 이름 바뀜·지워짐에 따라 위치를 옮기는 판정이다.
// 검색 결과에서 연 폴더는 PIDL로는 그 폴더의 아래로 보이지 않고, 셸도 검색 폴더 쪽으로는 알리지 않는다. 탭의 경로는 파싱 경로로 따라가므로(창의 FollowPaths)
// 검색 결과 아래의 위치는 파싱 경로로 판정한다. 라이브러리 등은 셸이 그 이름 공간으로도 알려 PIDL로 따라가며 그 이름 공간에 남는다(탐색기와 같다).
// 파싱 경로로 먼저 옮기면 그 알림을 놓쳐 실제 폴더 쪽 이름 공간으로 바뀐다.
internal sealed class TrailMove
{
    private readonly byte[] _from;
    private readonly byte[]? _to;
    private readonly List<byte[]> _searches;
    private readonly string? _fromPath;
    private readonly string? _toPath;

    public TrailMove(byte[] from, byte[]? to, List<FolderSearch> searches, List<byte[]> savedSearches)
    {
        _from = from;
        _to = to;
        _searches = [.. searches.Select(search => search.Results), .. savedSearches];
        _fromPath = _searches.Count > 0 ? ShellPath.FileSystemPathOf(from) : null;
        _toPath = _fromPath is null || to is null ? null : ShellPath.FileSystemPathOf(to);

        // 검색 폴더는 만들 때의 폴더가 범위로 박혀 있어 고쳐 적지 못한다. 그 검색은 버리고, 그 결과를 가리키던 곳은 검색한 폴더로 본다.
        Stale = searches.FindAll(search => IsBelow(search.Origin));
    }

    // 버린 검색이다(검색한 폴더가 옮겨짐).
    public List<FolderSearch> Stale { get; }

    public bool IsBelow(byte[] location) =>
        ShellPath.Below(_from, location) is not null || SearchedPath(location) is { } path && TabPath.IsAtOrBelow(path, _fromPath!);

    // 이름이 바뀐 뒤의 위치다. 지워졌거나 옮겨지지 않는 위치면 null이다.
    public byte[]? Moved(byte[] location) =>
        _to is null ? null
        : ShellPath.Below(_from, location) is { } below ? ShellPath.Join(_to, below)
        : _toPath is not null && SearchedPath(location) is { } path ? ShellPath.Moved(location, path, _fromPath!, _to, _toPath)
        : null;

    // 버린 검색의 결과이면 그 검색한 폴더다.
    public byte[] Unsearched(byte[] location) => Stale.Find(search => Native.ILIsEqual(search.Results, location))?.Origin ?? location;

    private string? SearchedPath(byte[] location) =>
        _fromPath is not null && _searches.Exists(results => ShellPath.Below(results, location) is not null) ? ShellPath.FileSystemPathOf(location) : null;
}

// 폴더(Origin)와 그 아래에서 글자(Query)로 찾은 검색이다. Results는 그 결과를 보이는 검색 폴더다.
internal sealed record FolderSearch(string Query, byte[] Origin, byte[] Results);
