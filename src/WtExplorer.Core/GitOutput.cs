namespace WtExplorer.Core;

public enum GitChange
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Copied,
    Conflicted,
    Untracked,
}

public sealed record GitEntry(string Path, string? OriginalPath, GitChange Change, int? Added, int? Removed)
{
    public string Extension => System.IO.Path.GetExtension(Path);
}

public sealed record GitStatus(bool HasHead, IReadOnlySet<string> Changed, IReadOnlyList<string> Conflicted, IReadOnlyList<string> Untracked);

// 경로는 저장소 루트 기준이고 「/」로 구분한다. 잘리거나 형식이 다른 출력을 일부만 읽으면 변경이 빠진 목록이 온전한 것처럼 보이므로 FormatException으로 거절한다.
public static class GitOutput
{
    public static IReadOnlyList<string> StatusArguments(bool showsUntracked) =>
        ["status", "--porcelain=v2", "--branch", "-z", "--no-renames", "--no-ahead-behind", showsUntracked ? "--untracked-files=all" : "--untracked-files=no"];

    // 상태와 줄 수를 마지막 커밋과 작업 트리의 한 비교에서 얻어야 이름 바뀜 짝과 숫자가 서로 맞는다.
    // 복사 찾기를 명시하지 않으면 저장소 설정(diff.renames)에 따라 복사가 나오거나 빠진다.
    public static IReadOnlyList<string> DiffArguments(string baseline) => ["diff", "--raw", "--numstat", "-z", "--find-copies", baseline, "--"];

    // index를 고쳐 쓰지 않는 비교에는 내용이 같은 파일(수정 시각만 바뀜, 스테이지한 변경을 작업 트리에서 되돌림)도 raw에 온다.
    // 텍스트면 numstat 줄이 없어 여기서 빼고, 바이너리는 줄 수 기록(-)이 있어 Merge에서 status로 거른다.
    public static IReadOnlyList<GitEntry> ParseDiff(string output)
    {
        var tokens = Tokens(output, "git diff");
        var entries = new List<GitEntry>();
        var at = 0;
        for (; at < tokens.Length - 1 && tokens[at].StartsWith(':'); at++)
        {
            var fields = tokens[at].Split(' ');
            var change = fields.Length != 5 ? throw new FormatException($"알 수 없는 git diff 줄입니다: {tokens[at]}") : fields[4] switch
            {
                "A" => GitChange.Added,
                "D" => GitChange.Deleted,
                "M" or "T" => GitChange.Modified,
                ['R', ..] => GitChange.Renamed,
                ['C', ..] => GitChange.Copied,
                _ => throw new FormatException($"알 수 없는 상태 표시입니다: {fields[4]}"),
            };
            var original = change is GitChange.Renamed or GitChange.Copied ? PathAt(tokens, ++at) : null;
            entries.Add(new GitEntry(PathAt(tokens, ++at), original, change, null, null));
        }

        var counted = new List<GitEntry>();
        var index = 0;
        for (; at < tokens.Length - 1; at++)
        {
            var fields = tokens[at].Split('\t', 3);
            if (fields.Length != 3)
            {
                throw new FormatException($"알 수 없는 git diff 줄입니다: {tokens[at]}");
            }

            var (original, path) = fields[2].Length == 0 ? (PathAt(tokens, ++at), PathAt(tokens, ++at)) : (null, fields[2]);
            while (index < entries.Count && (entries[index].Path != path || entries[index].OriginalPath != original))
            {
                index++;
            }

            if (index == entries.Count)
            {
                throw new FormatException($"git diff의 줄 수 기록에 맞는 상태 기록이 없습니다: {path}");
            }

            var entry = entries[index++];
            counted.Add((fields[0], fields[1]) is ("-", "-") ? entry : entry with { Added = Count(fields[0]), Removed = Count(fields[1]) });
        }

        return counted;
    }

    public static GitStatus ParseStatus(string output)
    {
        var tokens = Tokens(output, "git status");
        bool? hasHead = null;
        var changed = new HashSet<string>(StringComparer.Ordinal);
        var conflicted = new List<string>();
        var untracked = new List<string>();
        foreach (var token in tokens[..^1])
        {
            switch (token.Length > 1 && token[1] == ' ' ? token[0] : '\0')
            {
                case '#':
                    if (token.StartsWith("# branch.oid "))
                    {
                        hasHead = token != "# branch.oid (initial)";
                    }

                    break;
                case '1':
                    changed.Add(Fields(token, 9)[8]);
                    break;
                case 'u':
                    conflicted.Add(Fields(token, 11)[10]);
                    break;
                case '?':
                    untracked.Add(token[2..]);
                    break;
                default:
                    throw new FormatException($"알 수 없는 git status 줄입니다: {token}");
            }
        }

        return new GitStatus(hasHead ?? throw new FormatException("git status 출력에 커밋 머리줄이 없습니다."), changed, conflicted, untracked);
    }

    // status는 내용을 견줘 다시 확인하므로 줄 수가 없는 항목은 거기 나온 경로만 남겨, 수정 시각만 바뀐 바이너리를 거른다.
    // 줄 수가 있는 항목은 status 뒤에 저장한 파일일 수 있어 거르지 않는다.
    // 한쪽 변경을 그대로 고른 충돌 등은 마지막 커밋과 같아 비교 결과에 없다.
    public static IReadOnlyList<GitEntry> Merge(GitStatus status, IReadOnlyList<GitEntry> changes)
    {
        var conflicted = status.Conflicted.ToHashSet(StringComparer.Ordinal);
        var entries = changes
            .Where(entry => entry.Added is not null || status.Changed.Contains(entry.Path) || conflicted.Contains(entry.Path) || entry.OriginalPath is { } original && status.Changed.Contains(original))
            .Select(entry => conflicted.Contains(entry.Path) ? entry with { Change = GitChange.Conflicted } : entry)
            .ToList();
        var listed = entries.Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        entries.AddRange(status.Conflicted.Where(path => !listed.Contains(path)).Select(path => new GitEntry(path, null, GitChange.Conflicted, null, null)));
        entries.AddRange(status.Untracked.Select(path => new GitEntry(path, null, GitChange.Untracked, null, null)));
        return entries;
    }

    private static string[] Tokens(string output, string command)
    {
        var tokens = output.Split('\0');
        return tokens[^1].Length == 0 ? tokens : throw new FormatException($"{command} 출력이 끝나지 않았습니다.");
    }

    private static string[] Fields(string token, int count)
    {
        var fields = token.Split(' ', count);
        return fields.Length == count ? fields : throw new FormatException($"git status 줄의 항목 수가 맞지 않습니다: {token}");
    }

    private static string PathAt(string[] tokens, int at) =>
        at < tokens.Length - 1 ? tokens[at] : throw new FormatException("경로가 없습니다.");

    private static int Count(string field) =>
        int.TryParse(field, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count)
            ? count
            : throw new FormatException($"줄 수가 숫자가 아닙니다: {field}");
}
