using System.Runtime.InteropServices;

namespace WtExplorer.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct PROPERTYKEY
{
    public Guid FormatId;
    public uint PropertyId;
}

// 쓰지 않는 메서드는 vtable의 자리만 둔다. 부르면 안 된다. 실패는 결과로 받는다. 뷰가 폴더를 다 읽기 전이나 닫히는 중에는 실패할 수 있다.
[ComImport, Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView2
{
    void GetCurrentViewMode();
    void SetCurrentViewMode();
    void GetFolder();
    void Item();
    [PreserveSig] int ItemCount(uint flags, out int count);
    void Items();
    void GetSelectionMarkedItem();
    void GetFocusedItem();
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
    void GetSortColumnCount();
    void SetSortColumns();
    void GetSortColumns();
    void GetItem();
    void GetVisibleItem();
    void GetSelectedItem();
    [PreserveSig] int GetSelection([MarshalAs(UnmanagedType.Bool)] bool noneImpliesFolder, out IShellItemArray? items);
    void GetSelectionState();
    void InvokeVerbOnSelection();
    [PreserveSig] int SetViewModeAndIconSize(uint mode, int iconSize);
    [PreserveSig] int GetViewModeAndIconSize(out uint mode, out int iconSize);
}

[ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemArray
{
    void BindToHandler();
    void GetPropertyStore();
    void GetPropertyDescriptionList();
    void GetAttributes();
    [PreserveSig] int GetCount(out uint count);

    // 내주는 것은 IShellItem이다. 셸 확장의 항목은 IShellItem2를 구현하지 않을 수 있어 받는 쪽에서 가려 쓴다.
    [PreserveSig] int GetItemAt(uint index, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
}

[ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem2
{
    void BindToHandler();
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
