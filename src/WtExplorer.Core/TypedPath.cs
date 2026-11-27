namespace WtExplorer.Core;

public static class TypedPath
{
    // 주소 칸에 넣은 글자를 셸에 넘길 꼴로 정리한다. 쓸 수 없는 글자면 null이다.
    public static string? Clean(string typed)
    {
        // 탐색기의 「경로로 복사」는 경로를 따옴표로 감싼다. 환경 변수는 탐색기의 주소 칸처럼 먼저 푼다.
        var text = Environment.ExpandEnvironmentVariables(typed.Trim().Trim('"').Trim());

        // 셸은 빈 글자를 내 PC로 푼다.
        if (text.Length == 0)
        {
            return null;
        }

        // 셸은 「..」이나 「/」가 든 경로를 풀지 못한다. 경로가 아닌 글자(표시 이름을 이은 글자, 「shell:」 이름)는 그대로 둔다.
        if (!Path.IsPathFullyQualified(text))
        {
            return text;
        }

        try
        {
            return Path.GetFullPath(text);
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            // 붙여 넣은 글자가 경로로 쓸 수 없는 것(아주 긴 글자 등)이면 정리하다 예외가 난다.
            return null;
        }
    }
}
