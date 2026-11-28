using System.Runtime.InteropServices;
using System.Text;

namespace WtExplorer.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct CMINVOKECOMMANDINFO
{
    public uint Size;
    public uint Mask;
    public IntPtr Owner;

    // 동작 이름(ANSI 문자열의 주소)이거나, 메뉴에 넣을 때 준 첫 번호에서 센 항목 번호다.
    public IntPtr Verb;
    public IntPtr Parameters;
    public IntPtr Directory;
    public int Show;
    public uint HotKey;
    public IntPtr Icon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MENUITEMINFO
{
    public uint Size;
    public uint Mask;
    public uint Type;
    public uint State;
    public uint Id;
    public IntPtr SubMenu;
    public IntPtr CheckedBitmap;
    public IntPtr UncheckedBitmap;
    public UIntPtr ItemData;
    public IntPtr TypeData;
    public uint TextLength;
    public IntPtr Bitmap;
}

// 실패는 결과로 받는다. 셸 확장이 끼어 있어 어느 호출이든 실패할 수 있다.
[ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu
{
    [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags);
    [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFO info);
    [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, [Out, MarshalAs(UnmanagedType.LPArray)] byte[] name, uint size);
}

// 하위 메뉴를 채우게 하는 데만 쓴다. 앞의 세 자리는 IContextMenu의 것이다.
[ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu2
{
    void QueryContextMenu();
    void InvokeCommand();
    void GetCommandString();
    [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
}

[ComImport, Guid("fc4801a3-2ba9-11cf-a229-00aa003d7352"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectWithSite
{
    [PreserveSig] int SetSite([MarshalAs(UnmanagedType.IUnknown)] object? site);
}

internal static partial class Native
{
    public const uint CMF_NORMAL = 0;
    public const uint CMF_SYNCCASCADEMENU = 0x1000;
    public const uint GCS_VERBW = 4;
    public const int SW_SHOWNORMAL = 1;
    public const uint WM_INITMENUPOPUP = 0x0117;

    public const uint MIIM_STATE = 0x01;
    public const uint MIIM_ID = 0x02;
    public const uint MIIM_SUBMENU = 0x04;
    public const uint MIIM_BITMAP = 0x80;
    public const uint MIIM_FTYPE = 0x100;
    public const uint MFT_SEPARATOR = 0x800;
    public const uint MFS_DISABLED = 0x03;
    public const uint MFS_CHECKED = 0x08;
    public const uint MF_BYPOSITION = 0x400;

    [DllImport("user32.dll")]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    public static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    public static extern int GetMenuItemCount(IntPtr menu);

    [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW")]
    public static extern bool GetMenuItemInfo(IntPtr menu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref MENUITEMINFO info);

    [DllImport("user32.dll", EntryPoint = "GetMenuStringW", CharSet = CharSet.Unicode)]
    public static extern int GetMenuString(IntPtr menu, uint item, StringBuilder text, int capacity, uint flags);

    public const int VK_MBUTTON = 0x04;

    // 지금 처리하는 메시지가 온 때의 키 상태다. 눌려 있으면 음수다.
    [DllImport("user32.dll")]
    public static extern short GetKeyState(int key);

    public const uint CF_HDROP = 15;
    public const int WM_CLIPBOARDUPDATE = 0x031D;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RegisterClipboardFormat(string name);

    [DllImport("user32.dll")]
    public static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll")]
    public static extern bool AddClipboardFormatListener(IntPtr hwnd);
}
