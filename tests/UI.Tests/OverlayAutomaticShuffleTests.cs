using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-35: random Mods when the manager or the game starts, once for each start. OV-36: when a character comes into the
// field, for those that take part, not again within the cooldown, and never while the view is locked.
public sealed class OverlayAutomaticShuffleTests
{
    private static AppSession Start(string game, Action<JsonNode, AppSession>? more = null) => AppSession.Configured((shell, session) =>
    {
        shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
        shell["Repositories"]![0]!["OnlineGameName"] = game;
        foreach (string folder in Directory.GetDirectories(Path.Combine(session.TestData, "Loader", "Mods"))) Directory.Delete(folder, recursive: true);
        File.WriteAllText(Path.Combine(session.TestData, "Loader", "d3dx.ini"), "[Hunting]\r\nreload_config = no_modifiers VK_F10\r\n");
        more?.Invoke(shell, session);
    }).Start();

    private static string Loaded(AppSession app) => string.Join(",", Directory.GetDirectories(Path.Combine(app.TestData, "Loader", "Mods")).Select(path => Path.GetFileName(path)!).Order());
    // Another Mod is there now. For a moment the one before still is, under the name it gets before it is deleted.
    private static bool IsAnother(AppSession app, string before)
        => Loaded(app) is { Length: > 0 } now && now != before && !now.Contains("DISABLED ", StringComparison.Ordinal);

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 25)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    private static Window OpenModsPage(AppSession app)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay!, "OverlayModsTab");
        return overlay!;
    }

    // One of the shuffle button's automatic choices, which are folded at first.
    internal static AutomationElement Choice(Window overlay, string id)
    {
        AutomationElement? Anywhere(string wanted) => Find(overlay, wanted) ?? overlay.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(wanted));
        if (Anywhere(id) is { IsOffscreen: false } open) return open;
        // Opened again when it closed: a switch that has just ended draws the page anew.
        AutomationElement? automatic = Anywhere("OverlayAutomaticShuffle");
        for (int attempt = 0; automatic is null && attempt < 5; attempt++)
        {
            if (Find(overlay, "OverlayModShuffle") is { IsEnabled: true } menu && menu.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value != ExpandCollapseState.Expanded)
                menu.Patterns.ExpandCollapse.Pattern.Expand();
            Thread.Sleep(800);
            automatic = Anywhere("OverlayAutomaticShuffle");
        }
        if (automatic is null) throw new InvalidOperationException("The automatic choices are not in the menu.");
        if (automatic.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value != ExpandCollapseState.Expanded) automatic.Patterns.ExpandCollapse.Pattern.Expand();
        AutomationElement? found = null;
        WaitUntil(() => (found = Anywhere(id)) is not null, id + " in the menu");
        Thread.Sleep(400);
        return found!;
    }

    private static void CloseMenu(Window overlay)
    {
        Find(overlay, "OverlayModShuffle")!.Patterns.ExpandCollapse.Pattern.Collapse();
        Thread.Sleep(600);
    }

    [Fact]
    public void TheManagersStart_BringsAnotherMod_OnceForEachStart_AndOnlyWhenReady()
    {
        using AppSession app = Start("Another game");
        Window overlay = OpenModsPage(app);
        AppSession.ClickWhenReachable(() => Find(overlay, "OverlayModNext"), "The next Mod's button");
        WaitUntil(() => Loaded(app).Length > 0, "a Mod to start with");
        Assert.False(Choice(overlay, "OverlayShuffleAtGameStart").IsEnabled, "the game's start offered for a game that was not checked");
        Assert.False(Choice(overlay, "OverlayShuffleOnEntrance").IsEnabled, "characters offered for a game that was not checked");
        Choice(overlay, "OverlayShuffleAtManagerStart").Patterns.Toggle.Pattern.Toggle();
        app.WaitForSaved(saved => (bool?)saved["Repositories"]![0]!["ShuffleAtManagerStart"] == true, "The choice should be saved");
        string before = Loaded(app);

        // Two Mods: each start brings the other one, and nothing more happens after it.
        for (int start = 0; start < 2; start++)
        {
            app.Restart();
            WaitUntil(() => IsAnother(app, before), $"another Mod at start {start + 1}", () => $"loaded {Loaded(app)}; errors {string.Join(" / ", app.Errors())}");
            before = Loaded(app);
            Thread.Sleep(6000);
            Assert.Equal(before, Loaded(app));
        }
        // It is a preset only for that change: among the recent ones it would be one that no longer exists.
        Assert.DoesNotContain(app.ReadSaved()["OverlayRecentUses"]?.AsArray() ?? [], use => (string?)use!["Name"] == app.Text("AutomaticShuffle.Name"));
        overlay = OpenModsPage(app);
        Assert.Contains(string.Format(app.Text("AutomaticShuffle.Changed"), 1), Choice(overlay, "OverlayAutomaticShuffleLast").Name);

        // The Mods are not there, as on a drive that is not connected.
        string repository = Path.Combine(app.TestData, "ModRepository");
        app.Restart(() => Directory.Move(repository, repository + "-away"));
        Thread.Sleep(6000);
        Assert.Equal(before, Loaded(app));
        Assert.True(app.IsRunning);
    }

    [Fact]
    public void TheGamesStart_BringsAnotherMod_OnceForEachStart_WithOneRefresh()
    {
        using AppSession app = Start("Arknights: Endfield", (shell, _) =>
        {
            shell["Repositories"]![0]!["RefreshAfterSwitch"] = false;
        });
        string keyLog = Path.Combine(app.Root, "target-keys.log"), game = Path.Combine(app.Root, "Endfield.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), game);
        Window overlay = OpenModsPage(app);
        AppSession.ClickWhenReachable(() => Find(overlay, "OverlayModNext"), "The next Mod's button");
        WaitUntil(() => Loaded(app).Length > 0, "a Mod to start with");
        Choice(overlay, "OverlayShuffleAtGameStart").Patterns.Toggle.Pattern.Toggle();
        app.WaitForSaved(saved => (bool?)saved["Repositories"]![0]!["ShuffleAtGameStart"] == true && (bool?)saved["Repositories"]![0]!["RefreshAfterSwitch"] == true,
            "The choice and the refresh it needs should be saved");
        CloseMenu(overlay);
        int Refreshes() => TestTargetWindow.KeysIn(keyLog).Count(key => key == "F10");
        string State() => $"loaded {Loaded(app)}; refreshes {Refreshes()}; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";
        string before = Loaded(app);
        Thread.Sleep(4000);
        Assert.Equal(before, Loaded(app));

        for (int start = 1; start <= 2; start++)
        {
            using (TestTargetWindow.Start(keyLog, program: game))
            {
                TestTargetWindow.BringToFront(500, 400);
                WaitUntil(() => IsAnother(app, before), $"another Mod at start {start}", State, seconds: 45);
                before = Loaded(app);
                WaitUntil(() => Refreshes() == start, "its refresh", State);
                Thread.Sleep(8000);
                Assert.True(Loaded(app) == before && Refreshes() == start, $"changed again for the same start, from {before} — " + State());
            }
            // The same start would be a restart of the game itself within a minute.
            if (start == 1) Thread.Sleep(45_000);
        }
        app.AssertNoErrors();
    }

    // What the matcher makes of the painted picture: 24 x 24 cells of blue, green and red.
    private static string Reference(Func<int, int, bool> white)
    {
        byte[] cells = new byte[24 * 24 * 3];
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
                if (white(x, y)) cells.AsSpan((y * 24 + x) * 3, 3).Fill(255);
        return Convert.ToBase64String(cells);
    }

    [Fact]
    public void ACharacterComingIn_BringsAnotherMod_NotWithinTheCooldown_NorLocked_NorTurnedOff()
    {
        const int cooldown = 25;
        using AppSession app = Start("Arknights: Endfield", (shell, session) =>
        {
            JsonNode repository = shell["Repositories"]![0]!;
            repository["RefreshAfterSwitch"] = true;
            repository["ShuffleOnEntrance"] = true;
            repository["EntranceCharacters"] = new JsonArray("SecondCharacter");
            repository["EntranceCooldownSeconds"] = cooldown;
            string source = (string)repository["SourcePath"]!;
            foreach (string mod in new[] { "SecondA", "SecondB" })
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(source, "SecondCharacter", mod)).FullName, "mod.ini"), "[KeyLook]\nkey = l\ntype = cycle\n$look = 0,1\n");
            string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToUpperInvariant())))[..24];
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(session.AppFolder, "character-references")).FullName, name + ".json"), new JsonObject
            {
                // By the pictures of a region, not by the squad bar (OverlaySquadBarTests).
                ["SquadBar"] = false,
                ["Region"] = new JsonObject { ["X"] = .25, ["Y"] = .25, ["Width"] = .5, ["Height"] = .5 },
                ["References"] = new JsonObject
                {
                    ["TestCharacter"] = new JsonArray(Reference((x, _) => x < 12)),
                    ["SecondCharacter"] = new JsonArray(Reference((_, y) => y < 12))
                }
            }.ToJsonString());
        });
        string picture = Path.Combine(app.AppFolder, "test-picture.txt"), keyLog = Path.Combine(app.Root, "target-keys.log");
        File.WriteAllText(picture, "A");
        using var target = TestTargetWindow.Start(keyLog, picture);
        Window overlay = OpenModsPage(app);
        AppSession.Invoke(Find(overlay, "OverlayRefreshTargetsButton")!);
        ComboBox picker = Find(overlay, "OverlayTargetPicker")!.AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        AppSession.Invoke(Find(overlay, "OverlayFollowSwitch")!);
        void Front()
        {
            var panel = overlay.BoundingRectangle;
            TestTargetWindow.BringToFront(panel.Left > 700 ? panel.Left - 660 : panel.Right + 40, panel.Top + 60);
            WaitUntil(() => TestTargetWindow.IsInFront, "the target in front");
        }
        string Title() => Find(overlay, "OverlayTitleText")?.Name ?? string.Empty;
        int Refreshes() => TestTargetWindow.KeysIn(keyLog).Count(key => key == "F10");
        string State() => $"title {Title()}; loaded {Loaded(app)}; refreshes {Refreshes()}; status {Find(overlay, "OverlayFollowStatus")?.Name}; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";
        // The character is in the field for long enough to count, and the loader folder is as before.
        void Field(string character, string shows, string expected, string what)
        {
            File.WriteAllText(picture, character);
            WaitUntil(() => Title().Contains(shows, StringComparison.Ordinal), what + ": the view", State);
            Thread.Sleep(5500);
            Assert.True(Loaded(app) == expected, what + $": {expected} expected — " + State());
        }

        Front();
        Field("A", "TestMod", string.Empty, "who was there at the beginning");
        File.WriteAllText(picture, "B");
        WaitUntil(() => Loaded(app).Length > 0, "a Mod for who came in", State);
        var since = Stopwatch.StartNew();
        string first = Loaded(app);
        Assert.StartsWith("Second", first);
        WaitUntil(() => Refreshes() == 1, "its refresh", State);

        Field("A", "TestMod", first, "who does not take part");
        Field("B", "Second", first, "within the cooldown");
        File.WriteAllText(picture, "A");
        Thread.Sleep(Math.Max(6000, cooldown * 1000 + 1000 - (int)since.ElapsedMilliseconds));
        File.WriteAllText(picture, "B");
        WaitUntil(() => IsAnother(app, first), "another Mod after the cooldown", State);
        string second = Loaded(app);
        WaitUntil(() => Refreshes() == 2, "its refresh", State);

        // Locked on the first character, the second one comes in and keeps its Mod.
        Field("A", "TestMod", second, "back to the first");
        AppSession.Invoke(Find(overlay, "OverlayFollowLock")!);
        Front();
        Thread.Sleep(cooldown * 1000);
        File.WriteAllText(picture, "B");
        Thread.Sleep(7000);
        Assert.True(Loaded(app) == second, "locked — " + State());

        // Turned off, only the view follows.
        Choice(overlay, "OverlayShuffleOnEntrance").Patterns.Toggle.Pattern.Toggle();
        app.WaitForSaved(saved => (bool?)saved["Repositories"]![0]!["ShuffleOnEntrance"] != true, "The choice should be saved");
        CloseMenu(overlay);
        AppSession.Invoke(Find(overlay, "OverlayFollowLock")!);
        Front();
        Field("A", "TestMod", second, "turned off, the first");
        Field("B", "Second", second, "turned off, the second");
        Assert.Equal(2, Refreshes());
        app.AssertNoErrors();
    }
}
