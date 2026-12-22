using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class OverlayHotkeysTests
{
    private const uint Alt = HotkeyChord.Alt, Ctrl = HotkeyChord.Control, Shift = HotkeyChord.Shift;

    [Theory]
    [InlineData(Ctrl | Alt, 0x4B, true, "Ctrl+Alt+K")]
    [InlineData(Ctrl, 0x27, true, "Ctrl+→")]
    [InlineData(Alt | Shift, 0x70, true, "Alt+Shift+F1")]
    [InlineData(Ctrl, 0x61, true, "Ctrl+Num 1")]
    [InlineData(0u, 0x70, false, "F1")]                    // no modifier: the game's own key
    [InlineData(Shift, 0x4B, false, "Shift+K")]            // typing
    [InlineData(Alt, 0x73, false, "Alt+F4")]
    [InlineData(Ctrl | Alt, 0x2E, false, "Ctrl+Alt+Del")]
    [InlineData(Ctrl | 8, 0x4B, false, "Ctrl+K")]          // the Windows key
    [InlineData(Ctrl, 0x11, false, "Ctrl+?")]              // a modifier alone
    [InlineData(Ctrl, 0x1B, false, "Ctrl+?")]
    public void AChordNeedsCtrlOrAltAndAnAllowedKey(uint modifiers, uint key, bool valid, string label)
    {
        var chord = new HotkeyChord(modifiers, key);
        Assert.Equal(valid, chord.IsValid);
        Assert.Equal(label, chord.Label);
    }

    [Fact]
    public void ConflictsNameWhatHasTheChord()
    {
        var next = new HotkeyChord(Ctrl, 0x27);
        var overlay = new HotkeyChord(Ctrl | Alt, 0x4B);
        IReadOnlyList<OverlayHotkeyBinding> bindings = OverlayHotkeyMap.Assign([], OverlayHotkeyAction.NextMod, next);
        Assert.Equal((HotkeyConflict.OtherAction, OverlayHotkeyAction.NextMod), OverlayHotkeyMap.Check(bindings, OverlayHotkeyAction.UndoLast, next, overlay));
        Assert.Equal((HotkeyConflict.None, null), OverlayHotkeyMap.Check(bindings, OverlayHotkeyAction.NextMod, next, overlay));
        Assert.Equal((HotkeyConflict.OverlayHotkey, null), OverlayHotkeyMap.Check(bindings, OverlayHotkeyAction.UndoLast, overlay, overlay));
        Assert.Equal((HotkeyConflict.None, null), OverlayHotkeyMap.Check(bindings, OverlayHotkeyAction.UndoLast, overlay, null));
        Assert.Equal((HotkeyConflict.NotAllowed, null), OverlayHotkeyMap.Check(bindings, OverlayHotkeyAction.UndoLast, new(Shift, 0x4B), overlay));
    }

    [Fact]
    public void AnActionHasOneChord_AndClearedItHasNone()
    {
        IReadOnlyList<OverlayHotkeyBinding> bindings = OverlayHotkeyMap.Assign([], OverlayHotkeyAction.NextMod, new(Ctrl, 0x27));
        bindings = OverlayHotkeyMap.Assign(bindings, OverlayHotkeyAction.UndoLast, new(Ctrl, 0x5A));
        bindings = OverlayHotkeyMap.Assign(bindings, OverlayHotkeyAction.NextMod, new(Alt, 0x27));
        Assert.Equal(2, bindings.Count);
        Assert.Equal("Alt+→", OverlayHotkeyMap.Of(bindings, OverlayHotkeyAction.NextMod)!.Value.Label);
        bindings = OverlayHotkeyMap.Clear(bindings, OverlayHotkeyAction.NextMod);
        Assert.Null(OverlayHotkeyMap.Of(bindings, OverlayHotkeyAction.NextMod));
        Assert.NotNull(OverlayHotkeyMap.Of(bindings, OverlayHotkeyAction.UndoLast));
    }

    [Fact]
    public void ASettingsFileKeepsOnlyUsableHotkeys()
    {
        OverlayHotkeyBinding good = new(OverlayHotkeyAction.NextMod, Ctrl, 0x27);
        Assert.Equal([good], OverlayHotkeyMap.Valid([null, good, new(OverlayHotkeyAction.NextMod, Alt, 0x27), new(OverlayHotkeyAction.UndoLast, Ctrl, 0x27),
            new((OverlayHotkeyAction)99, Ctrl, 0x41), new(OverlayHotkeyAction.Favorite, 0, 0x41)]));
        Assert.Empty(OverlayHotkeyMap.Valid(null));
    }

    // A held key, a press during a switch and one right after it start nothing; the next deliberate press does.
    [Fact]
    public void OnlyOneActionRunsAtATime_AndNoneRightAfterIt()
    {
        var guard = new HotkeyRepeatGuard();
        Assert.True(guard.TryEnter(0));
        Assert.False(guard.TryEnter(30));
        Assert.False(guard.TryEnter(5000));
        guard.Exit(5000);
        Assert.False(guard.TryEnter(5100));
        Assert.True(guard.TryEnter(5000 + HotkeyRepeatGuard.PauseMilliseconds));
    }
}
