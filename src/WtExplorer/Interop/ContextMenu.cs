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

// 유니코드로 시키면(CMIC_MASK_UNICODE) 동작 이름이나 번호는 VerbW에 온다.
[StructLayout(LayoutKind.Sequential)]
internal struct CMINVOKECOMMANDINFOEX
{
    public CMINVOKECOMMANDINFO Base;
    public IntPtr Title;
    public IntPtr VerbW;
    public IntPtr ParametersW;
    public IntPtr DirectoryW;
    public IntPtr TitleW;
    public POINT Invoke;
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

// 남의 메뉴를 감싸 넘길 때 쓰는 IContextMenu다. 실행 정보와 글자 버퍼는 받은 주소 그대로 넘긴다.
// 실행 정보는 늘린 모양(CMINVOKECOMMANDINFOEX)으로 올 수 있고, 버퍼의 글자 종류는 type이 정한다.
[ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenuPass
{
    [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags);
    [PreserveSig] int InvokeCommand(IntPtr info);
    [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint size);
}

// 하위 메뉴와 직접 그리는 항목(보내기 등)은 메뉴를 띄운 쪽이 이것으로 메뉴에 메시지를 넘겨 채운다.
[ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu2
{
    [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags);
    [PreserveSig] int InvokeCommand(IntPtr info);
    [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint size);
    [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
}

[ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IContextMenu3
{
    [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags);
    [PreserveSig] int InvokeCommand(IntPtr info);
    [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint size);
    [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, IntPtr result);
}

[ComImport, Guid("fc4801a3-2ba9-11cf-a229-00aa003d7352"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectWithSite
{
    [PreserveSig] int SetSite([MarshalAs(UnmanagedType.IUnknown)] object? site);
    [PreserveSig] int GetSite(ref Guid iid, out IntPtr site);
}

internal static partial class Native
{
    public const uint CMF_NORMAL = 0;
    public const uint CMF_DEFAULTONLY = 0x01;
    public const uint CMF_SYNCCASCADEMENU = 0x1000;
    public const uint CMF_EXTENDEDVERBS = 0x100;
    public const uint GCS_VERBW = 4;
    public const uint GCS_VALIDATEA = 2;
    public const uint GCS_VALIDATEW = 6;
    public const uint CMIC_MASK_UNICODE = 0x4000;
    public const uint CMIC_MASK_SHIFT_DOWN = 0x10000000;
    public const uint CMIC_MASK_ASYNCOK = 0x00100000;
    public const int SW_SHOWNORMAL = 1;
    public const uint WM_INITMENUPOPUP = 0x0117;
    public const uint WM_DRAWITEM = 0x002B;
    public const uint WM_MEASUREITEM = 0x002C;
    public const uint WM_MENUCHAR = 0x0120;
    public const int ODT_MENU = 1;
    public const uint MF_STRING = 0;
    public const uint MF_SEPARATOR = 0x800;
    public const uint TPM_RIGHTBUTTON = 0x0002;
    public const uint TPM_RETURNCMD = 0x0100;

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
    public static extern bool InsertMenu(IntPtr menu, uint position, uint flags, UIntPtr id, string? text);

    [DllImport("user32.dll")]
    public static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr parameters);

    [DllImport("user32.dll")]
    public static extern int GetMenuDefaultItem(IntPtr menu, uint byPosition, uint flags);

    [DllImport("user32.dll")]
    public static extern uint GetMenuState(IntPtr menu, uint item, uint flags);

    [DllImport("user32.dll")]
    public static extern uint GetMenuItemID(IntPtr menu, int position);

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

    // GetAsyncKeyState와 달리 지금 처리하는 메시지가 온 때의 키 상태다.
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
