namespace WtExplorer.Core;

// 창의 보통 상태(최대화·최소화 전) 자리와 최대화 여부다. 자리와 크기는 화면 픽셀이다.
public sealed record WindowPlacement(int Left, int Top, int Width, int Height, bool IsMaximized);

// 창 자리를 모르면 Window는 null이다.
public sealed record SessionState(WorkspaceState Workspace, WindowPlacement? Window);
