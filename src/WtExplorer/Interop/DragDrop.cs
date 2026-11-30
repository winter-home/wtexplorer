using System.Runtime.InteropServices;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace WtExplorer.Interop;

// 위치는 화면 좌표(장치 픽셀)다. POINTL과 POINT는 같은 꼴이다.
[ComImport, Guid("00000122-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDropTarget
{
    [PreserveSig] int DragEnter(ComTypes.IDataObject data, uint keys, POINT at, ref uint effect);
    [PreserveSig] int DragOver(uint keys, POINT at, ref uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop(ComTypes.IDataObject data, uint keys, POINT at, ref uint effect);
}

[ComImport, Guid("4657278b-411b-11d2-839a-00c04fd918d0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDropTargetHelper
{
    [PreserveSig] int DragEnter(IntPtr target, ComTypes.IDataObject data, ref POINT at, uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int DragOver(ref POINT at, uint effect);
    [PreserveSig] int Drop(ComTypes.IDataObject data, ref POINT at, uint effect);
}

[ComImport, Guid("4657278a-411b-11d2-839a-00c04fd918d0")]
internal class DragDropHelper
{
}

internal static partial class Native
{
    public const int DRAGDROP_S_CANCEL = 0x40101;

    public const uint GA_ROOT = 2;

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    // 그 폴더를 연 창(뷰의 바탕)에 놓을 때 셸이 쓰는 대상이다. 옮기기·복사의 선택과 확인·진행 창은 이것이 정하고, owner는 그 창들의 부모다. 놓을 수 없는 폴더이면 null이다.
    public static IDropTarget? DropTargetOf(byte[] pidl, IntPtr owner)
    {
        if (ShellPath.FolderOf(pidl) is not { } folder)
        {
            return null;
        }

        // 폴더는 직접 해제하지 않는다. 뿌리의 데스크톱 폴더는 하나뿐이라 그 RCW를 다른 곳과 함께 쓴다.
        var target = typeof(IDropTarget).GUID;
        return folder.CreateViewObject(owner, ref target, out var view) >= 0 ? view as IDropTarget : null;
    }
}
