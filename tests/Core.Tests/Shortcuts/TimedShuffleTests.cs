using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class TimedShuffleTests
{
    private readonly TimedShuffle _timed = new();
    private DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    // Asks once a second, as the app does; how often something was due.
    private int Pass(int seconds, bool present = true, bool busy = false)
    {
        int due = 0;
        for (int i = 0; i < seconds; i++)
        {
            _now += TimeSpan.FromSeconds(1);
            if (_timed.Ask(_now, present, busy)) due++;
        }
        return due;
    }

    [Fact]
    public void Off_NothingIsEverDue()
    {
        Assert.Equal(0, Pass(7200));
        Assert.False(_timed.IsOn);
        Assert.Null(_timed.Next);
    }

    [Fact]
    public void EachInterval_OneIsDue()
    {
        _timed.Set(300);
        Assert.Equal(0, Pass(300));
        Assert.Equal(_now + TimeSpan.FromSeconds(1), _timed.Next);
        Assert.Equal(1, Pass(1));
        Assert.Equal(3, Pass(900));
    }

    [Fact]
    public void AwayFromTheGame_NothingIsMadeUpFor_AndTheTimeStartsAgain()
    {
        _timed.Set(300);
        Pass(290);
        Assert.Equal(0, Pass(3600, present: false));
        Assert.Null(_timed.Next);
        Assert.Equal(0, Pass(300));
        Assert.Equal(1, Pass(1));
    }

    [Fact]
    public void AfterSleep_TheTimeStartsAgain()
    {
        _timed.Set(300);
        Pass(200);
        _now += TimeSpan.FromHours(8);
        Assert.False(_timed.Ask(_now, present: true, busy: false));
        Assert.Equal(_now + TimeSpan.FromSeconds(300), _timed.Next);
        Assert.Equal(1, Pass(300));
    }

    [Fact]
    public void TheClockSetBack_StartsTheTimeAgain()
    {
        _timed.Set(300);
        Pass(200);
        _now -= TimeSpan.FromHours(1);
        Assert.Equal(0, Pass(299));
        Assert.Equal(1, Pass(2));
    }

    [Fact]
    public void Busy_SkipsWhatIsDue_AndWaitsForTheNext()
    {
        _timed.Set(300);
        Pass(299);
        Assert.Equal(0, Pass(5, busy: true));
        Assert.Equal(0, Pass(290));
        Assert.Equal(1, Pass(10));
    }

    [Fact]
    public void PausedByTheUser_OnlyTheUserContinues()
    {
        _timed.Set(300);
        Pass(100);
        _timed.Pause();
        Assert.Equal(0, Pass(600));
        Assert.True(_timed is { IsOn: true, IsPaused: true, Next: null });
        _timed.Resume();
        Assert.Equal(0, Pass(300));
        Assert.Equal(1, Pass(1));
    }

    [Fact]
    public void SwitchedByHand_TheNextIsAWholeIntervalAway()
    {
        _timed.Set(300);
        Pass(290);
        _timed.Restart();
        Assert.Equal(0, Pass(300));
        Assert.Equal(1, Pass(1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-5)]
    public void TurnedOff_NothingIsLeftOver(int? seconds)
    {
        _timed.Set(300);
        Pass(299);
        _timed.Set(seconds);
        Assert.Equal(0, Pass(900));
        Assert.False(_timed.IsOn);
        _timed.Pause();
        Assert.False(_timed.IsPaused);
    }

    [Fact]
    public void AVeryShortInterval_IsLengthened()
    {
        _timed.Set(1);
        Assert.Equal(2, Pass(11));
    }
}
