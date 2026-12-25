using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class KeyPressesTests
{
    // Each look: milliseconds, down, pressed since the last one.
    private static int Count(KeyPresses keys, params (long At, bool Down, bool Since)[] looks) => looks.Count(look => keys.Look(look.At, look.Down, look.Since, watched: true));

    [Fact]
    public void APress_CountsOnce_AlsoWhenItIsOverBeforeTheNextLook()
    {
        Assert.Equal(1, Count(new(), (0, false, false), (30, true, true), (60, true, false), (90, false, false)));
        Assert.Equal(1, Count(new(), (0, false, false), (30, false, true), (60, false, false)));
    }

    [Fact]
    public void PressedAgain_BetweenTwoLooks_CountsTwice()
    {
        Assert.Equal(2, Count(new(), (0, true, true), (30, true, false), (60, true, true), (90, true, false), (120, false, false)));
        // The second one is over as well by then.
        Assert.Equal(2, Count(new(), (0, true, true), (30, false, true), (60, false, false)));
    }

    [Fact]
    public void HeldDown_ItsRepeatsDoNotCount()
        => Assert.Equal(1, Count(new(), [(0, true, true), .. Enumerable.Range(1, 60).Select(look => (look * 30L, true, look * 30 >= 250))]));

    [Fact]
    public void HeldAlreadyWhenWatchingBegins_NothingCounts_UntilItIsPressedAnew()
    {
        var keys = new KeyPresses();
        Assert.False(keys.Look(0, down: true, since: true, watched: false));
        Assert.Equal(0, Count(keys, (30, true, true), (60, true, true), (90, false, false)));
        Assert.Equal(1, Count(keys, (120, true, true)));
    }
}
