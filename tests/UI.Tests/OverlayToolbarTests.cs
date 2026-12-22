using System.Diagnostics;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-09: the overlay as one row. Nothing overlaps or leaves the row at any width, also with long names; what cannot be used
// is disabled; the whole panel comes back with one click, and by itself for as long as there is something to read.
public sealed class OverlayToolbarTests
{
    private const string LongCharacter = "TestCharacterWithAVeryLongNameThatNeverFits";

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool repaint);

    private static double Scale(Window overlay) => GetDpiForWindow(overlay.Properties.NativeWindowHandle.Value) / 96.0;

    private static Window Open(AppSession app)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        return overlay!;
    }

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));
    private static string Text(Window overlay, string id) => Find(overlay, id)?.Name ?? "(none)";
    private static string Row(Window overlay) => $"text {Text(overlay, "OverlayToolbarText")}; position {Text(overlay, "OverlayToolbarPosition")}; bounds {overlay.BoundingRectangle}; "
        + "check " + string.Join(" / ", overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Select(line => line.Name));

    private static void Width(Window overlay, double dip)
    {
        var box = overlay.BoundingRectangle;
        MoveWindow(overlay.Properties.NativeWindowHandle.Value, box.X, box.Y, (int)Math.Round(dip * Scale(overlay)), box.Height, true);
        Thread.Sleep(700);
    }

    [Fact]
    public void TheToolbar_KeepsEverythingApartAtEveryWidth_StepsThroughTheMods_AndGoesBackToTheWholePanel()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            // Each its own file name, so that switching to one is not in conflict with the samples' Mods.
            foreach (string mod in new[] { "FirstModWithAVeryLongNameAsWell", "SecondMod" })
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(session.TestData, "ModRepository", LongCharacter, mod)).FullName, mod + ".ini"), "; empty\n");
        }).Start();
        Window overlay = Open(app);
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        ComboBox characters = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCharacterPicker"), "characters").AsComboBox();
        characters.Expand();
        Thread.Sleep(400);
        characters.Items.First(item => item.Name == LongCharacter).Patterns.SelectionItem.Pattern.Select();
        characters.Collapse();
        Thread.Sleep(600);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem"), "the first Mod"));
        int whole = overlay.BoundingRectangle.Height;

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayMoreButton"), "more"));
        AutomationElement desktop = overlay.Automation.GetDesktop();
        AutomationElement? toggle = null;
        WaitUntil(() => (toggle = Find(overlay, "OverlayToolbarToggle") ?? desktop.FindFirstDescendant(cf => cf.ByAutomationId("OverlayToolbarToggle"))) is not null, "the toolbar switch");
        AppSession.Invoke(toggle!);
        double scale = Scale(overlay);
        WaitUntil(() => overlay.BoundingRectangle.Height <= 56 * scale, "one row", () => Row(overlay));
        app.WaitForSaved(saved => (bool?)saved["OverlayToolbar"] == true, "the toolbar is saved");
        Assert.Null(Find(overlay, "OverlayModsTab"));

        string[] always = ["OverlayToolbarPrevious", "OverlayToolbarNext", "OverlayToolbarRestore", "OverlayCloseButton"];
        string[] extras = ["OverlayToolbarShuffle", "OverlayToolbarUndo", "OverlayMoreButton", "OverlayBallButton"];
        // The window's width with its invisible frame, from the narrowest on.
        int[] widths = [300, 360, 400, 440, 480];
        for (int fits = 0; fits < widths.Length; fits++)
        {
            Width(overlay, widths[fits]);
            string at = $"with {fits} more — {Row(overlay)}";
            AutomationElement[] shown = [.. always.Concat(extras.Take(fits)).Concat(["OverlayToolbarText", "OverlayToolbarPosition"])
                .Select(id => Find(overlay, id) ?? throw new InvalidOperationException(id + " is missing " + at))];
            foreach (string id in extras.Skip(fits)) Assert.True(Find(overlay, id) is null, id + " should be left out " + at);
            var row = overlay.BoundingRectangle;
            foreach (AutomationElement part in shown)
            {
                var box = part.BoundingRectangle;
                Assert.True(box.Width > 0 && box.Left >= row.Left && box.Right <= row.Right && box.Top >= row.Top - 1 && box.Bottom <= row.Bottom + 1,
                    $"{part.AutomationId} {box} leaves the row {at}");
                foreach (AutomationElement other in shown.Where(other => !ReferenceEquals(other, part)))
                    Assert.False(box.IntersectsWith(other.BoundingRectangle), $"{part.AutomationId} {box} is over {other.AutomationId} {other.BoundingRectangle} {at}");
            }
            // Each button says what it does and can be reached with the keyboard.
            foreach (AutomationElement button in shown.Where(part => part.AutomationId.StartsWith("OverlayToolbar", StringComparison.Ordinal) && part.Patterns.Invoke.IsSupported))
            {
                Assert.NotEmpty(button.Name);
                Assert.NotEmpty(button.HelpText);
                Assert.True(button.Properties.IsKeyboardFocusable.ValueOrDefault || !button.IsEnabled, button.AutomationId + " takes the keyboard");
            }
        }

        // The character allows one Mod, so next puts the second one on. That simply works, and the row stays a row.
        string second = Path.Combine(app.TestData, "Loader", "Mods", "SecondMod");
        WaitUntil(() => Text(overlay, "OverlayToolbarPosition") == "1/2", "the first Mod", () => Row(overlay));
        Assert.StartsWith(LongCharacter + " · ", Text(overlay, "OverlayToolbarText"), StringComparison.Ordinal);
        Find(overlay, "OverlayToolbarNext")!.Click();
        WaitUntil(() => Text(overlay, "OverlayToolbarText") == LongCharacter + " · SecondMod" && Text(overlay, "OverlayToolbarPosition") == "2/2", "the second Mod", () => Row(overlay));
        WaitUntil(() => Directory.Exists(second) && Find(overlay, "OverlayToolbarUndo") is { IsEnabled: true }, "the second Mod is enabled", () => Row(overlay));
        Assert.True(overlay.BoundingRectangle.Height <= 56 * scale, Row(overlay));

        // Something to decide: the whole panel with the question, and the row again once it is answered and done.
        Find(overlay, "OverlayToolbarUndo")!.Click();
        WaitUntil(() => Find(overlay, "OverlayModConfirm") is not null && overlay.BoundingRectangle.Height > 120 * scale, "the undo check", () => Row(overlay));
        Assert.True(Directory.Exists(second), "nothing is undone before the answer");
        AppSession.Invoke(Find(overlay, "OverlayModConfirm")!);
        WaitUntil(() => !Directory.Exists(second) && overlay.BoundingRectangle.Height <= 56 * scale && Find(overlay, "OverlayToolbarUndo") is { IsEnabled: true },
            "undone, and the row again", () => Row(overlay));

        // Something to read: the whole panel with the reason, and the row again once it is closed.
        Find(overlay, "OverlayToolbarUndo")!.Click();
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Any(line => line.Name == app.Text("Overlay.UndoNothing")),
            "why nothing is undone", () => Row(overlay));
        WaitUntil(() => overlay.BoundingRectangle.Height > 120 * scale, "the whole panel", () => Row(overlay));
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCancel"), "close"));
        WaitUntil(() => overlay.BoundingRectangle.Height <= 56 * scale && Find(overlay, "OverlayToolbarNext") is not null, "the row again", () => Row(overlay));

        // At the bottom of the screen the whole panel comes back above the row, wholly on the screen.
        var before = overlay.BoundingRectangle;
        var screen = desktop.BoundingRectangle;
        MoveWindow(overlay.Properties.NativeWindowHandle.Value, before.X, screen.Bottom - before.Height - (int)(60 * scale), before.Width, before.Height, true);
        Thread.Sleep(500);
        Find(overlay, "OverlayToolbarRestore")!.Click();
        WaitUntil(() => overlay.BoundingRectangle.Height > 120 * scale && Find(overlay, "OverlayModsTab") is not null, "the whole panel again", () => Row(overlay));
        Thread.Sleep(600);
        Assert.InRange(overlay.BoundingRectangle.Bottom, 0, screen.Bottom);
        Assert.True(overlay.BoundingRectangle.Height >= Math.Min(whole, 200 * scale), Row(overlay));
        Assert.Null(Find(overlay, "OverlayToolbarNext"));
        app.WaitForSaved(saved => (bool?)saved["OverlayToolbar"] != true, "the toolbar is off");
        app.AssertNoErrors();
    }

    // Saved, the row is what opens; with no Mod there is nothing to step to, and the way back works.
    [Fact]
    public void TheToolbar_OpensAsItWasSaved_AndDisablesWhatHasNothingToDo()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["OverlayToolbar"] = true;
            foreach (string folder in Directory.GetDirectories(Path.Combine(session.TestData, "ModRepository"))) Directory.Delete(folder, recursive: true);
        }).Start();
        Window overlay = Open(app);
        double scale = Scale(overlay);
        WaitUntil(() => overlay.BoundingRectangle.Height <= 56 * scale && Find(overlay, "OverlayToolbarNext") is not null, "one row", () => Row(overlay));
        Assert.Equal(app.Text("ShortcutPanel.SelectAMod"), Text(overlay, "OverlayToolbarText"));
        foreach (string id in new[] { "OverlayToolbarPrevious", "OverlayToolbarNext", "OverlayToolbarShuffle" })
            Assert.False(Find(overlay, id)!.IsEnabled, id + " has nothing to do");
        Find(overlay, "OverlayToolbarRestore")!.Click();
        WaitUntil(() => overlay.BoundingRectangle.Height > 100 * scale && Find(overlay, "OverlayModsTab") is not null, "the whole panel", () => Row(overlay));
        app.AssertNoErrors();
    }
}
