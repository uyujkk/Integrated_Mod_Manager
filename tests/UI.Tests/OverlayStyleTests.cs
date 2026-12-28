using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-38: a style chosen on the Shortcuts page is saved and changes the open overlay at once, which stays as it is: open or a ball.
public sealed class OverlayStyleTests
{
    private static void WaitUntil(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 15000) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    private static Window? Overlay(AppSession app) => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal));

    private static bool Has(AppSession app, string id) => Overlay(app)?.FindFirstDescendant(cf => cf.ByAutomationId(id)) is not null;

    // The industrial style's yellow line runs along the panel's top edge, above the title.
    private static bool HasYellowLine(AppSession app)
    {
        Rectangle title = AppSession.FindIn(Overlay(app)!, cf => cf.ByAutomationId("OverlayTitleText"), "the title").BoundingRectangle, box = Overlay(app)!.BoundingRectangle;
        using Bitmap screen = Capture.Screen().Bitmap;
        return Enumerable.Range(box.Top, title.Bottom - box.Top).Select(y => screen.GetPixel(title.Left + 4, y)).Any(color => color.R > 180 && color.G > 150 && color.B < 110);
    }

    // A cut or round corner shows what was there before the overlay, from the window's very first line on.
    private static void AssertCornersAreOpen(AppSession app, Bitmap before, string style, bool left)
    {
        nint window = Overlay(app)!.Properties.NativeWindowHandle.Value;
        var corner = new Point(0, 0);
        Assert.True(GetClientRect(window, out Rectangle size) && ClientToScreen(window, ref corner), "the overlay's content");
        using Bitmap now = Capture.Screen().Bitmap;
        // GetClientRect gives right and bottom, which from 0, 0 are the width and height.
        foreach (int x in left ? new[] { corner.X, corner.X + size.Width - 1 } : [corner.X + size.Width - 1])
        {
            Color seen = now.GetPixel(x, corner.Y), behind = before.GetPixel(x, corner.Y);
            Assert.True(seen == behind || style == "glass" && InShadow(seen, behind), $"{style}: {seen} instead of {behind} at {x}, {corner.Y}");
        }
    }

    // Windows rounds the glass and lays its own faint shadow around it: a little darker than before, never lighter.
    private static bool InShadow(Color seen, Color behind)
        => new[] { behind.R - seen.R, behind.G - seen.G, behind.B - seen.B }.All(darker => darker is >= 0 and <= 10);

    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rectangle box);

    // The window's frame beside and below the ball shows what is behind it, as the places a little further out do.
    private static void AssertNothingAroundTheBall(AppSession app)
    {
        Thread.Sleep(1200);
        Rectangle ball = AppSession.FindIn(Overlay(app)!, cf => cf.ByAutomationId("OverlayBall"), "the ball").BoundingRectangle;
        int x = ball.Left + ball.Width / 2, y = ball.Top + ball.Height / 2;
        using Bitmap screen = Capture.Screen().Bitmap;
        foreach ((Point near, Point far) in new[] { (new Point(ball.Left - 2, y), new Point(ball.Left - 14, y)), (new Point(ball.Right + 2, y), new Point(ball.Right + 14, y)),
            (new Point(x, ball.Bottom + 2), new Point(x, ball.Bottom + 14)) })
        {
            Color seen = screen.GetPixel(near.X, near.Y), behind = screen.GetPixel(far.X, far.Y);
            Assert.True(Math.Abs(seen.R - behind.R) + Math.Abs(seen.G - behind.G) + Math.Abs(seen.B - behind.B) < 45, $"{seen} at {near} beside the ball at {ball}, {behind} further out");
        }
    }

    [Fact]
    public void ChoosingAStyle_ChangesTheOpenOverlay_AndIsSaved()
    {
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        app.Expand("ShortcutsOverlayLookExpander");
        ComboBox Picker() => app.Find("ShortcutOverlayStylePicker").AsComboBox();
        Assert.Equal(app.Text("OverlayStyle.Industrial"), Picker().SelectedItem?.Name);

        using Bitmap before = Capture.Screen().Bitmap;
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        WaitUntil(() => Has(app, "OverlayTitleText"), "the overlay");
        Thread.Sleep(1200);
        Rectangle place = Overlay(app)!.BoundingRectangle;
        Assert.True(HasYellowLine(app), "the default style's yellow line");
        AssertCornersAreOpen(app, before, "industrial", left: false);

        Picker().Select(app.Text("OverlayStyle.Glass"));
        app.WaitForSaved(saved => (string?)saved["ShortcutOverlayStyle"] == "glass", "The style should be saved");
        WaitUntil(() => Has(app, "OverlayTitleText"), "the overlay in the next style");
        Thread.Sleep(1200);
        Assert.False(HasYellowLine(app), "another style has no yellow line");
        AssertCornersAreOpen(app, before, "glass", left: true);
        Rectangle after = Overlay(app)!.BoundingRectangle;
        Assert.InRange(after.X, place.X - 4, place.X + 4);
        Assert.InRange(after.Width, place.Width - 4, place.Width + 4);

        // As a ball it stays one, and opens as before.
        AppSession.Invoke(AppSession.FindIn(Overlay(app)!, cf => cf.ByAutomationId("OverlayBallButton"), "the ball button"));
        WaitUntil(() => Has(app, "OverlayBall"), "the ball");
        AssertNothingAroundTheBall(app);
        Picker().Select(app.Text("OverlayStyle.Refined"));
        app.WaitForSaved(saved => (string?)saved["ShortcutOverlayStyle"] == "refined", "The style should be saved");
        WaitUntil(() => Has(app, "OverlayBall") && !Has(app, "OverlayModPicker"), "the ball in the next style");
        AssertNothingAroundTheBall(app);
        AppSession.Invoke(AppSession.FindIn(Overlay(app)!, cf => cf.ByAutomationId("OverlayBall"), "the ball"));
        WaitUntil(() => Has(app, "OverlayCloseButton") && !Has(app, "OverlayBall"), "the panel again");
        Thread.Sleep(1200);
        AssertCornersAreOpen(app, before, "refined", left: true);

        Picker().Select(app.Text("OverlayStyle.Heavy"));
        app.WaitForSaved(saved => (string?)saved["ShortcutOverlayStyle"] == "heavy", "The style should be saved");
        WaitUntil(() => Has(app, "OverlayCloseButton") && !Has(app, "OverlayBall"), "the panel in the last style");
        Thread.Sleep(1200);
        Assert.False(HasYellowLine(app), "only the industrial style has a yellow line");
        AppSession.Invoke(AppSession.FindIn(Overlay(app)!, cf => cf.ByAutomationId("OverlayBallButton"), "the ball button"));
        WaitUntil(() => Has(app, "OverlayBall"), "the ball in the last style");
        AssertNothingAroundTheBall(app);
        app.AssertNoErrors();
    }
}
