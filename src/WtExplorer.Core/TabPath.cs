namespace WtExplorer.Core;

// 탭 경로 글자의 꼴이다. 셸이 푸는 이름(파일 시스템 경로, 「::{…}」, 「shell:」)과, 셸이 풀지 못하는 위치(휴대폰 안 등)에 적는 표시 이름 경로가 있다.
public static class TabPath
{
    public static bool IsDisplayPath(string path) =>
        !Path.IsPathFullyQualified(path)
        && !path.StartsWith("::", StringComparison.Ordinal)
        && !path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);

    // 표시 이름 경로는 대소문자만 다른 형제(기기)가 있을 수 있어 대소문자까지 견준다.
    public static bool IsAtOrBelow(string tabPath, string former)
    {
        var comparison = Comparison(former);
        var trimmed = former.TrimEnd('\\');
        return tabPath.Equals(trimmed, comparison) || tabPath.StartsWith(trimmed + '\\', comparison);
    }

    // 이름이 바뀐 위치(former)나 그 아래를 가리키던 탭 경로를 새 위치로 옮긴 글자다. 맞지 않거나 옮길 수 없으면 null이다.
    // 탭 자신은 새 위치의 탭 경로(self)가 된다. 그 아래는 새 위치를 former와 같은 꼴로 적은 글자(below)에 남은 글자를 잇는다.
    // 꼴이 다른 글자를 이으면 어느 쪽으로도 풀리지 않는 경로가 세션에 남는다.
    public static string? Rebase(string tabPath, string former, string self, string? below)
    {
        if (!IsAtOrBelow(tabPath, former))
        {
            return null;
        }

        var trimmed = former.TrimEnd('\\');
        if (tabPath.TrimEnd('\\').Length == trimmed.Length)
        {
            return self;
        }

        return below is not null && IsDisplayPath(below) == IsDisplayPath(former) ? below.TrimEnd('\\') + tabPath[trimmed.Length..] : null;
    }

    private static StringComparison Comparison(string path) => IsDisplayPath(path) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
}
