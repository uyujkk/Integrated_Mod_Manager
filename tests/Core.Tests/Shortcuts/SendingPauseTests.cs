using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class SendingPauseTests
{
    private const nint Game = 1, Manager = 2, Overlay = 3;

    [Fact]
    public void SwitchedOffInTheGame_ItStaysOff_UntilTheNextReturn()
    {
        var pause = new SendingPause();
        pause.Look(Game, overlay: false);
        Assert.False(pause.Paused);
        pause.Set(true, Game, overlay: false);
        pause.Look(Game, overlay: false);
        Assert.True(pause.Paused);
        pause.Look(Manager, overlay: false);
        pause.Look(Game, overlay: false);
        Assert.False(pause.Paused);
    }

    // The game came to the front and was not looked at yet.
    [Fact]
    public void SwitchedOffAtOnceAfterTheReturn_ItStaysOff()
    {
        var pause = new SendingPause();
        pause.Look(Manager, overlay: false);
        pause.Set(true, Game, overlay: false);
        pause.Look(Game, overlay: false);
        Assert.True(pause.Paused);
    }

    [Fact]
    public void TheOverlayInFront_OrNoWindowForAMoment_IsNoReturn()
    {
        var pause = new SendingPause();
        pause.Look(Game, overlay: false);
        pause.Set(true, Game, overlay: false);
        pause.Look(Overlay, overlay: true);
        pause.Look(Game, overlay: false);
        Assert.True(pause.Paused);
        pause.Look(0, overlay: false);
        pause.Look(Game, overlay: false);
        Assert.True(pause.Paused);
        // Switched off while the overlay has the keyboard.
        pause.Set(false, Game, overlay: false);
        pause.Set(true, Overlay, overlay: true);
        pause.Look(Game, overlay: false);
        Assert.True(pause.Paused);
    }

    [Fact]
    public void SwitchedOnByHand_ItIsNoLongerPaused()
    {
        var pause = new SendingPause();
        pause.Set(true, Game, overlay: false);
        pause.Set(false, Game, overlay: false);
        Assert.False(pause.Paused);
    }
}
