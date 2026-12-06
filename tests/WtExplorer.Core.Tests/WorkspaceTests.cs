using System.Text.Json;
using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class WorkspaceTests
{
    private static readonly WorkspaceDefaults Defaults = new("기본", GroupColor.Blue, "::{HOME}", "홈");

    private static Workspace Create(params string[][] groups) =>
        new(Defaults, new WorkspaceState(
            [.. groups.Select((paths, i) => new GroupState($"g{i}", GroupColor.Gray, false, [.. paths.Select(p => new TabState(p, p, false))], 0))],
            0));

    private static string[] Paths(TabGroup group) => [.. group.Tabs.Select(tab => tab.Path)];

    private static void AssertInvariants(Workspace workspace)
    {
        Assert.NotEmpty(workspace.Groups);
        Assert.Contains(workspace.ActiveGroup, workspace.Groups);
        Assert.All(workspace.Groups, group =>
        {
            Assert.NotEmpty(group.Tabs);
            Assert.Contains(group.ActiveTab, group.Tabs);
        });
        Assert.Equal(workspace.Groups.Sum(group => group.Tabs.Count), workspace.Groups.SelectMany(group => group.Tabs).Distinct().Count());
    }

    private static string Describe(Workspace workspace) =>
        JsonSerializer.Serialize(workspace.Groups.Select(group => new
        {
            group.Name,
            group.Color,
            group.IsPinned,
            IsActive = group == workspace.ActiveGroup,
            Tabs = group.Tabs.Select(tab => new { tab.Path, tab.Title, tab.IsPinned, IsActive = tab == group.ActiveTab }),
        }));

    [Fact]
    public void 만들_때_쓸_수_없는_값은_기본값으로_채운다()
    {
        var empty = new Workspace(Defaults, new WorkspaceState([], 5));
        Assert.Equal(["::{HOME}"], Paths(Assert.Single(empty.Groups)));
        Assert.Equal("기본 1", empty.ActiveGroup.Name);

        var noTabs = new Workspace(Defaults, new WorkspaceState([new GroupState("g", (GroupColor)99, false, [], 3)], -1));
        Assert.Equal(["::{HOME}"], Paths(noTabs.ActiveGroup));
        Assert.Same(noTabs.ActiveGroup.Tabs[0], noTabs.ActiveGroup.ActiveTab);
        Assert.Equal(GroupColor.Blue, noTabs.ActiveGroup.Color);

        var blank = new Workspace(Defaults, new WorkspaceState([new GroupState(" ", GroupColor.Red, false, [new TabState("", "x", true)], 0)], 0));
        Assert.Equal("기본 1", blank.ActiveGroup.Name);
        Assert.Equal(new TabState("::{HOME}", "홈", true), blank.ToState().Groups[0].Tabs[0]);
    }

    [Fact]
    public void 그룹의_마지막_탭이_닫히거나_옮겨지면_기본_탭이_채운다()
    {
        var workspace = Create(["a"], ["b"]);
        var first = workspace.Groups[0];
        var second = workspace.Groups[1];

        workspace.CloseTab(first.Tabs[0]);
        Assert.Equal(["::{HOME}"], Paths(first));
        Assert.Same(first.Tabs[0], first.ActiveTab);

        workspace.MoveTabToGroup(second.Tabs[0], first);
        Assert.Equal(["::{HOME}", "b"], Paths(first));
        Assert.Equal(["::{HOME}"], Paths(second));
        Assert.Same(second.Tabs[0], second.ActiveTab);

        var filled = second.Tabs[0];
        Assert.False(workspace.CloseTab(filled));
        Assert.Same(filled, Assert.Single(second.Tabs));
    }

    [Fact]
    public void 일괄_닫기는_고정된_탭을_남기고_활성_탭은_닫힐_때만_옮긴다()
    {
        var workspace = Create(["a", "b", "c", "d"]);
        var group = workspace.Groups[0];
        workspace.SetTabPinned(group.Tabs[3], true);
        workspace.ActivateTab(group.Tabs[2]);

        workspace.CloseTabsToRight(group.Tabs[1]);
        Assert.Equal(["a", "b", "d"], Paths(group));
        Assert.Equal("b", group.ActiveTab.Path);

        workspace.ActivateTab(group.Tabs[2]);
        workspace.CloseOtherTabs(group.Tabs[0]);
        Assert.Equal(["a", "d"], Paths(group));
        Assert.Equal("d", group.ActiveTab.Path);

        Assert.False(workspace.CloseTab(group.Tabs[1]));
        Assert.Equal(["a", "d"], Paths(group));
    }

    [Fact]
    public void 마지막_그룹과_고정된_그룹과_고정된_탭이_든_그룹은_삭제되지_않는다()
    {
        var workspace = Create(["a"], ["b"], ["c", "d"]);
        var pinned = workspace.Groups[1];
        var holder = workspace.Groups[2];
        workspace.SetGroupPinned(pinned, true);
        workspace.SetTabPinned(holder.Tabs[1], true);

        Assert.False(workspace.RemoveGroup(pinned));
        Assert.False(workspace.RemoveGroup(holder));
        workspace.SetTabPinned(holder.Tabs[1], false);
        Assert.True(workspace.RemoveGroup(holder));
        Assert.True(workspace.RemoveGroup(workspace.Groups[0]));
        Assert.Same(pinned, workspace.ActiveGroup);

        workspace.SetGroupPinned(pinned, false);
        Assert.False(workspace.RemoveGroup(pinned));
        Assert.Same(pinned, Assert.Single(workspace.Groups));
    }

    [Fact]
    public void 닫은_탭은_원래_그룹의_원래_자리에_되살아난다()
    {
        var workspace = Create(["a", "b", "c"], ["x"]);
        var first = workspace.Groups[0];
        workspace.CloseTab(first.Tabs[1]);
        workspace.ActivateGroup(workspace.Groups[1]);

        Assert.True(workspace.ReopenClosedTab());
        Assert.Equal(["a", "b", "c"], Paths(first));
        Assert.Same(first, workspace.ActiveGroup);
        Assert.Equal("b", first.ActiveTab.Path);
        Assert.False(workspace.ReopenClosedTab());

        workspace.CloseTab(first.Tabs[0]);
        workspace.RemoveGroup(first);
        Assert.True(workspace.ReopenClosedTab());
        Assert.Equal(["x", "a"], Paths(workspace.ActiveGroup));
    }

    [Fact]
    public void 변경_알림은_상태가_바뀐_연산마다_한_번_나가고_구독자가_실패해도_모두에게_전달된다()
    {
        var workspace = Create(["a"], ["b"]);
        var first = workspace.Groups[0];
        var second = workspace.Groups[1];
        var tab = first.Tabs[0];
        var notified = 0;
        workspace.Changed += (_, _) => throw new InvalidOperationException();
        workspace.Changed += (_, _) => notified++;

        Assert.Throws<AggregateException>(() => workspace.MoveTabToGroup(tab, second));
        Assert.Equal(1, notified);
        Assert.Equal(["::{HOME}"], Paths(first));
        Assert.Equal(["b", "a"], Paths(second));

        workspace.ActivateTab(tab);
        workspace.SetTabPinned(tab, false);
        workspace.MoveTabToGroup(tab, second);
        Assert.Equal(1, notified);
    }

    [Fact]
    public void 추가_복제_순서_변경은_지정한_자리에_둔다()
    {
        var workspace = Create(["a", "b"], ["x"]);
        var group = workspace.Groups[0];

        var added = workspace.AddTab(group, "c", "c");
        Assert.Equal(["a", "b", "c"], Paths(group));
        Assert.Same(added, group.ActiveTab);

        var notified = 0;
        void Count(object? sender, EventArgs e) => notified++;
        workspace.Changed += Count;
        workspace.AddTabs(workspace.Groups[1], [("y", "y"), ("z", "z")]);
        workspace.Changed -= Count;
        Assert.Equal(["x", "y", "z"], Paths(workspace.Groups[1]));
        Assert.Same(workspace.Groups[1].Tabs[2], workspace.Groups[1].ActiveTab);
        Assert.Equal(1, notified);
        Assert.Equal("x", workspace.AddTab(workspace.Groups[1]).Path);

        var addedGroup = workspace.AddGroup();
        Assert.Equal(("기본 1", GroupColor.Red), (addedGroup.Name, addedGroup.Color));
        Assert.Same(addedGroup, workspace.Groups[2]);
        Assert.Same(addedGroup, workspace.ActiveGroup);
        Assert.Equal(["::{HOME}"], Paths(addedGroup));

        var colored = Create(["a"]);
        while (colored.Groups.Count < Enum.GetValues<GroupColor>().Length)
        {
            colored.AddGroup();
        }

        Assert.Equal(Enum.GetValues<GroupColor>().Order(), colored.Groups.Select(g => g.Color).Order());

        GroupColor[] earlier = [GroupColor.Teal, GroupColor.Blue, GroupColor.Red];
        var restored = new Workspace(Defaults, new WorkspaceState(
            [.. earlier.Select((color, i) => new GroupState($"g{i}", color, false, [new TabState("a", "a", false)], 0))], 0));
        Assert.Equal(GroupColor.Green, restored.AddGroup().Color);

        var copy = workspace.DuplicateTab(group.Tabs[0]);
        Assert.Equal(["a", "a", "b", "c"], Paths(group));
        Assert.Same(copy, group.ActiveTab);

        workspace.MoveTab(copy, 3);
        Assert.Equal(["a", "b", "c", "a"], Paths(group));
        Assert.Same(copy, group.Tabs[3]);

        workspace.MoveGroup(group, 2);
        Assert.Equal(["g1", "기본 1", "g0"], workspace.Groups.Select(g => g.Name));

        workspace.AddGroup();
        workspace.RemoveGroup(addedGroup);
        workspace.AddGroup();
        Assert.Equal(["g1", "g0", "기본 2", "기본 1"], workspace.Groups.Select(g => g.Name));
    }

    [Fact]
    public void 이름_색_위치_변경은_내보낸_상태에_반영된다()
    {
        var workspace = Create(["a"]);
        var group = workspace.Groups[0];

        workspace.RenameGroup(group, "작업");
        workspace.RenameGroup(group, " ");
        workspace.SetGroupColor(group, GroupColor.Red);
        workspace.UpdateTabLocation(group.Tabs[0], "b", "비");

        var state = Assert.Single(workspace.ToState().Groups);
        Assert.Equal(("작업", GroupColor.Red), (state.Name, state.Color));
        Assert.Equal(new TabState("b", "비", false), Assert.Single(state.Tabs));
    }

    [Fact]
    public void 어떤_연산_순서로도_불변_규칙이_유지된다()
    {
        var random = new Random(20261126);
        var workspace = Create(["a", "b"], ["c"]);
        var counter = 0;
        workspace.Changed += (_, _) => AssertInvariants(workspace);

        for (var step = 0; step < 5000; step++)
        {
            var group = workspace.Groups[random.Next(workspace.Groups.Count)];
            var tab = group.Tabs[random.Next(group.Tabs.Count)];
            switch (random.Next(16))
            {
                case 0: workspace.AddTab(group, $"p{counter++}", "t"); break;
                case 1: workspace.CloseTab(tab); break;
                case 2: workspace.CloseOtherTabs(tab); break;
                case 3: workspace.CloseTabsToRight(tab); break;
                case 4: workspace.DuplicateTab(tab); break;
                case 5: workspace.MoveTab(tab, random.Next(-1, group.Tabs.Count + 1)); break;
                case 6: workspace.MoveTabToGroup(tab, workspace.Groups[random.Next(workspace.Groups.Count)]); break;
                case 7: workspace.SetTabPinned(tab, random.Next(2) == 0); break;
                case 8: workspace.ReopenClosedTab(); break;
                case 9: workspace.AddGroup(); break;
                case 10: workspace.RemoveGroup(group); break;
                case 11: workspace.MoveGroup(group, random.Next(-1, workspace.Groups.Count + 1)); break;
                case 12: workspace.SetGroupPinned(group, random.Next(2) == 0); break;
                case 13: workspace.ActivateGroup(group); break;
                case 14: workspace.ActivateTab(tab); break;
                case 15: workspace.UpdateTabLocation(tab, $"p{counter++}", "t"); break;
            }

            AssertInvariants(workspace);
        }

        Assert.Equal(Describe(workspace), Describe(new Workspace(Defaults, workspace.ToState())));
    }
}
