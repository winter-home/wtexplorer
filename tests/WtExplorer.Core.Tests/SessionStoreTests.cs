using System.Text;
using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public sealed class SessionStoreTests : IDisposable
{
    private const string Broken = "{ broken";

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("wtexplorer-session-");

    public void Dispose() => _directory.Delete(recursive: true);

    private string PathOf(string name) => Path.Combine(_directory.FullName, name);

    private SessionStore Open(out SessionState? restored) => SessionStore.Open(_directory.FullName, out restored);

    private string? RestoredFirstPath()
    {
        Open(out var restored);
        return restored?.Workspace.Groups[0].Tabs[0].Path;
    }

    private static SessionState State(string path) =>
        new(new([new GroupState("작업", GroupColor.Red, true, [new TabState(path, "제목", true), new TabState("b", "b", false)], 1)], 0), new(10, 20, 800, 600, true), 240, GitPanelState.Default);

    private string[] SetAside() => [.. _directory.GetFiles("*.unreadable-*").Select(file => File.ReadAllText(file.FullName))];

    [Fact]
    public void 저장한_상태를_다시_열면_복원된다()
    {
        var store = Open(out var nothing);
        store.Save(State("a1"));
        store.Save(State("a2"));
        store.Save(State("a3"));

        Open(out var restored);

        Assert.Null(nothing);
        Assert.Equal(State("a3").Workspace.Groups[0].Tabs, restored!.Workspace.Groups[0].Tabs);
        Assert.Equal(1, restored.Workspace.Groups[0].ActiveTabIndex);
        Assert.Equal(State("a3").Window, restored.Window);
        Assert.Contains("\"a2\"", File.ReadAllText(PathOf("session.bak.json")));
    }

    [Fact]
    public void 내용이_같으면_다시_쓰지_않아_직전_저장본이_남는다()
    {
        var store = Open(out _);
        store.Save(State("a1"));
        store.Save(State("a2"));

        File.WriteAllBytes(PathOf("session.json"), [.. Encoding.UTF8.Preamble, .. File.ReadAllBytes(PathOf("session.json"))]);
        store.Save(State("a2"));

        Assert.Contains("\"a1\"", File.ReadAllText(PathOf("session.bak.json")));
    }

    [Fact]
    public void 읽지_못한_원본은_남겨_두고_직전_저장본으로_복원한다()
    {
        var store = Open(out _);
        store.Save(State("a1"));
        store.Save(State("a2"));
        File.WriteAllText(PathOf("session.json"), Broken);

        using (new FileStream(PathOf("session.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal("a1", RestoredFirstPath());
            Assert.ThrowsAny<IOException>(() => store.Save(State("a3")));
        }

        store.Save(State("a3"));

        Assert.Equal([Broken], SetAside());
        Assert.Contains("\"a1\"", File.ReadAllText(PathOf("session.bak.json")));
        Assert.Equal("a3", RestoredFirstPath());
    }

    [Fact]
    public void 더_높은_버전의_직전_저장본은_덮이지_않는다()
    {
        const string newer = """{ "version": 99, "workspace": { "groups": [], "activeGroupIndex": 0 }, "window": null }""";
        Open(out _).Save(State("a1"));
        File.WriteAllText(PathOf("session.bak.json"), newer);

        Open(out _).Save(State("a2"));

        Assert.Equal([newer], SetAside());
        Assert.Contains("\"a1\"", File.ReadAllText(PathOf("session.bak.json")));
    }

    [Fact]
    public void 쓰기에_실패하면_기존_파일이_남는다()
    {
        var store = Open(out _);
        store.Save(State("a1"));

        using (new FileStream(PathOf("session.json.tmp"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => store.Save(State("a2")));
        }

        Assert.Equal("a1", RestoredFirstPath());
    }

    [Fact]
    public void 원본에_접근하지_못하면_저장소가_열리지_않는다()
    {
        Open(out _).Save(State("a1"));

        using (new FileStream(PathOf("session.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Open(out _));
        }

        Assert.ThrowsAny<IOException>(() => SessionStore.Open(Path.Combine(PathOf("session.json"), "unreachable"), out _));
    }
}
