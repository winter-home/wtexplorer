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

// 감시할 index와 HEAD 이동 기록은 worktree·서브모듈이면 작업 트리 밖에 있다.
internal sealed record GitRepository(string Root, string IndexPath, string HeadLogPath);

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

        var (exit, output, error) = await RunAsync(folder, ["rev-parse", "--show-toplevel", "--git-path", "index", "--git-path", "logs/HEAD"], token);
        if (exit != 0)
        {
            throw new GitException(GitLookup.IsInRepository(folder, Path.Exists) ? GitProblem.Failed : GitProblem.NotRepository, error);
        }

        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
        if (lines.Length != 3)
        {
            throw new GitException(GitProblem.Failed, $"git rev-parse 출력을 읽지 못했습니다.\n{output}");
        }

        return new GitRepository(Path.GetFullPath(lines[0]), Path.GetFullPath(lines[1], folder), Path.GetFullPath(lines[2], folder));
    }

    private static async Task<IReadOnlyList<GitEntry>> ReadHereAsync(GitRepository repository, bool showsUntracked, CancellationToken token)
    {
        var status = Parse(GitOutput.ParseStatus, await RunCheckedAsync(repository.Root, GitOutput.StatusArguments(showsUntracked), token));

        // 커밋이 없으면 HEAD 대신 빈 트리와 견준다. 빈 트리의 이름은 저장소의 해시 형식(SHA-1·SHA-256)마다 달라 git에 묻는다.
        var baseline = status.HasHead ? "HEAD" : (await RunCheckedAsync(repository.Root, ["hash-object", "-t", "tree", "--stdin"], token)).Trim();
        var changes = Parse(GitOutput.ParseDiff, await RunCheckedAsync(repository.Root, GitOutput.DiffArguments(baseline), token));
        return GitOutput.Merge(status, changes);
    }

    private static T Parse<T>(Func<string, T> parse, string output)
    {
        try
        {
            return parse(output);
        }
        catch (FormatException e)
        {
            throw new GitException(GitProblem.Failed, e.Message);
        }
    }

    private static async Task<string> RunCheckedAsync(string directory, IReadOnlyList<string> arguments, CancellationToken token)
    {
        var (exit, output, error) = await RunAsync(directory, arguments, token);
        return exit == 0 ? output : throw new GitException(GitProblem.Failed, error.Length > 0 ? error : $"git {arguments[0]} 실패 ({exit})");
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(string directory, IReadOnlyList<string> arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo(Executable.Value ?? throw new GitException(GitProblem.NotInstalled, "PATH에서 git.exe를 찾지 못했습니다."))
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };

        // 뒤에서 읽는 status가 index를 다시 쓰면 그 변경을 감시가 다시 받아 끝없이 읽고, 사용자의 git 작업과 index.lock을 다툰다.
        start.ArgumentList.Add("--no-optional-locks");

        // git diff는 --no-optional-locks와 별개로 수정 시각만 바뀐 파일을 보면 index를 고쳐 쓴다.
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("diff.autoRefreshIndex=false");
        foreach (var variable in RepositoryVariables)
        {
            start.Environment.Remove(variable);
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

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
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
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
}
