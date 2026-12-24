using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// Two keys are all there is to remember: the overlay's and the wheel's, for which the app finds a free one. The first open
// shows only what a switch takes, and the other pages are explained when the user gets there.
public sealed class OverlayTwoKeysTests
{
    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 15000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));

    private static string? Card(Window overlay) => Find(overlay, "OverlayGuideCard")?.Properties.Name.ValueOrDefault;

    private static Window OpenOverlay(AppSession app)
    {
        app.MainWindow.SetForeground();
        Thread.Sleep(300);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        return overlay!;
    }

    private static string Title(AppSession app, string step) => app.Text(step.Contains('.') ? step : $"OverlayGuide.{step}Title");

    // Goes through the cards from the one shown to the last, whose button ends the tour.
    private static void TakeTour(AppSession app, Window overlay, params string[] titles)
    {
        for (int step = 0; step < titles.Length; step++)
        {
            string expected = Title(app, titles[step]);
            WaitUntil(() => Card(overlay) == expected, "the card " + titles[step], () => $"shown '{Card(overlay)}'");
            if (titles.Length > 1)
                Assert.True(overlay.FindFirstDescendant(cf => cf.ByName(string.Format(app.Text("OverlayGuide.StepOf"), step + 1, titles.Length))) is not null, "counted: " + titles[step]);
            Assert.Equal(step == titles.Length - 1, Find(overlay, "OverlayGuideSkip") is null);
            AppSession.Invoke(Find(overlay, "OverlayGuideNext")!);
        }
        WaitUntil(() => Card(overlay) is null, "the tour over", () => $"shown '{Card(overlay)}'");
    }

    [Fact]
    public void TheFirstOpen_ShowsOnlyWhatASwitchTakes_AndEachOtherPageIsExplainedOnce()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            shell["OverlayGuideSeen"] = false;
        }).Start();
        Window overlay = OpenOverlay(app);
        TakeTour(app, overlay, "Character", "Enable", "Refresh", "Close");

        AppSession.ShowOverlayPage(overlay, "OverlayKeysTab");
        WaitUntil(() => Card(overlay) == app.Text("OverlayGuide.WindowTitle"), "the keys explained", () => $"shown '{Card(overlay)}'");
        AppSession.Invoke(Find(overlay, "OverlayGuideSkip")!);
        WaitUntil(() => Card(overlay) is null, "skipped");
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        TakeTour(app, overlay, "Save");
        AppSession.ShowOverlayPage(overlay, "OverlayKeysTab");
        Thread.Sleep(800);
        Assert.Null(Card(overlay));
        app.WaitForSaved(saved => (bool?)saved["OverlayGuideSeen"] == true && saved["OverlayPageHints"] is null && (string?)saved["OverlayPage"] == "keys", "What was shown should be saved");

        // The menu has all of it, page by page.
        AppSession.Invoke(SmokeTests.OverlayMenuItem(app, overlay, "OverlayGuideButton"));
        WaitUntil(() => Card(overlay) == Title(app, "Character"), "the whole tour", () => $"shown '{Card(overlay)}'");
        Assert.Null(Find(overlay, "OverlayGuideBack"));
        AppSession.Invoke(Find(overlay, "OverlayGuideNext")!);
        WaitUntil(() => Card(overlay) == Title(app, "Enable"), "the second card");
        AppSession.Invoke(Find(overlay, "OverlayGuideBack")!);
        TakeTour(app, overlay, "Character", "Enable", "Refresh", "Close", "Lists", "Undo", "Overlay.RestoreOriginal", "Outfits", "Shuffle", "Pages", "Save",
            "Window", "Send", "Keys", "Follow", "Menu", "Ball", "Wheel.Title", "WheelPresets");

        // Opened again, also after a restart, the overlay is where it was left, and the tour does not come back.
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        app.WaitForSaved(saved => (string?)saved["OverlayPage"] == "presets", "The page should be saved");
        app.AssertNoErrors();
        app.Restart();
        overlay = OpenOverlay(app);
        Assert.True(Find(overlay, "OverlayPresetsScroll") is { IsOffscreen: false }, "opened on the Presets page");
        Assert.Null(Card(overlay));
        app.AssertNoErrors();
    }

    // Settings of 4.9.1: its tour was seen, and nothing is saved about pages, which it did not have.
    [Fact]
    public void AfterAnUpgrade_TheFirstOpenShowsHowModsAreSwitched_Once()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            shell.AsObject().Remove("OverlayPage");
        }).Start();
        Window overlay = OpenOverlay(app);
        Assert.True(Find(overlay, "OverlayModsScroll") is { IsOffscreen: false }, "opened on the Mods page");
        TakeTour(app, overlay, "Character", "Enable", "Refresh", "Close");
        app.WaitForSaved(saved => (string?)saved["OverlayPage"] == "mods", "The page should be saved");
        app.Restart();
        overlay = OpenOverlay(app);
        Assert.True(Find(overlay, "OverlayModsScroll") is { IsOffscreen: false }, "opened on the Mods page again");
        Assert.Null(Card(overlay));
        app.AssertNoErrors();
    }

    [Fact]
    public void TheWheelGetsAKeyNothingUses_AndKeepsItWhenTheOthersAreCleared()
    {
        // The enabled Mods use Z and X.
        static void AddKey(AppSession session, string mod, string key)
            => File.AppendAllText(Directory.GetFiles(Path.Combine(session.TestData, "ModRepository", "TestCharacter", mod), "*.ini").FirstOrDefault()
                ?? Path.Combine(session.TestData, "ModRepository", "TestCharacter", mod, "keys.ini"), $"\r\n[KeyTwoKeys]\r\nkey = {key}\r\ntype = cycle\r\n$twokeys = 0,1\r\n");
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            // Both sample Mods count as enabled.
            OverlaySamples.Apply(shell, session);
            AddKey(session, "TestModA", "z");
            AddKey(session, "TestModB", "x");
            shell["OverlayActionHotkeys"] = new JsonArray(new JsonObject { ["Action"] = 0, ["Modifiers"] = 7, ["Key"] = 0x75 });
        }).Start();
        string[] Saved() => [.. (app.ReadSaved()["OverlayActionHotkeys"]?.AsArray() ?? []).Select(item => $"{item!["Action"]}:{item["Modifiers"]}+{item["Key"]}")];
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        app.Resize(1500, 1000);
        app.Expand("ShortcutsOverlayExpander");
        AutomationElement suggest = app.Find("ShortcutWheelSuggestButton", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(suggest);
        AppSession.Invoke(suggest);

        WaitUntil(() => Saved().Contains($"10:1+{(int)'V'}"), "Alt+V for the wheel", () => string.Join(",", Saved()) + "; errors " + string.Join(" / ", app.Errors()));
        string overlay = string.Format(app.Text("ShortcutPanel.OverlayHotkeySummary"), "Ctrl+Alt", "F9");
        app.FindByName(string.Format(app.Text("ShortcutPanel.OverlayHotkeysSummary"), overlay, "Alt+V"));
        Assert.True(app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ShortcutWheelSuggestButton")) is null or { IsOffscreen: true }, "nothing left to suggest");

        app.Expand("ShortcutsActionHotkeysExpander");
        app.FindByName(string.Format(app.Text("ActionHotkeys.Summary"), 1));
        AppSession.Invoke(app.Find("ShortcutActionHotkeysResetButton"));
        WaitUntil(() => Saved().SequenceEqual([$"10:1+{(int)'V'}"]), "only the wheel's key left", () => string.Join(",", Saved()));
        app.FindByName(app.Text("ActionHotkeys.SummaryNone"));
        app.AssertNoErrors();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterSeveralSwitches_TheOverlayOffersTheWheelsKeyOnce(bool accepted)
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
            shell["ClosedPageHints"] = new JsonArray("repository", "online", "updates", "shortcuts");
            foreach (string folder in Directory.GetDirectories(Path.Combine(session.TestData, "Loader", "Mods"))) Directory.Delete(folder, recursive: true);
        }).Start();
        string[] Loaded() => [.. Directory.GetDirectories(Path.Combine(app.TestData, "Loader", "Mods")).Select(path => Path.GetFileName(path)!)];
        Window overlay = OpenOverlay(app);
        bool Offers() => Find(overlay, "OverlayWheelOfferYes") is { IsOffscreen: false };
        string State() => $"loaded {string.Join(",", Loaded())}; offered {Offers()}; errors {string.Join(" / ", app.Errors())}";
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("TestModA")), "TestModA"));
        void Next(string expected)
        {
            AppSession.ClickWhenReachable(() => Find(overlay, "OverlayModNext"), "The next Mod's button");
            WaitUntil(() => Loaded().SequenceEqual([expected]), expected + " switched to", State);
            Thread.Sleep(800);
        }

        Next("TestModB");
        Next("TestModA");
        Assert.False(Offers(), "offered too early");
        Next("TestModB");
        WaitUntil(Offers, "the offer", State);
        if (accepted) Find(overlay, "OverlayWheelOfferYes")!.Click();
        else AppSession.Invoke(AppSession.FindIn(Find(overlay, "OverlayWheelOffer")!, cf => cf.ByAutomationId("CloseButton"), "the offer's close button"));
        WaitUntil(() => !Offers(), "the offer gone", State);
        app.WaitForSaved(saved => saved["ClosedPageHints"]!.AsArray().Any(id => (string?)id == "overlay-wheel")
            && (saved["OverlayActionHotkeys"]?.AsArray().Any(item => (int?)item!["Action"] == 10 && (int?)item["Modifiers"] == 1) == true) == accepted, "The answer should be saved");
        Next("TestModA");
        Assert.False(Offers(), "offered again");
        app.AssertNoErrors();
    }
}
