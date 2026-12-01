using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public sealed class ErrorLogFileTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("wtexplorer-log-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public void 이번_기록으로_상한을_넘으면_직전_한_벌만_남기고_새로_쓴다()
    {
        var path = Path.Combine(_directory.FullName, ErrorLogFile.FileName);
        File.WriteAllText(path, new string('a', (int)ErrorLogFile.MaxBytes - 3));

        Assert.True(ErrorLogFile.Append(_directory.FullName, "새 기록"));
        Assert.Equal("새 기록", File.ReadAllText(path));
        Assert.Equal(ErrorLogFile.MaxBytes - 3, new FileInfo(Path.Combine(_directory.FullName, ErrorLogFile.OldFileName)).Length);
    }

    [Fact]
    public void 쓸_수_없는_곳이어도_예외를_내지_않는다() =>
        Assert.False(ErrorLogFile.Append(Path.Combine(_directory.FullName, "없는 폴더"), "기록"));
}
