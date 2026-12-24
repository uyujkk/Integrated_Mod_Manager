using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-23: hotkeys for the overlay's actions. None by default; recorded on the Shortcuts page, where a chord already taken
// by an action, the overlay or another program is refused with the reason. They act only while the chosen window is in
// front, without opening the overlay unless there is something to decide.
public sealed class OverlayHotkeyTests
{
    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    private static string[] Saved(AppSession app) => [.. (app.ReadSaved()["OverlayActionHotkeys"]?.AsArray() ?? [])
        .Select(item => $"{item!["Action"]}:{item["Modifiers"]}+{item["Key"]}").Order()];

    private static JsonObject Hotkey(int action, uint modifiers, uint key) => new() { ["Action"] = action, ["Modifiers"] = modifiers, ["Key"] = key };

    private static AppSession OpenPage(AppSession app)
    {
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        app.Resize(1500, 1000);
        var bounds = app.Find("ShortcutsScrollViewer").BoundingRectangle;
        Mouse.MoveTo(new System.Drawing.Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        app.Expand("ShortcutsActionHotkeysExpander");
        return app;
    }

    // The row's button, scrolled to: its rows exist only once open and near the screen.
    private static AutomationElement OnPage(AppSession app, string id)
    {
        for (int step = 0; step < 14; step++)
        {
            if (app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(id)) is { } found)
            {
                if (!found.IsOffscreen) return found;
                if (found.Patterns.ScrollItem.IsSupported) { found.Patterns.ScrollItem.Pattern.ScrollIntoView(); Thread.Sleep(300); return found; }
            }
            Mouse.Scroll(-2);
            Thread.Sleep(300);
        }
        throw new InvalidOperationException("Not on the page: " + id);
    }

    // Clicks the row's button and presses the keys, as a user does.
    private static void Record(AppSession app, string action, params VirtualKeyShort[] keys)
    {
        AutomationElement button = OnPage(app, "ShortcutActionHotkey" + action);
        button.Click();
        WaitUntil(() => button.Name.EndsWith(app.Text("ActionHotkeys.PressKeys"), StringComparison.Ordinal), "recording " + action, () => button.Name);
        // Held for a moment, as a finger does: keys another program has are noticed only while they are down.
        foreach (VirtualKeyShort key in keys) Keyboard.Press(key);
        Thread.Sleep(150);
        foreach (VirtualKeyShort key in keys.Reverse()) Keyboard.Release(key);
        WaitUntil(() => !button.Name.EndsWith(app.Text("ActionHotkeys.PressKeys"), StringComparison.Ordinal), "recorded " + action, () => button.Name);
        Thread.Sleep(300);
    }

    private static bool Shown(AppSession app, string text) => app.MainWindow.FindFirstDescendant(cf => cf.ByName(text)) is not null;

    [Fact]
    public void Shortcuts_RecordsActionHotkeys_AndNamesWhatHasTheKeysAlready()
    {
        using AppSession app = OpenPage(AppSession.Configured().Start());
        Assert.Null(app.ReadSaved()["OverlayActionHotkeys"]);

        Record(app, "NextMod", VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.RIGHT);
        WaitUntil(() => Saved(app).SequenceEqual(["0:3+39"]), "the first hotkey saved", () => string.Join(",", Saved(app)));
        Assert.EndsWith("Ctrl+Alt+→", OnPage(app, "ShortcutActionHotkeyNextMod").Name, StringComparison.Ordinal);

        // Taken by an action, by the overlay (which must not open meanwhile), by another program; and one not allowed.
        Record(app, "UndoLast", VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.RIGHT);
        Assert.True(Shown(app, app.Text("ActionHotkeys.UsedByAction").Replace("{0}", "Ctrl+Alt+→").Replace("{1}", app.Text("ActionHotkeys.NextMod"))), "names the action");
        Record(app, "UndoLast", VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Assert.True(Shown(app, app.Text("ActionHotkeys.UsedByOverlay").Replace("{0}", "Ctrl+Alt+F9")), "names the overlay");
        Assert.Null(app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)));
        Assert.True(RegisterHotKey(0, 77, 2 | 4, 0x77), "Ctrl+Shift+F8 taken by the test");
        try
        {
            Record(app, "UndoLast", VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.F8);
            Assert.True(Shown(app, app.Text("ActionHotkeys.UsedBySystem").Replace("{0}", "Ctrl+Shift+F8")), "says another program has it");
        }
        finally { UnregisterHotKey(0, 77); }
        Record(app, "UndoLast", VirtualKeyShort.SHIFT, VirtualKeyShort.KEY_K);
        Assert.True(Shown(app, app.Text("ActionHotkeys.NotAllowed").Replace("{0}", "Shift+K")), "says what a hotkey needs");
        Assert.Equal(["0:3+39"], Saved(app));

        // Esc keeps what was there; the row's clear button takes it away, and the overlay's own hotkey is back.
        Record(app, "NextMod", VirtualKeyShort.ESCAPE);
        Assert.EndsWith("Ctrl+Alt+→", OnPage(app, "ShortcutActionHotkeyNextMod").Name, StringComparison.Ordinal);
        AppSession.Invoke(OnPage(app, "ShortcutActionHotkeyClearNextMod"));
        WaitUntil(() => app.ReadSaved()["OverlayActionHotkeys"] is null, "no hotkey left");
        Assert.EndsWith(app.Text("ActionHotkeys.NotSet"), OnPage(app, "ShortcutActionHotkeyNextMod").Name, StringComparison.Ordinal);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        WaitUntil(() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)) is not null, "the overlay's own hotkey works again");
        app.AssertNoErrors();
    }

    [Fact]
    public void Shortcuts_RecordsAMousesSideButton_AloneOrWithAKey()
    {
        using AppSession app = OpenPage(AppSession.Configured().Start());
        void RecordButton(string action, MouseButton side, VirtualKeyShort? with = null)
        {
            AutomationElement button = OnPage(app, "ShortcutActionHotkey" + action);
            button.Click();
            WaitUntil(() => button.Name.EndsWith(app.Text("ActionHotkeys.PressKeys"), StringComparison.Ordinal), "recording " + action, () => button.Name);
            if (with is { } key) Keyboard.Press(key);
            Mouse.Click(side);
            Thread.Sleep(100);
            if (with is { } held) Keyboard.Release(held);
            WaitUntil(() => !button.Name.EndsWith(app.Text("ActionHotkeys.PressKeys"), StringComparison.Ordinal), "recorded " + action, () => button.Name);
            Thread.Sleep(300);
        }

        string back = app.Text("ActionHotkeys.MouseBack");
        RecordButton("NextMod", MouseButton.XButton1);
        WaitUntil(() => Saved(app).SequenceEqual(["0:0+5"]), "a side button alone saved", () => string.Join(",", Saved(app)));
        Assert.EndsWith(back, OnPage(app, "ShortcutActionHotkeyNextMod").Name, StringComparison.Ordinal);
        RecordButton("UndoLast", MouseButton.XButton1);
        Assert.True(Shown(app, app.Text("ActionHotkeys.UsedByAction").Replace("{0}", back).Replace("{1}", app.Text("ActionHotkeys.NextMod"))), "names the action");
        RecordButton("UndoLast", MouseButton.XButton1, VirtualKeyShort.CONTROL);
        WaitUntil(() => Saved(app).SequenceEqual(["0:0+5", "6:2+5"]), "with Ctrl it is another one", () => string.Join(",", Saved(app)));
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_HotkeysActOnlyInTheGameWindow_AndOpenTheOverlayOnlyForADecision()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
            string mods = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(mods)) Directory.Delete(folder, recursive: true);
            shell["OverlayActionHotkeys"] = new JsonArray(Hotkey(0, 7, 0x70), Hotkey(4, 7, 0x71), Hotkey(5, 7, 0x72), Hotkey(6, 7, 0x74), Hotkey(7, 7, 0x75));
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string[] Loaded() => [.. Directory.GetDirectories(loader).Select(path => Path.GetFileName(path)!).Order()];
        Window? Overlay() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal));
        string State() => $"loaded {string.Join(",", Loaded())}; overlay {Overlay() is { IsOffscreen: false }}; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";
        // Ctrl+Alt+Shift with a function key: rarely taken by what else runs on the test machine.
        void Press(VirtualKeyShort key) => Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT, key);

        // The window is chosen on the overlay, which is closed again.
        using var target = TestTargetWindow.Start();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        WaitUntil(() => Overlay() is not null, "the overlay", State);
        Thread.Sleep(1200);
        Window overlay = Overlay()!;
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRefreshTargetsButton"), "refresh windows"));
        ComboBox picker = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTargetPicker"), "target picker").AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("TestModA")), "TestModA"));
        var panel = overlay.BoundingRectangle;
        System.Drawing.Point place = new(panel.Left > 700 ? panel.Left - 660 : panel.Right + 40, panel.Top + 60);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayCloseButton"), "close"));

        // Another window in front: the keys are not ours.
        app.MainWindow.Focus();
        app.MainWindow.SetForeground();
        Thread.Sleep(600);
        Press(VirtualKeyShort.F1);
        Thread.Sleep(1500);
        Assert.Empty(Loaded());
        Assert.True(Free(0x70), "another program can have the keys while the game is not in front");

        // In the game window: the next Mod is switched to at once, and round to the first again; the overlay stays closed.
        TestTargetWindow.BringToFront(place.X, place.Y);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front", State);
        Thread.Sleep(600);
        Assert.False(Free(0x70), "held while the game is in front");
        Press(VirtualKeyShort.F1);
        WaitUntil(() => Loaded().SequenceEqual(["TestModB"]), "TestModB switched to", State);
        Thread.Sleep(800);
        Press(VirtualKeyShort.F1);
        WaitUntil(() => Loaded().SequenceEqual(["TestModA"]), "TestModA switched to", State);
        Thread.Sleep(800);

        // Random (OV-24): the only other Mod; then back.
        Press(VirtualKeyShort.F6);
        WaitUntil(() => Loaded().SequenceEqual(["TestModB"]), "a random Mod", State);
        Thread.Sleep(800);
        Press(VirtualKeyShort.F1);
        WaitUntil(() => Loaded().SequenceEqual(["TestModA"]), "TestModA again", State);
        Thread.Sleep(800);

        // Undo, star, original look.
        Press(VirtualKeyShort.F5);
        WaitUntil(() => Loaded().SequenceEqual(["TestModB"]), "the last switch undone", State);
        Thread.Sleep(800);
        Press(VirtualKeyShort.F2);
        WaitUntil(() => app.ReadSaved()["OverlayFavoriteMods"]?.AsArray().Count == 1, "the shown Mod starred", State);
        Thread.Sleep(800);
        Press(VirtualKeyShort.F3);
        WaitUntil(() => Loaded().Length == 0, "the original look", State);
        Thread.Sleep(800);
        Assert.True(app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal)) is null or { IsOffscreen: true }, "the overlay stayed closed — " + State());

        // A folder IMM did not make at the next Mod's place: nothing runs, and the overlay opens with the check.
        string foreign = Path.Combine(loader, "TestModA");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "note.txt"), "mine");
        string foreignB = Path.Combine(loader, "TestModB");
        Directory.CreateDirectory(foreignB);
        File.WriteAllText(Path.Combine(foreignB, "note.txt"), "mine");
        Press(VirtualKeyShort.F1);
        string[] Lines() => Overlay()?.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Select(line => line.Name).ToArray() ?? [];
        WaitUntil(() => Lines().Any(line => line.StartsWith(app.Text("Overlay.ToggleExternalFolder").Split("{0}")[0], StringComparison.Ordinal)),
            "the check on the overlay", () => string.Join(" / ", Lines()) + "; " + State());
        Assert.Equal("mine", File.ReadAllText(Path.Combine(foreign, "note.txt")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(foreignB, "note.txt")));
        Directory.Delete(foreign, recursive: true);
        Directory.Delete(foreignB, recursive: true);

        // Cleared, the old keys do nothing at once.
        app.MainWindow.SetForeground();
        OpenPage(app);
        AppSession.Invoke(OnPage(app, "ShortcutActionHotkeysResetButton"));
        WaitUntil(() => app.ReadSaved()["OverlayActionHotkeys"] is null, "no hotkey left", State);
        TestTargetWindow.BringToFront(place.X, place.Y);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front again", State);
        Thread.Sleep(600);
        Assert.True(Free(0x70), "given back when cleared");
        Press(VirtualKeyShort.F1);
        Thread.Sleep(1500);
        Assert.Empty(Loaded());
        app.AssertNoErrors();
    }

    // Whether Windows would give Ctrl+Alt+Shift and the key to another program now.
    private static bool Free(uint key)
    {
        if (!RegisterHotKey(0, 78, 7, key)) return false;
        UnregisterHotKey(0, 78);
        return true;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
