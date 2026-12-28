using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-37: the wheel while its hotkey is held in the game window. Letting go uses what is marked, once; letting go in the middle,
// without a move, on an empty wheel, after Esc or with another window in front changes nothing.
public sealed class OverlayWheelTests
{
    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size; public uint Flags; public nint Cursor; public int X, Y; }
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint parameter, out Edges area, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? className, string title);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "mouse_event")] private static extern void MoveMouse(uint kind, int x, int y, uint data, nuint extra);

    // Ctrl+Alt+Shift+F6 opens it; only F6 stays down.
    private const VirtualKeyShort Key = VirtualKeyShort.F6;

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 15)
    {
        // One wheel closes when the next one opens: what is read just then may be gone, and is read again,
        // as is a file the app is just replacing. A busy computer may take too long to answer once.
        bool Holds()
        {
            try { return condition(); }
            catch (Exception ex) when (ex is FlaUI.Core.Exceptions.PropertyNotSupportedException or COMException or IOException or TimeoutException) { return false; }
        }
        var watch = Stopwatch.StartNew();
        while (!Holds())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(50);
        }
    }

    private static uint CursorFlags()
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        return GetCursorInfo(ref info) ? info.Flags : 99;
    }

    private static string[] Loaded(AppSession app) => [.. Directory.GetDirectories(Path.Combine(app.TestData, "Loader", "Mods")).Select(path => Path.GetFileName(path)!).Order()];

    // By its title: UI Automation does not list a window without a border among the app's windows.
    private static AutomationElement? Wheel(AppSession app)
        => FindWindowW(null, app.Text("Wheel.Title") + " · IMM") is not 0 and var window ? app.MainWindow.Automation.FromHandle(window) : null;

    private static string? Text(AutomationElement? wheel, string id) => wheel?.FindFirstDescendant(cf => cf.ByAutomationId(id))?.Name;

    private static string State(AppSession app) => $"loaded {string.Join(",", Loaded(app))}; wheel {Wheel(app)?.BoundingRectangle} '{Text(Wheel(app), "OverlayWheelChoice")}'; "
        + $"mouse {Mouse.Position}, cursor {CursorFlags()}; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";

    private static AppSession Start(params string[] starred) => Start(_ => { }, starred);

    private static AppSession Start(Action<AppSession> prepare, params string[] starred) => AppSession.Configured((shell, session) =>
    {
        Configure(shell, session, starred);
        prepare(session);
    }).Start();

    private static void Configure(JsonObject shell, AppSession session, string[] starred)
    {
        shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
        foreach (string folder in Directory.GetDirectories(Path.Combine(session.TestData, "Loader", "Mods"))) Directory.Delete(folder, recursive: true);
        shell["OverlayActionHotkeys"] = new JsonArray(new JsonObject { ["Action"] = 10, ["Modifiers"] = 7, ["Key"] = 0x75 });
        shell["OverlayFavoriteMods"] = new JsonArray([.. starred.Select(mod => (JsonNode)new JsonObject { ["RepositoryId"] = "ui-repository", ["RelativePath"] = @"TestCharacter\" + mod })]);
    }

    // Chooses the test's window on the overlay, shows TestModA there, closes the overlay and brings the window to the front.
    // Armed, the manager may send keys to it.
    private static void ToTheGame(AppSession app, bool armed = false)
    {
        Window? Overlay() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        WaitUntil(() => Overlay() is not null, "the overlay", () => State(app));
        Thread.Sleep(1200);
        Window overlay = Overlay()!;
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRefreshTargetsButton"), "refresh windows"));
        ComboBox picker = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTargetPicker"), "target picker").AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        if (armed)
        {
            AutomationElement send = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySendSwitch"), "the send switch");
            if (send.Patterns.Toggle.Pattern.ToggleState.Value != FlaUI.Core.Definitions.ToggleState.On) send.Patterns.Toggle.Pattern.Toggle();
            Thread.Sleep(300);
        }
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("TestModA")), "TestModA"));
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayCloseButton"), "close"));
        BackToTheGame(app);
    }

    private static void BackToTheGame(AppSession app)
    {
        TestTargetWindow.BringToFront(500, 400);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front", () => State(app));
        Thread.Sleep(700);
    }

    private static AutomationElement Hold(AppSession app)
    {
        VirtualKeyShort[] modifiers = [VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT];
        foreach (VirtualKeyShort key in modifiers) Keyboard.Press(key);
        Keyboard.Press(Key);
        Thread.Sleep(50);
        foreach (VirtualKeyShort key in modifiers.Reverse()) Keyboard.Release(key);
        WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") is not null, "the wheel", () => State(app));
        return Wheel(app)!;
    }

    private static void LetGo(AppSession app)
    {
        Keyboard.Release(Key);
        WaitUntil(() => Wheel(app) is null, "the wheel is gone", () => State(app));
    }

    // From the wheel's middle, in parts of its size.
    private static void PointAt(AutomationElement wheel, double x, double y)
    {
        Rectangle box = wheel.BoundingRectangle;
        Mouse.Position = new Point((int)(box.X + box.Width * (.5 + x)), (int)(box.Y + box.Height * (.5 + y)));
        Thread.Sleep(200);
    }

    [Fact]
    public void TheWheel_UsesWhatIsMarkedWhenTheKeyIsLetGo_AndNothingWhenCancelled()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = Start("TestModA", "TestModB");
        string Now() => State(app);
        ToTheGame(app);
        try
        {
            void Nothing(string when)
            {
                Thread.Sleep(1200);
                Assert.True(Loaded(app).Length == 0, when + " — " + Now());
            }

            // TestModA at the top, TestModB below it; the game keeps the keyboard, and is seen around the circle.
            Mouse.Position = new Point(700, 520);
            Thread.Sleep(300);
            using Bitmap before = Capture.Screen().Bitmap;
            AutomationElement wheel = Hold(app);
            Rectangle place = wheel.BoundingRectangle;
            using (Bitmap shown = Capture.Screen().Bitmap)
            {
                // The outermost pixels too: a window frame would be there.
                foreach (int inset in new[] { 0, 1, 2, 6 })
                {
                    foreach (Point corner in new Point[] { new(place.Left + inset, place.Top + inset), new(place.Right - 1 - inset, place.Top + inset), new(place.Left + inset, place.Bottom - 1 - inset), new(place.Right - 1 - inset, place.Bottom - 1 - inset) })
                        Assert.Equal(before.GetPixel(corner.X, corner.Y), shown.GetPixel(corner.X, corner.Y));
                }
            }
            Assert.Equal(["TestModA", "TestModB"], wheel.FindAllDescendants(cf => cf.ByAutomationId("OverlayWheelEntry")).Select(entry => entry.Name));
            Assert.Equal(app.Text("Wheel.Cancel"), Text(wheel, "OverlayWheelChoice"));
            Assert.True(TestTargetWindow.IsInFront, Now());
            LetGo(app);
            Nothing("let go without a move");

            // To an entry and back to the middle.
            wheel = Hold(app);
            PointAt(wheel, 0, .35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModB", "TestModB marked", Now);
            Assert.Empty(Loaded(app));
            PointAt(wheel, 0, .02);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == app.Text("Wheel.Cancel"), "nothing marked in the middle", Now);
            LetGo(app);
            Nothing("let go in the middle");

            // Esc, although the key is still held.
            wheel = Hold(app);
            PointAt(wheel, 0, .35);
            Keyboard.Press(VirtualKeyShort.ESCAPE);
            WaitUntil(() => Wheel(app) is null, "gone after Esc", Now);
            Keyboard.Release(VirtualKeyShort.ESCAPE);
            Keyboard.Release(Key);
            Nothing("cancelled with Esc");
            Assert.True(TestTargetWindow.IsInFront, Now());

            // Another window comes forward.
            wheel = Hold(app);
            PointAt(wheel, 0, .35);
            app.MainWindow.SetForeground();
            WaitUntil(() => Wheel(app) is null, "gone with another window in front", Now);
            Keyboard.Release(Key);
            Nothing("cancelled by another window");
            BackToTheGame(app);

            // Used once, and the overlay stays closed; the other one replaces it, and the one in use says so.
            Mouse.Position = new Point(700, 520);
            wheel = Hold(app);
            PointAt(wheel, 0, .35);
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]), "TestModB switched to", Now);
            Thread.Sleep(1000);
            Mouse.Position = new Point(700, 520);
            wheel = Hold(app);
            PointAt(wheel, 0, .35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelNote") == app.Text("Wheel.Current"), "TestModB is in use", Now);
            PointAt(wheel, 0, -.35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModA", "TestModA marked", Now);
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModA"]), "TestModA switched to", Now);
            Thread.Sleep(800);
            Assert.True(app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)) is null or { IsOffscreen: true }, "the overlay stayed closed — " + Now());

            // Esc was taken only while the wheel was open, and the overlay's own hotkey is still there.
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
            WaitUntil(() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)) is { IsOffscreen: false }, "the overlay's own hotkey", Now);
            app.AssertNoErrors();
        }
        finally { Keyboard.Release(Key); }
    }

    // Seen in a real game: in two of the three styles the wheel did not come up at all with Windows' animations on.
    [Theory]
    [InlineData("industrial", false)]
    [InlineData("glass", false)]
    [InlineData("refined", false)]
    [InlineData("heavy", false)]
    [InlineData("industrial", true)]
    public void TheWheel_ComesUpInEveryStyle_AndMarksAnEntry(string style, bool reduceMotion)
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            Configure(shell, session, ["TestModA", "TestModB"]);
            shell["ShortcutOverlayStyle"] = style;
            shell["ThemePreference"] = "dark";
            shell["ReduceMotion"] = reduceMotion;
        }).Start();
        ToTheGame(app);
        try
        {
            // Over the light test window. Its texts can be read even while nothing of it is seen, so its picture counts.
            Mouse.Position = new Point(680, 530);
            Thread.Sleep(300);
            using CaptureImage without = Capture.Rectangle(new Rectangle(630, 480, 100, 100));
            AutomationElement wheel = Hold(app);
            Thread.Sleep(reduceMotion ? 100 : 500);
            using CaptureImage shown = Capture.Rectangle(new Rectangle(630, 480, 100, 100));
            int changed = Enumerable.Range(0, 400).Count(at => Math.Abs(without.Bitmap.GetPixel(at % 20 * 5, at / 20 * 5).GetBrightness() - shown.Bitmap.GetPixel(at % 20 * 5, at / 20 * 5).GetBrightness()) > .1);
            Assert.True(changed > 300, $"the wheel is seen: {changed} of 400 points changed");
            PointAt(wheel, 0, .35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModB", "TestModB marked", () => State(app));
            PointAt(wheel, 0, .02);
            LetGo(app);
            app.AssertNoErrors();
        }
        finally { Keyboard.Release(Key); }
    }

    // Seen in a real game: another character's Mod uses the same key, and the wheel asked every time. That changes nobody's
    // look, so it is only said with the result; the same game resource still asks first.
    [Fact]
    public void TheWheel_SwitchesAtOnce_WhenOnlyShortcutsAreShared()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = Start(session =>
        {
            string other = Path.Combine(session.TestData, "Loader", "Mods", "Other");
            Directory.CreateDirectory(other);
            // TestModB's key, and the resource TestModA overrides.
            File.WriteAllText(Path.Combine(other, "other.ini"), "[KeyOther]\nkey = s\ntype = cycle\n$other = 0,1\n[TextureOverrideOther]\nhash = 1234abcd\n");
            File.WriteAllText(Path.Combine(session.TestData, "ModRepository", "TestCharacter", "TestModA", "mod.ini"), "[TextureOverrideA]\nhash = 1234abcd\n");
        }, "TestModA", "TestModB");
        string Now() => State(app);
        Window? Overlay() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal));
        string[] Lines() => Overlay()?.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Select(line => line.Name).ToArray() ?? [];
        ToTheGame(app);
        try
        {
            Mouse.Position = new Point(700, 520);
            AutomationElement wheel = Hold(app);
            PointAt(wheel, 0, .35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModB", "TestModB marked", Now);
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["Other", "TestModB"]), "TestModB switched to", () => string.Join(" / ", Lines()) + "; " + Now());
            Thread.Sleep(1000);
            Assert.True(Overlay() is null or { IsOffscreen: true }, "the overlay stayed closed — " + Now());

            Mouse.Position = new Point(700, 520);
            wheel = Hold(app);
            PointAt(wheel, 0, -.35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModA", "TestModA marked", Now);
            LetGo(app);
            WaitUntil(() => Lines().Contains(app.Text("IniConflicts.OverrideTheSameGameResourcesWhen")), "the overlay asks", () => string.Join(" / ", Lines()) + "; " + Now());
            Assert.Equal(["Other", "TestModB"], Loaded(app));
            app.AssertNoErrors();
        }
        finally { Keyboard.Release(Key); }
    }

    // The game hides the pointer: the wheel is in its middle, and the mouse's own moves choose.
    [Fact]
    public void TheWheel_FollowsTheMousesMoves_WhenTheGameHidesThePointer()
    {
        using var target = TestTargetWindow.Start(hidePointer: true);
        using AppSession app = Start("TestModA", "TestModB");
        ToTheGame(app);
        try
        {
            Mouse.Position = new Point(560, 580);
            // Windows says that it is hidden only once the mouse itself moved.
            MoveMouse(1, 3, 3, 0, 0);
            WaitUntil(() => CursorFlags() == 0, "the pointer is hidden", () => State(app));
            AutomationElement wheel = Hold(app);
            Rectangle box = wheel.BoundingRectangle, game = TestTargetWindow.Bounds;
            int middle = game.X + game.Width / 2;
            Assert.InRange(box.X + box.Width / 2, middle - 20, middle + 20);
            void Move(int y)
            {
                for (int step = 0; step < 10; step++)
                {
                    MoveMouse(1, 0, y / 10, 0, 0);
                    Thread.Sleep(20);
                }
            }
            Move(-600);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModA", "TestModA marked", () => State(app));
            // However far it went, the way to the other side is as long as the wheel.
            Move(400);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModB", "TestModB marked", () => State(app));
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]), "TestModB switched to", () => State(app));
            app.AssertNoErrors();
        }
        finally { Keyboard.Release(Key); }
    }

    // Staying on a Mod opens its presets. Letting go there at once is still the Mod alone; a preset switches to the Mod, writes
    // its values and reloads the game once for both. The middle goes back, and nothing is sent while switching is off.
    [Fact]
    public void TheWheel_OpensAModsPresets_AndUsesModAndPresetWithOneReload()
    {
        string keys = Path.Combine(Path.GetTempPath(), "imm-ui-keys-" + Guid.NewGuid().ToString("N") + ".txt");
        using var target = TestTargetWindow.Start(keys);
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            foreach (JsonNode? slot in shell["ModPersistentSlots"]!.AsArray())
                foreach (JsonNode? value in slot!["Values"]!.AsArray()) value!["Variable"] = "$" + (string?)value["Variable"];
            shell["CopyDeployments"] = new JsonArray();
            Configure(shell, session, ["TestModA", "TestModB"]);
        }).Start();
        string userIni = Path.Combine(app.TestData, "Loader", "d3dx_user.ini");
        string Hair() => File.ReadAllLines(userIni).Single(line => line.StartsWith(@"$\Mods\TestModA\mod.ini\hair = ", StringComparison.OrdinalIgnoreCase)).Split('=')[1].Trim();
        int Reloads() => TestTargetWindow.KeysIn(keys).Count(key => key == "F10");
        string Now() => State(app) + $"; hair {Hair()}, reloads {Reloads()}; entries {string.Join(",", Entries())}; note '{Text(Wheel(app), "OverlayWheelNote")}'";
        string[] Entries() => [.. Wheel(app)?.FindAllDescendants(cf => cf.ByAutomationId("OverlayWheelEntry")).Select(entry => entry.Name) ?? []];
        // The start's scan gives every Mod a slot with its own values: last on TestModA's wheel, and no preset of TestModB's.
        app.WaitForSaved(saved => saved["DefaultSlotSeeds"]?["ui-repository"]?.AsArray().Count == 2, "both Mods have their Default slot");
        string stay = app.Text("Wheel.StayForPresets").Replace("{0}", "4");
        ToTheGame(app, armed: true);
        void OpenPresets()
        {
            Mouse.Position = new Point(700, 520);
            AutomationElement wheel = Hold(app);
            Assert.Equal(2, Entries().Length);
            Assert.EndsWith("TestModA ›", Entries()[0]);
            // Marked while it is the one in use, and without an arrow: it has only its own values.
            Assert.EndsWith("TestModB", Entries()[1]);
            PointAt(wheel, 0, -.35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelNote") is { } note && note.EndsWith(stay, StringComparison.Ordinal) || Entries().Length == 4, "the note on presets", Now);
            WaitUntil(() => Entries().Length == 4, "the presets", Now);
        }
        try
        {
            // The Mod alone, by letting go as soon as its presets are there.
            string before = Hair();
            OpenPresets();
            Assert.Equal(["Battle", "Casual", "Everyday", app.Text("PersistentSlots.DefaultSlotName")], Entries());
            Assert.Equal("TestModA", Text(Wheel(app), "OverlayWheelChoice"));
            Assert.Equal(app.Text("Wheel.ModOnly"), Text(Wheel(app), "OverlayWheelNote"));
            app.Capture("Wheel-presets");
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModA"]), "TestModA switched to", Now);
            Thread.Sleep(1000);
            Assert.Equal((before, 0), (Hair(), Reloads()));

            // Back to the Mods from the middle, and to the other Mod.
            OpenPresets();
            Assert.Contains("● Everyday", Entries());
            PointAt(Wheel(app)!, 0, .02);
            WaitUntil(() => Entries().Length == 2, "back to the Mods", Now);
            PointAt(Wheel(app)!, 0, .35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModB", "TestModB marked", Now);
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]), "TestModB switched to", Now);
            Thread.Sleep(1000);

            // Mod and preset at once: "Casual" is the second of four, on the right.
            OpenPresets();
            PointAt(Wheel(app)!, .35, 0);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "Casual", "Casual marked", Now);
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModA"]) && Hair() == "0", "TestModA with Casual", Now);
            WaitUntil(() => Reloads() == 1, "one reload", Now);
            WaitUntil(() => !File.GetAttributes(userIni).HasFlag(FileAttributes.ReadOnly), "the loader's file writable again", Now, 20);
            Thread.Sleep(1000);
            Assert.Equal(1, Reloads());
            Assert.True(app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)) is null or { IsOffscreen: true }, "the overlay stayed closed — " + Now());
            app.AssertNoErrors();
        }
        finally
        {
            Keyboard.Release(Key);
            File.Delete(keys);
        }
    }

    // One side button held for the wheel, the other one for the overlay: both only in the game's window.
    [Fact]
    public void TheMousesSideButtons_HoldTheWheel_AndShowTheOverlay()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            Configure(shell, session, ["TestModA", "TestModB"]);
            shell["OverlayActionHotkeys"] = new JsonArray(new JsonObject { ["Action"] = 10, ["Modifiers"] = 0, ["Key"] = 5 },
                new JsonObject { ["Action"] = 11, ["Modifiers"] = 0, ["Key"] = 6 });
        }).Start();
        string Now() => State(app);
        bool OverlayShown() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)) is { IsOffscreen: false };
        ToTheGame(app);
        try
        {
            // Shift is held as well, as while running in a game.
            Mouse.Position = new Point(700, 520);
            Keyboard.Press(VirtualKeyShort.SHIFT);
            Mouse.Down(MouseButton.XButton1);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") is not null, "the wheel", Now);
            Keyboard.Release(VirtualKeyShort.SHIFT);
            PointAt(Wheel(app)!, 0, .35);
            WaitUntil(() => Text(Wheel(app), "OverlayWheelChoice") == "TestModB", "TestModB marked", Now);
            Mouse.Up(MouseButton.XButton1);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]), "TestModB switched to", Now);
            Thread.Sleep(1000);

            // On the game again: a click beside it would bring the window there to the front.
            Mouse.Position = new Point(700, 520);
            Assert.False(OverlayShown(), Now());
            Mouse.Click(MouseButton.XButton2);
            WaitUntil(OverlayShown, "the overlay shown", Now);
            Thread.Sleep(1200);
            Assert.True(TestTargetWindow.IsInFront, Now());
            Mouse.Click(MouseButton.XButton2);
            WaitUntil(() => !OverlayShown(), "the overlay hidden", Now);

            // Elsewhere the buttons belong to whatever is in front.
            app.MainWindow.SetForeground();
            Mouse.Position = new Point(700, 700);
            Thread.Sleep(700);
            Mouse.Click(MouseButton.XButton2);
            Mouse.Down(MouseButton.XButton1);
            Thread.Sleep(800);
            Assert.Null(Wheel(app));
            Assert.False(OverlayShown(), Now());
            Mouse.Up(MouseButton.XButton1);
            app.AssertNoErrors();
        }
        finally
        {
            Keyboard.Release(VirtualKeyShort.SHIFT);
            Mouse.Up(MouseButton.XButton1);
        }
    }

    [Fact]
    public void TheWheel_StaysOnTheScreenInEveryCorner_AndNeedsNoFavourites()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = Start();
        ToTheGame(app);
        SystemParametersInfo(0x30, 0, out Edges area, 0);
        try
        {
            foreach (Point corner in new Point[] { new(area.Left, area.Top), new(area.Right - 1, area.Top), new(area.Left, area.Bottom - 1), new(area.Right - 1, area.Bottom - 1) })
            {
                Mouse.Position = corner;
                AutomationElement wheel = Hold(app);
                Rectangle box = wheel.BoundingRectangle;
                Assert.True(box.Left >= area.Left && box.Top >= area.Top && box.Right <= area.Right && box.Bottom <= area.Bottom, $"{corner}: {State(app)}");
                Assert.InRange(box.Width * 96.0 / GetDpiForWindow(wheel.Properties.NativeWindowHandle.Value), 595, 605);
                // Nothing is starred: the character's Mods are there all the same.
                Assert.Equal(["TestModA", "TestModB"], wheel.FindAllDescendants(cf => cf.ByAutomationId("OverlayWheelEntry")).Select(entry => entry.Name));
                PointAt(wheel, 0, .02);
                LetGo(app);
                // A press right after the last one is not taken.
                Thread.Sleep(400);
            }
            Thread.Sleep(1200);
            Assert.Empty(Loaded(app));
            Mouse.Position = new Point(700, 520);
            PointAt(Hold(app), 0, .35);
            LetGo(app);
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]), "a Mod that is not starred switched to", () => State(app));
            app.AssertNoErrors();
        }
        finally { Keyboard.Release(Key); }
    }
}
