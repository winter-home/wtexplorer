namespace WtExplorer.Core;

// TabState·GroupState·WorkspaceState는 그대로 세션 파일의 형식이다(docs/wiki/session.md).
// 매개변수에 기본값을 주면 그 필드가 빠진 파일도 읽히므로 기본값을 두지 않는다.

public sealed record TabState(string Path, string Title, bool IsPinned);

public sealed record GroupState(string Name, GroupColor Color, bool IsPinned, IReadOnlyList<TabState> Tabs, int ActiveTabIndex);

public sealed record WorkspaceState(IReadOnlyList<GroupState> Groups, int ActiveGroupIndex);

public sealed record WorkspaceDefaults(string GroupNamePrefix, GroupColor GroupColor, string TabPath, string TabTitle);
