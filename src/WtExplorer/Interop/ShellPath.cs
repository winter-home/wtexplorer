namespace WtExplorer.Interop;

// 이름 공간의 한 위치다. IdList는 그 위치의 절대 PIDL이다.
internal sealed record ShellLocation(string Name, byte[] IdList)
{
    // 목록 컨트롤의 UI 자동화가 항목의 이름으로 읽는다.
    public override string ToString() => Name;
}

internal static class ShellPath
{
    // 위치까지의 단계를 뿌리 쪽부터 준다. 뿌리(바탕 화면)는 그 아래 위치의 단계로 넣지 않고, 위치가 뿌리일 때만 준다.
    public static IReadOnlyList<ShellLocation> Steps(byte[] idList)
    {
        // PIDL은 길이(2바이트)로 시작하는 항목이 이어지고 길이 0으로 끝난다. 앞쪽 항목들에 끝 표시를 붙이면 조상의 PIDL이다.
        var steps = new List<ShellLocation>();
        var end = 0;
        while (BitConverter.ToUInt16(idList, end) is var size and > 0)
        {
            end += size;
            var ancestor = new byte[end + sizeof(ushort)];
            Array.Copy(idList, ancestor, end);
            steps.Add(Location(ancestor));
        }

        return steps.Count > 0 ? steps : [Location(idList)];
    }

    private static ShellLocation Location(byte[] idList) => new(Native.NameOf(idList, Native.SIGDN_NORMALDISPLAY) ?? "", idList);
}
