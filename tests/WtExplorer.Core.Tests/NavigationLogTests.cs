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
        Assert.True(log.MayArrive(location => location == "a"));

        Assert.Equal(NavigationEnd.Superseded, Fail(log, "b"));
        Assert.Equal("c", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "c"));
        Assert.Equal("a", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        Assert.Null(log.Pending);
    }

    [Fact]
    public void 함께_끝난_탐색의_늦은_결과는_같은_곳으로_다시_시킨_탐색보다_먼저_짝짓는다()
    {
        var log = New();
        Begin(log, "c");
        Start(log, "c");
        Begin(log, "d");
        Start(log, "d");
        Assert.Equal(NavigationEnd.Latest, Complete(log, "d"));
        Assert.False(log.MayArrive(location => location == "c"));
        Assert.DoesNotContain(log.Unended(), navigation => navigation.Location == "c");

        Begin(log, "c");
        Assert.Equal(NavigationEnd.Late, Complete(log, "c"));
        Assert.Equal("c", log.Pending);
    }

    [Fact]
    public void 셸은_받은_탐색이_끝난_뒤에야_다음_탐색을_받아_그때_앞_탐색의_기록과_결과_기다림이_끝난다()
    {
        // 셸이 받은 탐색이 끝나기 전에 시킨 탐색은 바빠 거절되고, 받은 탐색은 시작·결과를 차례로 알린다.
        var log = New();
        Begin(log, "a");
        var refused = log.Prepare("b");
        log.Send(refused, noticesInCall: false);
        log.Cancel(refused);
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));

        // 그 뒤 셸이 받은 같은 곳의 결과는 끝난 앞 탐색이 아니라 새 탐색의 것이다.
        Begin(log, "a");
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        Assert.Null(log.Pending);

        // 끝내 실패로 뺀 탐색의 결과는 그만둔 다시 시키기가 많이 쌓여도 알아보고, 셸이 다음 탐색을 받으면 결과를 기다리지 않는다.
        Begin(log, "f8");
        log.GiveUp(Busy(log, "f9"));
        Assert.True(log.MayArrive(location => location == "f8"));
        for (var count = 0; count < 20; count++)
        {
            Busy(log, $"w{count}");
            log.Arrive();
        }

        Assert.Equal(NavigationEnd.Late, Fail(log, "f8"));
        Assert.False(log.AwaitsGivenUp);
        Assert.False(log.MayArrive(location => location == "f8"));

        Begin(log, "g8");
        log.GiveUp(Busy(log, "g9"));
        Assert.True(log.AwaitsGivenUp);
        Begin(log, "h");
        Assert.False(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "h"));

        // 셸이 그 순서를 어겨 결과 전에 다른 탐색을 시작해도 끝내 실패 탐색의 결과는 늦은 것이다.
        Begin(log, "k8");
        Start(log, "k8");
        log.GiveUp(Busy(log, "k9"));
        Assert.True(Start(log, "x"));
        Assert.Equal(NavigationEnd.Late, Fail(log, "k8"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "x"));

        // 셸이 시작한 첫 탐색 호출이 거절돼도 그 시작으로 끝난 기다림은 끝난 채다(시작 알림이 거절 뒤로 미뤄져도).
        Begin(log, "m8");
        log.GiveUp(Busy(log, "m9"));
        var first = log.Prepare("n");
        log.Send(first, noticesInCall: true);
        Start(log, "n");
        log.Cancel(first);
        Assert.False(log.AwaitsGivenUp);

        Begin(log, "p8");
        log.GiveUp(Busy(log, "p9"));
        first = log.Prepare("q");
        log.Send(first, noticesInCall: true);
        var startInCall = log.Arrive();
        log.Cancel(first);
        Assert.True(log.AwaitsGivenUp);
        log.Start("q", startInCall);
        Assert.False(log.AwaitsGivenUp);

        // 첫 탐색 호출이 시작을 알려도 그 호출이 거절되면 받은 것이 아니라, 그 결과까지 앞 기록을 남겨 오래된 따라가기를 다시 가장 뒤로 보지 않는다.
        var follow = Begin(log, "f");
        Start(log, "f");
        Begin(log, "e");
        Start(log, "e");
        Assert.Equal(NavigationEnd.Latest, Fail(log, "e"));
        var opening = log.Prepare("c");
        log.Send(opening, noticesInCall: true);
        Start(log, "c");
        Fail(log, "c");
        log.Cancel(opening);
        Assert.False(log.IsLatestTaken(follow));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "f"));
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
        var asked = log2.Prepare("a");
        log2.Send(asked, noticesInCall: true);
        Assert.True(Start(log2, "x"));
        log2.Cancel(asked);
        Assert.Equal("x", log2.Pending);

        // 결과의 짝은 셸이 바꿔 간 곳으로 대신한 항목이어도 시킨 탐색을 나타내고, 셸이 스스로 시작한 탐색은 앞서 시킨 탐색을 나타내지 않는다.
        // 앱이 시킨 그곳에 닿은 결과만 시킨 곳으로 본다(셸이 바꿔 간 곳·스스로 시작한 곳은 위치로 짝지어도 아님).
        var log3 = New();
        var sent = Begin(log3, "a");
        Assert.True(Start(log3, "x"));
        Assert.Equal(NavigationEnd.Latest, log3.End("x", log3.Arrive(), isCompleted: false, out var ended, out var isRequested));
        Assert.True(NavigationLog<string>.Represents(ended!, sent));
        Assert.False(isRequested);
        Assert.True(Start(log3, "s"));
        Assert.Equal(NavigationEnd.Latest, log3.End("s", log3.Arrive(), isCompleted: false, out ended, out isRequested));
        Assert.False(NavigationLog<string>.Represents(ended!, sent));
        Assert.False(isRequested);
        Begin(log3, "b");
        Start(log3, "b");
        log3.End("b", log3.Arrive(), isCompleted: true, out _, out isRequested);
        Assert.True(isRequested);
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
        Assert.Equal(NavigationEnd.Superseded, log.End("q", arrival, isCompleted: true));
        Assert.Equal("q", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "q"));
        Assert.Null(log.Pending);

        // 그 전에 있던 탐색이 없으면 뒤에 시킨 탐색이 남았을 때 밀려난 것이다.
        arrival = log.Arrive();
        Begin(log, "r");
        Assert.Equal(NavigationEnd.Superseded, log.End(null, arrival, isCompleted: false));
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
        var waiting = Busy(log, "g9");
        givenUp = waiting;
        Assert.Equal(NavigationEnd.Late, log.End("g8", log.Arrive(), isCompleted: false));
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

        Send(log, asked);
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        Assert.Null(log.Pending);

        // 그 사이 끼어든 탐색의 완료도 시키기 전의 탐색을 끝내지 않고, 뒤에 시키면 끼어든 탐색보다 뒤의 것이다.
        var outer = log.Prepare("o");
        Begin(log, "i");
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "i"));
        Assert.Equal("o", log.Pending);

        Begin(log, "j");
        Send(log, outer);
        Assert.Equal("o", log.Pending);
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "j"));
        Assert.True(log.Contains(outer));
    }

    [Fact]
    public void 다시_시킬_탐색은_가는_곳으로_남아_앞_결과를_밀어내고_셸이_받은_다른_탐색이_대신한다()
    {
        var log = New();
        var follow = Begin(log, "b8");
        Start(log, "b8");
        var retry = Busy(log, "b9");

        // 셸이 받은 따라가기는 끝나기 전까지 가장 뒤에 받은 탐색이다(다시 시킬 탐색은 받지 않았음). 그동안 그 탐색이 띄운 상자를 닫는다.
        Assert.True(log.IsLatestTaken(follow));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "b8"));
        Assert.False(log.IsLatestTaken(follow));
        Assert.Equal("b9", log.Pending);

        // 위치 없는 결과도 기다리는 탐색을 끝내지 않는다.
        Assert.Equal(NavigationEnd.Superseded, log.End(null, log.Arrive(), isCompleted: false));
        retry = log.Redirect(retry, "b10")!;
        Assert.Equal("b10", log.Pending);

        // 바꾸기 전에 들어온 알림을 모두 처리했으면 바꾸기 전 항목은 되살아나지 않는다.
        Assert.DoesNotContain(log.Unended(), navigation => navigation.Location == "b9");

        Send(log, retry);
        Assert.Null(log.Redirect(retry, "b11"));
        Assert.False(Start(log, "b10"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "b10"));

        // 셸이 시작한 새 탐색, 셸이 받은 뒤 탐색은 기다리던 탐색을 대신한다. 기다리기 전에 들어온 알림은 대신하지 않는다.
        var arrival = log.Arrive();
        var waiting = Busy(log, "c");
        Assert.False(log.Start("x", arrival));
        Assert.True(log.IsWaiting(waiting));
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "x"));
        Assert.True(Start(log, "y"));
        Assert.False(log.Contains(waiting));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "y"));

        // 셸이 앞 탐색을 바꿔 간 것은 그 자리를 대신할 뿐 기다리던 탐색을 그만두게 하지 않는다.
        follow = Begin(log, "g8");
        waiting = Busy(log, "g9");
        Assert.False(Start(log, "z"));
        Assert.True(log.IsWaiting(waiting));
        Assert.True(log.IsLatestTaken(follow));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "z"));
        log.Cancel(waiting);

        // 셸이 다시 시킬 곳으로 바로 가면 그 탐색이 시작한 것이다.
        follow = Begin(log, "e8");
        waiting = Busy(log, "e9");
        Assert.False(Start(log, "e9"));
        Assert.False(log.IsWaiting(waiting));
        Assert.False(log.IsLatestTaken(follow));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "e8"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "e9"));

        waiting = Busy(log, "c");
        Begin(log, "d");
        Assert.False(log.Contains(waiting));
        Assert.Equal("d", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "d"));

        // 끝내 실패하면 결과를 기다리던 앞 탐색도 가는 곳에서 빠진다. 그 늦은 실패는 늦은 것이고, 늦은 완료는 뷰가 닿은 곳이다(한 번만).
        Begin(log, "f8");
        waiting = Busy(log, "f9");
        log.GiveUp(waiting);
        Assert.Null(log.Pending);
        Assert.True(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Late, Fail(log, "f8"));
        Assert.False(log.AwaitsGivenUp);

        Begin(log, "m8");
        waiting = Busy(log, "m9");
        log.GiveUp(waiting);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "m8"));
        Assert.Equal(NavigationEnd.Late, Complete(log, "m8"));

        // 위치 없는 늦은 실패도 끝내 실패한 탐색의 것이다.
        Begin(log, "n8");
        waiting = Busy(log, "n9");
        log.GiveUp(waiting);
        Assert.Equal(NavigationEnd.Late, log.End(null, log.Arrive(), isCompleted: false));
        Assert.False(log.AwaitsGivenUp);

        // 늦은 시작 알림은 끝내 실패로 뺀 탐색을 가는 곳으로 되살리고, 그 결과는 새로 판정한다.
        Begin(log, "p8");
        waiting = Busy(log, "p9");
        log.GiveUp(waiting);
        Assert.True(Start(log, "p8"));
        Assert.Equal("p8", log.Pending);
        Assert.False(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "p8"));

        // 늦은 시작 알림은 같은 곳으로 뒤에 시킨 탐색보다 끝내 실패로 뺀 앞 탐색과 먼저 짝짓고, 셸이 바꿔 간 곳이면 그 자리를 대신한다.
        Begin(log, "q8");
        waiting = Busy(log, "q9");
        log.GiveUp(waiting);
        Begin(log, "q8");
        Assert.False(Start(log, "q8"));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "q8"));
        Assert.Equal("q8", log.Pending);
        Assert.False(Start(log, "q8"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "q8"));

        Begin(log, "r8");
        waiting = Busy(log, "r9");
        log.GiveUp(waiting);
        Assert.True(Start(log, "rx"));
        Assert.False(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Latest, Fail(log, "rx"));

        // 같은 곳의 끝내 실패한 탐색 둘은 결과를 하나씩 받는다. 앞 것의 기다림은 셸이 뒤에 받은 것으로 끝나 뒤 것의 결과로 기다림이 끝난다.
        Begin(log, "s8");
        Begin(log, "s8");
        waiting = Busy(log, "s9");
        log.GiveUp(waiting);
        Assert.Equal(NavigationEnd.Late, Fail(log, "s8"));
        Assert.False(log.AwaitsGivenUp);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "s8"));
        Assert.False(log.AwaitsGivenUp);

        // 시킬 준비 중에 들어온 알림은 그 뒤 기다리게 된 다시 시키기를 그만두게 하지 않는다.
        var prepared = log.Prepare("k9");
        var early = log.Arrive();
        log.Send(prepared, noticesInCall: false);
        log.Wait(prepared);
        Assert.False(log.Start("k", early));
        Assert.True(log.IsWaiting(prepared));
        log.Cancel(prepared);

        // 다시 시키기의 갈 곳을 바꾸기 전에 들어와 미뤄진 그곳의 시작 알림은 바꾸기 전 항목의 것이다(앞 탐색의 곳이 바뀐 것이 아님).
        Begin(log, "p");
        waiting = Busy(log, "h9");
        var wentBefore = log.Arrive();
        var redirected = log.Redirect(waiting, "h10")!;
        Assert.Contains(log.Unended(), navigation => navigation.Location == "h9");
        Assert.False(log.Start("h9", wentBefore));
        Assert.True(log.IsWaiting(redirected));
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "p"));
        Assert.Equal(NavigationEnd.Superseded, Fail(log, "h9"));
        Assert.Equal("h10", log.Pending);
    }

    [Fact]
    public void 시키는_호출_안의_알림은_그_탐색과_짝짓지_않고_호출_뒤_시작한_탐색이_그_호출을_밀어낸다()
    {
        var log = New();
        Begin(log, "b8");
        Start(log, "b8");

        // 뷰가 있으면 호출 안에서 온 결과는 시키는 탐색의 것이 아니다. 그 탐색이 바빠 거절되면 다시 시킬 곳으로 남는다.
        var calling = log.Prepare("b9");
        log.Send(calling, noticesInCall: false);
        Assert.Equal(NavigationEnd.Superseded, log.End(null, log.Arrive(), isCompleted: false));
        Assert.False(log.IsOvertaken(calling));
        log.Wait(calling);
        Assert.Equal("b9", log.Pending);

        // 다시 시키는 호출 안에서 겹쳐 시킨 따라가기가 기다리게 되면 그 호출은 밀려났고, 받아져도 그 따라가기는 남는다.
        log.Send(calling, noticesInCall: false);
        var overlapped = log.Prepare("b10");
        log.Send(overlapped, noticesInCall: false);
        log.Wait(overlapped);
        Assert.True(log.IsOvertaken(calling));
        log.Accept(calling, log.Arrive());
        Assert.False(log.IsLatest(calling));
        Assert.True(log.IsWaiting(overlapped));
        Assert.Equal("b10", log.Pending);
        log.Cancel(overlapped);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "b9"));

        // 바빠 거절된 호출 안에서 셸이 시작한 새 탐색은 처리가 미뤄져도 그 따라가기를 그만두게 한다.
        var busy = log.Prepare("d9");
        log.Send(busy, noticesInCall: false);
        var startedInCall = log.Arrive();
        log.Wait(busy);
        Assert.True(log.Start("y", startedInCall));
        Assert.False(log.Contains(busy));
        Assert.True(log.HasLater(busy));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "y"));

        // 호출 안에서 온 알림은 호출 결과를 적은 뒤 처리한다. 기다림 뒤에 시킨 탐색이 거절되면 그 호출 안에서 셸이 시작한 탐색이 가장 뒤라 그 실패가 가장 뒤의 실패고,
        // 그 거절을 밀어낸다. 시킬 준비만 된 탐색은 밀어내지 않는다.
        Busy(log, "w9");
        var asked = log.Prepare("c");
        log.Send(asked, noticesInCall: false);
        var outer = log.Prepare("o");
        Assert.False(log.IsOvertaken(asked));
        log.Cancel(outer);
        var shellStart = log.Arrive();
        var shellEnd = log.Arrive();
        log.Cancel(asked);
        Assert.True(log.Start("x", shellStart));
        Assert.Equal(NavigationEnd.Latest, log.End("x", shellEnd, isCompleted: false));
        Assert.True(log.HasLater(asked));

        // 셸이 다시 시킬 곳으로 바로 가도 그 시작이 기다림 뒤에 시킨 탐색보다 뒤다.
        Busy(log, "a9");
        asked = log.Prepare("c");
        log.Send(asked, noticesInCall: false);
        shellStart = log.Arrive();
        shellEnd = log.Arrive();
        log.Cancel(asked);
        Assert.False(log.Start("a9", shellStart));
        Assert.Equal(NavigationEnd.Latest, log.End("a9", shellEnd, isCompleted: false));
        Assert.True(log.HasLater(asked));

        // 셸이 그 탐색을 받으면 호출 안에서 셸이 시작한 탐색(다시 시킬 곳으로 바로 간 것 포함)은 그보다 앞이라, 그 결과는 밀려난 것이고 그 호출의 탐색을 함께 끝내지 않는다.
        // 셸이 바로 간 다시 시키기는 다시 시키지 않는다.
        var went = Busy(log, "a9");
        asked = log.Prepare("c");
        log.Send(asked, noticesInCall: false);
        shellStart = log.Arrive();
        shellEnd = log.Arrive();
        log.Accept(asked, log.Arrive());
        Assert.False(log.Start("a9", shellStart));
        Assert.Equal(NavigationEnd.Superseded, log.End("a9", shellEnd, isCompleted: false));
        Assert.False(log.Send(went, noticesInCall: false));
        Assert.Equal("c", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "c"));

        // 같은 곳이면 결과는 셸이 받은 그 탐색(자리가 뒤)의 것이다.
        asked = log.Prepare("e");
        log.Send(asked, noticesInCall: false);
        shellStart = log.Arrive();
        log.Accept(asked, log.Arrive());
        Assert.False(log.Start("e", shellStart));
        Assert.False(Start(log, "e"));
        Assert.Equal(NavigationEnd.Latest, Fail(log, "e"));
        Assert.False(log.Contains(asked));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "e"));

        // 호출 안에서 받아진 탐색을 셸이 바꿔 가도 셸이 스스로 시작한 탐색이 아니라 그 자리(나중에 받은 바깥 탐색의 앞)에 남는다.
        var outerSend = log.Prepare("m");
        log.Send(outerSend, noticesInCall: false);
        var innerSend = log.Prepare("n");
        log.Send(innerSend, noticesInCall: false);
        log.Accept(innerSend, log.Arrive());
        shellStart = log.Arrive();
        log.Accept(outerSend, log.Arrive());
        log.Start("r", shellStart);
        Assert.Equal("m", log.Pending);
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "r"));

        Assert.False(Start(log, "m"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "m"));

        // 겹친 두 호출이 받아진 뒤의 시작 알림도 셸이 받은 차례로 짝짓는다(먼저 받은 안쪽 탐색을 셸이 바꿔 감).
        outerSend = log.Prepare("m");
        log.Send(outerSend, noticesInCall: false);
        innerSend = log.Prepare("n");
        log.Send(innerSend, noticesInCall: false);
        log.Accept(innerSend, log.Arrive());
        log.Accept(outerSend, log.Arrive());
        Assert.False(Start(log, "k"));
        Assert.Equal("m", log.Pending);
        Assert.False(Start(log, "m"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "m"));

        // 거절한 뒤 처리된(호출 안에서 와 미뤄진) 셸의 새 탐색도 그 거절을 밀어낸다.
        asked = log.Prepare("c");
        log.Send(asked, noticesInCall: false);
        var deferred = log.Arrive();
        log.Cancel(asked);
        Assert.False(log.HasLater(asked));
        log.Start("z", deferred);
        Assert.True(log.HasLater(asked));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "z"));

        // 뷰의 첫 탐색은 호출 안에서 알림이 온다. 알림 처리 중이라 호출 뒤로 미뤄진 그 시작·실패는 거절한 뒤에도 앞 탐색을 대신하거나 끝내지 않는다.
        Begin(log, "p");
        var first = log.Prepare("f");
        log.Send(first, noticesInCall: true);
        var startInCall = log.Arrive();
        var failInCall = log.Arrive();
        log.Cancel(first);
        Assert.False(log.Start("f", startInCall));
        Assert.Equal(NavigationEnd.Late, log.End(null, failInCall, isCompleted: false));
        Assert.Equal("p", log.Pending);

        // 셸이 그 첫 탐색을 시작 전인 앞 탐색의 곳으로 바꿔 갔다고 알렸어도 그 시작·실패는 거절된 첫 탐색의 것이다.
        var changed = log.Prepare("q");
        log.Send(changed, noticesInCall: true);
        startInCall = log.Arrive();
        failInCall = log.Arrive();
        log.Cancel(changed);
        Assert.False(log.Start("p", startInCall));
        Assert.Equal(NavigationEnd.Late, log.End("p", failInCall, isCompleted: false));
        Assert.Equal("p", log.Pending);

        // 호출 중인 탐색은 끝내 실패가 함께 끝내지 않아, 그 호출이 거절되면 결과를 기다리지 않는다.
        Assert.Equal(NavigationEnd.Latest, Complete(log, "p"));
        var upward = log.Prepare("u");
        log.Send(upward, noticesInCall: false);
        var nested = Busy(log, "n9");
        log.GiveUp(nested);
        Assert.True(log.Contains(upward));
        log.Cancel(upward);
        Assert.False(log.AwaitsGivenUp);

        // 셸이 바꿔 간 첫 탐색도 그 호출이 돌아오기 전에는 뒤 탐색의 완료로 함께 끝나지 않는다. 그 시작 뒤에 호출 안에서 셸이 시작한 탐색은 그보다 뒤다.
        var opening = log.Prepare("o");
        log.Send(opening, noticesInCall: true);
        Start(log, "r");
        Assert.True(Start(log, "x"));
        Start(log, "y");
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "x"));
        log.Accept(opening, log.Arrive());
        Assert.Equal("y", log.Pending);
        Assert.Equal(NavigationEnd.Latest, Complete(log, "y"));

        // 겹친 첫 탐색 호출의 미뤄진 알림은 그것이 들어온 가장 안쪽 호출의 것이다(둘 다 거절됐을 때, 안쪽만 받아졌을 때).
        var outerCall = log.Prepare("a");
        log.Send(outerCall, noticesInCall: true);
        var innerCall = log.Prepare("b");
        log.Send(innerCall, noticesInCall: true);
        var innerStart = log.Arrive();
        var innerFail = log.Arrive();
        log.Cancel(innerCall);
        var outerStart = log.Arrive();
        var outerFail = log.Arrive();
        log.Cancel(outerCall);
        Assert.False(log.Start("b", innerStart));
        Assert.Equal(NavigationEnd.Late, log.End("b", innerFail, isCompleted: false));
        Assert.False(log.Start("a", outerStart));
        Assert.Equal(NavigationEnd.Late, log.End("a", outerFail, isCompleted: false));

        outerCall = log.Prepare("a");
        log.Send(outerCall, noticesInCall: true);
        innerCall = log.Prepare("b");
        log.Send(innerCall, noticesInCall: true);
        innerStart = log.Arrive();
        var innerComplete = log.Arrive();
        log.Accept(innerCall, log.Arrive());
        log.Cancel(outerCall);
        log.Start("b", innerStart);
        Assert.Equal(NavigationEnd.Latest, log.End("b", innerComplete, isCompleted: true));
        Assert.Null(log.Pending);
    }

    [Fact]
    public void 호출_결과를_먼저_적어도_그_호출_안의_알림은_알림이_온_때의_기록과_짝짓는다()
    {
        // 다시 시키는 호출 중에 겹친 새 따라가기가 거절되고 그 호출이 받아졌으면, 새 따라가기의 끝내 실패가 받아진 다시 시키기를 결과를 기다리는 끝내 실패 탐색으로 넘긴다.
        var log = New();
        var retry = Busy(log, "k9");
        log.Send(retry, noticesInCall: false);
        var refused = log.Prepare("k10");
        log.Send(refused, noticesInCall: false);
        Assert.Same(retry, log.Retry);
        log.Cancel(refused);
        log.Accept(retry, log.Arrive());
        Assert.Null(log.Retry);
        log.GiveUp(refused);
        Assert.True(log.AwaitsGivenUp);
        Assert.Null(log.Pending);
        Assert.Equal(NavigationEnd.Late, Fail(log, "k9"));

        // 끝내 실패로 뺀 겹친 두 호출도 셸이 받은 차례의 자리로 되살린다.
        log = New();
        var outer = log.Prepare("a");
        log.Send(outer, noticesInCall: false);
        var inner = log.Prepare("b");
        log.Send(inner, noticesInCall: false);
        log.Accept(inner, log.Arrive());
        log.Accept(outer, log.Arrive());
        log.GiveUp(Busy(log, "g"));
        Start(log, "b");
        Start(log, "a");
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "b"));
        Assert.Equal("a", log.Pending);

        // 셸이 바꿔 간 첫 탐색도 그 호출 안에서 먼저 받은 탐색 뒤로 옮긴다.
        log = New();
        var opening = log.Prepare("o");
        log.Send(opening, noticesInCall: true);
        Start(log, "r");
        var nested = log.Prepare("n");
        log.Send(nested, noticesInCall: false);
        log.Accept(nested, log.Arrive());
        log.Accept(opening, log.Arrive());
        Assert.Equal(NavigationEnd.Superseded, Complete(log, "n"));
        Assert.Equal("r", log.Pending);

        // 미뤄진 셸의 새 탐색 시작은 다른 탐색이 대신해 끝난 기록에 둔 다시 시키기도 그만두게 해, 그 뒤 그곳의 시작은 셸의 새 탐색이다.
        log = New();
        Busy(log, "w");
        var follow = log.Prepare("f");
        log.Send(follow, noticesInCall: false);
        var otherStart = log.Arrive();
        var wentStart = log.Arrive();
        Assert.True(log.Wait(follow));
        Assert.True(log.Start("x", otherStart));
        Assert.True(log.Start("w", wentStart));

        // 받은 호출이 그만두게 한 다시 시키기도 그 호출 안에서 셸이 그리로 바로 간 시작 알림과 짝짓는다(앞 탐색의 곳이 바뀐 것으로 보지 않음).
        log = New();
        Begin(log, "p");
        Busy(log, "w");
        var asked = log.Prepare("c");
        log.Send(asked, noticesInCall: false);
        wentStart = log.Arrive();
        log.Accept(asked, log.Arrive());
        Assert.False(log.Start("w", wentStart));
        Assert.False(Start(log, "p"));
        Assert.Equal("c", log.Pending);

        // 뷰가 없어도 거절된 다시 시키기는 끝난 기록으로 남지 않아, 그 호출 안에서 와 미뤄진 알림은 그 기록과 짝짓지 않는다.
        log = New();
        retry = Busy(log, "h9");
        log.Send(retry, noticesInCall: true);
        Assert.False(log.HandlesNoticesInCall(retry));
        var inCall = log.Arrive();
        log.Cancel(retry);
        Assert.True(log.Start("h9", inCall));

        // 셸은 첫 탐색 호출 안에서 그 탐색이 끝난 뒤 겹쳐 시킨 탐색을 받아 그 알림도 그 호출 안에서 보낸다. 그 첫 탐색의 결과를 처리하는 중이라
        // 알림은 받음을 적은 뒤로 미뤄진다. 셸이 그 시작 알림을 빠뜨려도(방어) 같은 곳의 결과는 바깥 호출의 끝난 탐색과 짝짓지 않는다.
        log = New();
        var first = log.Prepare("a");
        log.Send(first, noticesInCall: true);
        Assert.False(Start(log, "a"));
        Assert.Equal(NavigationEnd.Latest, Complete(log, "a"));
        nested = log.Prepare("a");
        log.Send(nested, noticesInCall: true);
        var nestedComplete = log.Arrive();
        log.Accept(nested, log.Arrive());
        Assert.Equal(NavigationEnd.Latest, log.End("a", nestedComplete, isCompleted: true));
        log.Accept(first, log.Arrive());
        Assert.Null(log.Pending);
    }

    private static NavigationLog<string> New() => new((a, b) => a == b);

    private static NavigationLog<string>.Navigation Begin(NavigationLog<string> log, string location)
    {
        var navigation = log.Prepare(location);
        Send(log, navigation);
        return navigation;
    }

    // 셸이 바빠 받지 않은 따라가기다(받지 않은 채 기다림이 됨).
    private static NavigationLog<string>.Navigation Busy(NavigationLog<string> log, string location)
    {
        var navigation = log.Prepare(location);
        log.Send(navigation, noticesInCall: false);
        log.Wait(navigation);
        return navigation;
    }

    private static void Send(NavigationLog<string> log, NavigationLog<string>.Navigation navigation)
    {
        log.Send(navigation, noticesInCall: false);
        log.Accept(navigation, log.Arrive());
    }

    private static bool Start(NavigationLog<string> log, string location) => log.Start(location, log.Arrive());

    private static NavigationEnd Complete(NavigationLog<string> log, string location) => log.End(location, log.Arrive(), isCompleted: true);

    private static NavigationEnd Fail(NavigationLog<string> log, string location) => log.End(location, log.Arrive(), isCompleted: false);
}
