namespace WtExplorer.Core;

// 불변 규칙: 그룹은 최소 1개, 각 그룹의 탭도 최소 1개이고 활성 그룹·활성 탭은 항상 목록 안에 있다.
// 모든 변경은 이 클래스의 연산을 거쳐야 규칙이 유지된다.
public sealed class Workspace
{
    // 닫은 탭 기록은 메모리에만 두고 세션에 저장하지 않으므로 개수를 제한한다.
    private const int MaxClosedTabs = 20;

    private readonly WorkspaceDefaults _defaults;
    private readonly List<TabGroup> _groups;
    private readonly List<ClosedTab> _closedTabs = [];

    public Workspace(WorkspaceDefaults defaults, WorkspaceState? state = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaults.GroupNamePrefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaults.TabPath);
        ArgumentNullException.ThrowIfNull(defaults.TabTitle);
        RequireDefined(defaults.GroupColor);
        _defaults = defaults;
        _groups = [.. (state?.Groups ?? []).Select(CreateGroup)];
        if (_groups.Count == 0)
        {
            _groups.Add(CreateDefaultGroup(NextGroupName(), defaults.GroupColor));
        }

        // 빈 이름에는 다른 그룹의 이름이 모두 정해진 뒤에 번호를 매겨야 겹치지 않는다.
        foreach (var group in _groups.Where(group => string.IsNullOrWhiteSpace(group.Name)))
        {
            group.Name = NextGroupName();
        }

        Groups = _groups.AsReadOnly();
        ActiveGroup = _groups[Math.Clamp(state?.ActiveGroupIndex ?? 0, 0, _groups.Count - 1)];
    }

    // 상태를 바꾼 연산이 끝난 뒤에 한 번 발생한다. 모델이 내는 알림은 이것뿐이다.
    // 연산 도중에 알리면 구독자가 불변 규칙이 깨진 상태를 보거나, 구독자의 실패·재변경이 연산을 중간에서 끊는다.
    public event EventHandler? Changed;

    public IReadOnlyList<TabGroup> Groups { get; }

    public TabGroup ActiveGroup { get; private set; }

    // 연산은 작업 공간에 없는 그룹·탭을 예외로 거절한다. 나중에 실행할 그룹·탭을 붙잡아 둔 쪽은 실행 직전에 이것으로 확인한다.
    public bool Contains(TabGroup group) => _groups.Contains(group);

    public bool Contains(FolderTab tab) => _groups.Any(group => group.Items.Contains(tab));

    public WorkspaceState ToState() =>
        new([.. _groups.Select(group => group.ToState())], _groups.IndexOf(ActiveGroup));

    public void ActivateGroup(TabGroup group)
    {
        Require(group);
        if (ActiveGroup == group)
        {
            return;
        }

        ActiveGroup = group;
        RaiseChanged();
    }

    public void ActivateTab(FolderTab tab)
    {
        var group = GroupOf(tab);
        if (group.ActiveTab == tab)
        {
            return;
        }

        group.ActiveTab = tab;
        RaiseChanged();
    }

    public FolderTab AddTab(TabGroup group) => AddTab(group, _defaults.TabPath, _defaults.TabTitle);

    public FolderTab AddTab(TabGroup group, string path, string title) => AddTabs(group, [(path, title)])[0];

    // 여러 탭을 한 번의 변경으로 더하고 마지막 것을 보이는 탭으로 한다. 하나씩 더하면 더할 때마다 그 탭이 보이는 탭이 되어 화면이 그 탭의 뷰를 만든다.
    // 더한 탭들을 준다. 변경 알림을 받은 쪽이 보이는 탭을 바꿀 수 있어, 알린 뒤의 보이는 탭이 더한 탭이라는 보장은 없다.
    public IReadOnlyList<FolderTab> AddTabs(TabGroup group, IReadOnlyList<(string Path, string Title)> tabs)
    {
        Require(group);
        foreach (var (path, title) in tabs)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            ArgumentNullException.ThrowIfNull(title);
        }

        if (tabs.Count == 0)
        {
            return [];
        }

        var added = tabs.Select(tab => new FolderTab(new TabState(tab.Path, tab.Title, IsPinned: false))).ToList();
        foreach (var tab in added)
        {
            group.Items.Add(tab);
        }

        group.ActiveTab = added[^1];
        RaiseChanged();
        return added;
    }

    public FolderTab DuplicateTab(FolderTab tab)
    {
        var group = GroupOf(tab);
        var copy = new FolderTab(tab.ToState() with { IsPinned = false });
        group.Items.Insert(group.Items.IndexOf(tab) + 1, copy);
        group.ActiveTab = copy;
        RaiseChanged();
        return copy;
    }

    public bool CanCloseTab(FolderTab tab) => CanClose(GroupOf(tab), tab);

    public bool CloseTab(FolderTab tab)
    {
        if (!CanCloseTab(tab))
        {
            return false;
        }

        Close(GroupOf(tab), [tab], tab);
        return true;
    }

    public bool CanCloseOtherTabs(FolderTab keep) => ClosableOthers(keep).Count > 0;

    public void CloseOtherTabs(FolderTab keep) => Close(GroupOf(keep), ClosableOthers(keep), keep);

    public bool CanCloseTabsToRight(FolderTab tab) => ClosableToRight(tab).Count > 0;

    public void CloseTabsToRight(FolderTab tab) => Close(GroupOf(tab), ClosableToRight(tab), tab);

    public bool ReopenClosedTab()
    {
        if (_closedTabs.Count == 0)
        {
            return false;
        }

        var closed = _closedTabs[^1];
        _closedTabs.RemoveAt(_closedTabs.Count - 1);
        var group = closed.Group ?? ActiveGroup;
        var tab = new FolderTab(closed.Tab);
        group.Items.Insert(closed.Group is null ? group.Items.Count : Math.Min(closed.Index, group.Items.Count), tab);
        group.ActiveTab = tab;
        ActiveGroup = group;
        RaiseChanged();
        return true;
    }

    public void MoveTab(FolderTab tab, int index)
    {
        if (Move(GroupOf(tab).Items, tab, index))
        {
            RaiseChanged();
        }
    }

    public void MoveTabToGroup(FolderTab tab, TabGroup target)
    {
        Require(target);
        var source = GroupOf(tab);
        if (source == target)
        {
            return;
        }

        Detach(source, tab);
        target.Items.Add(tab);
        target.ActiveTab = tab;
        RaiseChanged();
    }

    public void SetTabPinned(FolderTab tab, bool isPinned)
    {
        GroupOf(tab);
        if (tab.IsPinned == isPinned)
        {
            return;
        }

        tab.IsPinned = isPinned;
        RaiseChanged();
    }

    public void UpdateTabLocation(FolderTab tab, string path, string title)
    {
        GroupOf(tab);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(title);
        if (tab.Path == path && tab.Title == title)
        {
            return;
        }

        tab.Path = path;
        tab.Title = title;
        RaiseChanged();
    }

    public void SetTabView(FolderTab tab, ViewKind view, SortOrder? sort)
    {
        GroupOf(tab);
        if (!Enum.IsDefined(view))
        {
            throw new ArgumentOutOfRangeException(nameof(view));
        }

        if (tab.View == view && tab.Sort == sort)
        {
            return;
        }

        tab.View = view;
        tab.Sort = sort;
        RaiseChanged();
    }

    public TabGroup AddGroup()
    {
        var group = CreateDefaultGroup(NextGroupName(), NextGroupColor());
        _groups.Add(group);
        ActiveGroup = group;
        RaiseChanged();
        return group;
    }

    public void RenameGroup(TabGroup group, string name)
    {
        Require(group);
        ArgumentNullException.ThrowIfNull(name);

        // 공백뿐인 이름은 받지 않는다. 이름을 고치다 비운 채 끝내면 원래 이름이 남는다.
        if (string.IsNullOrWhiteSpace(name) || group.Name == name)
        {
            return;
        }

        group.Name = name;
        RaiseChanged();
    }

    public void SetGroupColor(TabGroup group, GroupColor color)
    {
        Require(group);
        RequireDefined(color);
        if (group.Color == color)
        {
            return;
        }

        group.Color = color;
        RaiseChanged();
    }

    public void SetGroupPinned(TabGroup group, bool isPinned)
    {
        Require(group);
        if (group.IsPinned == isPinned)
        {
            return;
        }

        group.IsPinned = isPinned;
        RaiseChanged();
    }

    // 고정된 탭은 고정을 풀기 전에는 닫히지 않으므로 그런 탭이 든 그룹도 지우지 않는다.
    public bool CanRemoveGroup(TabGroup group)
    {
        Require(group);
        return _groups.Count > 1 && !group.IsPinned && !group.Items.Any(tab => tab.IsPinned);
    }

    public bool RemoveGroup(TabGroup group)
    {
        if (!CanRemoveGroup(group))
        {
            return false;
        }

        var index = _groups.IndexOf(group);
        _groups.RemoveAt(index);
        if (ActiveGroup == group)
        {
            ActiveGroup = _groups[Math.Min(index, _groups.Count - 1)];
        }

        // 닫은 탭 기록이 삭제된 그룹과 그 탭들을 붙잡지 않게 한다.
        for (var i = 0; i < _closedTabs.Count; i++)
        {
            if (_closedTabs[i].Group == group)
            {
                _closedTabs[i] = _closedTabs[i] with { Group = null };
            }
        }

        RaiseChanged();
        return true;
    }

    public void MoveGroup(TabGroup group, int index)
    {
        Require(group);
        if (Move(_groups, group, index))
        {
            RaiseChanged();
        }
    }

    // 그룹 수로 번호를 매기면 그룹을 지운 뒤에 이름이 겹치므로 비어 있는 가장 작은 번호를 쓴다.
    private string NextGroupName()
    {
        for (var number = 1; ; number++)
        {
            var name = $"{_defaults.GroupNamePrefix} {number}";
            if (_groups.All(group => group.Name != name))
            {
                return name;
            }
        }
    }

    // 이웃한 그룹과 구분되도록, 마지막 그룹의 색을 뺀 색 가운데 가장 적게 쓴 색에서 마지막 색과 가장 먼 색을 고른다. 거리가 같으면 마지막 색의 다음 색부터 본다.
    private GroupColor NextGroupColor()
    {
        var colors = Enum.GetValues<GroupColor>();
        var last = _groups[^1].Color;
        var uses = colors.ToDictionary(color => color, color => _groups.Count(group => group.Color == color));
        var fewest = colors.Where(color => color != last).Min(color => uses[color]);
        var next = Array.IndexOf(colors, last) + 1;
        return Enumerable.Range(next, colors.Length)
            .Select(index => colors[index % colors.Length])
            .Where(color => color != last && uses[color] == fewest)
            .MaxBy(color => ColorDistance(last, color));
    }

    // 유채색은 GroupColor의 선언 순서를 색상환으로 보고 그 위의 칸 수로 잰다.
    // 회색·갈색은 색상환 밖의 색이라 유채색과는 중간 거리, 서로는 가까운 색으로 본다.
    private static int ColorDistance(GroupColor a, GroupColor b)
    {
        const int OffWheel = 3;
        var wheel = Enum.GetValues<GroupColor>().Where(color => color is not (GroupColor.Gray or GroupColor.Brown)).ToArray();
        var (i, j) = (Array.IndexOf(wheel, a), Array.IndexOf(wheel, b));
        if (a == b)
        {
            return 0;
        }

        if (i < 0 || j < 0)
        {
            return i < 0 && j < 0 ? 1 : OffWheel;
        }

        var steps = Math.Abs(i - j);
        return Math.Min(steps, wheel.Length - steps);
    }

    private static void RequireDefined(GroupColor color)
    {
        if (!Enum.IsDefined(color))
        {
            throw new ArgumentOutOfRangeException(nameof(color));
        }
    }

    private static bool Move<T>(List<T> items, T item, int index)
    {
        var from = items.IndexOf(item);
        var to = Math.Clamp(index, 0, items.Count - 1);
        if (from == to)
        {
            return false;
        }

        items.RemoveAt(from);
        items.Insert(to, item);
        return true;
    }

    // 구독자 하나가 실패해도 나머지 구독자가 변경을 놓치지 않도록 모두에게 알린 뒤에 실패를 던진다.
    // 그래서 연산이 던지는 AggregateException은 상태가 이미 바뀐 뒤에 난 구독자의 실패다.
    private void RaiseChanged()
    {
        List<Exception>? failures = null;
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler)handler)(this, EventArgs.Empty);
            }
            catch (Exception failure)
            {
                (failures ??= []).Add(failure);
            }
        }

        if (failures is not null)
        {
            throw new AggregateException(failures);
        }
    }

    // 저장된 상태의 값은 만들 때만 보정한다(빈 그룹 이름은 생성자가 채운다). 유효한 이름·경로의 기준은 연산이 거절하는 기준과 같다.
    private TabGroup CreateGroup(GroupState state)
    {
        var tabs = state.Tabs.Count > 0 ? state.Tabs : [DefaultTab()];
        return new TabGroup(
            state.Name,
            Enum.IsDefined(state.Color) ? state.Color : _defaults.GroupColor,
            state.IsPinned,
            tabs.Select(tab => new FolderTab((string.IsNullOrWhiteSpace(tab.Path) ? tab with { Path = _defaults.TabPath, Title = _defaults.TabTitle } : tab) with
            {
                View = Enum.IsDefined(tab.View) ? tab.View : TabState.DefaultView,
            })),
            state.ActiveTabIndex);
    }

    // 기본 위치의 탭 하나뿐인 그룹에서는 닫지 않는다. 닫아도 같은 탭으로 채워질 뿐이고, 닫기를 반복하면 닫은 탭 기록에서 실제로 닫은 탭이 밀려난다.
    private bool CanClose(TabGroup group, FolderTab tab) =>
        !tab.IsPinned
        && !(group.Items.Count == 1 && string.Equals(tab.Path, _defaults.TabPath, StringComparison.OrdinalIgnoreCase));

    private List<FolderTab> ClosableOthers(FolderTab keep)
    {
        var group = GroupOf(keep);
        return [.. group.Items.Where(tab => tab != keep && CanClose(group, tab))];
    }

    private List<FolderTab> ClosableToRight(FolderTab tab)
    {
        var group = GroupOf(tab);
        return [.. group.Items.Skip(group.Items.IndexOf(tab) + 1).Where(other => CanClose(group, other))];
    }

    private TabGroup CreateDefaultGroup(string name, GroupColor color) =>
        CreateGroup(new GroupState(name, color, IsPinned: false, [], ActiveTabIndex: 0));

    private TabState DefaultTab() => new(_defaults.TabPath, _defaults.TabTitle, IsPinned: false);

    // 활성 탭은 닫힐 때만 anchor로 옮긴다. 닫히지 않으면 사용자가 보던 탭을 그대로 둔다.
    private void Close(TabGroup group, IReadOnlyList<FolderTab> tabs, FolderTab anchor)
    {
        if (tabs.Count == 0)
        {
            return;
        }

        if (tabs.Contains(group.ActiveTab) && !tabs.Contains(anchor))
        {
            group.ActiveTab = anchor;
        }

        foreach (var tab in tabs)
        {
            var index = Detach(group, tab);
            _closedTabs.Add(new ClosedTab(tab.ToState(), group, index));
            if (_closedTabs.Count > MaxClosedTabs)
            {
                _closedTabs.RemoveAt(0);
            }
        }

        RaiseChanged();
    }

    private int Detach(TabGroup group, FolderTab tab)
    {
        var index = group.Items.IndexOf(tab);
        group.Items.RemoveAt(index);
        if (group.Items.Count == 0)
        {
            group.Items.Add(new FolderTab(DefaultTab()));
        }

        if (group.ActiveTab == tab)
        {
            group.ActiveTab = group.Items[Math.Min(index, group.Items.Count - 1)];
        }

        return index;
    }

    private void Require(TabGroup group)
    {
        if (!Contains(group))
        {
            throw new ArgumentException("작업 공간에 없는 그룹입니다.", nameof(group));
        }
    }

    private TabGroup GroupOf(FolderTab tab) =>
        _groups.FirstOrDefault(group => group.Items.Contains(tab))
        ?? throw new ArgumentException("작업 공간에 없는 탭입니다.", nameof(tab));

    // Group이 null이면 원래 그룹이 삭제된 기록이다.
    private sealed record ClosedTab(TabState Tab, TabGroup? Group, int Index);
}
