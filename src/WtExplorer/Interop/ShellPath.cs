using System.Runtime.InteropServices;
using System.Windows.Media;

namespace WtExplorer.Interop;

// 이름 공간의 한 위치다. IdList는 그 위치의 절대 PIDL이다.
// PointsElsewhere는 다른 곳의 폴더를 가리키는 항목이라는 표시다. 그런 위치로는 PIDL이 아니라 가리키는 폴더로 간다.
internal sealed record ShellLocation(string Name, byte[] IdList, bool PointsElsewhere = false)
{
    // 읽을 때마다 셸에 묻는다.
    public ImageSource? Icon => ShellIcons.Of(IdList);

    // 목록 컨트롤의 UI 자동화가 항목의 이름으로 읽는다.
    public override string ToString() => Name;
}

internal static class ShellPath
{
    // 이름 공간의 뿌리(바탕 화면)다. PIDL이 끝 표시뿐이다.
    public static byte[] Root => new byte[sizeof(ushort)];

    private const string Home = "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}";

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

    // 위치 바로 아래의 폴더를 셸이 놓는 순서로 준다. 읽을 수 없는 위치는 폴더가 없는 것으로 준다.
    public static IReadOnlyList<ShellLocation> Children(byte[] idList)
    {
        if (Native.SHGetDesktopFolder(out var folder) != 0)
        {
            return [];
        }

        // 뿌리는 그 자신이 폴더 객체다. 빈 PIDL로는 묶이지 않는다.
        if (idList.Length > sizeof(ushort))
        {
            var iid = typeof(IShellFolder).GUID;
            if (folder.BindToObject(idList, IntPtr.Zero, ref iid, out var bound) != 0 || bound is null)
            {
                return [];
            }

            folder = bound;
        }

        // 소유 창을 주지 않는다. 주면 셸이 암호나 디스크를 묻는 창을 띄울 수 있다.
        if (folder.EnumObjects(IntPtr.Zero, Native.SHCONTF_FOLDERS | Native.HiddenItemFlags, out var items) != 0 || items is null)
        {
            return [];
        }

        var children = new List<byte[]>();
        try
        {
            while (items.Next(1, out var child, out _) == 0)
            {
                try
                {
                    // 압축 파일도 폴더로 나온다. 탐색기의 목록처럼 뺀다.
                    var attributes = Native.SFGAO_STREAM;
                    if (folder.GetAttributesOf(1, ref child, ref attributes) != 0 || (attributes & Native.SFGAO_STREAM) == 0)
                    {
                        var item = new byte[Native.ILGetSize(child)];
                        Marshal.Copy(child, item, 0, item.Length);
                        children.Add(item);
                    }
                }
                finally
                {
                    Marshal.FreeCoTaskMem(child);
                }
            }
        }
        finally
        {
            // 열거자는 폴더를 연 채로 들고 있을 수 있다. GC를 기다리지 않고 놓는다.
            Marshal.ReleaseComObject(items);
        }

        // 비교 결과는 아래 16비트에 부호 있는 수로 온다. 실패한 비교를 순서로 읽으면 두 항목이 서로의 뒤가 되어 정렬이 예외를 낼 수 있다.
        children.Sort((a, b) => folder.CompareIDs(IntPtr.Zero, a, b) is var result and >= 0 ? (short)result : 0);

        // 홈 아래의 항목은 다른 곳의 폴더를 가리킨다. 뷰에서 열면(탐색기도) 가리키는 폴더로 가는데, 그 PIDL로 가면 「홈 › 이름」이라는 위치가 된다.
        // 홈만 가린다. 라이브러리나 바탕 화면 아래의 폴더도 경로로 다시 찾으면 다른 PIDL이 되지만, 그쪽은 뷰도 PIDL 그대로 연다.
        var pointsElsewhere = Home.Equals(Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING), StringComparison.OrdinalIgnoreCase);
        var parent = idList.AsSpan(0, idList.Length - sizeof(ushort));
        var locations = new List<ShellLocation>(children.Count);
        foreach (var child in children)
        {
            locations.Add(Location([.. parent, .. child]) with { PointsElsewhere = pointsElsewhere });
        }

        return locations;
    }

    private static ShellLocation Location(byte[] idList) => new(Native.NameOf(idList, Native.SIGDN_NORMALDISPLAY) ?? "", idList);
}
