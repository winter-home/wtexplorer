using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class NavigationLogTests
{
    [Fact]
    public void 받은_탐색의_늦은_시작_알림은_새_탐색이_아니고_시키지_않은_곳은_셸이_시작한_탐색이다()
    {
        var log = New();
        Begin(log, "b8");
        Begin(log, "b9");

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
        Begin(log, "a");
        Begin(log, "a");

        Assert.False(Start(log, "a"));

        // 뒤의 a가 남아 있어 셸이 바꿔 간 곳은 그 자리를 대신하고 가장 뒤의 것이 된다.
        Assert.True(Start(log, "x"));
        Assert.Equal("x", log.Pending);
    }

    [Fact]
    public void 같은_곳을_이어_시키면_앞_탐색의_완료는_밀려나고_뒤_탐색을_끝내지_않는다()
    {
        var log = New();
        Begin(log, "a");
        Start(log, "a");
        Begin(log, "a");

        Assert.Equal(NavigationEnd.Superseded, Complete(log, "a"));
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));

        // 둘 다 시작을 알렸으면 결과는 가장 뒤의 것이다.
        Begin(log, "a");
        Start(log, "a");
        Begin(log, "a");
        Start(log, "a");
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        Assert.Null(log.Pending);
    }

    [Fact]
    public void 실패는_그_탐색만_끝내고_밀려난_실패는_가는_곳을_두며_앞_탐색은_결과를_기다린다()
    {
        var log = New();
        Begin(log, "a");
        Start(log, "a");
        Begin(log, "b");
        Begin(log, "c");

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
        Begin(log, "c");
        Start(log, "c");
        Begin(log, "d");
        Start(log, "d");
        Assert.Equal(NavigationEnd.Latest, Complete(log, "d"));

        Begin(log, "c");
        Assert.Equal(NavigationEnd.Late, Complete(log, "c"));
        Assert.Equal("c", log.Pending);

        // 시키는 호출 안에서 뒤 탐색의 완료로 함께 끝난 뒤 거절된 탐색은 끝난 기록에서도 빠진다.
        var log2 = New();
        var asked = Begin(log2, "r");
        Begin(log2, "s");
        Assert.Equal(NavigationEnd.Latest, Complete(log2, "s"));
        log2.Cancel(asked);
        Begin(log2, "t");
        Assert.Equal(NavigationEnd.Latest, Complete(log2, "r"));
        Assert.Null(log2.Pending);
    }

    [Fact]
    public void 셸이_바꿔_간_곳은_시작을_알리지_않은_가장_앞의_탐색만_대신한다()
    {
        var log = New();
        Begin(log, "a");
        Begin(log, "b");

        Assert.False(Start(log, "x"));
        Assert.Equal("b", log.Pending);
        Assert.False(Start(log, "b"));
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "x"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "b"));

        // 바꿔 시작한 뒤 실패했으면 같은 곳으로 다시 시킨 탐색의 알림은 그 탐색의 것이다.
        Begin(log, "a");
        Assert.True(Start(log, "x"));
        Assert.Equal(NavigationEnd.Latest, Fail(log, "x"));
        Begin(log, "a");
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Fail(log, "a"));
        Assert.Null(log.Pending);

        // 시킨 쪽의 항목으로 거절해도 셸이 시작한 탐색은 남는다.
        var log2 = New();
        var asked = Begin(log2, "a");
        Assert.True(Start(log2, "x"));
        log2.Cancel(asked);
        Assert.Equal("x", log2.Pending);
    }

    [Fact]
    public void 알림이_들어온_뒤_시킨_탐색은_그_알림이_짝짓거나_끝내지_않는다()
    {
        var log = New();
        var arrival = log.Arrive();
        var asked = Begin(log, "a");

        Assert.False(log.Start("a", arrival));

        // 그 알림은 셸이 시작한 탐색으로 따로 적혀, 뒤에 시킨 탐색이 거절돼도 남는다.
        log.Cancel(asked);
        Assert.Equal("a", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));

        // 결과도 그 뒤에 시킨 같은 곳과 짝짓지 않고, 그 전에 있던 가장 뒤의 탐색의 것으로 본다.
        Begin(log, "p");
        arrival = log.Arrive();
        Begin(log, "q");
        Assert.Equal(NavigationEnd.Superseded, log.End("q", arrival, isCompleted: true, out _));
        Assert.Equal("q", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "q"));
        Assert.Null(log.Pending);

        // 그 전에 있던 탐색이 없으면 뒤에 시킨 탐색이 남았을 때 밀려난 것이다.
        arrival = log.Arrive();
        Begin(log, "r");
        Assert.Equal(NavigationEnd.Superseded, log.End(null, arrival, isCompleted: false, out _));
        Assert.Equal("r", log.Pending);
    }

    [Fact]
    public void 위치_비교_중에_거절된_탐색은_짝짓거나_대신하거나_끝내지_않는다()
    {
        NavigationLog<string>.Navigation? rejected = null;
        NavigationLog<string>.Navigation? givenUp = null;
        NavigationLog<string>? log = null;
        log = new((a, b) =>
        {
            if (rejected is not null)
            {
                log!.Cancel(rejected);
                rejected = null;
            }

            if (givenUp is not null)
            {
                log!.GiveUp(givenUp);
                givenUp = null;
            }

            return a == b;
        });

        rejected = Begin(log, "a");
        Begin(log, "a");
        Assert.False(Start(log, "a"));
        Assert.Equal("a", log.Pending);

        // 남은 가장 앞의 탐색(q)을 셸이 바꿔 간 것으로 본다.
        rejected = Begin(log, "p");
        Begin(log, "q");
        Assert.True(Start(log, "x"));
        Assert.Equal("x", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "x"));

        // 결과도 비교하는 사이 거절된 탐색을 건너뛰어 앞의 같은 곳과 짝짓는다.
        Begin(log, "p");
        Start(log, "p");
        var second = Begin(log, "p");
        Start(log, "p");
        var last = Begin(log, "q");
        rejected = second;
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "p"));
        Assert.Equal("q", log.Pending);
        log.Cancel(last);
        Assert.Null(log.Pending);

        // 결과를 비교하는 사이 따라가기가 끝내 실패해 뺀 앞 탐색의 결과면, 그 결과로 기다림이 끝났다.
        Begin(log, "g8");
        Start(log, "g8");
        var waiting = Begin(log, "g9");
        log.Wait(waiting);
        givenUp = waiting;
        Assert.Equal(NavigationEnd.Late, log.End("g8", log.Arrive(), isCompleted: false, out var endedWait));
        Assert.True(endedWait);
        Assert.False(log.AwaitsGivenUp);
    }

    [Fact]
    public void 시키기_전의_탐색은_알림과_짝짓지_않고_셸이_시작한_탐색보다_뒤에_남는다()
    {
        var log = New();
        var asked = log.Prepare("a");
        Assert.Equal("a", log.Pending);

        Assert.False(Start(log, "a"));
        Assert.Equal("a", log.Pending);
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "a"));

        log.Send(asked);
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        Assert.Null(log.Pending);

        // 그 사이 끼어든 탐색의 완료도 시키기 전의 탐색을 끝내지 않고, 뒤에 시키면 끼어든 탐색보다 뒤의 것이다.
        var outer = log.Prepare("o");
        Begin(log, "i");
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "i"));
        Assert.Equal("o", log.Pending);

        Begin(log, "j");
        log.Send(outer);
        Assert.Equal("o", log.Pending);
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "j"));
        Assert.True(log.Contains(outer));
    }

    [Fact]
    public void 다시_시킬_탐색은_가는_곳으로_남아_앞_결과를_밀어내고_셸이_받은_다른_탐색이_대신한다()
    {
        var log = New();
        Begin(log, "b8");
        Start(log, "b8");
        var retry = Begin(log, "b9");
        log.Wait(retry);

        Assert.Equal(NavigationEnd.Superseded, Fail(log, "b8"));
        Assert.Equal("b9", log.Pending);

        // 위치 없는 결과도 기다리는 탐색을 끝내지 않는다.
        Assert.Equal(NavigationEnd.Superseded, log.End(null, log.Arrive(), isCompleted: false, out _));
        retry = log.Redirect(retry, "b10")!;
        Assert.Equal("b10", log.Pending);

        log.Send(retry);
        Assert.Null(log.Redirect(retry, "b11"));
        Assert.False(Start(log, "b10"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "b10"));

        // 셸이 시작한 새 탐색, 셸이 받은 뒤 탐색은 기다리던 탐색을 대신한다. 기다리기 전에 들어온 알림은 대신하지 않는다.
        var arrival = log.Arrive();
        var waiting = Begin(log, "c");
        log.Wait(waiting);
        Assert.False(log.Start("x", arrival));
        Assert.True(log.IsWaiting(waiting));
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "x"));
        Assert.True(Start(log, "y"));
        Assert.False(log.Contains(waiting));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "y"));

        // 셸이 앞 탐색을 바꿔 간 것은 그 자리를 대신할 뿐 기다리던 탐색을 그만두게 하지 않는다.
        Begin(log, "g8");
        waiting = Begin(log, "g9");
        log.Wait(waiting);
        Assert.False(Start(log, "z"));
        Assert.True(log.IsWaiting(waiting));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "z"));
        log.Cancel(waiting);

        // 셸이 다시 시킬 곳으로 바로 가면 그 탐색이 시작한 것이다.
        Begin(log, "e8");
        waiting = Begin(log, "e9");
        log.Wait(waiting);
        Assert.False(Start(log, "e9"));
        Assert.False(log.IsWaiting(waiting));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "e8"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "e9"));

        waiting = Begin(log, "c");
        log.Wait(waiting);
        var browse = Begin(log, "d");
        log.Accept(browse);
        Assert.False(log.Contains(waiting));
        Assert.Equal("d", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "d"));

        // 끝내 실패하면 결과를 기다리던 앞 탐색도 가는 곳에서 빠진다. 그 늦은 실패는 늦은 것이고, 늦은 완료는 뷰가 닿은 곳이다(한 번만).
        Begin(log, "f8");
        waiting = Begin(log, "f9");
        log.Wait(waiting);
        log.GiveUp(waiting);
        Assert.Null(log.Pending);
        Assert.True(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Late, Fail(log, "f8"));
        Assert.False(log.AwaitsGivenUp);

        Begin(log, "m8");
        waiting = Begin(log, "m9");
        log.Wait(waiting);
        log.GiveUp(waiting);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "m8"));
        Assert.Equal(NavigationEnd.Late, Complete(log, "m8"));

        // 위치 없는 늦은 실패도 끝내 실패한 탐색의 것이다.
        Begin(log, "n8");
        waiting = Begin(log, "n9");
        log.Wait(waiting);
        log.GiveUp(waiting);
        Assert.Equal(NavigationEnd.Late, log.End(null, log.Arrive(), isCompleted: false, out _));
        Assert.False(log.AwaitsGivenUp);

        // 늦은 시작 알림은 끝내 실패로 뺀 탐색을 가는 곳으로 되살리고, 그 결과는 새로 판정한다.
        Begin(log, "p8");
        waiting = Begin(log, "p9");
        log.Wait(waiting);
        log.GiveUp(waiting);
        Assert.True(Start(log, "p8"));
        Assert.Equal("p8", log.Pending);
        Assert.False(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "p8"));

        // 늦은 시작 알림은 같은 곳으로 뒤에 시킨 탐색보다 끝내 실패로 뺀 앞 탐색과 먼저 짝짓고, 셸이 바꿔 간 곳이면 그 자리를 대신한다.
        Begin(log, "q8");
        waiting = Begin(log, "q9");
        log.Wait(waiting);
        log.GiveUp(waiting);
        Begin(log, "q8");
        Assert.False(Start(log, "q8"));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "q8"));
        Assert.Equal("q8", log.Pending);
        Assert.False(Start(log, "q8"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "q8"));

        Begin(log, "r8");
        waiting = Begin(log, "r9");
        log.Wait(waiting);
        log.GiveUp(waiting);
        Assert.True(Start(log, "rx"));
        Assert.False(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "rx"));

        // 같은 곳의 끝내 실패한 탐색 둘은 결과를 하나씩 받는다.
        Begin(log, "s8");
        Begin(log, "s8");
        waiting = Begin(log, "s9");
        log.Wait(waiting);
        log.GiveUp(waiting);
        Assert.Equal(NavigationEnd.Late, Fail(log, "s8"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "s8"));
        Assert.False(log.AwaitsGivenUp);

        // 시킬 준비 중에 들어온 알림은 그 뒤 기다리게 된 다시 시키기를 그만두게 하지 않는다.
        var prepared = log.Prepare("k9");
        var early = log.Arrive();
        log.Send(prepared);
        log.Wait(prepared);
        Assert.False(log.Start("k", early));
        Assert.True(log.IsWaiting(prepared));
        log.Cancel(prepared);

        // 갈 곳을 바꾸기 전에 들어온 알림은 바꾼 다시 시키기를 그만두게 하지 않는다.
        waiting = Begin(log, "h9");
        log.Wait(waiting);
        var arrival2 = log.Arrive();
        var redirected = log.Redirect(waiting, "h10")!;
        Assert.False(log.Start("h9", arrival2));
        Assert.True(log.IsWaiting(redirected));
    }

    private static NavigationLog<string> New() => new((a, b) => a == b);

    private static NavigationLog<string>.Navigation Begin(NavigationLog<string> log, string location)
    {
        var navigation = log.Prepare(location);
        log.Send(navigation);
        return navigation;
    }

    private static bool Start(NavigationLog<string> log, string location) => log.Start(location, log.Arrive());

    private static NavigationEnd Complete(NavigationLog<string> log, string location) => log.End(location, log.Arrive(), isCompleted: true, out _);

    private static NavigationEnd Fail(NavigationLog<string> log, string location) => log.End(location, log.Arrive(), isCompleted: false, out _);
}
