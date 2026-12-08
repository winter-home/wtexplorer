using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using WtExplorer.Core;

namespace WtExplorer.Git;

internal enum GitProblem
{
    NotInstalled,
    NotRepository,
    Failed,
    TimedOut,
}

internal sealed class GitException(GitProblem problem, string message) : Exception(message)
{
    public GitProblem Problem { get; } = problem;
}

internal static class GitRunner
{
    // 큰 저장소(Unreal 등)는 fsmonitor 없이 첫 status가 수십 초 걸린다.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    // 앱이 물려받은 환경 변수가 저장소를 정하면 탭 폴더와 다른 저장소를 읽는다.
    private static readonly string[] RepositoryVariables = ["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_SHALLOW_FILE"];

    // 프로세스의 PATH는 실행 중에 바뀌지 않는다.
    private static readonly Lazy<string?> Executable = new(() => GitLookup.FindExecutable(Environment.GetEnvironmentVariable("PATH"), File.Exists));

    // 파일 확인(PATH, 상위 폴더의 .git)이 네트워크 폴더에서 멈출 수 있어 호출한 스레드(UI)에서 돌리지 않는다.
    public static Task<GitRepository> FindAsync(string folder, CancellationToken token) => Task.Run(() => FindHereAsync(folder, token), token);

    public static Task<IReadOnlyList<GitEntry>> ReadAsync(GitRepository repository, bool showsUntracked, CancellationToken token) =>
        Task.Run(() => ReadHereAsync(repository, showsUntracked, token), token);

    private static async Task<GitRepository> FindHereAsync(string folder, CancellationToken token)
    {
        // 지워진 폴더나 ZIP처럼 디렉터리가 아닌 곳은 git을 그 폴더에서 띄울 수조차 없어 실행 실패로 섞인다.
        if (!Directory.Exists(folder) || GitLookup.IsInGitFolder(folder))
        {
            throw new GitException(GitProblem.NotRepository, $"Git 작업 트리가 아닙니다: {folder}");
        }

        var (exit, output, error) = await RunAsync(folder, ["rev-parse", "--path-format=absolute", "--show-toplevel", "--git-path", "index", "--git-path", "logs/HEAD"], token);
        if (exit != 0)
        {
            throw new GitException(GitLookup.IsInRepository(folder, Path.Exists) ? GitProblem.Failed : GitProblem.NotRepository, error);
        }

        var lines = output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        if (lines.Length != 3 || lines.Any(line => !Path.IsPathFullyQualified(line) || line.Contains('\0')))
        {
            throw new FormatException($"git rev-parse 출력을 읽지 못했습니다.\n{output}");
        }

        // git 경로는 폴더 기준 상대 경로면 폴더의 대소문자·정션에 따라 같은 저장소도 달라 보여, git이 푼 절대 경로로 받는다.
        return new GitRepository(Path.GetFullPath(lines[0]), Path.GetFullPath(lines[1]), Path.GetFullPath(lines[2]));
    }

    private static async Task<IReadOnlyList<GitEntry>> ReadHereAsync(GitRepository repository, bool showsUntracked, CancellationToken token)
    {
        var status = GitOutput.ParseStatus(await RunCheckedAsync(repository.Root, GitOutput.StatusArguments(showsUntracked), token));

        // 커밋이 없으면 HEAD 대신 빈 트리와 견준다. 빈 트리의 이름은 저장소의 해시 형식(SHA-1·SHA-256)마다 달라 git에 묻는다.
        var baseline = status.HasHead ? "HEAD" : (await RunCheckedAsync(repository.Root, ["hash-object", "-t", "tree", "--stdin"], token)).Trim();
        var changes = GitOutput.ParseDiff(await RunCheckedAsync(repository.Root, GitOutput.DiffArguments(baseline), token));
        return GitOutput.Merge(status, changes);
    }

    private static async Task<string> RunCheckedAsync(string directory, IReadOnlyList<string> arguments, CancellationToken token, Stream? destination = null)
    {
        var (exit, output, error) = await RunAsync(directory, arguments, token, destination);
        return exit == 0 ? output : throw new GitException(GitProblem.Failed, error.Length > 0 ? error : $"git {arguments[0]} 실패 ({exit})");
    }

    // difftool은 diff.tool이 없으면 merge.tool을 쓴다. 값이 없는 것(종료 코드 1)과 설정을 읽지 못한 실패는 가른다.
    public static async Task<string?> DiffToolAsync(GitRepository repository)
    {
        foreach (var name in new[] { "diff.tool", "merge.tool" })
        {
            var (exit, output, error) = await RunAsync(repository.Root, ["config", "--get", name], CancellationToken.None);
            if (exit == 0 && output.Trim() is { Length: > 0 } tool)
            {
                return tool;
            }

            if (exit is not (0 or 1))
            {
                throw new GitException(GitProblem.Failed, error.Length > 0 ? error : $"git config 실패 ({exit})");
            }
        }

        return null;
    }

    // 꺼낸 내용은 글자로 풀지 않고 그대로 쓴다. 바이너리 파일도 비교 도구가 받는다.
    public static Task WriteAsync(GitRepository repository, IReadOnlyList<string> arguments, Stream destination) =>
        RunCheckedAsync(repository.Root, arguments, CancellationToken.None, destination);

    // 비교 도구는 사용자가 닫을 때까지 떠 있어 시간 제한 없이 기다린다. 성공으로 볼 종료 코드는 인자마다 달라 부르는 쪽이 가린다.
    public static async Task<(int Exit, string Error)> ShowDiffAsync(GitRepository repository, IReadOnlyList<string> arguments)
    {
        Process process;
        try
        {
            process = Process.Start(StartInfo(repository.Root, arguments, capturesOutput: false))!;
        }
        catch (Win32Exception e)
        {
            throw new GitException(GitProblem.Failed, e.Message);
        }

        using (process)
        using (process.StandardError)
        {
            process.StandardInput.Close();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, error.Trim() is { Length: > 0 } text ? text : $"git difftool 실패 ({process.ExitCode})");
        }
    }

    // 안에서 git을 부르는 외부 도구도 앱의 git 실행과 같은 저장소를 보게 한다.
    public static void ClearRepository(ProcessStartInfo start)
    {
        foreach (var variable in RepositoryVariables)
        {
            start.Environment.Remove(variable);
        }
    }

    // 받지 않는 출력은 파이프로 잇지 않는다. 읽지 않는 파이프가 차면 띄운 도구가 멈춘다.
    private static ProcessStartInfo StartInfo(string directory, IReadOnlyList<string> arguments, bool capturesOutput = true)
    {
        var start = new ProcessStartInfo(Executable.Value ?? throw new GitException(GitProblem.NotInstalled, "PATH에서 git.exe를 찾지 못했습니다."))
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = capturesOutput,
            RedirectStandardError = true,
            StandardOutputEncoding = capturesOutput ? new UTF8Encoding(false) : null,
            StandardErrorEncoding = new UTF8Encoding(false),
        };

        // 뒤에서 읽는 status가 index를 다시 쓰면 그 변경을 감시가 다시 받아 끝없이 읽고, 사용자의 git 작업과 index.lock을 다툰다.
        start.ArgumentList.Add("--no-optional-locks");

        // git diff는 --no-optional-locks와 별개로 수정 시각만 바뀐 파일을 보면 index를 고쳐 쓴다.
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("diff.autoRefreshIndex=false");
        ClearRepository(start);
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(string directory, IReadOnlyList<string> arguments, CancellationToken token, Stream? destination = null)
    {
        var start = StartInfo(directory, arguments);

        // 앞의 파일 확인(폴더, PATH)이 네트워크 폴더에서 오래 걸리는 사이 취소됐으면 git을 띄우지 않는다. 띄운 뒤에야 취소가 프로세스를 끝낸다.
        token.ThrowIfCancellationRequested();
        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (Win32Exception e)
        {
            throw new GitException(GitProblem.Failed, e.Message);
        }

        // Process.Dispose는 꺼내 준 출력 스트림을 닫지 않아, 직접 닫지 않으면 호출마다 파이프 핸들이 GC 때까지 남는다.
        using (process)
        using (process.StandardOutput)
        using (process.StandardError)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(Limit);
            process.StandardInput.Close();
            var output = destination is null ? process.StandardOutput.ReadToEndAsync(limit.Token) : CopyAsync(process.StandardOutput.BaseStream, destination, limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            try
            {
                await process.WaitForExitAsync(limit.Token);
                return (process.ExitCode, await output, (await error).Trim());
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException)
                {
                    // 그사이 끝났거나 자식 일부를 멈추지 못해도 취소·시간 초과로 끝내야 부르는 쪽이 다음 읽기로 넘어간다.
                }

                // 읽던 작업의 실패를 받지 않고 두면 관찰되지 않은 작업 예외로 오류 기록에 남는다.
                await ((Task)Task.WhenAll(output, error)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                token.ThrowIfCancellationRequested();
                throw new GitException(GitProblem.TimedOut, $"git {arguments[0]}이(가) {Limit.TotalMinutes}분 안에 끝나지 않았습니다.");
            }
        }
    }

    private static async Task<string> CopyAsync(Stream source, Stream destination, CancellationToken token)
    {
        await source.CopyToAsync(destination, token);
        return "";
    }
}
