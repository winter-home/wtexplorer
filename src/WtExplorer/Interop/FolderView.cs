using System.Runtime.InteropServices;

namespace WtExplorer.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTYKEY
{
    public Guid FormatId;
    public uint PropertyId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SORTCOLUMN
{
    public PROPERTYKEY Key;

    // 1이면 오름차순, -1이면 내림차순이다.
    public int Direction;
}

// 쓰지 않는 메서드는 vtable의 자리만 둔다. 부르면 안 된다. 실패는 결과로 받는다. 뷰가 폴더를 다 읽기 전이나 닫히는 중에는 실패할 수 있다.
[ComImport, Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView2
{
    void GetCurrentViewMode();
    void SetCurrentViewMode();
    [PreserveSig] int GetFolder(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? folder);
    void Item();
    [PreserveSig] int ItemCount(uint flags, out int count);
    void Items();
    void GetSelectionMarkedItem();
    [PreserveSig] int GetFocusedItem(out int index);
    void GetItemPosition();
    void GetSpacing();
    void GetDefaultSpacing();
    void GetAutoArrange();
    void SelectItem();
    void SelectAndPositionItems();
    void SetGroupBy();
    void GetGroupBy();
    void SetViewProperty();
    void GetViewProperty();
    void SetTileViewProperties();
    void SetExtendedTileViewProperties();
    void SetText();
    void SetCurrentFolderFlags();
    void GetCurrentFolderFlags();
    [PreserveSig] int GetSortColumnCount(out int count);
    [PreserveSig] int SetSortColumns([In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] SORTCOLUMN[] columns, int count);
    [PreserveSig] int GetSortColumns([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] SORTCOLUMN[] columns, int count);
    [PreserveSig] int GetItem(int index, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
    void GetVisibleItem();
    void GetSelectedItem();
    [PreserveSig] int GetSelection([MarshalAs(UnmanagedType.Bool)] bool noneImpliesFolder, out IShellItemArray? items);
    void GetSelectionState();
    void InvokeVerbOnSelection();
    [PreserveSig] int SetViewModeAndIconSize(uint mode, int iconSize);
    [PreserveSig] int GetViewModeAndIconSize(out uint mode, out int iconSize);
    void SetGroupSubsetCount();
    void GetGroupSubsetCount();
    void SetRedraw();
    void IsMoveInSameFolder();
    [PreserveSig] int DoRename();
}

[ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemArray
{
    void BindToHandler();
    void GetPropertyStore();
    void GetPropertyDescriptionList();

    // 물은 속성 가운데 모든 항목에 있는 것만 낸다(how가 SIATTRIBFLAGS_AND일 때). 일부만 있으면 결과는 1(S_FALSE)이다.
    [PreserveSig] int GetAttributes(int how, uint mask, out uint attributes);
    [PreserveSig] int GetCount(out uint count);

    // 내주는 것은 IShellItem이다. 셸 확장의 항목은 IShellItem2를 구현하지 않을 수 있어 받는 쪽에서 가려 쓴다.
    [PreserveSig] int GetItemAt(uint index, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
}

[ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem2
{
    [PreserveSig] int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    void GetParent();
    void GetDisplayName();

    // 물은 속성이 모두 있으면 0, 일부만 있으면 1(S_FALSE)이다.
    [PreserveSig] int GetAttributes(uint mask, out uint attributes);
    void Compare();
    void GetPropertyStore();
    void GetPropertyStoreWithCreateObject();
    void GetPropertyStoreForKeys();
    void GetPropertyDescriptionList();
    void Update();
    void GetProperty();
    void GetCLSID();
    void GetFileTime();
    void GetInt32();
    void GetString();
    void GetUInt32();
    [PreserveSig] int GetUInt64(ref PROPERTYKEY key, out ulong value);
}

[ComImport, Guid("11a66efa-382e-451a-9234-1e0e12ef3085"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLibrary
{
    [PreserveSig] int LoadLibraryFromItem(IShellItem2 library, uint mode);
    void LoadLibraryFromKnownFolder();
    void AddFolder();
    void RemoveFolder();
    void GetFolders();
    void ResolveFolder();
    [PreserveSig] int GetDefaultSaveFolder(int type, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? folder);
}

[ComImport, Guid("d9b3211d-e57f-4426-aaef-30a806add397")]
internal class ShellLibrary
{
}

internal static partial class Native
{
    public const int SIATTRIBFLAGS_AND = 1;
    public const int SIATTRIBFLAGS_OR = 2;

    // 이것을 주지 않으면 셸은 항목이 많은 배열에서 앞쪽 일부만 보고 답한다.
    public const int SIATTRIBFLAGS_ALLITEMS = 0x4000;

    [DllImport("shell32.dll")]
    public static extern int SHCreateItemFromIDList(byte[] pidl, ref Guid riid, out IShellItem2? item);

    // 물은 속성 가운데 그 위치에 있는 것이다. 위치를 열 수 없으면 없는 것으로 본다.
    public static uint AttributesOf(byte[] pidl, uint mask)
    {
        var iid = typeof(IShellItem2).GUID;
        if (SHCreateItemFromIDList(pidl, ref iid, out var item) != 0 || item is null)
        {
            return 0;
        }

        try
        {
            return item.GetAttributes(mask, out var attributes) >= 0 ? attributes & mask : 0;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    // 라이브러리로 열리고 기본 저장 위치가 있는지다. 라이브러리가 아닌 위치는 열리지 않는다.
    public static bool HasLibrarySaveFolder(byte[] pidl)
    {
        const uint STGM_READ = 0;
        const int DSFT_DETECT = 1;
        var iid = typeof(IShellItem2).GUID;
        if (SHCreateItemFromIDList(pidl, ref iid, out var item) != 0 || item is null)
        {
            return false;
        }

        IShellLibrary? library = null;
        try
        {
            library = (IShellLibrary)new ShellLibrary();
            if (library.LoadLibraryFromItem(item, STGM_READ) < 0 || library.GetDefaultSaveFolder(DSFT_DETECT, ref iid, out var folder) < 0 || folder is null)
            {
                return false;
            }

            Marshal.ReleaseComObject(folder);
            return true;
        }
        catch (COMException)
        {
            // 라이브러리 객체를 만들지 못하면 저장 위치가 없는 것으로 본다. 탐색을 마치는 처리는 이어 간다.
            return false;
        }
        finally
        {
            if (library is not null)
            {
                Marshal.ReleaseComObject(library);
            }

            Marshal.ReleaseComObject(item);
        }
    }
}
