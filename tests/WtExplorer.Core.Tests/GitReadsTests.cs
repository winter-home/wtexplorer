using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class GitReadsTests
{
    private static readonly GitRepository Repository = new(@"C:\repo", @"C:\repo\.git\index", @"C:\repo\.git\logs\HEAD");
    private static readonly GitRepository Other = new(@"C:\other", @"C:\other\.git\index", @"C:\other\.git\logs\HEAD");
    private static readonly GitEntry[] Entries = [new("a.cs", null, GitChange.Modified, 1, 0)];

    private static GitReads Listed()
    {
        var reads = new GitReads();
        Assert.True(reads.Locate(@"C:\repo", force: true, null));
        Assert.True(reads.Find(reads.Read, Repository));
        reads.List(reads.Read, Entries);
        return reads;
    }

    [Fact]
    public void 같은_저장소는_다시_읽지_않고_다시_읽기_요청이면_읽는다()
    {
        var reads = Listed();

        Assert.False(reads.Locate(@"C:\repo", force: false, null));
        Assert.True(reads.Locate(@"C:\repo\src", force: false, null));
        Assert.False(reads.IsListShown);
        Assert.Same(Repository, reads.Found);
        Assert.False(reads.Find(reads.Read, Repository));
        Assert.True(reads.IsListShown);
        Assert.Same(Entries, reads.Entries);

        Assert.True(reads.Locate(@"C:\repo\src", force: true, null));
        Assert.True(reads.IsListShown);
        Assert.True(reads.IsReading);
        Assert.True(reads.Find(reads.Read, Repository));

        Assert.True(reads.Locate(@"C:\repo", force: false, null));
        Assert.True(reads.Find(reads.Read, Repository));
        reads.List(reads.Read, Entries);

        Assert.True(reads.Locate(@"C:\repo\src", force: false, null));
        Assert.True(reads.Find(reads.Read, Repository with { IndexPath = @"C:\elsewhere\index" }));
        Assert.Empty(reads.Entries);
    }

    [Fact]
    public void 읽을_폴더가_없는_동안에는_감시를_놓고_돌아오면_다시_읽는다()
    {
        var reads = Listed();

        Assert.False(reads.Locate(null, force: false, "열 수 없음"));
        Assert.Null(reads.Found);
        Assert.False(reads.IsListShown);
        Assert.Equal("열 수 없음", reads.Notice);
        Assert.Same(Entries, reads.Entries);

        Assert.True(reads.Locate(@"C:\repo", force: false, null));
        Assert.True(reads.Find(reads.Read, Repository));
    }

    [Fact]
    public void 읽는_동안_바뀌면_읽기를_버리지_않고_끝난_뒤_다시_읽는다()
    {
        var reads = Listed();
        Assert.True(reads.Change());

        Assert.True(reads.Locate(@"C:\repo", force: true, null));
        var read = reads.Read;
        Assert.True(reads.Find(read, Repository));
        Assert.False(reads.Change());
        reads.List(read, Entries);
        Assert.True(reads.TakeChange());
        Assert.False(reads.TakeChange());

        Assert.True(reads.Locate(@"C:\repo\src", force: false, null));
        Assert.False(reads.Change());
        Assert.True(reads.Find(reads.Read, Repository));
        reads.List(reads.Read, Entries);
        Assert.True(reads.TakeChange());

        Assert.True(reads.Locate(@"C:\repo", force: false, null));
        Assert.False(reads.Change());
        Assert.True(reads.Locate(@"C:\repo\src", force: false, null));
        Assert.True(reads.Find(reads.Read, Repository));
    }

    [Fact]
    public void 버려진_읽기의_결과와_실패는_상태를_바꾸지_않는다()
    {
        var reads = Listed();
        Assert.True(reads.Locate(@"C:\repo", force: true, null));
        var first = reads.Read;
        Assert.True(reads.Find(first, Repository));

        Assert.True(reads.Locate(@"C:\other", force: false, null));
        reads.List(first, []);
        reads.Fail(first, "실패");
        Assert.False(reads.Find(first, Repository));
        Assert.Same(Entries, reads.Entries);
        Assert.Null(reads.Notice);
        Assert.True(reads.IsReading);

        Assert.True(reads.Find(reads.Read, Other));
        Assert.Empty(reads.Entries);
        reads.Stop();
        reads.List(reads.Read - 1, Entries);
        Assert.Empty(reads.Entries);
        Assert.False(reads.IsReading);
    }

    [Fact]
    public void 목록_읽기가_실패해도_판정한_저장소는_남는다()
    {
        var reads = Listed();
        Assert.True(reads.Locate(@"C:\repo", force: true, null));
        Assert.True(reads.Find(reads.Read, Repository));
        reads.Fail(reads.Read, "시간 초과");
        Assert.Same(Repository, reads.Found);
        Assert.Null(reads.Listed);
        Assert.Empty(reads.Entries);
        Assert.Equal("시간 초과", reads.Notice);

        Assert.True(reads.Locate(@"C:\repo", force: true, null));
        reads.Fail(reads.Read, "저장소 아님");
        Assert.Null(reads.Found);
    }
}
