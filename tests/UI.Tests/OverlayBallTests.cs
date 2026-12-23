using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-10: the overlay put away as a ball. Dragging the ball never opens the panel, near an edge it sticks to it, and a click
// or the hotkey brings the panel back to the same place, size and page. The game keeps the keyboard all the time.
public sealed class OverlayBallTests
{
    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint parameter, out Edges area, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    private static void Hotkey() => Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));

    private static void Drag(Point from, Point to)
    {
        Mouse.MoveTo(from);
        Mouse.Down(MouseButton.Left);
        for (int step = 1; step <= 10; step++)
        {
            Mouse.Position = new Point(from.X + (to.X - from.X) * step / 10, from.Y + (to.Y - from.Y) * step / 10);
            Thread.Sleep(30);
        }
        Mouse.Up(MouseButton.Left);
        Thread.Sleep(500);
    }

    private static Point Middle(Rectangle box) => new(box.X + box.Width / 2, box.Y + box.Height / 2);

    [Fact]
    public void TheBall_IsDraggedWithoutOpening_SticksToTheEdge_AndBringsThePanelBackAsItWas()
    {
        using var game = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        Hotkey();
        Window? found = null;
        WaitUntil(() => (found = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Window overlay = found!;
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        Thread.Sleep(600);
        double scale = GetDpiForWindow(overlay.Properties.NativeWindowHandle.Value) / 96.0;
        Rectangle panel = overlay.BoundingRectangle;
        string title = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTitleText"), "the title").Name;
        string State() => $"window {overlay.BoundingRectangle}, panel {panel}, ball {Find(overlay, "OverlayBall")?.BoundingRectangle}, in front {TestTargetWindow.InFront()}";
        void GameHasTheKeyboard(string when) => Assert.True(TestTargetWindow.IsInFront, when + " — " + State());
        bool IsBall() => overlay.BoundingRectangle.Width <= 80 * scale && Find(overlay, "OverlayBall") is not null;
        bool IsPanel() => overlay.BoundingRectangle == panel && Find(overlay, "OverlayModPrevious") is not null;

        TestTargetWindow.BringToFront(500, 400);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front", State);
        AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayBallButton"), "the ball button").Click();
        WaitUntil(IsBall, "the ball", State);
        GameHasTheKeyboard("put away as a ball");
        AutomationElement ball = Find(overlay, "OverlayBall")!;
        Assert.InRange(ball.BoundingRectangle.Width, 46 * scale, 50 * scale);
        Assert.InRange(ball.BoundingRectangle.Height, 46 * scale, 50 * scale);
        Assert.NotEmpty(ball.Name);
        Assert.NotEmpty(ball.HelpText);
        Assert.Null(Find(overlay, "OverlayModPrevious"));

        // Dragged: it goes along and stays a ball.
        SystemParametersInfo(0x30, 0, out Edges area, 0);
        Point target = new(area.Left + (area.Right - area.Left) / 2, area.Top + (area.Bottom - area.Top) / 2);
        Drag(Middle(ball.BoundingRectangle), target);
        Assert.True(IsBall(), "still a ball after a drag — " + State());
        Point now = Middle(Find(overlay, "OverlayBall")!.BoundingRectangle);
        Assert.True(Math.Abs(now.X - target.X) <= 8 * scale && Math.Abs(now.Y - target.Y) <= 8 * scale, $"the ball is where it was dropped ({target}) — {State()}");
        // Near the right edge it sticks to it, and its place is saved.
        Drag(now, new Point(area.Right - (int)(38 * scale), now.Y));
        Assert.True(IsBall(), "still a ball at the edge — " + State());
        Assert.InRange(area.Right - Find(overlay, "OverlayBall")!.BoundingRectangle.Right, 0, 12 * scale);
        app.WaitForSaved(saved => saved["OverlayBallPlacements"]?[0]?["Left"]?.GetValue<double>() > 0, "The ball's place should be saved");
        Rectangle edge = overlay.BoundingRectangle;
        GameHasTheKeyboard("dragged");

        // A click: the panel where and as it was.
        Find(overlay, "OverlayBall")!.Click();
        WaitUntil(IsPanel, "the panel as it was", State);
        Assert.Equal(title, Find(overlay, "OverlayTitleText")!.Name);
        GameHasTheKeyboard("opened with a click");

        // Again: the ball comes where it was left; the hotkey brings the panel back too, and only then hides it.
        AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayBallButton"), "the ball button").Click();
        WaitUntil(IsBall, "the ball again", State);
        Assert.Equal(edge, overlay.BoundingRectangle);
        Hotkey();
        WaitUntil(IsPanel, "the panel after the hotkey", State);
        GameHasTheKeyboard("opened with the hotkey");
        Hotkey();
        WaitUntil(() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)) is null, "the overlay is hidden");
        app.AssertNoErrors();
    }
}
