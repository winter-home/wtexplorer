using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace WtExplorer.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
    public int Left, Top, Right, Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FOLDERSETTINGS
{
    public uint ViewMode;
    public uint Flags;
}

// 메서드 순서가 COM vtable 순서이므로 바꾸거나 빼면 안 된다.
[ComImport, Guid("dfd3b6b5-c10c-4be9-85f6-a66969f402f6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IExplorerBrowser
{
    void Initialize(IntPtr hwndParent, ref RECT prc, ref FOLDERSETTINGS pfs);
    void Destroy();
    void SetRect(IntPtr phdwp, RECT rcBrowser);
    void SetPropertyBag([MarshalAs(UnmanagedType.LPWStr)] string pszPropertyBag);
    void SetEmptyText([MarshalAs(UnmanagedType.LPWStr)] string pszEmptyText);
    void SetFolderSettings(ref FOLDERSETTINGS pfs);
    void Advise(IExplorerBrowserEvents psbe, out uint pdwCookie);
    void Unadvise(uint dwCookie);
    void SetOptions(uint dwFlag);
    void GetOptions(out uint pdwFlag);

    // 탐색 실패는 결과로 받는다. 예외로 받으면 실패 코드에 따라 종류가 달라져(접근 거부 등) 호출부가 일부만 처리하게 된다.
    [PreserveSig] int BrowseToIDList(IntPtr pidl, uint uFlags);

    void BrowseToObject([MarshalAs(UnmanagedType.IUnknown)] object punk, uint uFlags);
    void FillFromObject([MarshalAs(UnmanagedType.IUnknown)] object punk, uint dwFlags);
    void RemoveAll();

    // 뷰가 없으면(탐색에 실패한 탭) 실패한다. 그것은 예외로 다룰 일이 아니다.
    [PreserveSig] int GetCurrentView(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
}

[ComImport, Guid("361bbdc7-e6ee-4e13-be58-58e2240c810f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IExplorerBrowserEvents
{
    [PreserveSig] int OnNavigationPending(IntPtr pidlFolder);
    [PreserveSig] int OnViewCreated([MarshalAs(UnmanagedType.IUnknown)] object psv);
    [PreserveSig] int OnNavigationComplete(IntPtr pidlFolder);
    [PreserveSig] int OnNavigationFailed(IntPtr pidlFolder);
}

[ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellServiceProvider
{
    [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IntPtr result);
}

// 뷰는 이 인터페이스의 IID를 서비스 이름으로 물어 찾는다.
[ComImport, Guid("000214f1-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICommDlgBrowser
{
    [PreserveSig] int OnDefaultCommand(IntPtr view);
    [PreserveSig] int OnStateChange(IntPtr view, uint change);
    [PreserveSig] int IncludeObject(IntPtr view, IntPtr pidl);
}

// 앞의 세 자리는 ICommDlgBrowser의 것이다.
[ComImport, Guid("10339516-2894-11d2-9039-00c04f8eeb3e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICommDlgBrowser2
{
    [PreserveSig] int OnDefaultCommand(IntPtr view);
    [PreserveSig] int OnStateChange(IntPtr view, uint change);
    [PreserveSig] int IncludeObject(IntPtr view, IntPtr pidl);
    [PreserveSig] int Notify(IntPtr view, uint type);
    [PreserveSig] int GetDefaultMenuText(IntPtr view, IntPtr text, int size);
    [PreserveSig] int GetViewFlags(out uint flags);
}

// 쓰지 않는 메서드는 vtable의 자리만 둔다. 부르면 안 된다.
[ComImport, Guid("000214e3-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellView
{
    [PreserveSig] int GetWindow(out IntPtr hwnd);
    void ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool enterMode);
    [PreserveSig] int TranslateAccelerator(ref MSG msg);
    void EnableModeless([MarshalAs(UnmanagedType.Bool)] bool enable);
    void UIActivate(uint state);

    // 보던 폴더가 없어진 뒤 등에는 실패할 수 있다. 예외로 받으면 새로 고침 한 번이 앱을 끝낸다.
    [PreserveSig] int Refresh();

    void CreateViewWindow();
    void DestroyViewWindow();
    void GetCurrentInfo();
    void AddPropertySheetPages();
    void SaveViewState();
    [PreserveSig] int SelectItem([MarshalAs(UnmanagedType.LPArray)] byte[] pidl, uint flags);
    [PreserveSig] int GetItemObject(uint item, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
}

[ComImport, Guid("000214f2-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumIDList
{
    [PreserveSig] int Next(uint count, out IntPtr pidl, out uint fetched);
}

// 쓰지 않는 메서드는 vtable의 자리만 둔다. 부르면 안 된다. 실패는 결과로 받는다. 읽을 수 없는 폴더는 예외로 다룰 일이 아니다.
[ComImport, Guid("000214e6-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellFolder
{
    void ParseDisplayName();
    [PreserveSig] int EnumObjects(IntPtr hwnd, uint flags, out IEnumIDList? items);
    [PreserveSig] int BindToObject([MarshalAs(UnmanagedType.LPArray)] byte[] pidl, IntPtr bindCtx, ref Guid riid, out IShellFolder? folder);
    void BindToStorage();
    [PreserveSig] int CompareIDs(IntPtr lParam, [MarshalAs(UnmanagedType.LPArray)] byte[] pidl1, [MarshalAs(UnmanagedType.LPArray)] byte[] pidl2);
    [PreserveSig] int CreateViewObject(IntPtr owner, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? view);
    [PreserveSig] int GetAttributesOf(uint count, ref IntPtr pidl, ref uint attributes);
}

[ComImport, Guid("68284faa-6a48-11d0-8c78-00c04fd918b4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInputObject
{
    [PreserveSig] int UIActivateIO([MarshalAs(UnmanagedType.Bool)] bool fActivate, ref MSG pMsg);
    [PreserveSig] int HasFocusIO();
    [PreserveSig] int TranslateAcceleratorIO(ref MSG pMsg);
}

// 넘기기만 하고 메서드를 부르지 않아 vtable 자리를 두지 않는다.
[ComImport, Guid("0fc988d4-c935-4b97-a973-46282ea175c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICondition
{
}

[ComImport, Guid("a879e3c4-af77-44fb-8f37-ebd1487cf920"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IQueryParserManager
{
    [PreserveSig] int CreateLoadedParser([MarshalAs(UnmanagedType.LPWStr)] string catalog, ushort langId, ref Guid riid, out IQueryParser? parser);
    [PreserveSig] int InitializeOptions([MarshalAs(UnmanagedType.Bool)] bool naturalQuery, [MarshalAs(UnmanagedType.Bool)] bool autoWildcard, IQueryParser parser);
}

[ComImport, Guid("2ebdee67-3505-43f8-9946-ea44abc8e5b0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IQueryParser
{
    [PreserveSig] int Parse([MarshalAs(UnmanagedType.LPWStr)] string input, IntPtr customProperties, out IQuerySolution? solution);
    void SetOption();
    void GetOption();
    [PreserveSig] int SetMultiOption(int option, [MarshalAs(UnmanagedType.LPWStr)] string key, [In] ref TextVariant value);
}

// VT_LPWSTR를 담은 PROPVARIANT와 같은 배치여야 한다.
[StructLayout(LayoutKind.Sequential)]
internal struct TextVariant(string text)
{
    private const ushort VT_LPWSTR = 31;

    public ushort Type = VT_LPWSTR;
    public ushort Reserved1, Reserved2, Reserved3;

    [MarshalAs(UnmanagedType.LPWStr)]
    public string Text = text;

    public IntPtr Unused;
}

// GetQuery 앞의 넷은 이 인터페이스가 물려받는 IConditionFactory의 자리다.
[ComImport, Guid("d6ebc66b-8921-4193-afdd-a1789fb7ff57"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IQuerySolution
{
    void MakeNot();
    void MakeAndOr();
    void MakeLeaf();
    [PreserveSig] int Resolve(ICondition condition, int options, ref SYSTEMTIME now, out ICondition? resolved);
    [PreserveSig] int GetQuery(out ICondition? condition, IntPtr mainType);
}

[ComImport, Guid("a0ffbc28-5482-4366-be27-3e81e78e06c2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISearchFolderItemFactory
{
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name);
    void SetFolderTypeID();
    void SetFolderLogicalViewMode();
    void SetIconSize();
    void SetVisibleColumns();
    void SetSortColumns();
    void SetGroupColumn();
    void SetStacks();
    [PreserveSig] int SetScope(IntPtr shellItemArray);
    [PreserveSig] int SetCondition(ICondition condition);
    void GetShellItem();
    [PreserveSig] int GetIDList(out IntPtr pidl);
}

[StructLayout(LayoutKind.Sequential)]
internal struct SYSTEMTIME
{
    public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
}

internal static partial class Native
{
    public static readonly Guid CLSID_ExplorerBrowser = new("71f96385-ddd6-48d3-a0c1-ae06e8b055fb");
    public static readonly Guid CLSID_QueryParserManager = new("5088b39a-29b4-4d9d-8245-4ee289222f66");
    public static readonly Guid CLSID_SearchFolderItemFactory = new("14010e02-bbbd-41f0-88e3-eda371216584");

    public const uint CLSCTX_INPROC_SERVER = 1;

    // 만들지 못한 것을 결과로 받는다. Activator로 만들면 실패 코드마다 다른 예외가 난다(등록 없음, 거부, DLL 없음).
    [DllImport("ole32.dll")]
    public static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? created);

    public const ushort LOCALE_USER_DEFAULT = 0x0400;
    public const int SQRO_DONT_SPLIT_WORDS = 0x40;
    public const int SQMO_DEFAULT_PROPERTY = 1;

    public const uint EBO_NOBORDER = 0x40;

    public const uint FWF_AUTOARRANGE = 0x00000001;
    public const uint FWF_NOHEADERINALLVIEWS = 0x01000000;
    public const uint FVM_ICON = 1;
    public const uint FVM_SMALLICON = 2;
    public const uint FVM_LIST = 3;
    public const uint FVM_DETAILS = 4;
    public const uint FVM_TILE = 6;
    public const uint FVM_CONTENT = 8;

    public const int E_NOINTERFACE = unchecked((int)0x80004002);
    public const int E_FAIL = unchecked((int)0x80004005);
    public const uint CDB2GVF_NOSELECTVERB = 0x08;
    public const uint CDB2GVF_NOINCLUDEITEM = 0x10;
    public const uint SVGIO_BACKGROUND = 0;
    public const uint SVGIO_SELECTION = 1;
    public const uint SVGIO_ALLVIEW = 2;
    public const uint SVSI_SELECT = 0x1;
    public const uint SVSI_DESELECTOTHERS = 0x4;
    public const uint SVSI_ENSUREVISIBLE = 0x8;
    public const uint SVSI_FOCUSED = 0x10;

    public static readonly Guid IID_IDispatch = new("00020400-0000-0000-c000-000000000046");

    public static readonly PROPERTYKEY PKEY_Size = new() { FormatId = new Guid("b725f130-47ef-101a-a5f1-02608c9eebac"), PropertyId = 12 };

    [DllImport("shlwapi.dll")]
    public static extern int SHCreateThreadRef(IntPtr pcRef, out IntPtr ppunk);

    [DllImport("shlwapi.dll")]
    public static extern int SHSetThreadRef(IntPtr punk);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr StrFormatByteSizeW(long bytes, [Out] char[] text, uint capacity);

    // 탐색기가 크기를 적는 것과 같은 글자(「114바이트」, 「1.20KB」)를 내려고 셸에 맡긴다.
    public static string FormatBytes(long bytes)
    {
        var text = new char[32];
        StrFormatByteSizeW(bytes, text, (uint)text.Length);
        return new string(text, 0, Math.Max(0, Array.IndexOf(text, '\0')));
    }

    public const uint SBSP_ABSOLUTE = 0x0000;

    public const uint SHCONTF_FOLDERS = 0x20;
    private const uint SHCONTF_INCLUDEHIDDEN = 0x80;
    private const uint SHCONTF_INCLUDESUPERHIDDEN = 0x10000;
    public const uint AllHiddenItemFlags = SHCONTF_INCLUDEHIDDEN | SHCONTF_INCLUDESUPERHIDDEN;
    public const uint SFGAO_CANCOPY = 0x1;
    public const uint SFGAO_CANMOVE = 0x2;
    public const uint SFGAO_CANRENAME = 0x10;
    public const uint SFGAO_CANDELETE = 0x20;
    public const uint SFGAO_DROPTARGET = 0x100;
    public const uint SFGAO_STREAM = 0x00400000;
    public const uint SFGAO_FILESYSTEM = 0x40000000;
    public const uint SFGAO_FOLDER = 0x20000000;

    public const uint SIGDN_NORMALDISPLAY = 0x00000000;
    public const uint SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;

    public const uint WS_CHILD = 0x40000000;
    public const uint WS_VISIBLE = 0x10000000;
    public const uint WS_CLIPCHILDREN = 0x02000000;
    public const uint WS_CLIPSIBLINGS = 0x04000000;

    public const uint WM_THEMECHANGED = 0x031A;
    public const int WM_SETTINGCHANGE = 0x001A;

    public const int APPMODE_FORCEDARK = 2;
    public const int APPMODE_FORCELIGHT = 3;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    public static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool GetKeyboardState(byte[] state);

    [DllImport("user32.dll")]
    public static extern bool SetKeyboardState(byte[] state);

    // GetKeyState와 달리 스레드가 아직 처리하지 않은 입력도 반영한다.
    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);

    [DllImport("user32.dll")]
    public static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    public static extern IntPtr DispatchMessage(ref MSG msg);

    [DllImport("user32.dll")]
    public static extern bool IsChild(IntPtr parent, IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetFocus();

    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHParseDisplayName(string name, IntPtr bindCtx, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHParseDisplayName")]
    public static extern int SHParseDisplayName(string name, System.Runtime.InteropServices.ComTypes.IBindCtx bindCtx, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("ole32.dll")]
    public static extern int CreateBindCtx(uint reserved, out System.Runtime.InteropServices.ComTypes.IBindCtx bindCtx);

    [DllImport("shell32.dll")]
    private static extern int SHGetNameFromIDList(byte[] pidl, uint sigdn, out IntPtr name);

    [DllImport("shell32.dll")]
    public static extern int SHCreateShellItemArrayFromIDLists(uint count, ref IntPtr pidls, out IntPtr array);

    [DllImport("kernel32.dll")]
    public static extern void GetLocalTime(out SYSTEMTIME time);

    [DllImport("shell32.dll")]
    public static extern uint ILGetSize(IntPtr pidl);

    [DllImport("shell32.dll")]
    public static extern int SHGetDesktopFolder(out IShellFolder folder);

    [DllImport("shell32.dll")]
    private static extern void SHGetSetSettings([In, Out] byte[] state, uint mask, [MarshalAs(UnmanagedType.Bool)] bool set);

    private const uint SSF_SHOWALLOBJECTS = 0x1;
    private const uint SSF_SHOWSUPERHIDDEN = 0x40000;

    public static uint HiddenItemFlags
    {
        get
        {
            // 상태(SHELLSTATE)의 첫 4바이트가 한 비트씩의 플래그 묶음이다. 숨긴 항목 표시가 첫 비트, 보호된 파일 표시가 열여섯째 비트다.
            var state = new byte[64];
            SHGetSetSettings(state, SSF_SHOWALLOBJECTS | SSF_SHOWSUPERHIDDEN, false);
            var bits = BitConverter.ToUInt32(state, 0);

            // 보호된 파일은 숨긴 항목을 보일 때만 보인다.
            return (bits & 1) == 0 ? 0 : SHCONTF_INCLUDEHIDDEN | ((bits & 0x8000) == 0 ? 0 : SHCONTF_INCLUDESUPERHIDDEN);
        }
    }

    // 셸 상태에 없는 설정(탐색 창 설정, 간격 좁게 보기)은 폴더 옵션과 탐색기의 메뉴가 이 값을 쓴다.
    // 읽지 못하면 꺼진 것으로 본다. 설정 하나를 읽지 못해 탐색 창을 만들지 못하면 안 된다.
    public static bool ExplorerSetting(string name)
    {
        try
        {
            return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", name, null) is int value && value != 0;
        }
        catch (Exception exception) when (exception is System.Security.SecurityException or System.IO.IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [DllImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ILIsEqual(byte[] pidl1, byte[] pidl2);

    [DllImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ILIsParent(byte[] parent, byte[] child, [MarshalAs(UnmanagedType.Bool)] bool immediate);

    // 다크 모드용 uxtheme 함수는 이름 없이 서수로만 노출된다(비공개 API).
    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    public static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#133")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool AllowDarkModeForWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.I1)] bool allow);

    // 내장한 셸 컨트롤은 테마가 바뀌었다는 알림을 받을 때 이 표시를 읽어 다시 그린다.
    public static void SetDarkMode(IntPtr hwnd, bool dark)
    {
        // 창이 없으면 아래의 열거가 화면의 모든 최상위 창을 돈다.
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        AllowDarkModeForWindow(hwnd, dark);
        EnumChildWindows(hwnd, (child, _) =>
        {
            AllowDarkModeForWindow(child, dark);
            SendMessage(child, WM_THEMECHANGED, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }

    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    public static extern void FlushMenuThemes();

    [StructLayout(LayoutKind.Sequential)]
    public struct MARGINS
    {
        public int Left, Right, Top, Bottom;
    }

    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    public const int DWMWA_CAPTION_BUTTON_BOUNDS = 5;
    public const int DWMSBT_TABBEDWINDOW = 4;

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);

    [DllImport("dwmapi.dll")]
    public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    [DllImport("dwmapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DwmDefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, out IntPtr result);

    public const int WM_NCCALCSIZE = 0x0083;
    public const int WM_NCHITTEST = 0x0084;
    public const int WM_ACTIVATE = 0x0006;
    public const int WA_INACTIVE = 0;
    public const int WM_SETFOCUS = 0x0007;
    public const int WM_APPCOMMAND = 0x0319;
    public const int WM_APP = 0x8000;
    public const int APPCOMMAND_BROWSER_BACKWARD = 1;
    public const int APPCOMMAND_BROWSER_FORWARD = 2;
    public const int APPCOMMAND_BROWSER_REFRESH = 3;
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_XBUTTONDOWN = 0x020B;
    public const int WM_NCRBUTTONDOWN = 0x00A4;
    public const int WM_NCMBUTTONDOWN = 0x00A7;
    public const int WM_NCXBUTTONDOWN = 0x00AB;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_MOUSEHWHEEL = 0x020E;
    public const int WM_NCLBUTTONDOWN = 0x00A1;
    public const long KF_PREVIOUSLY_DOWN = 1L << 30;
    public const int VK_TAB = 0x09;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;
    public const int VK_LSHIFT = 0xA0;
    public const int VK_RSHIFT = 0xA1;

    public const int HTCLIENT = 1;
    public const int HTCAPTION = 2;
    public const int HTTOP = 12;
    public const int HTTOPLEFT = 13;
    public const int HTTOPRIGHT = 14;

    public const int SM_CXSIZEFRAME = 32;
    public const int SM_CXPADDEDBORDER = 92;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    public static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hwnd, int command);

    public const int SW_RESTORE = 9;
    public const uint SW_HIDE = 0;
    public const uint SW_SHOWMINIMIZED = 2;
    public const uint SW_SHOWMAXIMIZED = 3;
    public const uint WPF_RESTORETOMAXIMIZED = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int Length;
        public uint Flags, ShowCmd;
        public int MinX, MinY, MaxX, MaxY;
        public RECT NormalPosition;
    }

    [DllImport("user32.dll")]
    public static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    public const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int Size;
        public RECT Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    public const uint ABM_GETAUTOHIDEBAREX = 11;
    public const uint ABE_LEFT = 0;
    public const uint ABE_TOP = 1;
    public const uint ABE_RIGHT = 2;
    public const uint ABE_BOTTOM = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA
    {
        public int Size;
        public IntPtr Window;
        public uint CallbackMessage, Edge;
        public RECT Rect;
        public IntPtr Param;
    }

    [DllImport("shell32.dll")]
    public static extern IntPtr SHAppBarMessage(uint message, ref APPBARDATA data);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetricsForDpi(int index, uint dpi);

    public const int SIID_FOLDER = 3;
    public const uint SHGSI_ICON = 0x100;
    public const uint SHGSI_SMALLICON = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHSTOCKICONINFO
    {
        public uint Size;
        public IntPtr Icon;
        public int SystemImageIndex, IconIndex;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Path;
    }

    [DllImport("shell32.dll")]
    public static extern int SHGetStockIconInfo(int id, uint flags, ref SHSTOCKICONINFO info);

    public const uint SHGFI_ICON = 0x100;
    public const uint SHGFI_SMALLICON = 0x1;
    public const uint SHGFI_PIDL = 0x8;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(byte[] pidl, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, [Out] char[] name, int capacity);

    public static string ClassNameOf(IntPtr hwnd)
    {
        var name = new char[256];
        return new string(name, 0, GetClassName(hwnd, name, name.Length));
    }

    public static string? NameOf(byte[] pidl, uint sigdn) => SHGetNameFromIDList(pidl, sigdn, out var name) == 0 ? TakeString(name) : null;

    private static string? TakeString(IntPtr ptr)
    {
        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }
}
