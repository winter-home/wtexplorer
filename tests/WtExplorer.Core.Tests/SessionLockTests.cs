using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public sealed class SessionLockTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("wtexplorer-lock-");

    public void Dispose() => _directory.Delete(recursive: true);

    private string LockPath => Path.Combine(_directory.FullName, SessionLock.FileName);

    [Fact]
    public void 쥔_동안_다른_실행은_맡지_못하고_놓으면_파일이_없어진다()
    {
        using (var held = SessionLock.Acquire(_directory.FullName))
        {
            Assert.NotNull(held);
            Assert.Null(SessionLock.Acquire(_directory.FullName));
        }

        Assert.False(File.Exists(LockPath));
        using var again = SessionLock.Acquire(_directory.FullName);
        Assert.NotNull(again);
    }

    [Fact]
    public void 이_앱이_만들지_않은_같은_이름의_파일은_지우지_않는다()
    {
        File.WriteAllText(LockPath, "다른 도구");
        using (var held = SessionLock.Acquire(_directory.FullName))
        {
            Assert.NotNull(held);
        }

        Assert.Equal("다른 도구", File.ReadAllText(LockPath));
    }

    [Fact]
    public void 열_권한이_없으면_쥔_것과_구분해_알린다()
    {
        File.WriteAllText(LockPath, "");
        File.SetAttributes(LockPath, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => SessionLock.Acquire(_directory.FullName));
        }
        finally
        {
            File.SetAttributes(LockPath, FileAttributes.Normal);
        }
    }
}
