using System.Runtime.InteropServices;

namespace WtExplorer.Interop;

// 탐색기의 탐색 창이 쓰는 트리 컨트롤이다. 쓰지 않는 메서드는 vtable의 자리만 둔다. 부르면 안 된다.
[ComImport, Guid("7cc7aed8-290e-49bc-8945-c1401cc9306c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface INameSpaceTreeControl2
{
    void Initialize(IntPtr parent, ref RECT rect, uint style);
    [PreserveSig] int TreeAdvise(INameSpaceTreeControlEvents sink, out uint cookie);
    [PreserveSig] int TreeUnadvise(uint cookie);
    [PreserveSig] int AppendRoot(IShellItem2 root, uint enumFlags, uint rootStyle, IntPtr filter);
    void InsertRoot();
    void RemoveRoot();
    void RemoveAllRoots();
    void GetRootItems();
    [PreserveSig] int SetItemState(IShellItem2 item, uint mask, uint state);
    void GetItemState();
    [PreserveSig] int GetSelectedItems(out IShellItemArray? items);
    void GetItemCustomState();
    void SetItemCustomState();
    [PreserveSig] int EnsureItemVisible(IShellItem2 item);
    void SetTheme();
    void GetNextItem();
    void HitTest();
    void GetItemRect();
    void CollapseAll();
    void SetControlStyle();
    void GetControlStyle();
    void SetControlStyle2(uint mask, uint style);
}

// 트리가 알리는 일이다. 쓰지 않는 인자는 주소로 받는다. 항목마다 오는 알림(더해짐, 지워짐)에서 래퍼를 만들지 않는다.
[ComImport, Guid("93d77985-b3d8-4484-8318-672cdda002ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface INameSpaceTreeControlEvents
{
    [PreserveSig] int OnItemClick([MarshalAs(UnmanagedType.IUnknown)] object item, uint hit, uint click);
    [PreserveSig] int OnPropertyItemCommit(IntPtr item);
    [PreserveSig] int OnItemStateChanging(IntPtr item, uint mask, uint state);
    [PreserveSig] int OnItemStateChanged(IntPtr item, uint mask, uint state);
    [PreserveSig] int OnSelectionChanged(IntPtr items);
    [PreserveSig] int OnKeyboardInput(uint msg, IntPtr wParam, IntPtr lParam);
    [PreserveSig] int OnBeforeExpand(IntPtr item);
    [PreserveSig] int OnAfterExpand(IntPtr item);
    [PreserveSig] int OnBeginLabelEdit(IntPtr item);
    [PreserveSig] int OnEndLabelEdit(IntPtr item);
    [PreserveSig] int OnGetToolTip(IntPtr item, IntPtr tip, int length);
    [PreserveSig] int OnBeforeItemDelete(IntPtr item);
    [PreserveSig] int OnItemAdded(IntPtr item, int isRoot);
    [PreserveSig] int OnItemDeleted(IntPtr item, int isRoot);
    [PreserveSig] int OnBeforeContextMenu(IntPtr item, IntPtr iid, out IntPtr result);
    [PreserveSig] int OnAfterContextMenu(IntPtr item, IntPtr menu, IntPtr iid, out IntPtr result);
    [PreserveSig] int OnBeforeStateImageChange(IntPtr item);
    [PreserveSig] int OnGetDefaultIconIndex(IntPtr item, IntPtr defaultIcon, IntPtr openIcon);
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

    public const uint NSTCIS_SELECTED = 0x0001;
    public const uint NSTCIS_SELECTEDNOEXPAND = 0x0010;

    public const uint NSTCEHT_ONITEMBUTTON = 0x0010;

    public const uint NSTCECT_LBUTTON = 0x1;
    public const uint NSTCECT_MBUTTON = 0x2;
    public const uint NSTCECT_BUTTON = 0x3;
    public const uint NSTCECT_DBLCLICK = 0x4;

    public const uint NSTCRS_VISIBLE = 0x0000;
    public const uint NSTCRS_HIDDEN = 0x0001;
    public const uint NSTCRS_EXPANDED = 0x0002;

    public const uint SHCONTF_NAVIGATION_ENUM = 0x01000;

    public const uint TVM_SETITEMHEIGHT = 0x111B;
    public const uint TVM_SETBKCOLOR = 0x111D;
    public const uint TVM_SETTEXTCOLOR = 0x111E;

    [DllImport("shell32.dll")]
    private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out IntPtr pidl);

    // 셸 항목의 절대 PIDL이다. 구하지 못하면 null이다.
    public static byte[]? IdListOf(object item)
    {
        if (SHGetIDListFromObject(item, out var pidl) != 0)
        {
            return null;
        }

        try
        {
            var idList = new byte[ILGetSize(pidl)];
            Marshal.Copy(pidl, idList, 0, idList.Length);
            return idList;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }
}
