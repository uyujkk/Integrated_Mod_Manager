using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests.Shortcuts;

// OV-37: the wheel shown while a hotkey is held.
public sealed class OverlayWheelTests
{
    private static readonly OverlayDisplay Left = new("left", new WindowRect(-2560, 0, 2560, 1400), 1.5);
    private static readonly OverlayDisplay Right = new("right", new WindowRect(0, 40, 1920, 1000), 1);

    [Theory]
    [InlineData(2, 0, 3, 2, 0, 3)]
    [InlineData(8, 5, 1, 7, 0, 1)]
    [InlineData(20, 9, 20, 4, 0, 4)]
    [InlineData(1, 9, 20, 1, 0, 7)]
    [InlineData(20, 9, 0, 8, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 0)]
    // Nothing starred: the character's Mods fill the wheel.
    [InlineData(0, 20, 0, 0, 8, 0)]
    [InlineData(0, 2, 0, 0, 2, 0)]
    [InlineData(2, 20, 3, 2, 3, 3)]
    public void Entries_KeepARoomForBothKinds_AndFillUpWithOtherMods(int starred, int others, int outfits, int shownStarred, int shownOthers, int shownOutfits)
    {
        string[] Some(string kind, int count) => [.. Enumerable.Range(0, count).Select(index => kind + index)];
        Assert.Equal([.. Some("starred", shownStarred), .. Some("other", shownOthers), .. Some("outfit", shownOutfits)],
            OverlayWheel.Entries(Some("starred", starred), Some("other", others), Some("outfit", outfits)));
    }

    [Fact]
    public void EntryAt_IsTheEntryInThatDirection_AndNoneInTheMiddle()
    {
        for (int count = 1; count <= OverlayWheel.MaxEntries; count++)
        {
            for (int index = 0; index < count; index++)
            {
                (double x, double y) = OverlayWheel.Place(index, count);
                Assert.Equal(index, OverlayWheel.EntryAt(x, y, count));
                // However far out; inside the dead zone nothing.
                Assert.Equal(index, OverlayWheel.EntryAt(x * 20, y * 20, count));
                Assert.Equal(-1, OverlayWheel.EntryAt(x * .3, y * .3, count));
            }
        }
        Assert.Equal(0, OverlayWheel.EntryAt(0, -100, 4));
        Assert.Equal(1, OverlayWheel.EntryAt(100, 0, 4));
        Assert.Equal(2, OverlayWheel.EntryAt(0, 100, 4));
        Assert.Equal(3, OverlayWheel.EntryAt(-100, 0, 4));
        Assert.Equal(-1, OverlayWheel.EntryAt(300, 0, 0));
    }

    // What is drawn as an entry's direction is exactly what chooses it, and the directions leave no gap.
    [Fact]
    public void Sector_IsWhatChoosesTheEntry()
    {
        for (int count = 1; count <= OverlayWheel.MaxEntries; count++)
        {
            for (int index = 0; index < count; index++)
            {
                (double from, double to) = OverlayWheel.Sector(index, count);
                Assert.Equal(OverlayWheel.Sector((index + 1) % count, count).From + (index + 1 == count ? 2 * Math.PI : 0), to, 9);
                foreach (double angle in new[] { from + .01, (from + to) / 2, to - .01 })
                {
                    (double x, double y) = OverlayWheel.Toward(angle, 100);
                    Assert.Equal(index, OverlayWheel.EntryAt(x, y, count));
                }
            }
        }
    }

    // The lines between the directions keep off the cards, at every corner of theirs.
    [Fact]
    public void Entries_KeepAGapToTheLinesBetweenTheDirections()
    {
        for (int count = 2; count <= OverlayWheel.MaxEntries; count++)
        {
            for (int index = 0; index < count; index++)
            {
                (double from, double to) = OverlayWheel.Sector(index, count);
                (double x, double y) = OverlayWheel.Place(index, count);
                foreach ((int right, int down) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
                {
                    double cornerX = x + right * OverlayWheel.EntryWidth / 2, cornerY = y + down * OverlayWheel.EntryHeight / 2;
                    double left = cornerX * Math.Cos(from) + cornerY * Math.Sin(from), other = -(cornerX * Math.Cos(to) + cornerY * Math.Sin(to));
                    Assert.True(Math.Min(left, other) >= 10, $"{count}/{index}: {left:0.0} and {other:0.0}");
                }
            }
        }
    }

    [Fact]
    public void Entries_DoNotCoverEachOtherOrLeaveTheWheel()
    {
        for (int count = 1; count <= OverlayWheel.MaxEntries; count++)
        {
            (double X, double Y)[] places = [.. Enumerable.Range(0, count).Select(index => OverlayWheel.Place(index, count))];
            foreach ((double x, double y) in places)
            {
                // Its corners too, clear of what is drawn along the circle's edge.
                Assert.True(Math.Sqrt(Math.Pow(Math.Abs(x) + OverlayWheel.EntryWidth / 2, 2) + Math.Pow(Math.Abs(y) + OverlayWheel.EntryHeight / 2, 2)) <= OverlayWheel.Size / 2 - 24, $"{count}: {(x, y)}");
                Assert.All(places.Where(other => other != (x, y)), other =>
                    Assert.True(Math.Abs(other.X - x) >= OverlayWheel.EntryWidth || Math.Abs(other.Y - y) >= OverlayWheel.EntryHeight, $"{count}: {other} and {(x, y)}"));
            }
        }
    }

    [Fact]
    public void Bounds_StayOnTheDisplay_InEveryCorner()
    {
        foreach (OverlayDisplay display in new[] { Left, Right })
        {
            WindowRect area = display.WorkArea;
            int side = (int)(OverlayWheel.Size * display.Scale);
            var middle = new WindowRect(area.X + area.Width / 2 - side / 2, area.Y + area.Height / 2 - side / 2, side, side);
            Assert.Equal(middle, OverlayWheel.Bounds(area.X + area.Width / 2, area.Y + area.Height / 2, display));
            foreach (int x in new[] { area.X, area.X + area.Width - 1 })
            {
                foreach (int y in new[] { area.Y, area.Y + area.Height - 1 })
                {
                    WindowRect wheel = OverlayWheel.Bounds(x, y, display);
                    Assert.Equal((side, side), (wheel.Width, wheel.Height));
                    Assert.True(wheel.X >= area.X && wheel.Y >= area.Y && wheel.X + side <= area.X + area.Width && wheel.Y + side <= area.Y + area.Height, wheel.ToString());
                }
            }
        }
        // A display lower than the wheel: smaller rather than over its edge.
        WindowRect small = OverlayWheel.Bounds(10, 10, new OverlayDisplay("small", new WindowRect(0, 0, 1366, 700), 2));
        Assert.Equal(new WindowRect(0, 0, 700, 700), small);
    }

    [Fact]
    public void Session_ChoosesOnlyAfterAMove_AndEndsOnce()
    {
        // At the corner the wheel's middle is elsewhere: letting go without a move uses nothing.
        var corner = new OverlayWheelSession(4, (0, 0), (230, 230), 1);
        corner.MoveTo(3, 3);
        Assert.Equal(-1, corner.Chosen);
        corner.MoveTo(230, 20);
        Assert.Equal(0, corner.Chosen);
        Assert.Equal(0, corner.Release());
        Assert.Equal(-1, corner.Release());

        var back = new OverlayWheelSession(4, (500, 500), (500, 500), 1.5);
        back.MoveTo(700, 500);
        Assert.Equal(1, back.Chosen);
        back.MoveTo(510, 495);
        Assert.Equal(-1, back.Release());

        var cancelled = new OverlayWheelSession(4, (500, 500), (500, 500), 1);
        cancelled.MoveTo(700, 500);
        cancelled.Cancel();
        cancelled.MoveTo(700, 500);
        Assert.Equal(-1, cancelled.Chosen);
        Assert.Equal(-1, cancelled.Release());

        var empty = new OverlayWheelSession(0, (500, 500), (500, 500), 1);
        empty.MoveTo(700, 500);
        Assert.Equal(-1, empty.Release());
    }

    [Fact]
    public void Session_FollowsAHiddenPointerByItsMoves_AndTheWayBackIsShort()
    {
        var session = new OverlayWheelSession(4, (500, 500), (500, 500), 1);
        for (int step = 0; step < 100; step++) session.MoveBy(50, 0);
        Assert.Equal(1, session.Chosen);
        session.MoveBy(-(int)OverlayWheel.EntryDistance, 0);
        Assert.Equal(-1, session.Chosen);
        session.MoveBy(0, 80);
        Assert.Equal(2, session.Release());
    }

    // A Mod's presets open under a resting pointer: it chooses none until it goes on, further than an unsteady hand does.
    [Fact]
    public void Session_OpenedUnderThePointer_ChoosesNothingUntilItGoesOn()
    {
        var first = new OverlayWheelSession(4, (500, 500), (500, 500), 1);
        first.MoveTo(660, 500);
        Assert.True(first.Moved);
        var presets = new OverlayWheelSession(3, first.Pointer, (500, 500), 1, OverlayWheel.PresetStartDistance);
        presets.MoveTo(670, 510);
        Assert.False(presets.Moved);
        Assert.Equal(-1, presets.Chosen);
        presets.MoveTo(500, 340);
        Assert.Equal(0, presets.Chosen);
        // Back near where it opened, the direction counts.
        presets.MoveTo(660, 505);
        Assert.Equal(1, presets.Chosen);
    }

    [Fact]
    public void Dwell_TellsOnceForEachStay()
    {
        var dwell = new OverlayWheelDwell();
        long now = 10_000;
        Assert.False(dwell.StaysOn(2, now));
        Assert.False(dwell.StaysOn(2, now + OverlayWheelDwell.Milliseconds - 1));
        // On its way over another entry the time begins again.
        Assert.False(dwell.StaysOn(3, now + OverlayWheelDwell.Milliseconds));
        Assert.False(dwell.StaysOn(2, now += OverlayWheelDwell.Milliseconds + 1));
        Assert.True(dwell.StaysOn(2, now + OverlayWheelDwell.Milliseconds));
        Assert.False(dwell.StaysOn(2, now + 5 * OverlayWheelDwell.Milliseconds));
        Assert.False(dwell.StaysOn(-1, now + 6 * OverlayWheelDwell.Milliseconds));
        Assert.True(dwell.StaysOn(-1, now + 7 * OverlayWheelDwell.Milliseconds));
    }
}
