using System.Runtime.InteropServices;
using WtExplorer.Interop;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace WtExplorer.Hosting;

// 한 위치에 놓는 셸 대상이다. 들어온 뒤 떠나거나 놓을 때까지 쓰고, 떠나면 Dispose로 셸에 알린다.
internal sealed class ShellDrop : IDisposable
{
    private IDropTarget? _target;

    private ShellDrop(byte[] place, IDropTarget target)
    {
        Place = place;
        _target = target;
    }

    public byte[] Place { get; }

    // effect는 원본이 허락한 효과를 받아 대상이 받는 효과로 바꾼다. 받지 않으면 null이고 effect는 0이다.
    public static ShellDrop? Enter(byte[] place, IntPtr owner, ComTypes.IDataObject data, uint keys, POINT at, ref uint effect)
    {
        if (Native.DropTargetOf(place, owner) is not { } target)
        {
            effect = 0;
            return null;
        }

        if (target.DragEnter(data, keys, at, ref effect) < 0)
        {
            effect = 0;
            Marshal.ReleaseComObject(target);
            return null;
        }

        return new ShellDrop(place, target);
    }

    public uint Over(uint keys, POINT at, uint allowed)
    {
        var effect = allowed;
        return _target is { } target && target.DragOver(keys, at, ref effect) >= 0 ? effect : 0;
    }

    // 놓은 뒤에는 떠난 것으로 알리지 않는다. 실패하거나 취소하면 아무것도 하지 않은 것으로 답한다. 옮기기를 시킨 원본이 그 답을 보고 원본을 지운다.
    public uint Drop(ComTypes.IDataObject data, uint keys, POINT at, uint allowed)
    {
        if (_target is not { } target)
        {
            return 0;
        }

        _target = null;
        try
        {
            var effect = allowed;
            var result = target.Drop(data, keys, at, ref effect);
            return result < 0 || result == Native.DRAGDROP_S_CANCEL ? 0 : effect;
        }
        finally
        {
            Marshal.ReleaseComObject(target);
        }
    }

    public void Dispose()
    {
        if (_target is { } target)
        {
            _target = null;
            target.DragLeave();
            Marshal.ReleaseComObject(target);
        }
    }
}
