using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;
using WtExplorer.Core;

namespace WtExplorer.Git;

internal static class GitDiff
{
    // 꺼낸 파일은 비교 도구 창이 열려 있는 동안 쓰여 바로 지우지 않는다. 하루 지난 것은 다음에 꺼낼 때 지운다.
    private static readonly string Extracted = Path.Combine(Path.GetTempPath(), "WtExplorer", "Diff");

    // 레지스트리·파일 확인과 git 실행이 UI 스레드를 붙잡지 않게 한다.
    public static Task<string?> ShowAsync(GitRepository repository, GitEntry entry) => Task.Run(() => ShowHereAsync(repository, entry));

    private static async Task<string?> ShowHereAsync(GitRepository repository, GitEntry entry)
    {
        // TortoiseGit은 작업 트리에 없는 파일을 HEAD와 견주라고 하면 견줄 파일을 고르라고 묻고, HEAD에 없는 파일은 HEAD에서 꺼내려다 git 오류로 멈추며, 이름 바뀐 파일은 index에만 있을 때만 원래 이름을 찾는다.
        // 그래서 지워진 파일과 이름 바뀐·복사된 파일은 HEAD의 파일을 꺼내고, 추가된 파일은 빈 파일을 기준으로 두 파일로 견준다.
        // 추가된 서브모듈은 폴더라 TortoiseGit이 폴더 하나로 받아야 서브모듈 차이를 보이므로 빈 파일과 짝짓지 않는다.
        var current = FullPath(repository, entry.Path);
        (string Base, string Current)? files;
        try
        {
            files = entry.OriginalPath is { } original ? (await ExtractAsync(repository, original), current)
                : entry.Change == GitChange.Deleted ? await ExtractDeletedAsync(repository, entry.Path)
                : entry.Change == GitChange.Added && File.Exists(current) ? (EmptyFile(NewFolder(), Path.GetFileName(entry.Path)), current)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or GitException)
        {
            return $"비교할 파일을 준비하지 못해 차이를 볼 수 없습니다.\n{exception.Message.Trim()}";
        }

        var isTortoiseFailed = false;
        if (TortoiseProc() is { } proc)
        {
            try
            {
                // 두 파일을 주면 /path2가 기준(왼쪽)이다. 인자를 하나씩 따옴표로 감싸면 TortoiseGitProc이 「/path:」 꼴을 알아보지 못해 인자 글을 직접 짓는다.
                var arguments = files is { } pair
                    ? $"/command:diff /path:\"{pair.Current}\" /path2:\"{pair.Base}\""
                    : $"/command:diff /path:\"{current}\"";
                var start = new ProcessStartInfo(proc, arguments) { UseShellExecute = false, WorkingDirectory = repository.Root };
                GitRunner.ClearRepository(start);
                using var _ = Process.Start(start);
                return null;
            }
            catch (Win32Exception exception)
            {
                ErrorLog.Write(exception, nameof(GitDiff));
                isTortoiseFailed = true;
            }
        }

        var lead = isTortoiseFailed ? "TortoiseGit을 띄우지 못했고, " : "TortoiseGit이 없고 ";
        try
        {
            // 도구 이름을 넘기지 않으면 git은 설정이 틀렸을 때 콘솔 도구(vimdiff 등)를 골라 보이지 않는 창에서 입력을 기다린다.
            if (await GitRunner.DiffToolAsync(repository) is not { } tool)
            {
                return $"{lead}git의 비교 도구(diff.tool)도 설정되지 않아 차이를 볼 수 없습니다.";
            }

            if (files is { } pair)
            {
                // --no-index는 차이가 있으면 1로 끝나고, 내용이 같으면 도구를 띄우지 않고 0으로 끝난다.
                var (exit, error) = await GitRunner.ShowDiffAsync(repository, ["difftool", $"--tool={tool}", "--no-prompt", "--no-index", "--", pair.Base, pair.Current]);
                return exit switch
                {
                    1 => null,
                    0 => "두 파일의 내용이 같아 비교 도구를 띄우지 않았습니다.",
                    _ => $"{lead}git difftool도 실패했습니다.\n{error}",
                };
            }

            var (code, message) = await GitRunner.ShowDiffAsync(repository, ["--literal-pathspecs", "difftool", $"--tool={tool}", "--no-prompt", "HEAD", "--", entry.Path]);
            return code == 0 ? null : $"{lead}git difftool도 실패했습니다.\n{message}";
        }
        catch (GitException exception)
        {
            return $"{lead}git difftool을 실행하지 못했습니다.\n{exception.Message.Trim()}";
        }
    }

    private static string FullPath(GitRepository repository, string path) => Path.GetFullPath(Path.Combine(repository.Root, path));

    // 키를 읽지 못하는 계정도 difftool로 대신할 수 있게 TortoiseGit이 없는 것으로 본다.
    private static string? TortoiseProc()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(@"SOFTWARE\TortoiseGit");
            return key?.GetValue("ProcPath") is string path && File.Exists(path) ? path : null;
        }
        catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
        {
            ErrorLog.Write(exception, nameof(GitDiff));
            return null;
        }
    }

    // 비교 창에 원래 파일 이름이 보이도록 이름을 그대로 두고 폴더로 가른다. 파일 이름이 폴더 이름과 겹치지 않게 두 파일 모두 하위 폴더에 둔다.
    private static async Task<(string Base, string Current)> ExtractDeletedAsync(GitRepository repository, string path)
    {
        var head = await ExtractAsync(repository, path);
        return (head, EmptyFile(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(head))!, "worktree"), Path.GetFileName(head)));
    }

    private static string NewFolder()
    {
        RemoveOld();
        return Path.Combine(Extracted, Guid.NewGuid().ToString("N"), "HEAD");
    }

    private static string EmptyFile(string folder, string name)
    {
        var file = Path.Combine(Directory.CreateDirectory(folder).FullName, name);
        File.WriteAllBytes(file, []);
        return file;
    }

    private static async Task<string> ExtractAsync(GitRepository repository, string path)
    {
        var file = Path.Combine(Directory.CreateDirectory(NewFolder()).FullName, Path.GetFileName(path));

        // 꺼낼 때 저장소의 필터(줄 끝·LFS)를 거쳐야 작업 트리의 파일과 같은 꼴로 견준다.
        await using var stream = File.Create(file);
        await GitRunner.WriteAsync(repository, ["cat-file", "--filters", $"HEAD:{path}"], stream);
        return file;
    }

    private static void RemoveOld()
    {
        if (!Directory.Exists(Extracted))
        {
            return;
        }

        foreach (var folder in Directory.EnumerateDirectories(Extracted))
        {
            try
            {
                if (Directory.GetCreationTimeUtc(folder) < DateTime.UtcNow.AddDays(-1))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // 아직 비교 도구가 쥐고 있거나 다른 실행이 지우는 중이면 다음에 지운다.
            }
        }
    }
}
