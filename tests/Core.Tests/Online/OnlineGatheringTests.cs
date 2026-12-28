using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests.Online;

public sealed class OnlineGatheringTests
{
    [Fact]
    public void ItReadsOnlyAsFarAsThePageNeeds()
    {
        var list = new OnlineGathering<int>(3, entry => entry);
        Assert.False(list.IsReady(1));
        list.Add([1, 2], looked: 40, total: 100, sourcePages: 3);
        Assert.False(list.IsReady(1));
        Assert.Equal((2, 40), (list.NextSource, list.Checked));
        // 2 comes again, as the site's pages moved on by one.
        list.Add([2, 3, 4], 40, 100, 3);
        Assert.Equal([1, 2, 3], list.PageOf(1));
        Assert.True(list.IsReady(1));
        Assert.True(list.HasNext(1));
        Assert.False(list.IsReady(2));
        list.Add([5], 20, 100, 3);
        Assert.Equal([4, 5], list.PageOf(2));
        Assert.True(list.IsComplete && list.IsReady(2));
        Assert.False(list.HasNext(2));
        Assert.Equal((5, 100, 100), (list.Found, list.Checked, list.Total));
    }

    [Fact]
    public void AnEmptyCategoryIsCompleteAtOnce()
    {
        var list = new OnlineGathering<int>(3, entry => entry);
        list.Add([], 0, 0, 0);
        Assert.True(list.IsReady(1));
        Assert.Empty(list.PageOf(1));
    }
}
