namespace WtExplorer.Core;

// 이름은 세션 파일에도 저장된다(docs/wiki/session.md).
public enum ViewKind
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

public sealed record SortOrder(Guid FormatId, uint PropertyId, bool IsDescending);
