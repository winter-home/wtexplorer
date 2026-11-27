using System.Runtime.InteropServices;

namespace WtExplorer.Interop;

// 탐색기의 탐색 창이 쓰는 트리 컨트롤이다. 쓰지 않는 메서드는 vtable의 자리만 둔다. 부르면 안 된다.
[ComImport, Guid("7cc7aed8-290e-49bc-8945-c1401cc9306c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface INameSpaceTreeControl2
{
    void Initialize(IntPtr parent, ref RECT rect, uint style);
    void TreeAdvise();
    void TreeUnadvise();
    [PreserveSig] int AppendRoot(IShellItem2 root, uint enumFlags, uint rootStyle, IntPtr filter);
    void InsertRoot();
    void RemoveRoot();
    void RemoveAllRoots();
    void GetRootItems();
    void SetItemState();
    void GetItemState();
    void GetSelectedItems();
    void GetItemCustomState();
    void SetItemCustomState();
    void EnsureItemVisible();
    void SetTheme();
    void GetNextItem();
    void HitTest();
    void GetItemRect();
    void CollapseAll();
    void SetControlStyle();
    void GetControlStyle();
    void SetControlStyle2(uint mask, uint style);
}

[ComImport, Guid("00000114-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IOleWindow
{
    [PreserveSig] int GetWindow(out IntPtr hwnd);
}

internal static partial class Native
{
    public static readonly Guid CLSID_NamespaceTreeControl = new("ae054212-3535-4430-83ed-d501aa6680e6");

    public const uint NSTCS_HASEXPANDOS = 0x00000001;
    public const uint NSTCS_FULLROWSELECT = 0x00000008;
    public const uint NSTCS_ROOTHASEXPANDO = 0x00000040;
    public const uint NSTCS_SHOWSELECTIONALWAYS = 0x00000080;
    public const uint NSTCS_NOINFOTIP = 0x00000200;
    public const uint NSTCS_AUTOHSCROLL = 0x00100000;
    public const uint NSTCS_FADEINOUTEXPANDOS = 0x00200000;
    public const uint NSTCS_ALLOWJUNCTIONS = 0x10000000;

    public const uint NSTCS2_INTERRUPTNOTIFICATIONS = 0x00000001;
    public const uint NSTCS2_DISPLAYPADDING = 0x00000004;
    public const uint NSTCS2_DISPLAYPINNEDONLY = 0x00000008;
    public const uint NTSCS2_NOSINGLETONAUTOEXPAND = 0x00000010;

    public const uint NSTCRS_HIDDEN = 0x0001;
    public const uint NSTCRS_EXPANDED = 0x0002;

    public const uint SHCONTF_NAVIGATION_ENUM = 0x01000;

    public const uint TVM_SETITEMHEIGHT = 0x111B;
    public const uint TVM_SETBKCOLOR = 0x111D;
    public const uint TVM_SETTEXTCOLOR = 0x111E;
}
