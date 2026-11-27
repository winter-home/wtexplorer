namespace WtExplorer.Core;

// Sort가 null이면 폴더의 기본 정렬이다.
public sealed record TabState(string Path, string Title, bool IsPinned, ViewKind View = TabState.DefaultView, SortOrder? Sort = null)
{
    public const ViewKind DefaultView = ViewKind.Details;
}

public sealed record GroupState(string Name, GroupColor Color, bool IsPinned, IReadOnlyList<TabState> Tabs, int ActiveTabIndex);

public sealed record WorkspaceState(IReadOnlyList<GroupState> Groups, int ActiveGroupIndex);

public sealed record WorkspaceDefaults(string GroupNamePrefix, GroupColor GroupColor, string TabPath, string TabTitle);
