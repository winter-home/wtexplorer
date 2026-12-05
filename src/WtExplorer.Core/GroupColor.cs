namespace WtExplorer.Core;

// 이름이 디자인 토큰 `Group.*`의 키다. 값을 추가하거나 이름을 바꾸면 두 테마 사전의 키도 함께 바꾼다.
// 이름은 세션 파일에도 저장된다(docs/wiki/session.md). 순서는 색 메뉴의 순서이고, 회색·갈색 뒤의 유채색은 색상환 순서여야 한다.
// 새 그룹의 색은 이 색상환에서 앞 그룹과 먼 색으로 고른다(Workspace).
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
