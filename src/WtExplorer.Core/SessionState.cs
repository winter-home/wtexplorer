namespace WtExplorer.Core;

// 자리는 최대화·최소화 전 보통 상태의 것이고 단위는 화면 픽셀이다.
public sealed record WindowPlacement(int Left, int Top, int Width, int Height, bool IsMaximized);

// TreeWidth의 단위는 장치 독립 픽셀이다.
public sealed record SessionState(WorkspaceState Workspace, WindowPlacement? Window, int? TreeWidth);
