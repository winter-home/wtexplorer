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
internal struct POINT
{
    public int X, Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GUITHREADINFO
{
    public uint Size;
    public uint Flags;
    public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
    public RECT CaretRect;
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
    public const uint CMF_DEFAULTONLY = 0x01;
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

    public const uint WM_NCDESTROY = 0x0082;
    public const uint WM_ENTERMENULOOP = 0x0211;
    public const uint WM_EXITMENULOOP = 0x0212;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONUP = 0x0205;
    public const int VK_RETURN = 0x0D;
    public const int VK_MBUTTON = 0x04;
    public const uint MF_BYCOMMAND = 0;
    public const uint MF_HILITE = 0x80;
    public const int WH_MSGFILTER = -1;
    public const int MSGF_MENU = 2;
    public const uint MN_GETHMENU = 0x01E1;

    [DllImport("user32.dll", EntryPoint = "InsertMenuW", CharSet = CharSet.Unicode)]
    public static extern bool InsertMenu(IntPtr menu, uint position, uint flags, UIntPtr id, string text);

    // 기본 항목(굵게 보이는 항목)의 자리다. 없으면 -1이다.
    [DllImport("user32.dll")]
    public static extern int GetMenuDefaultItem(IntPtr menu, uint byPosition, uint flags);

    // 항목의 상태(MF_*)다. 그 번호의 항목이 없으면 uint.MaxValue다.
    [DllImport("user32.dll")]
    public static extern uint GetMenuState(IntPtr menu, uint item, uint flags);

    [DllImport("user32.dll")]
    public static extern uint GetMenuItemID(IntPtr menu, int position);

    // 화면 좌표 아래 항목의 자리다. 없으면 -1이다.
    [DllImport("user32.dll")]
    public static extern int MenuItemFromPoint(IntPtr hwnd, IntPtr menu, POINT at);

    [DllImport("user32.dll")]
    public static extern bool EndMenu();

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT at);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);

    [DllImport("user32.dll")]
    public static extern bool DeleteMenu(IntPtr menu, uint item, uint flags);

    // 지금 처리하는 메시지가 온 때의 키 상태다. 눌려 있으면 음수다.
    [DllImport("user32.dll")]
    public static extern short GetKeyState(int key);

    public delegate IntPtr SubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    public static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll")]
    public static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id);

    [DllImport("comctl32.dll")]
    public static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    public static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    public static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

    public const uint CF_HDROP = 15;
    public const int WM_CLIPBOARDUPDATE = 0x031D;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint RegisterClipboardFormat(string name);

    [DllImport("user32.dll")]
    public static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll")]
    public static extern bool AddClipboardFormatListener(IntPtr hwnd);
}
