using System.Diagnostics;
using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// What the user reads and clicks stays clear: scroll bars have their own room beside buttons, and a new list in the
// Online page does not begin with an empty one.
public sealed class ScrollRoomTests
{
    // WinUI's scroll bar once it is pointed at.
    private const double Bar = 12;

    private static void ManyMods(AppSession app)
    {
        string character = Path.Combine(app.TestData, "ModRepository", "TestCharacter");
        for (int index = 1; index <= 40; index++)
        {
            string mod = Directory.CreateDirectory(Path.Combine(character, $"Scroll Mod {index:00}")).FullName;
            File.WriteAllText(Path.Combine(mod, "mod.ini"), "[Constants]\nglobal $x = 0\n");
        }
    }

    private static void SavePicture(Bitmap picture, string name)
    {
        string folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots")).FullName;
        picture.Save(Path.Combine(folder, name + ".png"));
    }

    private static void AssertClear(AppSession app, AutomationElement scroller, AutomationElement content, string what)
    {
        Assert.True(scroller.Patterns.Scroll.Pattern.VerticallyScrollable.Value, what + ": the list has to scroll for this test");
        double scale = GetDpiForWindow(app.MainWindow.Properties.NativeWindowHandle.Value) / 96.0;
        Rectangle area = scroller.BoundingRectangle, box = content.BoundingRectangle;
        Assert.True(box.Right <= area.Right - Bar * scale + 1, $"{what}: ends at {box.Right}, the scroll bar begins at {area.Right - Bar * scale}");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "mouse_event")]
    private static extern void SendMouse(uint flags, int x, int y, uint data, nuint extra);

    // Slides onto the point as a hand does. WinUI shows no scroll bar for a cursor that is only placed there.
    private static void Hover(Point point)
    {
        const uint Move = 1;
        const int Steps = 20;
        Mouse.MoveTo(new Point(point.X - Steps, point.Y));
        for (int step = 0; step < Steps; step++)
        {
            SendMouse(Move, 1, 0, 0, 0);
            Thread.Sleep(30);
        }
    }

    private static (AppSession App, Window Overlay) OpenOverlay(string style)
    {
        AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            ManyMods(session);
            shell["OverlayPage"] = "mods";
            shell["ThemePreference"] = "light";
            shell["ShortcutOverlayStyle"] = style;
        });
        try
        {
            app.Start();
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
            Window? overlay = null;
            OnlineTests.WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)))
                ?.FindFirstDescendant(cf => cf.ByAutomationId("OverlayModFavorite")) is not null, "the overlay's Mods");
            Thread.Sleep(1500);
            return (app, overlay!);
        }
        catch
        {
            app.Dispose();
            throw;
        }
    }

    [Theory]
    [InlineData("industrial")]
    [InlineData("heavy")]
    public void Overlay_ScrollBarIsBesideTheStars(string style)
    {
        (AppSession app, Window overlay) = OpenOverlay(style);
        using AppSession session = app;
        AutomationElement scroller = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModsScroll"), "the Mods page");
        AutomationElement star = overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModFavorite")).First(item => !item.IsOffscreen);
        Hover(new Point(scroller.BoundingRectangle.Right - 3, star.BoundingRectangle.Bottom + 60));
        Thread.Sleep(1200);
        using (Bitmap bar = Capture.Rectangle(overlay.BoundingRectangle).Bitmap) SavePicture(bar, "overlay-scroll-" + style);
        AssertClear(app, scroller, star, "the overlay's stars");
        app.AssertNoErrors();
    }

    [Fact]
    public void Repository_ScrollBarsAreBesideTheRows()
    {
        using AppSession app = AppSession.Configured((shell, session) => { ManyMods(session); shell["CurrentPrimarySection"] = "repository"; }).Start();
        app.Resize(1400, 800);
        AutomationElement list = app.Find("SecondLevelListView");
        AutomationElement row = AppSession.FindIn(list, cf => cf.ByControlType(ControlType.ListItem), "a Mod");
        Hover(new Point(list.BoundingRectangle.Right - 4, list.BoundingRectangle.Top + 80));
        Thread.Sleep(1200);
        app.Capture("repository-scroll");
        AssertClear(app, list, row, "the Mod list");
        app.AssertNoErrors();
    }

    // The controls' own animations took the old rows away about a second before they showed the new ones.
    [Fact]
    public void Online_ANewCategoryDoesNotLeaveTheListEmpty()
    {
        using AppSession app = OnlineTests.StartOnline();
        app.Resize(1400, 900);
        OnlineTests.Visible(app, "Sample Mod 01");
        AutomationElement Category(string name) => AppSession.FindIn(app.FindByName(app.Text("OnlineCategories.SubBarName")), cf => cf.ByName(name), name);
        // Once each, so that the pictures and lists are there and only the switch itself is measured.
        AppSession.Invoke(Category("Weapons"));
        OnlineTests.Visible(app, "Sample Blade");
        AppSession.Invoke(Category("Characters"));
        OnlineTests.Visible(app, "Sample Mod 01");
        Thread.Sleep(2500);

        Rectangle list = app.Find("OnlineVirtualizedListView").BoundingRectangle;
        // Below the filter chips, which come with the category and push the rows down.
        var rows = new Rectangle(list.Left + 20, list.Top + 90, list.Width / 2, 320);
        AutomationElement weapons = Category("Weapons");
        double empty = 0, last = 0;
        var frames = new List<string>();
        var watch = Stopwatch.StartNew();
        // Beside the pictures: the call returns only after the app has dealt with it, which hid the first half second.
        Task invoke = Task.Run(() => AppSession.Invoke(weapons));
        while (watch.ElapsedMilliseconds < 2500)
        {
            using Bitmap picture = Capture.Rectangle(rows).Bitmap;
            double now = watch.ElapsedMilliseconds;
            bool nothing = IsEmpty(picture);
            if (nothing) empty += now - last;
            frames.Add($"{now:0} {(nothing ? "empty" : "rows")}");
            if (frames.Count % 6 == 1 && now < 1800) SavePicture(picture, $"online-switch-{now:0000}");
            last = now;
        }
        invoke.Wait(5000);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots")).FullName, "online-empty.txt"), $"{empty:0} ms\n" + string.Join("\n", frames));
        Assert.True(empty < 500, $"The list was empty for {empty:0} ms");
        OnlineTests.AssertNoErrorsBesidesSampleMode(app);
    }

    private static bool IsEmpty(Bitmap picture)
    {
        int low = 765, high = 0;
        for (int x = 0; x < picture.Width; x += 3)
        {
            for (int y = 0; y < picture.Height; y += 3)
            {
                Color color = picture.GetPixel(x, y);
                int sum = color.R + color.G + color.B;
                (low, high) = (Math.Min(low, sum), Math.Max(high, sum));
            }
        }
        return high - low < 90;
    }
}
