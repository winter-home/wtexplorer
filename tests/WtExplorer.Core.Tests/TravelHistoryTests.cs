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

        // 같은 곳에 다시 닿은 것(같은 주소를 다시 입력)은 이력을 바꾸지 않는다.
        Assert.Equal(TravelArrival.Revisited, history.Arrive("B", Traveler.None));
        Assert.True(history.CanGoForward);

        Assert.Equal(TravelArrival.Appended, history.Arrive("D", Traveler.None));
        Assert.False(history.CanGoForward);
        Travel(history, -1, "B");

        // 앞으로 가려다 다른 곳에 닿으면 새 이동이다. 가는 중에는 다른 이동을 받지 않는다.
        Assert.True(history.TryTarget(1, out var ahead));
        Assert.Equal("D", ahead);
        Assert.False(history.TryTarget(-1, out _));
        history.Arrive("E", Traveler.Arrived);
        Assert.False(history.CanGoForward);

        // 실패한 이동은 버린다. 그 뒤에 가려던 곳에 닿아도 새 이동이라 앞으로 갈 곳이 남지 않는다.
        Assert.True(history.TryTarget(-1, out _));
        history.Abandon();
        history.Arrive("B", Traveler.None);
        Assert.False(history.CanGoForward);
        Travel(history, -1, "E");
        Travel(history, -1, "B");
        Travel(history, -1, "A");
        Assert.False(history.TryTarget(-1, out _));

        // 지나온 폴더의 이름이 바뀌면 고쳐 적은 위치로 간다.
        history.Rewrite(location => location == "B" ? "B2" : location);
        Travel(history, 1, "B2");

        // 고친 뒤 이웃한 칸이 같은 위치가 되면 합친다.
        history.Rewrite(location => location == "E" ? "B2" : location);
        Assert.False(history.CanGoForward);
        Travel(history, -1, "A");

        // 뒤로 가는 중에 다른 탐색이 먼저 닿으면 적되 뒤로 가는 이동은 남는다. 가려던 곳에 먼저 닿아도 같다. 그 이동을 시킨 탐색이 끝났으면 남기지 않는다.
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

        // 앞으로 가는 중에 다른 곳에 먼저 닿아 가려던 칸이 지워져도 그 이동을 시킨 탐색이 끝날 때까지 다음 이동을 주지 않는다.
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

        // 견주지 않고 적은 새 이동도 가려던 이동을 버리고 앞으로 갈 곳을 지운다.
        history.Push("I");
        Assert.Equal("I", history.Current);
        Assert.False(history.CanGoForward);
        Assert.True(history.TryTarget(-1, out var beforeI));

        // 고칠 값을 정하는 동안(메시지를 돌림) 가려던 곳에 닿아 옮긴 자리는 고쳐 적기가 덮지 않는다.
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

        // 견주는 동안(메시지를 돌림) 뒤의 닿음이 먼저 적혔으면 앞 닿음은 지난 곳이라 적지 않는다.
        duringCompare = () => Assert.Equal(TravelArrival.Appended, history.Arrive("K", Traveler.None));
        Assert.Equal(TravelArrival.Superseded, history.Arrive("J", Traveler.None));
        Assert.Equal("K", history.Current);
        Travel(history, -1, "I2");

        // 그 사이 새로 준 뒤로 가기는 늦게 끝난 앞 닿음이 버리지 않는다.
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

        // 견주는 사이 고쳐 적기가 가려던 칸을 앞 칸과 합치고 그 이동이 버려지면, 비교 전의 자리 번호(이제 범위 밖)로 옮기지 않는다.
        Assert.True(history.TryTarget(1, out var merged));
        duringCompare = () =>
        {
            history.Rewrite(location => location == "L" ? "I2" : location);
            history.Abandon();
        };
        Assert.Equal(TravelArrival.Superseded, history.Arrive(merged, Traveler.Arrived));
        Assert.Equal("I2", history.Current);
        Assert.False(history.CanGoForward);

        // 고칠 값을 정하는 동안 바뀐 칸도 고쳐 적는다. 겹친 고쳐 적기의 결과와 옛 이름 아래 늦은 닿음은 새 이름으로 옮기고,
        // 새 이름에 닿은 칸은 고친 앞 칸과 합친다.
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
