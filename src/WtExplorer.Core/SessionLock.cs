namespace WtExplorer.Core;

// 세션 폴더를 한 프로세스만 쓰게 하는 잠금이다(docs/wiki/session.md). 폴더를 가리키는 표기, 로그온 세션, 권한이 달라도 같은 파일이다.
public sealed class SessionLock : IDisposable
{
    public const string FileName = "session.lock";

    private const int ERROR_SHARING_VIOLATION = unchecked((int)0x80070020);
    private const int ERROR_FILE_EXISTS = unchecked((int)0x80070050);

    private readonly FileStream _file;

    private SessionLock(FileStream file) => _file = file;

    // 다른 프로세스가 쥐고 있으면 null이다. 접근이 거부되면 UnauthorizedAccessException을 던진다.
    // 앞의 프로세스가 놓아 지워지는 중인 파일도 잠시 거부되므로, 부르는 쪽은 거부가 이어질 때만 권한이 없는 것으로 본다.
    // 폴더를 만들 수 없는 등 다른 까닭이면 그 예외를 그대로 던진다.
    public static SessionLock? Acquire(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName);
        try
        {
            // 이 실행이 만든 파일만 닫을 때 지운다. 강제 종료로 핸들이 닫혀도 지워진다.
            return new SessionLock(new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
        }
        catch (IOException e) when (e.HResult == ERROR_FILE_EXISTS)
        {
        }

        try
        {
            // 이 앱이 만들지 않은 같은 이름의 파일은 지우지 않는다.
            return new SessionLock(new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1));
        }
        catch (FileNotFoundException)
        {
            // 쥐고 있던 프로세스가 그 사이 놓았다. 다시 시도하면 맡는다.
            return null;
        }
        catch (IOException e) when (e.HResult == ERROR_SHARING_VIOLATION)
        {
            return null;
        }
    }

    public void Dispose() => _file.Dispose();
}
