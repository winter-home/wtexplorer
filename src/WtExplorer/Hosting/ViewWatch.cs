using System.Runtime.InteropServices;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// SelectedBytes는 선택한 것이 모두 크기를 가진 파일일 때만 있다.
internal readonly record struct ViewStatus(int ItemCount, int SelectedCount, long? SelectedBytes, uint Mode, int IconSize);

internal sealed class ViewWatch : IDisposable
{
    // 뷰가 내는 알림(DShellFolderViewEvents) 가운데 선택, 열거 끝, 보기 모드, 내용, 아이콘 크기, 선택한 항목 자체가 바뀐 것이다.
    private static readonly Guid Events = new("62112aa2-ebe4-11cf-a5fb-0020afe7292d");
    private static readonly int[] Changes = [200, 201, 205, 207, 215, 220];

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
    public ViewStatus? Read() =>
        _view.ItemCount(Native.SVGIO_ALLVIEW, out var items) == 0
        && _view.ItemCount(Native.SVGIO_SELECTION, out var selected) == 0
        && _view.GetViewModeAndIconSize(out var mode, out var iconSize) == 0
            ? new ViewStatus(items, selected, selected > 0 ? SelectedBytes() : null, mode, iconSize)
            : null;

    public void SetMode(uint mode, int iconSize) => _view.SetViewModeAndIconSize(mode, iconSize);

    public void Dispose()
    {
        foreach (var change in Changes)
        {
            ComEventsHelper.Remove(_source, Events, change, _changed);
        }
    }

    private long? SelectedBytes()
    {
        // 선택이 그새 없어졌으면 빈 배열과 함께 1(S_FALSE)이 온다. 그 배열도 놓아야 한다.
        var found = _view.GetSelection(false, out var items);
        if (items is null)
        {
            return null;
        }

        // 선택 배열과 항목의 래퍼를 바로 놓는다. 수만 개를 고르면 수거될 때까지 그만큼 쌓인다.
        try
        {
            if (found != 0 || items.GetCount(out var count) != 0)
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
        finally
        {
            Marshal.ReleaseComObject(items);
        }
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
