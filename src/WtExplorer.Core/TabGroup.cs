namespace WtExplorer.Core;

// 탭과 그룹은 Workspace의 연산으로만 바뀐다. 직접 바꾸면 불변 규칙과 변경 알림을 건너뛴다.
public sealed class FolderTab
{
    internal FolderTab(TabState state)
    {
        Path = state.Path;
        Title = state.Title;
        IsPinned = state.IsPinned;
        View = state.View;
        Sort = state.Sort;
    }

    public string Path { get; internal set; }

    public string Title { get; internal set; }

    public bool IsPinned { get; internal set; }

    public ViewKind View { get; internal set; }

    public SortOrder? Sort { get; internal set; }

    internal TabState ToState() => new(Path, Title, IsPinned, View, Sort);
}

public sealed class TabGroup
{
    internal TabGroup(string name, GroupColor color, bool isPinned, IEnumerable<FolderTab> tabs, int activeTabIndex)
    {
        Name = name;
        Color = color;
        IsPinned = isPinned;
        Items = [.. tabs];
        Tabs = Items.AsReadOnly();
        ActiveTab = Items[Math.Clamp(activeTabIndex, 0, Items.Count - 1)];
    }

    public string Name { get; internal set; }

    public GroupColor Color { get; internal set; }

    public bool IsPinned { get; internal set; }

    public FolderTab ActiveTab { get; internal set; }

    public IReadOnlyList<FolderTab> Tabs { get; }

    internal List<FolderTab> Items { get; }

    internal GroupState ToState() =>
        new(Name, Color, IsPinned, [.. Items.Select(tab => tab.ToState())], Items.IndexOf(ActiveTab));
}
