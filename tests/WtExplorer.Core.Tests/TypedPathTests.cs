using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class TypedPathTests
{
    [Fact]
    public void 넣은_글자를_셸에_넘길_꼴로_정리하고_쓸_수_없으면_거절한다()
    {
        Assert.Equal(@"C:\Windows", TypedPath.Clean("\" C:\\Windows \""));
        Assert.Equal(@"C:\Users", TypedPath.Clean("C:/Windows/../Users"));
        Assert.Equal(Environment.GetEnvironmentVariable("windir"), TypedPath.Clean("%windir%"));
        Assert.Equal(@"내 PC\", TypedPath.Clean(@"내 PC\"));

        Assert.Null(TypedPath.Clean("\"\""));
        Assert.Null(TypedPath.Clean(@"C:\" + new string('a', 40000)));
    }
}
