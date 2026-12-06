using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class TravelHistoryTests
{
    [Fact]
    public void 뒤로_간_뒤_새로_이동하면_앞으로_갈_곳이_없어진다()
    {
        Action? duringCompare = null;
        var history = new TravelHistory<string>((a, b) =>
        {
            var hook = duringCompare;
            duringCompare = null;
            hook?.Invoke();
            return a == b;
        });
        history.Arrive("A", Traveler.None);
        history.Arrive("B", Traveler.None);
        history.Arrive("C", Traveler.None);

        Travel(history, -1, "B");
        Assert.True(history.CanGoBack);
        Assert.True(history.CanGoForward);
        Assert.Equal("B", history.Current);

        Assert.Equal(TravelArrival.Revisited, history.Arrive("B", Traveler.None));
        Assert.True(history.CanGoForward);

        Assert.Equal(TravelArrival.Appended, history.Arrive("D", Traveler.None));
        Assert.False(history.CanGoForward);
        Travel(history, -1, "B");

        Assert.True(history.TryTarget(1, out var ahead));
        Assert.Equal("D", ahead);
        Assert.False(history.TryTarget(-1, out _));
        history.Arrive("E", Traveler.Arrived);
        Assert.False(history.CanGoForward);

        Assert.True(history.TryTarget(-1, out _));
        history.Abandon();
        history.Arrive("B", Traveler.None);
        Assert.False(history.CanGoForward);
        Travel(history, -1, "E");
        Travel(history, -1, "B");
        Travel(history, -1, "A");
        Assert.False(history.TryTarget(-1, out _));

        history.Rewrite(location => location == "B" ? "B2" : location);
        Travel(history, 1, "B2");

        history.Rewrite(location => location == "E" ? "B2" : location);
        Assert.False(history.CanGoForward);
        Travel(history, -1, "A");

        Travel(history, 1, "B2");
        Assert.True(history.TryTarget(-1, out _));
        Assert.Equal(TravelArrival.Appended, history.Arrive("F", Traveler.Going));
        Assert.Equal(TravelArrival.Appended, history.Arrive("A", Traveler.Going));
        Assert.Equal(TravelArrival.Revisited, history.Arrive("A", Traveler.Arrived));
        Assert.True(history.CanGoForward);
        Travel(history, 1, "B2");
        Assert.True(history.TryTarget(-1, out _));
        history.Arrive("G", Traveler.None);
        Assert.True(history.TryTarget(-1, out _));
        history.Abandon();

        // H가 새 이동으로 가려던 칸을 지워도 그 이동을 시킨 탐색은 아직 가는 중이다.
        Assert.True(history.TryTarget(-1, out var back));
        Assert.Equal(TravelArrival.Revisited, history.Arrive(back, Traveler.Arrived));
        Assert.True(history.TryTarget(1, out var next));
        Assert.Equal(TravelArrival.Appended, history.Arrive("H", Traveler.Going));
        Assert.False(history.TryTarget(-1, out _));
        Assert.Equal(TravelArrival.Appended, history.Arrive(next, Traveler.Arrived));
        Assert.True(history.TryTarget(-1, out var previous));
        Assert.Equal(TravelArrival.Revisited, history.Arrive(previous, Traveler.Arrived));
        Assert.True(history.CanGoForward);
        Assert.True(history.TryTarget(-1, out _));

        history.Push("I");
        Assert.Equal("I", history.Current);
        Assert.False(history.CanGoForward);
        Assert.True(history.TryTarget(-1, out var beforeI));

        // map 안의 닿음은 고칠 값을 정하는 셸 호출이 메시지를 돌리는 사이의 닿음을 흉내 낸다.
        history.Rewrite(location =>
        {
            if (location == "I")
            {
                Assert.Equal(TravelArrival.Revisited, history.Arrive(beforeI, Traveler.Arrived));
            }

            return location == "I" ? "I2" : location;
        });
        Assert.Equal(beforeI, history.Current);
        Travel(history, 1, "I2");

        // duringCompare는 셸 비교가 메시지를 돌리는 사이의 닿음을 흉내 낸다.
        duringCompare = () => Assert.Equal(TravelArrival.Appended, history.Arrive("K", Traveler.None));
        Assert.Equal(TravelArrival.Superseded, history.Arrive("J", Traveler.None));
        Assert.Equal("K", history.Current);
        Travel(history, -1, "I2");

        Assert.True(history.TryTarget(1, out var forward));
        duringCompare = () =>
        {
            Assert.Equal(TravelArrival.Appended, history.Arrive("L", Traveler.None));
            Assert.True(history.TryTarget(-1, out _));
        };
        Assert.Equal(TravelArrival.Superseded, history.Arrive(forward, Traveler.Arrived));
        Assert.Equal("L", history.Current);
        Assert.Equal(TravelArrival.Revisited, history.Arrive("I2", Traveler.Arrived));
        Assert.True(history.CanGoForward);

        // 가려던 칸을 앞 칸과 합치면 비교 전의 자리 번호가 범위 밖이 된다.
        Assert.True(history.TryTarget(1, out var merged));
        duringCompare = () =>
        {
            history.Rewrite(location => location == "L" ? "I2" : location);
            history.Abandon();
        };
        Assert.Equal(TravelArrival.Superseded, history.Arrive(merged, Traveler.Arrived));
        Assert.Equal("I2", history.Current);
        Assert.False(history.CanGoForward);

        // 고칠 값을 정하는 사이 겹친 고쳐 적기(N/c)와 옛 이름·새 이름 아래 닿음이 칸을 바꾼다.
        history.Arrive("N", Traveler.None);
        history.Arrive("N/b", Traveler.None);
        var during = true;
        history.Rewrite(location =>
        {
            if (location == "N" && during)
            {
                during = false;
                history.Rewrite(inner => inner == "N/b" ? "N/c" : inner);
                history.Arrive("N/a", Traveler.None);
                history.Arrive("N2/a", Traveler.None);
            }

            return location.StartsWith('N') && !location.StartsWith("N2") ? "N2" + location[1..] : location;
        });
        Assert.Equal("N2/a", history.Current);
        Travel(history, -1, "N2/c");
        Travel(history, -1, "N2");
        Travel(history, -1, "I2");
    }

    private static void Travel(TravelHistory<string> history, int step, string expected)
    {
        Assert.True(history.TryTarget(step, out var location));
        Assert.Equal(expected, location);
        Assert.Equal(TravelArrival.Revisited, history.Arrive(location, Traveler.Arrived));
    }
}
