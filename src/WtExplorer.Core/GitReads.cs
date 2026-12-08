namespace WtExplorer.Core;

// 감시할 index와 HEAD 이동 기록은 worktree·서브모듈이면 작업 트리 밖에 있다.
public sealed record GitRepository(string Root, string IndexPath, string HeadLogPath);

// 읽기마다 번호를 매겨 지금 번호가 아닌 읽기의 결과·실패는 버린다. 번호는 읽기를 시작하거나 읽을 폴더를 잃거나 멈출 때 바뀌며,
// 그때 앞 읽기를 취소하는 것은 부르는 쪽이 맡는다.
public sealed class GitReads
{
    private bool _isStale;
    private bool _isListing;
    private string? _folder;

    public int Read { get; private set; }

    // 판정한 저장소와 목록을 읽은 저장소를 나눠 둔다. 목록 읽기가 실패해도 판정한 저장소는 남아 그 변경을 따라갈 수 있다.
    public GitRepository? Found { get; private set; }

    public GitRepository? Listed { get; private set; }

    public IReadOnlyList<GitEntry> Entries { get; private set; } = [];

    public bool IsListShown { get; private set; }

    public bool IsReading { get; private set; }

    public string? Notice { get; private set; }

    // 다시 읽기 요청은 읽을 폴더가 없거나 그 읽기가 버려져도 남아, 뒤 읽기가 같은 저장소라는 이유로 건너뛰지 않는다.
    // 폴더·루트는 대소문자를 가려 비교한다. 대소문자를 구분하는 폴더에서는 이름만 같은 다른 저장소일 수 있고, 같은 곳을 다르게 보면 한 번 더 읽을 뿐이다.
    public bool Locate(string? folder, bool force, string? notice)
    {
        _isStale |= force;
        if (folder is null)
        {
            Read++;
            _folder = null;
            Found = null;
            IsListShown = false;
            IsReading = false;
            Notice = notice;
            return false;
        }

        var isMoved = !string.Equals(folder, _folder, StringComparison.Ordinal);
        if (!force && !isMoved)
        {
            return false;
        }

        Read++;
        _folder = folder;
        if (isMoved)
        {
            Found = null;
            IsListShown = false;
        }

        _isListing = false;
        IsReading = true;
        Notice = null;
        return true;
    }

    // 목록을 읽어야 하면 참이다. 같은 저장소 안에서 폴더만 옮긴 것이면 읽어 둔 목록이 그대로 맞다.
    public bool Find(int read, GitRepository repository)
    {
        if (read != Read)
        {
            return false;
        }

        Found = repository;
        if (!string.Equals(Listed?.Root, repository.Root, StringComparison.Ordinal))
        {
            Listed = null;
            Entries = [];
            IsListShown = false;
        }

        if (!_isStale && Listed is not null)
        {
            IsReading = false;
            IsListShown = true;
            return false;
        }

        _isListing = true;
        return true;
    }

    public void List(int read, IReadOnlyList<GitEntry> entries)
    {
        if (read != Read)
        {
            return;
        }

        Listed = Found;
        Entries = entries;
        _isStale = false;
        IsReading = false;
        IsListShown = true;
    }

    public void Fail(int read, string notice)
    {
        if (read != Read)
        {
            return;
        }

        if (!_isListing)
        {
            Found = null;
        }

        Listed = null;
        Entries = [];
        IsListShown = false;
        IsReading = false;
        Notice = notice;
    }

    // 멈춘 동안에는 위치도 변경도 따라가지 않으므로 다시 시작할 때 지금 폴더를 처음부터 판정하고 목록도 다시 읽는다.
    public void Stop() => Locate(null, force: true, Notice);
}
