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
            [new GroupState("작업", GroupColor.Red, true, [new TabState("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "내 PC", true), new TabState("b", "b", false)], 1)],
            0);

        var parsed = SessionFormat.Parse(SessionFormat.Serialize(state));

        Assert.Equal(0, parsed!.ActiveGroupIndex);
        var group = Assert.Single(parsed.Groups);
        Assert.Equal(("작업", GroupColor.Red, true, 1), (group.Name, group.Color, group.IsPinned, group.ActiveTabIndex));
        Assert.Equal(state.Groups[0].Tabs, group.Tabs);

        Assert.Throws<ArgumentException>(() => SessionFormat.Serialize(new WorkspaceState(new GroupState[1], 0)));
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
    public void 읽지_못하는_내용은_거절한다(string content)
    {
        // 잘못된 UTF-8 바이트를 문자열로 적을 수 있도록 Latin-1로 바이트를 만든다.
        Assert.Null(SessionFormat.Parse(Encoding.Latin1.GetBytes(content)));
    }

    [Fact]
    public void 모르는_색_이름은_거절하지_않고_기본_색으로_열린다()
    {
        const string content = """{ "version": 1, "workspace": { "groups": [ { "name": "g", "color": "Magenta", "isPinned": false, "tabs": [ { "path": "a", "title": "A", "isPinned": true } ], "activeTabIndex": 0 } ], "activeGroupIndex": 0 } }""";

        var parsed = SessionFormat.Parse([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(content)]);

        Assert.Equal(new TabState("a", "A", true), parsed!.Groups[0].Tabs[0]);
        Assert.Equal(GroupColor.Blue, new Workspace(Defaults, parsed).ActiveGroup.Color);
    }
}
