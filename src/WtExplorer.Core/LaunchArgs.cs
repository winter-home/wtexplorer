namespace WtExplorer.Core;

// 실행 인자를 푼 것이다. Dark가 null이면 시스템의 모드를 따른다.
// SessionDirectory가 null이면 세션 폴더 인자를 줬는데 값을 알 수 없는 것이다. 그 실행은 저장하지 않는다.
// 기본 폴더로 넘어가면 실제 세션을 건드리지 않으려고 준 인자가 실제 세션을 열게 된다.
public sealed record LaunchArgs(bool? Dark, string? SessionDirectory, IReadOnlyList<string> Paths)
{
    private const string SessionOption = "--session-dir";

    // 경로는 실행한 프로세스의 현재 폴더로 완전한 경로로 바꾼다. 실행 중인 프로세스에 넘기면 그쪽의 현재 폴더는 다르다.
    public static LaunchArgs Parse(IReadOnlyList<string> args, string? defaultSessionDirectory, string currentDirectory)
    {
        var dark = args.Contains("--dark") ? true : args.Contains("--light") ? (bool?)false : null;

        // 세션 폴더 인자를 두 번 주면 어느 것인지 알 수 없다. 옵션 뒤의 값은 어느 경우든 경로로 보지 않는다.
        var options = Enumerable.Range(0, args.Count).Where(index => args[index].StartsWith(SessionOption, StringComparison.Ordinal)).ToList();
        var option = options.Count > 0 ? options[0] : -1;
        var value = option < 0 ? null : args.ElementAtOrDefault(option + 1);
        var hasValue = options.Count == 1 && args[option] == SessionOption && !string.IsNullOrWhiteSpace(value) && !value.StartsWith("--", StringComparison.Ordinal);
        var sessionDirectory = option < 0 ? defaultSessionDirectory : hasValue ? FullPath(value!, currentDirectory) : null;

        var paths = args
            .Where((arg, index) => !arg.StartsWith("--", StringComparison.Ordinal) && !options.Contains(index - 1) && arg.Trim().Length > 0)
            .Select(arg => ResolvePath(arg, currentDirectory))
            .ToList();
        return new LaunchArgs(dark, sessionDirectory, paths);
    }

    // 「shell:」 이름, 「::{…}」 같은 셸 이름(드라이브 문자 자리 밖에 「:」가 든 글자)은 그대로 둔다. 「C:하위」 같은 드라이브 상대 경로는 푼다.
    // 환경 변수는 여기서만 푼다(받는 쪽은 다시 풀지 않는다). 먼저 풀지 않으면 「%USERPROFILE%\…」가 현재 폴더 아래로 붙는다.
    private static string ResolvePath(string arg, string currentDirectory)
    {
        // 앞뒤 공백도 이름의 일부일 수 있어 자르지 않는다.
        var text = Environment.ExpandEnvironmentVariables(arg);
        return text.Contains(':') && !IsDrivePath(text) ? text : FullPath(text, currentDirectory) ?? text;
    }

    private static bool IsDrivePath(string path) => path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';

    private static string? FullPath(string path, string currentDirectory)
    {
        try
        {
            // 다른 드라이브의 드라이브 상대 경로는 그 드라이브의 현재 폴더(프로세스가 드라이브마다 기억함)를 따른다.
            return IsDrivePath(path) && !Path.IsPathFullyQualified(path) && !string.Equals(Path.GetPathRoot(currentDirectory), path[..2] + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(path, currentDirectory);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }
}
