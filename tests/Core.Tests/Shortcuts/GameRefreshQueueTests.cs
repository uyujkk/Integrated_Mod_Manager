using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests.Shortcuts;

// OV-21: how often the game is refreshed after switching.
public sealed class GameRefreshQueueTests
{
    [Fact]
    public void ThreeChangesInARow_AreRefreshedOnce()
    {
        var queue = new GameRefreshQueue();
        var tickets = new List<int>();
        for (int change = 0; change < 3; change++)
        {
            queue.Begin();
            tickets.Add(queue.End(changed: true)!.Value);
        }
        Assert.Equal([false, false, true], tickets.Select(queue.Take));
        Assert.False(queue.Take(tickets[2]));
    }

    [Fact]
    public void AChangeThatFails_AsksForNone_ButKeepsTheOneOwedBefore()
    {
        var queue = new GameRefreshQueue();
        queue.Begin();
        Assert.Null(queue.End(changed: false));

        queue.Begin();
        int first = queue.End(changed: true)!.Value;
        queue.Begin();
        Assert.False(queue.IsCurrent(first));
        int after = queue.End(changed: false)!.Value;
        Assert.False(queue.Take(first));
        Assert.True(queue.Take(after));
    }

    [Fact]
    public void NothingIsRefreshed_WhileAChangeRunsOrAfterItWasDropped()
    {
        var queue = new GameRefreshQueue();
        queue.Begin();
        queue.Begin();
        Assert.Null(queue.End(changed: true));
        int ticket = queue.End(changed: false)!.Value;
        Assert.True(queue.IsCurrent(ticket));
        queue.Drop();
        Assert.False(queue.Take(ticket));
    }
}
