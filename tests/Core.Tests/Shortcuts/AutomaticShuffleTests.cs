using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

// OV-35: each start of the game counts once. OV-36: fast switches and wrong recognitions change nothing.
public sealed class AutomaticShuffleTests
{
    private readonly GameStarts _starts = new();
    private readonly CharacterEntrance _entrance = new();
    private DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    private bool Running(int secondsLater, params (int, long)[] processes)
    {
        _now += TimeSpan.FromSeconds(secondsLater);
        return _starts.Look(_now, processes);
    }

    [Fact]
    public void TheSameStart_CountsOnce()
    {
        Assert.False(Running(3));
        Assert.True(Running(3, (10, 100)));
        for (int i = 0; i < 100; i++) Assert.False(Running(3, (10, 100)));
    }

    [Fact]
    public void AGameThatRanBefore_WasNotStartedNow()
    {
        Assert.False(Running(3, (10, 100)));
        Assert.False(Running(3, (10, 100)));
        Assert.False(Running(3));
        Assert.True(Running(3, (11, 200)));
    }

    [Fact]
    public void StartedAgain_CountsAgain_AlsoWithTheSameId()
    {
        Running(3);
        Assert.True(Running(3, (10, 100)));
        Assert.False(Running(600));
        Assert.True(Running(3, (10, 900)));
    }

    [Fact]
    public void AGameThatRestartsItselfWhileStarting_IsOneStart()
    {
        Running(3);
        Assert.True(Running(3, (10, 100)));
        Assert.False(Running(3, (10, 100), (11, 103)));
        Assert.False(Running(3, (11, 103)));
        Assert.False(Running(3));
        Assert.False(Running(3, (12, 112)));
        Assert.False(Running(300, (12, 112)));
    }

    [Fact]
    public void AnotherGame_BeginsWithWhatRuns()
    {
        Running(3);
        Assert.True(Running(3, (10, 100)));
        _starts.Reset();
        Assert.False(Running(3, (20, 50)));
        Assert.True(Running(3, (21, 60)));
    }

    // One look every 0.7 seconds, as the app does; who came in.
    private List<string> See(string? character, double seconds, Func<string, bool>? allowed = null)
    {
        var came = new List<string>();
        for (double passed = 0; passed < seconds; passed += .7)
        {
            _now += TimeSpan.FromSeconds(.7);
            if (_entrance.Look(_now, character, Cooldown, allowed ?? (_ => true)) is { } one) came.Add(one);
        }
        return came;
    }

    [Fact]
    public void WhoIsThereAtTheBeginning_DidNotComeIn()
    {
        Assert.Empty(See("A", 60));
        Assert.Equal(["B"], See("B", 60));
    }

    [Fact]
    public void FastSwitches_ChangeNothing()
    {
        See("A", 10);
        for (int i = 0; i < 20; i++) Assert.Empty(See("B", 2).Concat(See("A", 2)).Concat(See("C", 1)));
        Assert.Empty(See("A", 10));
    }

    [Fact]
    public void ALookThatRecognisesNobody_DoesNotStartAgain()
    {
        See("A", 10);
        Assert.Empty(See("B", 2));
        Assert.Empty(See(null, 1.4));
        Assert.Equal(["B"], See("B", 2));
        Assert.Empty(See(null, 5));
        Assert.Empty(See("B", 20));
    }

    [Fact]
    public void AfterAChange_NobodyForTheWholeCooldown_AndNoneIsMadeUpFor()
    {
        See("A", 10);
        Assert.Equal(["B"], See("B", 10));
        _entrance.Changed(_now);
        Assert.Empty(See("A", 100));
        Assert.Empty(See("B", 100));
        // The cooldown ends while B is there: B came during it.
        Assert.Empty(See("B", 200));
        Assert.Equal(["A"], See("A", 10));
    }

    [Fact]
    public void WhoDoesNotTakePart_StartsNoCooldown()
    {
        See("A", 10);
        Assert.Empty(See("B", 10, name => name != "B"));
        Assert.Equal(["C"], See("C", 10, name => name != "B"));
    }

    [Fact]
    public void AwayFromTheGame_TheTimeStartsAgain()
    {
        See("A", 10);
        Assert.Empty(See("B", 2));
        _now += TimeSpan.FromMinutes(10);
        Assert.Empty(See("B", 2));
        Assert.Equal(["B"], See("B", 3));
    }

    [Fact]
    public void TurnedOffAndOn_TheCooldownStays()
    {
        See("A", 10);
        See("B", 10);
        _entrance.Changed(_now);
        _entrance.Reset();
        See("A", 10);
        Assert.Empty(See("B", 10));
    }
}
