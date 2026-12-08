namespace WtExplorer.Core;

public static class GitLookup
{
    // 이름만 넘기면 Windows가 앱의 현재 폴더를 PATH보다 먼저 찾아, 앱을 띄운 폴더에 심긴 git.exe가 실행된다.
    // 상대 경로인 PATH 항목도 현재 폴더를 따르므로 건너뛴다.
    public static string? FindExecutable(string? pathVariable, Func<string, bool> exists)
    {
        foreach (var entry in (pathVariable ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var folder = entry.Trim('"');
            if (Path.IsPathFullyQualified(folder) && Path.Combine(folder, "git.exe") is var candidate && exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    // .git 폴더 안은 작업 트리가 아니라 둘러볼 뿐인 곳이다. 서브모듈의 git 폴더(core.worktree)에서는 git이 작업 트리를 찾아 성공하므로 git을 부르기 전에 가린다.
    public static bool IsInGitFolder(string folder) =>
        folder.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],StringSplitOptions.RemoveEmptyEntries).Any(part => part.Equals(".git", StringComparison.OrdinalIgnoreCase));

    // git의 오류 문구는 언어 설정을 따르므로, git이 저장소를 찾지 못했을 때 저장소 아님과 git 실패를 문구 대신 상위의 .git으로 가린다.
    public static bool IsInRepository(string folder, Func<string, bool> exists)
    {
        for (var at = Path.TrimEndingDirectorySeparator(folder); !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            if (exists(Path.Combine(at, ".git")))
            {
                return true;
            }
        }

        return false;
    }
}
