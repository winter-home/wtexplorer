using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class TabHistoryTests
{
    [Fact]
    public void 검색은_이력에_있거나_닿을_수_있을_때만_남고_이름이_바뀌면_검색한_폴더로_고쳐_적는다()
    {
        byte[] folder = [1], results = [1, 9], other = [2];
        var history = new TabHistory(
            (first, second) => first.AsSpan().SequenceEqual(second),
            (ancestor, location) => location.AsSpan().StartsWith(ancestor),
            _ => false);

        var search = new FolderSearch("q", folder, results);
        history.Arrive(folder, _ => false, Traveler.None);
        history.AddSearch(search, null);

        // 뷰가 알리는 위치는 만든 것과 다른 배열이다.
        Assert.Same(search, history.Arrive([1, 9], _ => false, Traveler.None));
        Assert.Same(folder, history.Place);

        // 이력에 있는 검색은 남고, 이력에 없고 닿을 수 없는 검색은 지운다.
        history.Arrive(other, _ => false, Traveler.None);
        history.AddSearch(new FolderSearch("q", other, [2, 9]), null);
        history.Arrive([3], _ => false, Traveler.None);
        Assert.Equal([search], history.Searches);

        // 검색한 폴더가 옮겨지면 그 검색을 버리고 결과 칸은 검색한 폴더로 고쳐 적어, 이웃한 같은 위치와 합친다.
        history.Rewrite([search], entry => entry.AsSpan().SequenceEqual(results) ? search.Origin : entry, _ => null);
        Assert.Empty(history.Searches);
        Assert.True(history.TryTarget(-1, out var back));
        Assert.Same(other, back);
        history.Arrive(back, _ => false, Traveler.Arrived);
        Assert.True(history.TryTarget(-1, out back));
        Assert.Same(folder, back);
        history.Arrive(back, _ => false, Traveler.Arrived);
        Assert.False(history.CanGoBack);
    }
}
