namespace WtExplorer.Core;

public sealed record TabState(string Path, string Title, bool IsPinned = false);

public sealed record GroupState(string Name, GroupColor Color, bool IsPinned, IReadOnlyList<TabState> Tabs, int ActiveTabIndex);

public sealed record WorkspaceState(IReadOnlyList<GroupState> Groups, int ActiveGroupIndex);

public sealed record WorkspaceDefaults(string GroupName, GroupColor GroupColor, string TabPath, string TabTitle);
