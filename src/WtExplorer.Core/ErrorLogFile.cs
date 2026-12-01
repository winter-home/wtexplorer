using System.Text;

namespace WtExplorer.Core;

// 예기치 못한 오류를 남기는 파일이다(docs/wiki/session.md). 오래 써도 커지지 않게 상한을 넘으면 직전 한 벌만 남긴다.
public static class ErrorLogFile
{
    public const string FileName = "error.log";
    public const string OldFileName = "error.old.log";
    public const long MaxBytes = 1 << 20;

    // 쓰지 못해도 예외를 내지 않는다. 기록하다 난 오류가 앱을 멈추게 해서는 안 된다.
    public static bool Append(string directory, string entry)
    {
        try
        {
            var path = Path.Combine(directory, FileName);
            if (new FileInfo(path) is { Exists: true } file && file.Length + Encoding.UTF8.GetByteCount(entry) > MaxBytes)
            {
                File.Move(path, Path.Combine(directory, OldFileName), overwrite: true);
            }

            File.AppendAllText(path, entry, Encoding.UTF8);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
