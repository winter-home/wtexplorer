using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 탐색기 「보기」 메뉴의 종류다.
internal enum ViewKind
{
    ExtraLargeIcons,
    LargeIcons,
    MediumIcons,
    SmallIcons,
    List,
    Details,
    Tiles,
    Content,
}

internal static class ViewKinds
{
    // 탐색기에서 그 보기를 골랐을 때 뷰가 갖는 보기 모드와 아이콘 크기다.
    public static (uint Mode, int IconSize) ShellValue(this ViewKind kind) => kind switch
    {
        ViewKind.ExtraLargeIcons => (Native.FVM_ICON, 256),
        ViewKind.LargeIcons => (Native.FVM_ICON, 96),
        ViewKind.MediumIcons => (Native.FVM_ICON, 48),
        ViewKind.SmallIcons => (Native.FVM_SMALLICON, 16),
        ViewKind.List => (Native.FVM_LIST, 16),
        ViewKind.Details => (Native.FVM_DETAILS, 16),
        ViewKind.Tiles => (Native.FVM_TILE, 48),
        ViewKind.Content => (Native.FVM_CONTENT, 32),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // 셸의 보기 메뉴가 표시를 붙이는 기준과 같다. 아이콘 보기는 크기를 바퀴로 바꿀 수 있어 사이 값이 온다.
    public static ViewKind? Of(uint mode, int iconSize) => mode switch
    {
        Native.FVM_ICON => iconSize switch
        {
            >= 256 => ViewKind.ExtraLargeIcons,
            >= 96 => ViewKind.LargeIcons,
            >= 48 => ViewKind.MediumIcons,
            _ => ViewKind.SmallIcons,
        },
        Native.FVM_SMALLICON => ViewKind.SmallIcons,
        Native.FVM_LIST => ViewKind.List,
        Native.FVM_DETAILS => ViewKind.Details,
        Native.FVM_TILE => ViewKind.Tiles,
        Native.FVM_CONTENT => ViewKind.Content,
        _ => null,
    };
}
