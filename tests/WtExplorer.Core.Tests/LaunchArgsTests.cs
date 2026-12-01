using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class LaunchArgsTests
{
    private const string Here = @"C:\work\here";

    [Fact]
    public void 경로는_실행한_곳의_폴더로_풀고_세션_폴더_값은_경로로_보지_않는다()
    {
        Environment.SetEnvironmentVariable("WT_TEST_ROOT", @"E:\r");
        var args = LaunchArgs.Parse(
            ["--dark", "--session-dir", @"..\s", "sub", " 앞 공백", @"D:\x", "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", @"%WT_TEST_ROOT%\y", "C:sub"], @"C:\default", Here);
        Environment.SetEnvironmentVariable("WT_TEST_ROOT", null);
        Assert.True(args.Dark);
        Assert.Equal(@"C:\work\s", args.SessionDirectory);
        Assert.Equal([@"C:\work\here\sub", @"C:\work\here\ 앞 공백", @"D:\x", "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", @"E:\r\y", @"C:\work\here\sub"], args.Paths);

        Assert.Equal(@"C:\default", LaunchArgs.Parse([], @"C:\default", Here).SessionDirectory);
    }

    [Theory]
    [InlineData("--session-dir")]
    [InlineData("--session-dir", "--light")]
    [InlineData("--session-dir", " ")]
    [InlineData(@"--session-dir=C:\s")]
    [InlineData("--session-dir", "a", "--session-dir", "b")]
    public void 값을_알_수_없는_세션_폴더_인자는_기본_폴더로_넘어가지_않는다(params string[] args) =>
        Assert.Null(LaunchArgs.Parse(args, @"C:\default", Here).SessionDirectory);
}
