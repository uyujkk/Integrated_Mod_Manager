using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-21: the game follows a switch by itself. Off until the user says yes to the overlay's one question; then the loader's
// reload key goes to the chosen window once, also for several switches in a row, and never when it cannot be sent.
public sealed class OverlayRefreshTests
{
    private const VirtualKeyShort Key = VirtualKeyShort.F6;

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));

    private static AppSession Start(string game, Action<JsonObject, string>? prepare = null) => AppSession.Configured((shell, session) =>
    {
        shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
        shell["Repositories"]![0]!["OnlineGameName"] = game;
        foreach (string folder in Directory.GetDirectories(Path.Combine(session.TestData, "Loader", "Mods"))) Directory.Delete(folder, recursive: true);
        // Ctrl+Alt+Shift+F6: the next Mod.
        shell["OverlayActionHotkeys"] = new JsonArray(new JsonObject { ["Action"] = 0, ["Modifiers"] = 7, ["Key"] = 0x75 });
        File.WriteAllText(Path.Combine(session.TestData, "Loader", "d3dx.ini"), "[Hunting]\r\nreload_config = no_modifiers VK_F10\r\n");
        prepare?.Invoke(shell, Path.Combine(session.TestData, "Loader"));
    }).Start();

    private static string[] Loaded(AppSession app) => [.. Directory.GetDirectories(Path.Combine(app.TestData, "Loader", "Mods")).Select(path => Path.GetFileName(path)!).Order()];

    private static Window OpenOnTheGame(AppSession app)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay!, "OverlayModsTab");
        AppSession.Invoke(Find(overlay!, "OverlayRefreshTargetsButton")!);
        ComboBox picker = Find(overlay!, "OverlayTargetPicker")!.AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        AppSession.Invoke(AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("TestModA")), "TestModA"));
        TestTargetWindow.BringToFront(500, 400);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front");
        return overlay!;
    }

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 15000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    [Fact]
    public void TheGameFollowsASwitch_OnlyAfterAYes_AndOncePerBurst()
    {
        using AppSession app = Start("Arknights: Endfield");
        string keyLog = Path.Combine(app.Root, "target-keys.log"), d3dx = Path.Combine(app.TestData, "Loader", "d3dx.ini");
        using var target = TestTargetWindow.Start(keyLog);
        Window overlay = OpenOnTheGame(app);
        string Status() => Find(overlay, "OverlayStatusButton")?.Properties.HelpText.ValueOrDefault ?? Find(overlay, "OverlayStatusBar")?.Properties.Name.ValueOrDefault ?? string.Empty;
        int Refreshes() => TestTargetWindow.KeysIn(keyLog).Count(key => key == "F10");
        string State() => $"loaded {string.Join(",", Loaded(app))}; refreshes {Refreshes()}; status '{Status()}'; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";
        bool Offers() => Find(overlay, "OverlayRefreshOfferYes") is { IsOffscreen: false };
        void Exactly(int count, string when)
        {
            WaitUntil(() => Refreshes() >= count, when, State);
            Thread.Sleep(1500);
            Assert.True(Refreshes() == count, $"{when}: {count} refreshes expected — {State()}");
        }
        void Next(string expected)
        {
            AppSession.ClickWhenReachable(() => Find(overlay, "OverlayModNext"), "The next Mod's button");
            WaitUntil(() => Loaded(app).SequenceEqual([expected]), expected + " switched to", State);
        }

        // Nothing is sent before the user was asked; the question comes with the first switch.
        Assert.False(Offers(), "asked before anything was switched");
        Next("TestModB");
        WaitUntil(Offers, "the question", State);
        Exactly(0, "before the answer");
        Find(overlay, "OverlayRefreshOfferYes")!.Click();
        app.WaitForSaved(saved => (bool?)saved["Repositories"]![0]!["RefreshAfterSwitch"] == true, "The yes should be saved");
        Exactly(1, "yes refreshes the game now");
        Assert.False(Offers(), "asked again");

        Next("TestModA");
        Exactly(2, "one switch");

        // Three steps with the modifiers held: the key can only follow once they are up, and does so once.
        VirtualKeyShort[] modifiers = [VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT];
        foreach (VirtualKeyShort key in modifiers) Keyboard.Press(key);
        try
        {
            foreach (string mod in new[] { "TestModB", "TestModA", "TestModB" })
            {
                // A press while the change before is still being finished is dropped, not kept for later: then it is pressed again.
                bool Switched() => Loaded(app).SequenceEqual([mod]);
                for (int press = 0; press < 3 && !Switched(); press++)
                {
                    Keyboard.Press(Key);
                    Thread.Sleep(50);
                    Keyboard.Release(Key);
                    var since = Stopwatch.StartNew();
                    while (!Switched() && since.ElapsedMilliseconds < 5000) Thread.Sleep(100);
                }
                Assert.True(Switched(), $"{mod} by hotkey — {State()}");
                Thread.Sleep(700);
            }
            Assert.True(Refreshes() == 2, "refreshed between two switches — " + State());
        }
        finally { foreach (VirtualKeyShort key in modifiers.Reverse()) Keyboard.Release(key); }
        Exactly(3, "three switches in a row");

        // A key that cannot be sent: the switch stays, the reason is shown, and the menu tries again without "Send".
        File.WriteAllText(d3dx, "[Hunting]\r\nreload_config = VK_LBUTTON\r\n");
        Next("TestModA");
        string reason = string.Format(app.Text("Overlay.RefreshGameUnsupported"), "VK_LBUTTON");
        WaitUntil(() => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayStatusBar"))?.FindAllDescendants().Any(part => part.Properties.Name.ValueOrDefault?.Contains(reason, StringComparison.Ordinal) == true) == true, "the reason", State);
        Exactly(3, "a key that cannot be sent");
        File.WriteAllText(d3dx, "[Hunting]\r\nreload_config = no_modifiers VK_F10\r\n");
        AppSession.Invoke(SmokeTests.OverlayMenuItem(app, overlay, "OverlayRefreshGameButton"));
        Exactly(4, "tried again by hand");

        // Turned off again in the menu.
        AppSession.Invoke(SmokeTests.OverlayMenuItem(app, overlay, "OverlayRefreshAfterSwitch"));
        app.WaitForSaved(saved => (bool?)saved["Repositories"]![0]!["RefreshAfterSwitch"] == false, "The no should be saved");
        // The menu stays open after a switch in it, and the first click beside it only closes it.
        Find(overlay, "OverlayMoreButton")!.Click();
        WaitUntil(() => Find(overlay, "OverlayRefreshAfterSwitch") is null or { IsOffscreen: true }, "the menu closed", State);
        TestTargetWindow.BringToFront(500, 400);
        Next("TestModB");
        Exactly(4, "turned off");
        Assert.False(Offers(), "asked after a no");
        app.AssertNoErrors();
    }

    // Asked once, after the first refresh of a loader that compiles every shader again: yes writes the setting with a backup,
    // no is remembered. The page's switch stays for both.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheLoadersShaderCache_IsOfferedOnceAfterARefresh(bool accepted)
    {
        const string Off = "[Hunting]\r\nreload_config = no_modifiers VK_F10\r\n[Rendering]\r\ncache_shaders = 0\r\n";
        using AppSession app = Start("Arknights: Endfield", (shell, loader) =>
        {
            shell["Repositories"]![0]!["RefreshAfterSwitch"] = true;
            File.WriteAllText(Path.Combine(loader, "d3dx.ini"), Off);
        });
        string loader = Path.Combine(app.TestData, "Loader"), d3dx = Path.Combine(loader, "d3dx.ini");
        using var target = TestTargetWindow.Start(Path.Combine(app.Root, "target-keys.log"));
        Window overlay = OpenOnTheGame(app);
        int Refreshes() => TestTargetWindow.KeysIn(Path.Combine(app.Root, "target-keys.log")).Count(key => key == "F10");
        string State() => $"loaded {string.Join(",", Loaded(app))}; refreshes {Refreshes()}; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";
        bool Offers() => Find(overlay, "OverlayShaderCacheOfferYes") is { IsOffscreen: false };
        void Next(string expected, int refreshes)
        {
            AppSession.ClickWhenReachable(() => Find(overlay, "OverlayModNext"), "The next Mod's button");
            WaitUntil(() => Loaded(app).SequenceEqual([expected]) && Refreshes() == refreshes, expected + " switched to and shown", State);
        }

        Assert.False(Offers(), "asked before anything was refreshed");
        Next("TestModB", 1);
        WaitUntil(Offers, "the question", State);
        app.Capture("Overlay-shader-cache-offer");
        if (accepted) Find(overlay, "OverlayShaderCacheOfferYes")!.Click();
        else AppSession.Invoke(AppSession.FindIn(Find(overlay, "OverlayShaderCacheOffer")!, cf => cf.ByAutomationId("CloseButton"), "the offer's close button"));
        app.WaitForSaved(saved => saved["ClosedPageHints"]!.AsArray().Any(hint => (string?)hint == "loader-shader-cache"), "The answer should be saved");
        Assert.Equal(accepted ? Off.Replace("cache_shaders = 0", "cache_shaders = 1") : Off, File.ReadAllText(d3dx));
        string[] backups = Directory.GetFiles(loader, "d3dx.ini.imm-*");
        if (accepted) Assert.Equal(Off, File.ReadAllText(Assert.Single(backups)));
        else Assert.Empty(backups);

        TestTargetWindow.BringToFront(500, 400);
        Next("TestModA", 2);
        Thread.Sleep(1000);
        Assert.False(Offers(), "asked again");
        app.AssertNoErrors();
    }

    [Fact]
    public void AnotherGame_IsNeitherRefreshedNorAskedAbout()
    {
        using AppSession app = Start("Another game");
        string keyLog = Path.Combine(app.Root, "target-keys.log");
        using var target = TestTargetWindow.Start(keyLog);
        Window overlay = OpenOnTheGame(app);
        AppSession.ClickWhenReachable(() => Find(overlay, "OverlayModNext"), "The next Mod's button");
        WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]), "TestModB switched to");
        Thread.Sleep(2000);
        Assert.True(Find(overlay, "OverlayRefreshOfferYes") is null or { IsOffscreen: true }, "asked for a game that was not checked");
        Assert.False(TestTargetWindow.KeysIn(keyLog).Contains("F10"), "refreshed a game that was not checked");
        app.AssertNoErrors();
    }
}
