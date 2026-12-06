using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class TabHistoryTests
{
    [Fact]
    public void 칸의_검색은_검색_목록과_함께_바뀌고_검색한_폴더가_옮겨지면_그_폴더로_고쳐_적는다()
    {
        byte[]? trigger = null;
        Action? duringCompare = null;
        byte[] folder = [1], results = [1, 9], other = [2], renamed = [5];
        var history = new TabHistory(
            (first, second) =>
            {
                if (ReferenceEquals(first, trigger))
                {
                    trigger = null;
                    duringCompare?.Invoke();
                }

                return first.AsSpan().SequenceEqual(second);
            },
            (ancestor, location) => location.AsSpan().StartsWith(ancestor),
            _ => false);

        var search = new FolderSearch("q", folder, results);
        history.Arrive(folder, _ => false, Traveler.None, isKnown: false, known: null);
        history.AddSearch(search, null);

        // 뷰가 알리는 위치는 만든 것과 다른 배열이다.
        Assert.Same(search, history.Arrive([1, 9], _ => false, Traveler.None, isKnown: false, known: null));
        Assert.Same(folder, history.Place);

        var again = new FolderSearch("q", folder, [1, 9]);
        history.AddSearch(again, search);
        Assert.Same(again, history.Arrive([1, 9], _ => false, Traveler.None, isKnown: false, known: null));

        history.Arrive(other, _ => false, Traveler.None, isKnown: false, known: null);

        trigger = again.Results;
        duringCompare = () => Assert.Fail("검색을 찾는 비교를 했다.");
        Assert.True(history.TryKnow([1, 9], out var known));
        Assert.Same(again, known);
        Assert.Same(again, history.Arrive([1, 9], _ => false, Traveler.None, isKnown: true, known));
        trigger = null;
        history.Arrive(other, _ => false, Traveler.None, isKnown: false, known: null);
        history.AddSearch(new FolderSearch("q", other, [2, 9]), null);
        history.Arrive([3], _ => false, Traveler.None, isKnown: false, known: null);
        Assert.Equal([again], history.Searches);

        trigger = again.Results;
        duringCompare = () => Assert.Null(history.Arrive([4], _ => false, Traveler.None, isKnown: false, known: null));
        Assert.Null(history.Arrive([1, 9], _ => false, Traveler.None, isKnown: false, known: null));
        Assert.Equal([4], history.Place);

        trigger = again.Results;
        duringCompare = () => history.Rewrite([again], [again], location => location.AsSpan().SequenceEqual(folder) ? renamed : null, _ => null);
        Assert.Null(history.Arrive([1, 9], _ => false, Traveler.None, isKnown: false, known: null));
        Assert.Empty(history.Searches);
        Assert.Same(renamed, history.Place);
        foreach (var expected in new[] { [4], renamed, [3], other, renamed, other, renamed })
        {
            Assert.True(history.TryTarget(-1, out var back));
            Assert.Equal(expected, back);
            history.Arrive(back, _ => false, Traveler.Arrived, isKnown: false, known: null);
        }

        Assert.False(history.CanGoBack);

        // 고쳐 적는 동안 닿은 [5, 9]는 버린 검색을 알아보지 못해 검색 아님으로 적혀, 위치 비교로만 버린 검색의 결과임을 알 수 있다.
        var moving = new FolderSearch("r", renamed, [5, 9]);
        history.AddSearch(moving, null);
        byte[] renamedAgain = [6];
        var arriving = true;
        history.Rewrite(
            [moving],
            [moving],
            location =>
            {
                if (arriving)
                {
                    arriving = false;
                    history.Arrive([5, 9], _ => false, Traveler.None, isKnown: false, known: null);
                }

                return location.AsSpan().SequenceEqual(renamed) ? renamedAgain : null;
            },
            _ => null);
        Assert.Equal(renamedAgain, history.Place);
        Assert.False(history.CanGoBack);

        // 셸은 결과 폴더를 이름으로 견줘, 다른 폴더에서 같은 이름으로 만든 검색을 버린 검색으로 잘못 볼 수 있다.
        var leaving = new FolderSearch("s", renamedAgain, [6, 9]);
        history.AddSearch(leaving, null);
        var fresh = new FolderSearch("s", other, [6, 9]);
        byte[] renamedThird = [7];
        var adding = true;
        history.Rewrite(
            [leaving],
            [leaving],
            location =>
            {
                if (adding)
                {
                    adding = false;
                    history.AddSearch(fresh, null);
                    history.Arrive([6, 9], _ => false, Traveler.None, isKnown: true, fresh);
                }

                return location.AsSpan().SequenceEqual(renamedAgain) ? renamedThird : null;
            },
            _ => null);
        Assert.Same(other, history.Place);
        Assert.True(history.TryTarget(-1, out var beforeFresh));
        Assert.Equal(renamedThird, beforeFresh);
    }
}
