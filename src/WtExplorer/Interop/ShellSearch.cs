using System.Runtime.InteropServices;

namespace WtExplorer.Interop;

internal static class ShellSearch
{
    // 폴더와 그 아래에서 글자로 찾은 결과를 보이는 검색 폴더의 PIDL이다. 만들지 못하면 null이다.
    // 「search-ms:」 주소로는 얻지 못한다. 셸은 그 주소를 폴더가 아닌 항목으로 푼다.
    // name은 주소 줄에 보이는 이름이다. 셸은 검색 폴더를 이 이름으로만 견준다(대소문자도 가리지 않는다).
    // 이름이 같으면 범위나 글자가 달라도 같은 위치로 보아, 뷰가 새 결과로 가지 않는다.
    public static byte[]? Folder(byte[] scope, string query, string name)
    {
        // 글자는 탐색기의 검색 칸과 같은 해석기로 조건으로 바꾼다(낱말 앞부분 일치, 「종류:」 같은 고급 검색 구문).
        // 속성을 대지 않은 글자는 탐색기처럼 이름·내용 같은 글자 속성에서만 찾게 한다. 그대로 두면 모든 속성에서 찾아,
        // 「f」가 종류(folder)에 맞는 폴더까지 다 나온다.
        var iid = typeof(IQueryParser).GUID;
        var textProperty = new TextVariant("System.Generic.String");
        if (Create<IQueryParserManager>(Native.CLSID_QueryParserManager) is not { } manager
            || manager.CreateLoadedParser("SystemIndex", Native.LOCALE_USER_DEFAULT, ref iid, out var parser) != 0 || parser is null
            || manager.InitializeOptions(false, true, parser) != 0
            || parser.SetMultiOption(Native.SQMO_DEFAULT_PROPERTY, "System.StructuredQueryType.String", ref textProperty) != 0
            || parser.Parse(query, IntPtr.Zero, out var solution) != 0 || solution is null
            || solution.GetQuery(out var condition, IntPtr.Zero) != 0 || condition is null)
        {
            return null;
        }

        // 「오늘」 같은 상대 날짜를 지금 시각으로 푼다.
        Native.GetLocalTime(out var now);
        if (solution.Resolve(condition, Native.SQRO_DONT_SPLIT_WORDS, ref now, out var resolved) != 0 || resolved is null)
        {
            return null;
        }

        if (Create<ISearchFolderItemFactory>(Native.CLSID_SearchFolderItemFactory) is not { } factory)
        {
            return null;
        }

        var pinned = GCHandle.Alloc(scope, GCHandleType.Pinned);
        var scopes = IntPtr.Zero;
        var folder = IntPtr.Zero;
        try
        {
            var first = pinned.AddrOfPinnedObject();
            if (Native.SHCreateShellItemArrayFromIDLists(1, ref first, out scopes) != 0
                || factory.SetScope(scopes) != 0
                || factory.SetCondition(resolved) != 0
                || factory.SetDisplayName(name) != 0
                || factory.GetIDList(out folder) != 0)
            {
                return null;
            }

            var idList = new byte[Native.ILGetSize(folder)];
            Marshal.Copy(folder, idList, 0, idList.Length);
            return idList;
        }
        finally
        {
            Marshal.FreeCoTaskMem(folder);
            if (scopes != IntPtr.Zero)
            {
                Marshal.Release(scopes);
            }

            pinned.Free();
        }
    }

    private static T? Create<T>(Guid clsid)
        where T : class
    {
        var iid = typeof(T).GUID;
        return Native.CoCreateInstance(ref clsid, IntPtr.Zero, Native.CLSCTX_INPROC_SERVER, ref iid, out var created) == 0 ? created as T : null;
    }
}
