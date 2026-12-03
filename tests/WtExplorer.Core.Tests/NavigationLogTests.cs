using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class NavigationLogTests
{
    [Fact]
    public void 받은_탐색의_늦은_시작_알림은_새_탐색이_아니고_시키지_않은_곳은_셸이_시작한_탐색이다()
    {
        var log = New();
        log.Begin("b8");
        log.Begin("b9");

        Assert.False(Start(log, "b8"));
        Assert.Equal("b9", log.Pending);
        Assert.False(Start(log, "b9"));
        Assert.True(Start(log, "up"));
        Assert.Equal("up", log.Pending);
    }

    [Fact]
    public void 같은_곳을_시작_알림_전에_이어_시키면_가장_앞의_것과_짝짓는다()
    {
        var log = New();
        log.Begin("a");
        log.Begin("a");

        Assert.False(Start(log, "a"));

        // 뒤의 a가 남아 있어 셸이 바꿔 간 곳은 그 자리를 대신하고 가장 뒤의 것이 된다.
        Assert.True(Start(log, "x"));
        Assert.Equal("x", log.Pending);
    }

    [Fact]
    public void 셸이_바꿔_간_곳은_시작을_알리지_않은_가장_앞의_탐색만_대신한다()
    {
        var log = New();
        log.Begin("a");
        log.Begin("b");

        Assert.False(Start(log, "x"));
        Assert.Equal("b", log.Pending);
        Assert.False(Start(log, "b"));

        // 시킨 쪽의 항목으로 거절해도 셸이 시작한 탐색은 남는다.
        var log2 = New();
        var asked = log2.Begin("a");
        Assert.True(Start(log2, "x"));
        log2.Cancel(asked);
        Assert.Equal("x", log2.Pending);
    }

    [Fact]
    public void 알림이_들어온_뒤_시킨_탐색은_그_알림이_짝짓지_않는다()
    {
        var log = New();
        var arrival = log.Arrive();
        var asked = log.Begin("a");

        Assert.False(log.Start("a", arrival));

        // 그 알림은 셸이 시작한 탐색으로 따로 적혀, 뒤에 시킨 탐색이 거절돼도 남는다.
        log.Cancel(asked);
        Assert.Equal("a", log.Pending);
    }

    [Fact]
    public void 위치_비교_중에_거절된_탐색은_짝짓거나_대신하지_않는다()
    {
        NavigationLog<string>.Navigation? rejected = null;
        NavigationLog<string>? log = null;
        log = new((a, b) =>
        {
            if (rejected is not null)
            {
                log!.Cancel(rejected);
                rejected = null;
            }

            return a == b;
        });

        rejected = log.Begin("a");
        log.Begin("a");
        Assert.False(Start(log, "a"));
        Assert.Equal("a", log.Pending);

        // 남은 가장 앞의 탐색(q)을 셸이 바꿔 간 것으로 본다.
        rejected = log.Begin("p");
        log.Begin("q");
        Assert.True(Start(log, "x"));
        Assert.Equal("x", log.Pending);
    }

    private static NavigationLog<string> New() => new((a, b) => a == b);

    private static bool Start(NavigationLog<string> log, string location) => log.Start(location, log.Arrive());
}
