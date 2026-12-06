namespace WtExplorer.Core;

// 이름이 디자인 토큰 `Group.*`의 키다. 값을 추가하거나 이름을 바꾸면 두 테마 사전의 키도 함께 바꾼다.
// 이름은 세션 파일에도 저장된다(docs/wiki/session.md). 회색·갈색 뒤의 유채색은 색상환 순서여야 한다. 새 그룹 색을 이 순서로 재어 고른다(Workspace).
public enum GroupColor
{
    Gray,
    Brown,
    Red,
    Orange,
    Yellow,
    Lime,
    Green,
    Teal,
    Blue,
    Indigo,
    Purple,
    Pink,
}
