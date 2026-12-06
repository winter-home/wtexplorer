using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class ViewTrackerTests
{
    private static readonly SortOrder ByName = new(Guid.Parse("b725f130-47ef-101a-a5f1-02608c9eebac"), 10, false);
    private static readonly SortOrder BySize = ByName with { PropertyId = 12, IsDescending = true };

    [Fact]
    public void 넣은_직후와_달라진_것만_탭의_값이_된다()
    {
        var tracker = new ViewTracker(ViewKind.Tiles, BySize);
        tracker.Start(ViewKind.Tiles, ByName);
        Assert.False(tracker.Observe(ViewKind.Tiles, ByName));
        Assert.Equal((ViewKind.Tiles, BySize), (tracker.View, tracker.Sort));

        Assert.True(tracker.Observe(ViewKind.List, ByName));
        Assert.True(tracker.Observe(ViewKind.List, ByName with { IsDescending = true }));
        Assert.Equal((ViewKind.List, ByName with { IsDescending = true }), (tracker.View, tracker.Sort));

        tracker.Start(ViewKind.Content, BySize);
        Assert.False(tracker.Observe(ViewKind.Content, BySize));
        Assert.Equal(ViewKind.List, tracker.View);
    }

    [Fact]
    public void 시작할_때_읽지_못한_값은_처음_읽혀도_탭의_값을_덮지_않는다()
    {
        var tracker = new ViewTracker(ViewKind.Details, null);
        tracker.Start(null, null);

        Assert.False(tracker.Observe(ViewKind.Tiles, ByName));
        Assert.False(tracker.Observe(null, null));
        Assert.Equal((ViewKind.Details, null), (tracker.View, tracker.Sort));

        Assert.True(tracker.Observe(ViewKind.Tiles, BySize));
        Assert.Equal((ViewKind.Details, BySize), (tracker.View, tracker.Sort));
    }
}
