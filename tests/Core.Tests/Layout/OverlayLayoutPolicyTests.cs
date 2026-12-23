using IntegratedModManager.Core.Layout;

namespace IntegratedModManager.Core.Tests;

// The overlay's size and place, remembered per display (overlay redesign, tier 2).
public sealed class OverlayLayoutPolicyTests
{
    private static readonly OverlayDisplay Primary = new(@"\\.\DISPLAY1|3840x2160", new WindowRect(0, 0, 3840, 2100), 1.5);
    private static readonly OverlayDisplay Second = new(@"\\.\DISPLAY2|1920x1080", new WindowRect(3840, 0, 1920, 1040), 1.0);

    [Fact]
    public void FirstUseOpensAtTheTopRightOfThePrimaryDisplay()
    {
        var (bounds, maxHeight, display) = OverlayLayoutPolicy.Restore([], [Primary, Second], Primary);
        Assert.Equal(Primary, display);
        Assert.Equal(860, maxHeight);
        Assert.Equal(new WindowRect(3840 - 630 - 30, 30, 630, 1290), bounds);
    }

    [Fact]
    public void ThePlaceIsKeptPerDisplayInDipAndRestoredOnThatDisplay()
    {
        var window = new WindowRect(3840 + 100, 50, 500, 600);
        List<OverlayPlacement> saved = OverlayLayoutPolicy.Remember([], window, Second, 640);
        Assert.Equal(Second.Key, saved[0].Display);
        Assert.Equal((100.0, 50.0, 500.0, 640.0), (saved[0].Left, saved[0].Top, saved[0].Width, saved[0].MaxHeight));

        var (bounds, maxHeight, display) = OverlayLayoutPolicy.Restore(saved, [Primary, Second], Primary);
        Assert.Equal(Second, display);
        Assert.Equal(640, maxHeight);
        Assert.Equal(new WindowRect(3940, 50, 500, 640), bounds);
    }

    [Fact]
    public void AScaleChangeKeepsTheSizeInDip()
    {
        List<OverlayPlacement> saved = OverlayLayoutPolicy.Remember([], new WindowRect(3940, 50, 500, 600), Second, 600);
        OverlayDisplay scaled = Second with { Scale = 1.25 };
        var (bounds, _, _) = OverlayLayoutPolicy.Restore(saved, [Primary, scaled], Primary);
        Assert.Equal(new WindowRect(3840 + 125, 62, 625, 750), bounds); // 62.5 rounds to even
    }

    [Fact]
    public void AnUnpluggedDisplayFallsBackToTheNextRememberedOneThenThePrimary()
    {
        List<OverlayPlacement> saved = OverlayLayoutPolicy.Remember([], new WindowRect(200, 300, 600, 900), Primary, 700);
        saved = OverlayLayoutPolicy.Remember(saved, new WindowRect(3940, 50, 500, 600), Second, 600);
        Assert.Equal([Second.Key, Primary.Key], saved.Select(placement => placement.Display));

        var (bounds, maxHeight, display) = OverlayLayoutPolicy.Restore(saved, [Primary], Primary);
        Assert.Equal(Primary, display);
        Assert.Equal(700, maxHeight);
        Assert.Equal(new WindowRect(200, 300, 600, 1050), bounds);

        var (fallback, _, onPrimary) = OverlayLayoutPolicy.Restore([saved[0]], [Primary], Primary);
        Assert.Equal(Primary, onPrimary);
        Assert.Equal(new WindowRect(3840 - 630 - 30, 30, 630, 1290), fallback);
    }

    [Fact]
    public void ARestoredPlaceIsKeptInsideTheWorkArea()
    {
        var off = new OverlayPlacement { Display = Second.Key, Left = 1800, Top = 1000, Width = 3000, MaxHeight = 5000 };
        var (bounds, _, _) = OverlayLayoutPolicy.Restore([off], [Second], Primary);
        Assert.Equal(new WindowRect(3840, 0, 1920, 1040), bounds);
        var tiny = new OverlayPlacement { Display = Second.Key, Left = 10, Top = 10, Width = 50, MaxHeight = 10 };
        var (small, maxHeight, _) = OverlayLayoutPolicy.Restore([tiny], [Second], Primary);
        Assert.Equal((300, 120), (small.Width, small.Height));
        Assert.Equal(120, maxHeight);
    }

    [Fact]
    public void RememberingKeepsOnePlacePerDisplayAndAtMostEight()
    {
        List<OverlayPlacement> saved = [];
        for (int i = 0; i < 10; i++)
            saved = OverlayLayoutPolicy.Remember(saved, new WindowRect(0, 0, 400, 400), new OverlayDisplay("D" + i, new WindowRect(0, 0, 1000, 1000), 1), 400);
        saved = OverlayLayoutPolicy.Remember(saved, new WindowRect(10, 10, 400, 400), new OverlayDisplay("D9", new WindowRect(0, 0, 1000, 1000), 1), 400);
        Assert.Equal(8, saved.Count);
        Assert.Equal("D9", saved[0].Display);
        Assert.Single(saved, placement => placement.Display == "D9");
    }

    [Theory]
    [InlineData(10, 10, 0, 0)]          // near the top left: both edges stick
    [InlineData(30, 30, 30, 30)]        // further than 16 DIP at 150%: stays
    [InlineData(3840 - 630 - 20, 500, 3840 - 630, 500)] // near the right edge
    [InlineData(500, 2100 - 900 - 23, 500, 2100 - 900)] // near the bottom edge
    public void DraggingNearAnEdgeSnapsToIt(int x, int y, int snappedX, int snappedY)
        => Assert.Equal(new WindowRect(snappedX, snappedY, 630, 900), OverlayLayoutPolicy.Snap(new WindowRect(x, y, 630, 900), Primary));

    [Fact]
    public void TheDisplayIsTheOneMostOfTheWindowIsOn()
    {
        Assert.Equal(Second, OverlayLayoutPolicy.DisplayOf([Primary, Second], new WindowRect(3700, 100, 600, 400)));
        Assert.Equal(Primary, OverlayLayoutPolicy.DisplayOf([Primary, Second], new WindowRect(3500, 100, 600, 400)));
        Assert.Equal(Second, OverlayLayoutPolicy.DisplayOf([Primary, Second], new WindowRect(6000, 100, 300, 300)));
        Assert.Null(OverlayLayoutPolicy.DisplayOf([], new WindowRect(0, 0, 10, 10)));
    }

    [Theory]
    [InlineData(null, 14)]
    [InlineData(12, 12)]
    [InlineData(20, 20)]
    [InlineData(15, 14)]
    [InlineData(0, 14)]
    [InlineData(99, 14)]
    public void TheCompactFontSizeIsOneOfTheOfferedSizes(int? saved, int expected)
        => Assert.Equal(expected, OverlayLayoutPolicy.CompactFontSize(saved));

    // OV-10: a hand that trembles on a click does not drag the ball, at any scale.
    [Theory]
    [InlineData(4, 0, 1, false)]
    [InlineData(5, 0, 1, true)]
    [InlineData(0, -5, 1, true)]
    [InlineData(8, 8, 2, false)]
    [InlineData(-9, 0, 2, true)]
    public void ADragBeginsBeyondAFewPixels(int x, int y, double scale, bool expected)
        => Assert.Equal(expected, OverlayLayoutPolicy.IsDrag(x, y, scale));

    // The ball comes at the panel's top right corner the first time, then where it was left on that display.
    [Fact]
    public void TheBallComesWhereItWasLeftOnThePanelsDisplay()
    {
        WindowRect work = Primary.WorkArea;
        var panel = new WindowRect(work.X + 100, work.Y + 50, 600, 500);
        Assert.Equal(new WindowRect(work.X + 640, work.Y + 50, 60, 60), OverlayLayoutPolicy.BallBounds([], [Primary], panel, 60, 60));

        var left = new WindowRect(work.X + 30, work.Y + 400, 60, 60);
        List<OverlayPlacement> places = OverlayLayoutPolicy.Remember([], left, Primary, 0);
        WindowRect back = OverlayLayoutPolicy.BallBounds(places, [Primary], panel, 60, 60);
        Assert.InRange(back.X, left.X - 1, left.X + 1);
        Assert.InRange(back.Y, left.Y - 1, left.Y + 1);

        // A place that is no longer on the display, and a ball that would hang over its edge, are moved in.
        OverlayPlacement[] far = [new() { Display = Primary.Key, Left = 99999, Top = -500 }];
        WindowRect inside = OverlayLayoutPolicy.BallBounds(far, [Primary], panel, 60, 60);
        Assert.Equal((work.X + work.Width - 60, work.Y), (inside.X, inside.Y));
        var hanging = new WindowRect(work.X - 20, work.Y + 10, 60, 60);
        Assert.Equal(hanging with { X = work.X }, OverlayLayoutPolicy.BallBounds([], [Primary], hanging, 60, 60));
    }

    // OV-09: the row keeps the character, the steps and the way back at every width; the rest comes as there is room.
    [Theory]
    [InlineData(300, false, 0)]
    [InlineData(339, false, 0)]
    [InlineData(340, false, 1)]
    [InlineData(380, false, 2)]
    [InlineData(404, false, 2)] // the default width without its frame
    [InlineData(420, false, 3)]
    [InlineData(459, false, 3)]
    [InlineData(460, false, 4)]
    [InlineData(900, false, 4)]
    [InlineData(420, true, 2)] // a failure's icon takes the room of one
    [InlineData(300, true, 0)]
    [InlineData(0, false, 0)]  // before the first layout
    public void TheToolbarKeepsTheButtonsThatFit(double width, bool status, int expected)
        => Assert.Equal(expected, OverlayLayoutPolicy.ToolbarExtras(width, status));

    // A toolbar left at the bottom of the display opens there again, although the whole panel would not fit there.
    [Fact]
    public void AToolbarAtTheBottomOpensThereAgain()
    {
        double bottom = Primary.WorkArea.Height / Primary.Scale - OverlayLayoutPolicy.ToolbarHeight;
        OverlayPlacement[] saved = [new() { Display = Primary.Key, Left = 40, Top = bottom, Width = 420, MaxHeight = 700 }];
        var (row, maxHeight, _) = OverlayLayoutPolicy.Restore(saved, [Primary], Primary, OverlayLayoutPolicy.ToolbarHeight);
        Assert.Equal(Primary.WorkArea.Y + (int)Math.Round(bottom * Primary.Scale), row.Y);
        Assert.Equal((int)Math.Round(OverlayLayoutPolicy.ToolbarHeight * Primary.Scale), row.Height);
        Assert.Equal(700, maxHeight);
        Assert.True(OverlayLayoutPolicy.Restore(saved, [Primary], Primary).Bounds.Y < row.Y);
    }

    [Theory]
    [InlineData(400, 860, 1.5, 2100, 0, 600)]   // follows the content
    [InlineData(1200, 860, 1.5, 2100, 0, 1290)] // up to what the user allowed
    [InlineData(50, 860, 1.5, 2100, 0, 180)]    // at least the minimum
    [InlineData(400, 860, 1.5, 2100, 12, 612)]  // plus the window frame
    [InlineData(1200, 2000, 1.0, 900, 0, 860)]  // never past the work area (less the margins)
    public void TheHeightFollowsTheContent(double content, double max, double scale, int workArea, int frame, int expected)
        => Assert.Equal(expected, OverlayLayoutPolicy.FitHeight(content, max, scale, workArea, frame));
    [Theory]
    [InlineData(3210, 0, 630, 870, 2970)]   // on the right half: keeps its right edge
    [InlineData(20, 0, 630, 870, 20)]       // on the left half: keeps its left edge
    [InlineData(1500, 0, 300, 870, 1500)]   // left half by its middle
    [InlineData(1800, 0, 300, 870, 1230)]   // right half by its middle
    public void WideningForPicturesGrowsTowardTheMiddle(int x, int y, int width, int minimum, int expectedX)
    {
        WindowRect area = new(0, 0, 3840, 2100);
        WindowRect widened = OverlayLayoutPolicy.Widen(new WindowRect(x, y, width, 900), minimum, area);
        Assert.Equal(new WindowRect(expectedX, y, minimum, 900), widened);
    }

    [Fact]
    public void WideningStaysInsideTheWorkArea()
    {
        WindowRect area = new(100, 0, 1000, 800);
        // Already wide enough: unchanged.
        Assert.Equal(new WindowRect(200, 10, 900, 600), OverlayLayoutPolicy.Widen(new WindowRect(200, 10, 900, 600), 870, area));
        // Never wider than the work area, and moved in rather than left hanging off it.
        Assert.Equal(new WindowRect(100, 10, 1000, 600), OverlayLayoutPolicy.Widen(new WindowRect(500, 10, 400, 600), 1500, area));
        Assert.Equal(new WindowRect(150, 10, 870, 600), OverlayLayoutPolicy.Widen(new WindowRect(150, 10, 300, 600), 870, area));
        Assert.Equal(new WindowRect(230, 10, 870, 600), OverlayLayoutPolicy.Widen(new WindowRect(800, 10, 300, 600), 870, area));
    }

    // OV-11: a secondary display left of the primary one, at negative coordinates and another scale.
    private static readonly OverlayDisplay Left = new(@"\\.\DISPLAY3|2560x1440", new WindowRect(-2560, 0, 2560, 1400), 1.25);

    [Fact]
    public void WithItsDisplayUnplugged_ItOpensOnTheGamesDisplay()
    {
        List<OverlayPlacement> saved = OverlayLayoutPolicy.Remember([], new WindowRect(-2400, 40, 600, 900), Left, 700);
        var game = new WindowRect(3840 + 100, 100, 1600, 900);
        OverlayDisplay fallback = OverlayLayoutPolicy.FallbackDisplay([Primary, Second], game, Primary);

        var (bounds, _, display) = OverlayLayoutPolicy.Restore(saved, [Primary, Second], fallback);

        Assert.Equal(Second, display);
        Assert.True(bounds.X >= Second.WorkArea.X && bounds.X + bounds.Width <= Second.WorkArea.X + Second.WorkArea.Width, bounds.ToString());
        Assert.True(bounds.Y >= 0 && bounds.Y + bounds.Height <= Second.WorkArea.Height, bounds.ToString());
    }

    [Fact]
    public void WithoutAGameWindow_TheFallbackIsThePrimaryDisplay()
    {
        Assert.Equal(Primary, OverlayLayoutPolicy.FallbackDisplay([Primary, Second], null, Primary));
        Assert.Equal(Primary, OverlayLayoutPolicy.FallbackDisplay([Primary, Second], new WindowRect(0, 0, 0, 0), Primary));
    }

    [Fact]
    public void WhenItsDisplayIsUnpluggedWhileOpen_ItMovesBackWhereTheTitleBarCanBeReached()
    {
        // Saved on the left display and also once on the second one; the left one goes away.
        var onLeft = new WindowRect(-2400, 40, 750, 1100);
        List<OverlayPlacement> saved = OverlayLayoutPolicy.Remember(
            OverlayLayoutPolicy.Remember([], new WindowRect(3840 + 200, 60, 500, 700), Second, 700), onLeft, Left, 880);

        WindowRect? moved = OverlayLayoutPolicy.KeepReachable(onLeft, [Primary, Second], saved, Primary);

        Assert.NotNull(moved);
        Assert.Equal(new WindowRect(3840 + 200, 60, 500, 700), moved);
    }

    [Fact]
    public void WhenNoSavedDisplayIsLeft_ItGoesToTheFallbackDisplay()
    {
        WindowRect? moved = OverlayLayoutPolicy.KeepReachable(new WindowRect(-2400, 40, 750, 1100), [Primary], [], Primary);

        Assert.Equal(OverlayLayoutPolicy.Restore([], [Primary], Primary).Bounds, moved);
    }

    [Fact]
    public void APanelHalfOffItsShrunkenWorkArea_IsMovedInKeepingItsSize()
    {
        // The taskbar grew: the panel now hangs over the bottom of the work area.
        var shrunk = Second with { WorkArea = new WindowRect(3840, 0, 1920, 900) };
        var window = new WindowRect(3840 + 1500, 400, 400, 600);

        WindowRect? moved = OverlayLayoutPolicy.KeepReachable(window, [Primary, shrunk], [], Primary);

        Assert.Equal(new WindowRect(3840 + 1500, 300, 400, 600), moved);
    }

    [Fact]
    public void APanelInsideAWorkArea_StaysWhereTheUserPutIt()
    {
        Assert.Null(OverlayLayoutPolicy.KeepReachable(new WindowRect(-2000, 100, 600, 800), [Primary, Left], [], Primary));
        Assert.Null(OverlayLayoutPolicy.KeepReachable(new WindowRect(3840 + 10, 10, 500, 500), [Primary, Second], [], Primary));
    }
}
