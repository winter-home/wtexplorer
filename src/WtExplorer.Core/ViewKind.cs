namespace WtExplorer.Core;

// 탐색기 「보기」 메뉴의 종류다. 이름은 세션 파일에도 저장된다(docs/wiki/session.md).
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

// 정렬의 첫 기준이다. 기준 열은 셸 속성 키(형식 ID와 속성 번호)로 가리킨다.
public sealed record SortOrder(Guid FormatId, uint PropertyId, bool IsDescending);
