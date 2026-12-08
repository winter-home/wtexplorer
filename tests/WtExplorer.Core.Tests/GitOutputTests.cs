using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class GitOutputTests
{
    [Fact]
    public void 비교와_상태를_항목으로_합친다()
    {
        var changes = GitOutput.ParseDiff(string.Join('\0',
            ":100644 100644 aaaa bbbb M", "src/a b.cs",
            ":000000 100644 0000 0000 A", "새 파일.png",
            ":100644 000000 cccc 0000 D", "gone.txt",
            ":100644 100644 dddd eeee R087", "docs/old.md", "docs/\"new\".md",
            ":100644 100644 ffff ffff C75", "source.md", "copy.md",
            ":100644 100644 gggg 0000 M", "touched.txt",
            ":100644 100644 hhhh 0000 M", "touched.bin",
            ":100644 100644 pppp 0000 M", "reverted.txt",
            ":100644 100644 rrrr 0000 M", "saved-later.txt",
            ":100644 100644 iiii jjjj M", "conflict.cs",
            "3\t1\tsrc/a b.cs",
            "-\t-\t새 파일.png",
            "0\t5\tgone.txt",
            "2\t1\t", "docs/old.md", "docs/\"new\".md",
            "0\t0\t", "source.md", "copy.md",
            "-\t-\ttouched.bin",
            "1\t0\tsaved-later.txt",
            "4\t0\tconflict.cs",
            ""));

        var status = GitOutput.ParseStatus(string.Join('\0',
            "# branch.oid 1234567890abcdef",
            "# branch.head main",
            "1 .M N... 100644 100644 100644 aaaa bbbb src/a b.cs",
            "1 A. N... 000000 100644 100644 0000 kkkk 새 파일.png",
            "1 .D N... 100644 100644 000000 cccc cccc gone.txt",
            "1 D. N... 100644 000000 000000 dddd 0000 docs/old.md",
            "1 A. N... 000000 100644 100644 0000 eeee docs/\"new\".md",
            "1 A. N... 000000 100644 100644 0000 ffff copy.md",
            "1 MM N... 100644 100644 100644 pppp qqqq reverted.txt",
            "u UU N... 100644 100644 100644 100644 iiii llll mmmm conflict.cs",
            "u UD N... 100644 100644 000000 100644 nnnn oooo 0000 kept.cs",
            "? gone.txt",
            ""));

        Assert.True(status.HasHead);
        Assert.Equal(
            [
                new GitEntry("src/a b.cs", null, GitChange.Modified, 3, 1),
                new GitEntry("새 파일.png", null, GitChange.Added, null, null),
                new GitEntry("gone.txt", null, GitChange.Deleted, 0, 5),
                new GitEntry("docs/\"new\".md", "docs/old.md", GitChange.Renamed, 2, 1),
                new GitEntry("copy.md", "source.md", GitChange.Copied, 0, 0),
                new GitEntry("saved-later.txt", null, GitChange.Modified, 1, 0),
                new GitEntry("conflict.cs", null, GitChange.Conflicted, 4, 0),
                new GitEntry("kept.cs", null, GitChange.Conflicted, null, null),
                new GitEntry("gone.txt", null, GitChange.Untracked, null, null),
            ],
            GitOutput.Merge(status, changes));

        var empty = GitOutput.ParseStatus("# branch.oid (initial)\0# branch.head main\0");
        Assert.False(empty.HasHead);
        Assert.Empty(GitOutput.Merge(empty, GitOutput.ParseDiff("")));
    }

    [Theory]
    [InlineData(":100644 100644 aaaa bbbb M\0a.txt\0" + "1\t0\ta.txt")]
    [InlineData(":100644 100644 aaaa bbbb X\0a.txt\0")]
    [InlineData(":100644 100644 aaaa bbbb R100\0old.md\0")]
    [InlineData(":100644 100644 aaaa bbbb M\0a.txt\0" + "1\t0\tb.txt\0")]
    [InlineData(":100644 100644 aaaa bbbb M\0a.txt\0" + "x\t0\ta.txt\0")]
    [InlineData(":100644 100644 aaaa bbbb M\0a.txt\0" + "1\t0\ta.txt\0" + "2\t0\ta.txt\0")]
    public void 잘리거나_형식이_다른_비교_출력은_거절한다(string output) =>
        Assert.Throws<FormatException>(() => GitOutput.ParseDiff(output));

    [Theory]
    [InlineData("? a.txt\0")]
    [InlineData("# branch.oid abcd\0" + "1 .M N... 100644 100644 100644 aaaa bbbb\0")]
    [InlineData("# branch.oid abcd\0" + "u UU N... 100644 100644 100644 100644 gggg hhhh iiii\0")]
    [InlineData("# branch.oid abcd\0" + "2 R. N... 100644 100644 100644 eeee eeee R100 new.md\0old.md\0")]
    public void 잘리거나_형식이_다른_상태_출력은_거절한다(string output) =>
        Assert.Throws<FormatException>(() => GitOutput.ParseStatus(output));

    [Fact]
    public void git과_저장소는_정해진_자리에서만_찾는다()
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"tools\git.exe", @"C:\Git\cmd\git.exe", @"D:\Other\git.exe", @"D:\repo\.git" };

        Assert.Equal(@"C:\Git\cmd\git.exe", GitLookup.FindExecutable(@"tools; C:\Empty ;""C:\Git\cmd"";D:\Other", present.Contains));
        Assert.Null(GitLookup.FindExecutable(@".;tools", _ => true));
        Assert.True(GitLookup.IsInRepository(@"D:\repo\src\", present.Contains));
        Assert.True(GitLookup.IsInGitFolder(@"D:\repo\.git\modules\sub"));
        Assert.False(GitLookup.IsInGitFolder(@"D:\repo\.github"));
        Assert.False(GitLookup.IsInRepository(@"D:\other", present.Contains));
    }
}
