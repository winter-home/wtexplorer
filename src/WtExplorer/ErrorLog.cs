using System.IO;
using System.Runtime.CompilerServices;
using WtExplorer.Core;

namespace WtExplorer;

// 처리되지 않은 예외와 네이티브가 부르는 경계에서 난 예외를 세션 폴더의 기록 파일에 남긴다.
internal static class ErrorLog
{
    private static readonly Lock Gate = new();
    private static string? _directory;

    // 바로 앞 기록의 내용과, 그 뒤 같은 내용이 다시 난 횟수다. 그릴 때마다 같은 예외가 나면 상한을 채워 처음 원인을 밀어내지 않게 한다.
    private static string? _last;
    private static int _repeats;

    public static string? FilePath => _directory is null ? null : Path.Combine(_directory, ErrorLogFile.FileName);

    // 세션 폴더를 알 수 없는 실행은 남기지 않는다.
    public static void Start(string? directory)
    {
        lock (Gate)
        {
            _directory = directory;
        }
    }

    // 세션 폴더의 잠금을 놓기 전에 부른다. 쓰던 기록이 끝난 뒤에 돌아와, 그 폴더를 이어받은 실행의 기록과 섞이지 않는다.
    public static void Stop()
    {
        lock (Gate)
        {
            if (_directory is { } directory && _repeats > 0)
            {
                ErrorLogFile.Append(directory, Repeated());
            }

            _directory = null;
            _last = null;
            _repeats = 0;
        }
    }

    private static string Repeated() => $"(앞 기록이 {_repeats}번 더 났다){Environment.NewLine}{Environment.NewLine}";

    // 남겼으면 참이다.
    public static bool Write(Exception exception, string where)
    {
        var time = DateTime.Now;
        string text;
        try
        {
            text = exception.ToString();
        }
        catch (Exception)
        {
            // 예외 형식이 내용을 만들다 다시 던질 수 있다. 그래도 부른 쪽의 처리(계속 실행, 실패 값)는 이어져야 한다.
            text = exception.GetType().FullName ?? "";
        }

        var body = $"{where}{Environment.NewLine}{text}";
        lock (Gate)
        {
            if (_directory is not { } directory)
            {
                return false;
            }

            if (body == _last)
            {
                _repeats++;
                return true;
            }

            var repeated = _repeats > 0 ? Repeated() : "";
            if (!ErrorLogFile.Append(directory, $"{repeated}[{time:yyyy-MM-dd HH:mm:ss.fff}] {body}{Environment.NewLine}{Environment.NewLine}"))
            {
                return false;
            }

            _last = body;
            _repeats = 0;
            return true;
        }
    }

    // 네이티브가 부르는 경계(COM 콜백, 서브클래스·훅 프로시저, 스레드·작업 진입점)에서 난 예외는 기록 없이 사라지거나 앱을 끝낸다. 경계에서 받아 남긴다.
    // 실패 값과 이어 할 처리가 경계마다 달라, HRESULT를 돌려주는 COM 콜백은 이것으로, 그 밖은 그 자리의 catch로 받는다.
    // 셸이나 관리 코드를 부르는 본문이 있는 콜백을 감싼다. 필드만 바꾸거나, 메시지 처리로 넘기거나, 실패를 결과 코드로 주는(PreserveSig) 셸 호출로 넘기기만 하는 콜백은 감싸지 않는다.
    public static int Guard(Func<int> callback, int failed, [CallerMemberName] string where = "")
    {
        try
        {
            return callback();
        }
        catch (Exception exception)
        {
            Write(exception, where);
            return failed;
        }
    }
}
