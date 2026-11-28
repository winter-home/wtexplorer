using System.Runtime.InteropServices;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 뷰에 시킬 수 있는 편집 명령이다. 지금 할 수 있는 것을 알릴 때는 묶어서 쓴다.
[Flags]
internal enum ViewActions
{
    None = 0,
    Cut = 1,
    Copy = 2,
    Rename = 4,
    Delete = 8,
    Paste = 16,
    Create = 32,
}

// SelectedBytes는 선택한 것이 모두 크기를 가진 파일일 때만 있다.
// Actions는 선택한 항목 모두에 할 수 있는 명령이다. 위치에 달린 명령(붙여넣기, 새로 만들기)은 들어 있지 않다.
internal readonly record struct ViewStatus(int ItemCount, int SelectedCount, long? SelectedBytes, ViewActions Actions, ViewKind? Kind);

internal sealed class ViewWatch : IDisposable
{
    // 뷰가 내는 알림(DShellFolderViewEvents) 가운데 선택, 열거 끝, 보기 모드, 내용, 정렬 끝, 아이콘 크기, 선택한 항목 자체가 바뀐 것이다.
    private static readonly Guid Events = new("62112aa2-ebe4-11cf-a5fb-0020afe7292d");
    private static readonly int[] Changes = [200, 201, 205, 207, 214, 215, 220];

    // 셸 메뉴에 시킬 때의 동작 이름이다. 잘라내기·복사·삭제는 선택의 메뉴에, 붙여넣기와 새 폴더는 바탕의 메뉴에 있다.
    private static readonly Dictionary<ViewActions, (uint Of, string Verb)> Verbs = new()
    {
        [ViewActions.Cut] = (Native.SVGIO_SELECTION, "cut"),
        [ViewActions.Copy] = (Native.SVGIO_SELECTION, "copy"),
        [ViewActions.Delete] = (Native.SVGIO_SELECTION, "delete"),
        [ViewActions.Paste] = (Native.SVGIO_BACKGROUND, "paste"),
        [ViewActions.Create] = (Native.SVGIO_BACKGROUND, ShellMenu.NewFolder),
    };

    private readonly IFolderView2 _view;

    // 알림을 내는 객체다. 붙잡아 두지 않으면 수거되면서 연결이 끊겨, 알림이 처음 얼마 동안만 온다.
    private readonly object _source;
    private readonly Action _changed;

    private ViewWatch(IFolderView2 view, object source, Action changed)
    {
        _view = view;
        _source = source;
        _changed = changed;
    }

    // 폴더 뷰가 아닌 뷰(웹 화면으로 그리는 위치)나 알림을 내지 않는 뷰에서는 null이다.
    public static ViewWatch? Attach(object view, Action changed)
    {
        var iid = Native.IID_IDispatch;
        if (view is not IFolderView2 folderView
            || ((IShellView)view).GetItemObject(Native.SVGIO_BACKGROUND, ref iid, out var source) != 0
            || source is null)
        {
            return null;
        }

        var watch = new ViewWatch(folderView, source, changed);
        try
        {
            foreach (var change in Changes)
            {
                ComEventsHelper.Combine(source, Events, change, changed);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            watch.Dispose();
            return null;
        }

        return watch;
    }

    // 뷰가 답하지 않으면 null이다. 읽지 못한 것을 빈 폴더로 보이지 않는다.
    public ViewStatus? Read()
    {
        if (_view.ItemCount(Native.SVGIO_ALLVIEW, out var items) != 0
            || _view.ItemCount(Native.SVGIO_SELECTION, out var selected) != 0
            || _view.GetViewModeAndIconSize(out var mode, out var iconSize) != 0)
        {
            return null;
        }

        long? bytes = null;
        var actions = ViewActions.None;
        if (selected > 0)
        {
            ReadSelection(out bytes, out actions);
        }

        return new ViewStatus(items, selected, bytes, actions, ViewKinds.Of(mode, iconSize));
    }

    public void Show(ViewKind kind)
    {
        var (mode, iconSize) = kind.ShellValue();
        _view.SetViewModeAndIconSize(mode, iconSize);
    }

    // 뷰가 받지 않으면 뷰의 정렬은 그대로다.
    public void Sort(SortOrder sort)
    {
        var key = new PROPERTYKEY { FormatId = sort.FormatId, PropertyId = sort.PropertyId };
        _view.SetSortColumns([new SORTCOLUMN { Key = key, Direction = sort.IsDescending ? -1 : 1 }], 1);
    }

    // 뷰의 보기 종류와 정렬의 첫 기준이다. 읽지 못한 것은 null이다.
    public (ViewKind? Kind, SortOrder? Sort) ReadView()
    {
        ViewKind? kind = _view.GetViewModeAndIconSize(out var mode, out var iconSize) == 0 ? ViewKinds.Of(mode, iconSize) : null;
        if (_view.GetSortColumnCount(out var count) != 0 || count < 1)
        {
            return (kind, null);
        }

        var columns = new SORTCOLUMN[count];
        return _view.GetSortColumns(columns, count) != 0
            ? (kind, null)
            : (kind, new SortOrder(columns[0].Key.FormatId, columns[0].Key.PropertyId, columns[0].Direction < 0));
    }

    // 실패는 셸이 알린다. owner는 셸이 띄우는 창(확인, 진행)의 부모다.
    public void Run(ViewActions action, IntPtr owner)
    {
        if (action == ViewActions.Rename)
        {
            _view.DoRename();
        }
        else if (Verbs.TryGetValue(action, out var target))
        {
            using var menu = ShellMenu.Open((IShellView)_view, target.Of, Native.CMF_NORMAL, owner);
            menu?.Invoke(target.Verb);
        }
    }

    // 하위 메뉴(새로 만들기, 정렬 기준)의 항목을 읽을 바탕 메뉴다. 쓰고 나면 닫아야 한다.
    // 셸은 하위 메뉴를 뒤에서 마저 채울 수 있다. 한 번 읽어 옮겨 보이므로 다 채운 것을 달라고 한다.
    public ShellMenu? OpenMenu(IntPtr owner) =>
        ShellMenu.Open((IShellView)_view, Native.SVGIO_BACKGROUND, Native.CMF_SYNCCASCADEMENU, owner);

    public bool Shows(ShellMenu menu) => menu.IsOf(_view);

    // 뷰에서 선택한 것이 모두 폴더이면 그 폴더들이다. 아니면(선택이 없을 때, 폴더 뷰가 아닐 때 포함) 비어 있다.
    public static IReadOnlyList<ShellLocation> SelectedFolders(object view)
    {
        if (view is not IFolderView2 shown || FolderSelection(shown) is not { } items)
        {
            return [];
        }

        try
        {
            return Locations(items);
        }
        finally
        {
            Marshal.ReleaseComObject(items);
        }
    }

    public void Dispose()
    {
        foreach (var change in Changes)
        {
            ComEventsHelper.Remove(_source, Events, change, _changed);
        }
    }

    // 선택한 것이 모두 폴더이면 그 선택이다. 받은 쪽이 놓는다.
    // 압축 파일은 폴더로 치지 않는다. 폴더로도 열리지만 파일이고, 뷰가 하던 여는 동작을 그대로 둔다.
    private static IShellItemArray? FolderSelection(IFolderView2 view)
    {
        var found = view.GetSelection(false, out var items);
        if (items is null)
        {
            return null;
        }

        if (found == 0
            && items.GetAttributes(Native.SIATTRIBFLAGS_AND | Native.SIATTRIBFLAGS_ALLITEMS, Native.SFGAO_FOLDER, out var folders) >= 0
            && (folders & Native.SFGAO_FOLDER) != 0
            && items.GetAttributes(Native.SIATTRIBFLAGS_OR | Native.SIATTRIBFLAGS_ALLITEMS, Native.SFGAO_STREAM, out var files) >= 0
            && (files & Native.SFGAO_STREAM) == 0)
        {
            return items;
        }

        Marshal.ReleaseComObject(items);
        return null;
    }

    // PIDL을 구하지 못한 항목은 뺀다.
    private static IReadOnlyList<ShellLocation> Locations(IShellItemArray items)
    {
        var locations = new List<ShellLocation>();
        if (items.GetCount(out var count) != 0)
        {
            return locations;
        }

        for (uint at = 0; at < count; at++)
        {
            if (items.GetItemAt(at, out var item) != 0 || item is null)
            {
                continue;
            }

            var idList = Native.IdListOf(item);
            Marshal.ReleaseComObject(item);
            if (idList is not null)
            {
                locations.Add(new ShellLocation(Native.NameOf(idList, Native.SIGDN_NORMALDISPLAY) ?? "", idList));
            }
        }

        return locations;
    }

    private void ReadSelection(out long? bytes, out ViewActions actions)
    {
        bytes = null;
        actions = ViewActions.None;

        // 선택이 그새 없어졌으면 빈 배열과 함께 1(S_FALSE)이 온다. 그 배열도 놓아야 한다.
        var found = _view.GetSelection(false, out var items);
        if (items is null)
        {
            return;
        }

        // 선택 배열과 항목의 래퍼를 바로 놓는다. 수만 개를 고르면 수거될 때까지 그만큼 쌓인다.
        try
        {
            if (found != 0)
            {
                return;
            }

            const uint Asked = Native.SFGAO_CANMOVE | Native.SFGAO_CANCOPY | Native.SFGAO_CANRENAME | Native.SFGAO_CANDELETE;
            if (items.GetAttributes(Native.SIATTRIBFLAGS_AND, Asked, out var allowed) >= 0)
            {
                actions = ((allowed & Native.SFGAO_CANMOVE) != 0 ? ViewActions.Cut : 0)
                    | ((allowed & Native.SFGAO_CANCOPY) != 0 ? ViewActions.Copy : 0)
                    | ((allowed & Native.SFGAO_CANRENAME) != 0 ? ViewActions.Rename : 0)
                    | ((allowed & Native.SFGAO_CANDELETE) != 0 ? ViewActions.Delete : 0);
            }

            bytes = TotalBytes(items);
        }
        finally
        {
            Marshal.ReleaseComObject(items);
        }
    }

    private static long? TotalBytes(IShellItemArray items)
    {
        if (items.GetCount(out var count) != 0)
        {
            return null;
        }

        ulong total = 0;
        for (uint at = 0; at < count; at++)
        {
            if (items.GetItemAt(at, out var item) != 0 || item is null)
            {
                return null;
            }

            var bytes = FileBytes(item);
            Marshal.ReleaseComObject(item);
            if (bytes is null)
            {
                return null;
            }

            total += bytes.Value;
        }

        return (long)total;
    }

    // 폴더는 크기를 내주는 위치(휴지통)에서도 세지 않는다. 압축 파일은 폴더이면서 파일이라 센다.
    private static ulong? FileBytes(object item)
    {
        const uint Kinds = Native.SFGAO_FOLDER | Native.SFGAO_STREAM;
        var size = Native.PKEY_Size;
        return item is IShellItem2 sized
            && sized.GetAttributes(Kinds, out var kinds) >= 0
            && (kinds & Kinds) != Native.SFGAO_FOLDER
            && sized.GetUInt64(ref size, out var bytes) == 0
                ? bytes
                : null;
    }
}
