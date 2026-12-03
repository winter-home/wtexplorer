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
        Assert.Equal(NavigationEnd.Latest, Complete(log, "up"));
        Assert.Null(log.Pending);

        // 끝난 탐색과 같은 곳의 시작 알림은 다시 들어간 새 탐색이다.
        Assert.True(Start(log, "up"));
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
    public void 같은_곳을_이어_시키면_앞_탐색의_완료는_밀려나고_뒤_탐색을_끝내지_않는다()
    {
        var log = New();
        log.Begin("a");
        Start(log, "a");
        log.Begin("a");

        Assert.Equal(NavigationEnd.Superseded, Complete(log, "a"));
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));

        // 둘 다 시작을 알렸으면 결과는 가장 뒤의 것이다.
        log.Begin("a");
        Start(log, "a");
        log.Begin("a");
        Start(log, "a");
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        Assert.Null(log.Pending);
    }

    [Fact]
    public void 실패는_그_탐색만_끝내고_밀려난_실패는_가는_곳을_두며_앞_탐색은_결과를_기다린다()
    {
        var log = New();
        log.Begin("a");
        Start(log, "a");
        log.Begin("b");
        log.Begin("c");

        Assert.Equal(NavigationEnd.Superseded, Fail(log, "b"));
        Assert.Equal("c", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "c"));
        Assert.Equal("a", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        Assert.Null(log.Pending);
    }

    [Fact]
    public void 함께_끝난_탐색의_늦은_결과는_같은_곳으로_다시_시킨_탐색보다_먼저_짝짓고_거절되면_늦은_것이_아니다()
    {
        var log = New();
        log.Begin("c");
        Start(log, "c");
        log.Begin("d");
        Start(log, "d");
        Assert.Equal(NavigationEnd.Latest, Complete(log, "d"));

        log.Begin("c");
        Assert.Equal(NavigationEnd.Late, Complete(log, "c"));
        Assert.Equal("c", log.Pending);

        // 시키는 호출 안에서 뒤 탐색의 완료로 함께 끝난 뒤 거절된 탐색은 끝난 기록에서도 빠진다.
        var log2 = New();
        var asked = log2.Begin("r");
        log2.Begin("s");
        Assert.Equal(NavigationEnd.Latest, Complete(log2, "s"));
        log2.Cancel(asked);
        log2.Begin("t");
        Assert.Equal(NavigationEnd.Latest, Complete(log2, "r"));
        Assert.Null(log2.Pending);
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
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "x"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "b"));

        // 바꿔 시작한 뒤 실패했으면 같은 곳으로 다시 시킨 탐색의 알림은 그 탐색의 것이다.
        log.Begin("a");
        Assert.True(Start(log, "x"));
        Assert.Equal(NavigationEnd.Latest, Fail(log, "x"));
        log.Begin("a");
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Fail(log, "a"));
        Assert.Null(log.Pending);

        // 시킨 쪽의 항목으로 거절해도 셸이 시작한 탐색은 남는다.
        var log2 = New();
        var asked = log2.Begin("a");
        Assert.True(Start(log2, "x"));
        log2.Cancel(asked);
        Assert.Equal("x", log2.Pending);
    }

    [Fact]
    public void 알림이_들어온_뒤_시킨_탐색은_그_알림이_짝짓거나_끝내지_않는다()
    {
        var log = New();
        var arrival = log.Arrive();
        var asked = log.Begin("a");

        Assert.False(log.Start("a", arrival));

        // 그 알림은 셸이 시작한 탐색으로 따로 적혀, 뒤에 시킨 탐색이 거절돼도 남는다.
        log.Cancel(asked);
        Assert.Equal("a", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));

        // 결과도 그 뒤에 시킨 같은 곳과 짝짓지 않고, 그 전에 있던 가장 뒤의 탐색의 것으로 본다.
        log.Begin("p");
        arrival = log.Arrive();
        log.Begin("q");
        Assert.Equal(NavigationEnd.Superseded, log.End("q", arrival, isCompleted: true));
        Assert.Equal("q", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "q"));
        Assert.Null(log.Pending);

        // 그 전에 있던 탐색이 없으면 뒤에 시킨 탐색이 남았을 때 밀려난 것이다.
        arrival = log.Arrive();
        log.Begin("r");
        Assert.Equal(NavigationEnd.Superseded, log.End(null, arrival, isCompleted: false));
        Assert.Equal("r", log.Pending);
    }

    [Fact]
    public void 위치_비교_중에_거절된_탐색은_짝짓거나_대신하거나_끝내지_않는다()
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
        Assert.Equal(NavigationEnd.Latest, Complete(log, "x"));

        // 결과도 비교하는 사이 거절된 탐색을 건너뛰어 앞의 같은 곳과 짝짓는다.
        log.Begin("p");
        Start(log, "p");
        var second = log.Begin("p");
        Start(log, "p");
        var last = log.Begin("q");
        rejected = second;
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "p"));
        Assert.Equal("q", log.Pending);
        log.Cancel(last);
        Assert.Null(log.Pending);
    }

    private static NavigationLog<string> New() => new((a, b) => a == b);

    private static bool Start(NavigationLog<string> log, string location) => log.Start(location, log.Arrive());

    private static NavigationEnd Complete(NavigationLog<string> log, string location) => log.End(location, log.Arrive(), isCompleted: true);

    private static NavigationEnd Fail(NavigationLog<string> log, string location) => log.End(location, log.Arrive(), isCompleted: false);
}
