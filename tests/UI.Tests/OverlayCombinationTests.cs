using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-29: a combination preset applied from the overlay. Its Mods change with the main window's checks and backup; its values
// only where that was checked in the game, with one reload key. Whatever step fails, folders, values and records are as before.
public sealed class OverlayCombinationTests
{
    private static string UserIni(AppSession app) => Path.Combine(app.TestData, "Loader", "d3dx_user.ini");
    private static string Mods(AppSession app) => Path.Combine(app.TestData, "Loader", "Mods");
    private static string KeyLog(AppSession app) => Path.Combine(app.Root, "target-keys.log");
    private static string[] Loaded(AppSession app) => [.. Directory.GetDirectories(Mods(app)).Select(path => Path.GetFileName(path)!).Order()];
    private static int Reloads(AppSession app) => File.Exists(KeyLog(app)) ? File.ReadAllLines(KeyLog(app)).Count(key => key == "F10") : 0;

    private static string Value(AppSession app, string mod, string variable)
    {
        string prefix = $@"$\Mods\{mod}\mod.ini\{variable} = ";
        return File.ReadAllLines(UserIni(app)).Single(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))[prefix.Length..].Trim();
    }

    // Copies of both Mods are enabled; the preset has TestModB alone, with one value.
    private static AppSession Start(string game) => AppSession.Configured((shell, session) =>
    {
        OverlaySamples.Apply(shell, session);
        shell["Repositories"]![0]!["UseDirectoryLinks"] = false;
        shell["Repositories"]![0]!["OnlineGameName"] = game;
        // Its own refresh after a switch would be a second key.
        shell["Repositories"]![0]!["RefreshAfterSwitch"] = true;
        File.WriteAllText(Path.Combine(session.TestData, "Loader", "d3dx.ini"), "[Hunting]\r\nreload_config = no_modifiers VK_F10\r\n");
        shell["ConfigurationProfiles"] = new JsonArray(new JsonObject
        {
            ["Id"] = "only-b", ["RepositoryId"] = "ui-repository", ["Name"] = "Only B", ["ModRelativePaths"] = new JsonArray(@"TestCharacter\TestModB"),
            ["IncludesPersistentState"] = true,
            ["PersistentStates"] = new JsonArray(new JsonObject
            {
                ["ModRelativePath"] = @"TestCharacter\TestModB",
                ["Values"] = new JsonArray(new JsonObject
                {
                    ["RelativeIniPath"] = "mod.ini", ["Variable"] = "$style", ["RuntimeKey"] = @"$\Mods\TestModB\mod.ini\style", ["Value"] = "3"
                })
            })
        });
    }).Start();

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));

    private static string Lines(Window overlay)
        => string.Join("\n", overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayCombinationLine")).Select(line => line.Properties.Name.ValueOrDefault));

    private static string State(AppSession app, Window overlay)
        => $"loaded {string.Join(",", Loaded(app))}; reloads {Reloads(app)}; lines '{Lines(overlay)}'; errors {string.Join(" / ", app.Errors())}";

    private static Window OpenOverlay(AppSession app)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        return overlay!;
    }

    private static void Arm(Window overlay)
    {
        AppSession.Invoke(Find(overlay, "OverlayRefreshTargetsButton")!);
        ComboBox picker = Find(overlay, "OverlayTargetPicker")!.AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        AutomationElement send = Find(overlay, "OverlaySendSwitch")!;
        if (send.Patterns.Toggle.Pattern.ToggleState.Value != ToggleState.On) send.Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => send.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, "sending on");
        TestTargetWindow.BringToFront(500, 400);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front");
    }

    // Opens the preset's card and asks what applying it does; until a button under that is used, nothing changes.
    private static void Check(AppSession app, Window overlay)
    {
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        if (Find(overlay, "OverlayCombinationMod") is null) AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayCombinationItem"), "the preset"));
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayCombinationApply"), "Apply"));
        WaitUntil(() => Find(overlay, "OverlayCombinationCancel") is not null, "what applying does", () => State(app, overlay));
    }

    private static void AssertAsBefore(AppSession app, string values, string records, string when)
    {
        Assert.True(Loaded(app).SequenceEqual(["TestModA", "TestModB"]), when + ": " + string.Join(",", Loaded(app)));
        Assert.True(File.Exists(Path.Combine(Mods(app), "TestModA", "mod.ini")), when + ": TestModA is whole");
        Assert.Equal(values, File.ReadAllText(UserIni(app)));
        Assert.Equal(records, app.ReadSaved()["CopyDeployments"]!.ToJsonString());
        Assert.Equal(0, Reloads(app));
    }

    [Fact]
    public void Endfield_ModsAndValuesComeTogether_WithOneReload_AndStayAfterARestart()
    {
        using AppSession app = Start("Arknights: Endfield");
        using var target = TestTargetWindow.Start(KeyLog(app));
        Window overlay = OpenOverlay(app);
        Arm(overlay);
        string values = File.ReadAllText(UserIni(app)), records = app.ReadSaved()["CopyDeployments"]!.ToJsonString();
        Check(app, overlay);
        Assert.Contains(string.Format(app.Text("Overlay.CombinationWill"), 0, 1), Lines(overlay));
        Assert.Contains(string.Format(app.Text("Overlay.CombinationValuesWill"), 1), Lines(overlay));
        AppSession.Invoke(Find(overlay, "OverlayCombinationCancel")!);
        Thread.Sleep(800);
        AssertAsBefore(app, values, records, "cancelled");

        Check(app, overlay);
        AppSession.Invoke(Find(overlay, "OverlayCombinationConfirm")!);
        WaitUntil(() => Lines(overlay).Contains(app.Text("HotReload.ReloadSent"), StringComparison.Ordinal), "applied", () => State(app, overlay), 30);
        Assert.Equal(["TestModB"], Loaded(app));
        Assert.Equal("3", Value(app, "TestModB", "style"));
        Assert.Equal("1", Value(app, "TestModA", "hair"));
        Assert.Equal("88", Value(app, "Unrelated", "hair"));
        Thread.Sleep(2000);
        Assert.True(Reloads(app) == 1, "one key for Mods and values — " + State(app, overlay));
        WaitUntil(() => !File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly), "the loader's file writable again");
        app.WaitForSaved(saved => (string?)saved["OverlayRecentUses"]?[0]?["PresetId"] == "only-b" && saved["CopyDeployments"]!.AsArray().Count == 1, "the use and the one copy");

        app.Restart();
        Assert.Equal(["TestModB"], Loaded(app));
        Assert.Equal("3", Value(app, "TestModB", "style"));
        overlay = OpenOverlay(app);
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        WaitUntil(() => Find(overlay, "OverlayCombinationItem")?.Properties.HelpText.ValueOrDefault?.Contains(app.Text("Overlay.CombinationModsMatch"), StringComparison.Ordinal) == true,
            "the same Mods after a restart");
        app.AssertNoErrors();
    }

    [Fact]
    public void AnotherGame_ChangesTheModsOnly_AndPointsToTheMainWindow()
    {
        using AppSession app = Start("Another game");
        using var target = TestTargetWindow.Start(KeyLog(app));
        Window overlay = OpenOverlay(app);
        Arm(overlay);
        string values = File.ReadAllText(UserIni(app));
        Check(app, overlay);
        Assert.Contains(app.Text("Overlay.CombinationValuesUnchecked"), Lines(overlay));
        Assert.Null(Find(overlay, "OverlayCombinationConfirm"));
        AppSession.Invoke(Find(overlay, "OverlayCombinationConfirmMods")!);
        WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]) && Find(overlay, "OverlayCombinationApply") is { IsEnabled: true }, "the Mods changed", () => State(app, overlay), 30);
        Thread.Sleep(1500);
        Assert.Equal(values, File.ReadAllText(UserIni(app)));
        Assert.Equal(0, Reloads(app));

        // Only the values are left, which the main window restores with the game closed.
        Check(app, overlay);
        Assert.Contains(app.Text("Overlay.CombinationModsAlready"), Lines(overlay));
        Assert.Null(Find(overlay, "OverlayCombinationConfirmMods"));
        AppSession.Invoke(Find(overlay, "OverlayCombinationMainWindow")!);
        WaitUntil(() => app.Shows("CombinationPresetList"), "the main window's presets", () => State(app, overlay));
        WaitUntil(() => app.Find("CombinationPresetList").FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem))
            .Any(item => item.Patterns.SelectionItem.Pattern.IsSelected.Value && item.FindFirstDescendant(cf => cf.ByName("Only B")) is not null), "the preset chosen there");
        app.AssertNoErrors();
    }

    [Fact]
    public void AFailedStep_PutsEverythingBack()
    {
        using AppSession app = Start("Arknights: Endfield");
        using var target = TestTargetWindow.Start(KeyLog(app));
        Window overlay = OpenOverlay(app);
        Arm(overlay);
        string values = File.ReadAllText(UserIni(app)), records = app.ReadSaved()["CopyDeployments"]!.ToJsonString();

        // The Mods are changed when writing the values fails.
        Check(app, overlay);
        using (new FileStream(UserIni(app), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AppSession.Invoke(Find(overlay, "OverlayCombinationConfirm")!);
            WaitUntil(() => Lines(overlay).StartsWith(app.Text("Overlay.CombinationPutBack"), StringComparison.Ordinal), "put back after the values", () => State(app, overlay), 30);
        }
        AssertAsBefore(app, values, records, "values");

        // A folder that cannot be moved stops the Mods' part.
        Check(app, overlay);
        using (new FileStream(Path.Combine(Mods(app), "TestModA", "mod.ini"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AppSession.Invoke(Find(overlay, "OverlayCombinationConfirm")!);
            string[] stopped = [app.Text("Overlay.CombinationPutBack"), app.Text("Overlay.CombinationNotStarted")];
            WaitUntil(() => stopped.Any(text => Lines(overlay).StartsWith(text, StringComparison.Ordinal)), "stopped at the Mods", () => State(app, overlay), 30);
        }
        AssertAsBefore(app, values, records, "Mods");

        // Nothing stands in the way of another try.
        Check(app, overlay);
        AppSession.Invoke(Find(overlay, "OverlayCombinationConfirm")!);
        WaitUntil(() => Loaded(app).SequenceEqual(["TestModB"]) && Value(app, "TestModB", "style") == "3", "applied at last", () => State(app, overlay), 30);
    }
}
