using System.Text;
using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class SessionFormatTests
{
    private static readonly WorkspaceDefaults Defaults = new("기본", GroupColor.Blue, "::{HOME}", "홈");

    [Fact]
    public void 쓴_내용을_읽으면_같은_상태가_된다()
    {
        var state = new WorkspaceState(
            [new GroupState("작업", GroupColor.Red, true, [new TabState("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "내 PC", true), new TabState("b", "b", false, ViewKind.Tiles, new SortOrder(Guid.Parse("b725f130-47ef-101a-a5f1-02608c9eebac"), 12, true))], 1)],
            0);
        var window = new WindowPlacement(-1200, 40, 900, 600, true);
        var panel = new GitPanelState(true, GitPanelSide.Right, 260, 420);
        var none = GitPanelState.Default;

        var parsed = SessionFormat.Parse(SessionFormat.Serialize(new SessionState(state, window, 310, panel)));

        Assert.Equal(0, parsed!.Workspace.ActiveGroupIndex);
        var group = Assert.Single(parsed.Workspace.Groups);
        Assert.Equal(("작업", GroupColor.Red, true, 1), (group.Name, group.Color, group.IsPinned, group.ActiveTabIndex));
        Assert.Equal(state.Groups[0].Tabs, group.Tabs);
        Assert.Equal(window, parsed.Window);
        Assert.Equal(310, parsed.TreeWidth);
        Assert.Equal(panel, parsed.GitPanel);

        Assert.Null(SessionFormat.Parse(SessionFormat.Serialize(new SessionState(state, null, null, none)))!.Window);
        Assert.Equal(
            SessionFormat.Serialize(new SessionState(state, null, null, panel with { Side = GitPanelSide.Bottom, BottomHeight = null, RightWidth = null })),
            SessionFormat.Serialize(new SessionState(state, window with { Height = 0 }, 0, panel with { Side = (GitPanelSide)7, BottomHeight = 0, RightWidth = -1 })));
        Assert.Null(SessionFormat.Parse("""{ "version": 2, "workspace": { "groups": [], "activeGroupIndex": 0 }, "window": { "left": 2147483647, "top": 0, "width": 800, "height": 600, "isMaximized": false } }"""u8)!.Window);

        var fourth = SessionFormat.Parse("""{ "version": 4, "workspace": { "groups": [], "activeGroupIndex": 0 }, "window": null, "treeWidth": -5 }"""u8);
        Assert.Null(fourth!.TreeWidth);
        Assert.Equal(none, fourth.GitPanel);
        Assert.Equal(
            new GitPanelState(true, GitPanelSide.Bottom, null, 300),
            SessionFormat.Parse("""{ "version": 5, "workspace": { "groups": [], "activeGroupIndex": 0 }, "window": null, "treeWidth": null, "gitPanel": { "isShown": true, "side": "Left", "bottomHeight": 0, "rightWidth": 300 } }"""u8)!.GitPanel);

        Assert.Throws<ArgumentException>(() => SessionFormat.Serialize(new SessionState(new WorkspaceState(new GroupState[1], 0), null, null, none)));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [ { "name": "g", "color": "Red", "isPinned": false, "tabs": [ { "path": "aÿ", "title": "a", "isPinned": false } ], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [], "activeGroupIndex": 0 }, "extra": 0 }""")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [ null ], "groups": [], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [ { "name": null, "color": "Red", "isPinned": false, "tabs": [], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [ { "name": "g", "color": null, "isPinned": false, "tabs": [], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [ { "name": "g", "color": 3, "isPinned": false, "tabs": [], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [ { "name": "g", "color": "Red", "isPinned": false, "tabs": [ null ], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": 1, "workspace": { "groups": [ { "name": "g", "color": "Red", "isPinned": false, "tabs": [ { "path": "a", "title": "a" } ], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": 2, "workspace": { "groups": [], "activeGroupIndex": 0 } }""")]
    [InlineData("""{ "version": "2", "workspace": { "groups": [], "activeGroupIndex": 0 }, "window": null }""")]
    [InlineData("""{ "version": 99, "workspace": { "groups": [], "activeGroupIndex": 0 }, "window": null }""")]
    public void 읽지_못하는_내용은_거절한다(string content)
    {
        // 잘못된 UTF-8 바이트를 문자열로 적을 수 있도록 Latin-1로 바이트를 만든다.
        Assert.Null(SessionFormat.Parse(Encoding.Latin1.GetBytes(content)));
    }

    [Fact]
    public void 이전_버전_파일과_모르는_이름과_읽지_못하는_정렬_기준은_거절하지_않고_읽는다()
    {
        const string content = """{ "version": 1, "workspace": { "groups": [ { "name": "g", "color": "Magenta", "isPinned": false, "tabs": [ { "path": "a", "title": "A", "isPinned": true } ], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""";

        var parsed = SessionFormat.Parse([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(content)]);

        Assert.Equal(new TabState("a", "A", true), parsed!.Workspace.Groups[0].Tabs[0]);
        Assert.Null(parsed.Window);
        Assert.Equal(GroupColor.Blue, new Workspace(Defaults, parsed.Workspace).ActiveGroup.Color);

        var second = SessionFormat.Parse("""{ "version": 2, "workspace": { "groups": [ { "name": "g", "color": "Red", "isPinned": false, "tabs": [ { "path": "a", "title": "A", "isPinned": false } ], "activeTabIndex": 0 } ], "activeGroupIndex": 0 }, "window": { "left": 1, "top": 2, "width": 3, "height": 4, "isMaximized": false } }"""u8);
        Assert.Equal(new TabState("a", "A", false, ViewKind.Details, null), second!.Workspace.Groups[0].Tabs[0]);
        Assert.Equal(new WindowPlacement(1, 2, 3, 4, false), second.Window);

        var unknown = SessionFormat.Parse("""{ "version": 3, "workspace": { "groups": [ { "name": "g", "color": "Red", "isPinned": false, "tabs": [ { "path": "a", "title": "A", "isPinned": false, "view": "Filmstrip", "sort": { "column": "{b725f130} 12", "isDescending": true } } ], "activeTabIndex": 0 } ], "activeGroupIndex": 0 }, "window": null }"""u8);
        Assert.Equal(new TabState("a", "A", false, ViewKind.Details, null), new Workspace(Defaults, unknown!.Workspace).ToState().Groups[0].Tabs[0]);
        Assert.Null(unknown.TreeWidth);
    }
}
