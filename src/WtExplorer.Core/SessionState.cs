namespace WtExplorer.Core;

// 자리는 최대화·최소화 전 보통 상태의 것이고 단위는 화면 픽셀이다.
public sealed record WindowPlacement(int Left, int Top, int Width, int Height, bool IsMaximized);

// 이름은 세션 파일에도 저장된다(docs/wiki/session.md).
public enum GitPanelSide
{
    Bottom,
    Right,
}

// 크기의 단위는 장치 독립 픽셀이고, null은 그 위치의 크기를 정한 적이 없는 것이다.
public sealed record GitPanelState(bool IsShown, GitPanelSide Side, int? BottomHeight, int? RightWidth)
{
    public static GitPanelState Default { get; } = new(false, GitPanelSide.Bottom, null, null);
}

// TreeWidth의 단위는 장치 독립 픽셀이다.
public sealed record SessionState(WorkspaceState Workspace, WindowPlacement? Window, int? TreeWidth, GitPanelState GitPanel);
