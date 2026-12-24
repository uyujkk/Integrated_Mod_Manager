using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// State slots on the synthetic test data (OverlaySamples: TestModA's Battle, Casual and Everyday slots), written before
// stage J finish step 6 moves the slot code out of the window, to pin what restoring, capturing and switching from the
// overlay write. Only the test's own d3dx_user.ini changes; the reload key (F10) goes to TestTargetWindow only.
public sealed class StateSlotTests
{
    private static string UserIni(AppSession app) => Path.Combine(app.TestData, "Loader", "d3dx_user.ini");

    private static string Value(AppSession app, string mod, string variable)
    {
        string prefix = $@"$\Mods\{mod}\mod.ini\{variable} = ";
        return File.ReadAllLines(UserIni(app)).Single(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))[prefix.Length..].Trim();
    }

    private static void AssertOthersUntouched(AppSession app)
    {
        // Not part of TestModA's slots: never written.
        Assert.Equal("55", Value(app, "TestModA", "temporary"));
        Assert.Equal("2", Value(app, "TestModB", "style"));
        Assert.Equal("88", Value(app, "Unrelated", "hair"));
    }

    // TestModA's slots as capturing saves them: the variable with its "$". (OverlaySamples' slots leave the "$" out,
    // which the loader-state engine refuses; Workspace_AnUnsupportedSlotIsRefusedAndNothingIsWritten pins that.)
    private static void ValidSlots(JsonObject shell, AppSession app)
    {
        OverlaySamples.Apply(shell, app);
        foreach (JsonNode? slot in shell["ModPersistentSlots"]!.AsArray())
            foreach (JsonNode? value in slot!["Values"]!.AsArray())
                value!["Variable"] = "$" + (string?)value["Variable"];
    }

    private static int SlotCount(AppSession app, string mod)
        => app.ReadSaved()["ModPersistentSlots"]!.AsArray().Count(slot => (string?)slot!["ModRelativePath"] == @"TestCharacter\" + mod);

    private static JsonNode? Slot(AppSession app, string name)
        => app.ReadSaved()["ModPersistentSlots"]!.AsArray().FirstOrDefault(slot => (string?)slot!["Name"] == name);

    private static void WaitUntil(Func<bool> condition, string what, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + LastSeen());
            Thread.Sleep(100);
        }
    }

    // What the last overlay check read, for a timeout's message.
    [ThreadStatic] private static string? _lastSeen;

    private static string LastSeen() => _lastSeen is null ? string.Empty : " (last seen: " + _lastSeen + ")";

    private static AppSession StartOnSlots(bool validSlots = true)
    {
        AppSession app = AppSession.Configured((shell, session) =>
        {
            if (validSlots) ValidSlots(shell, session);
            else OverlaySamples.Apply(shell, session);
            shell["CurrentPrimarySection"] = "repository";
        }).Start();
        try
        {
            app.Resize(1600, 1000);
            app.InvokeByName("TestCharacter");
            // The list item holds the Mod's name as text.
            AutomationElement? mod = app.FindByName("TestModA", TimeSpan.FromSeconds(10));
            while (mod is not null && mod.ControlType != ControlType.ListItem) mod = mod.Parent;
            Assert.NotNull(mod);
            mod.Patterns.SelectionItem.Pattern.Select();
            app.Find("PersistentSlotsTab", TimeSpan.FromSeconds(10)).Patterns.SelectionItem.Pattern.Select();
            WaitUntil(() => app.Find("PersistentSlotStatusTextBlock").Name.Contains("TestModA", StringComparison.Ordinal), "TestModA's slots");
            return app;
        }
        catch
        {
            // A session that never reached the test's "using" would keep the overlay hotkey for the next tests.
            app.Dispose();
            throw;
        }
    }

    private static void ChooseSlot(AppSession app, string name)
    {
        ComboBox combo = app.Find("PersistentSlotComboBox").AsComboBox();
        combo.Expand();
        Thread.Sleep(400);
        combo.Items.First(item => item.Name.StartsWith(name + " ·", StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        combo.Collapse();
        Thread.Sleep(500);
    }

    // Renaming and updating the selected slot are buttons beside the slot list (once only under "More…").
    [Fact]
    public void Workspace_TheSelectedSlotIsRenamedWithTheButtonBesideTheList()
    {
        using AppSession app = StartOnSlots();
        ChooseSlot(app, "Battle");
        Assert.True(app.Find("UpdatePersistentSlotButton").IsEnabled);
        Assert.Equal(app.Text("PersistentVariants.UpdateSelectedSlot"), app.Find("UpdatePersistentSlotButton").Name);

        AppSession.Invoke(app.Find("RenamePersistentSlotButton"));
        app.Find("PromptTextBox", TimeSpan.FromSeconds(10)).Patterns.Value.Pattern.SetValue("Battle renamed");
        AppSession.Invoke(app.FindByName(app.Text("Dialogs.Rename")));
        WaitUntil(() => Slot(app, "Battle renamed") is not null, "the slot renamed");
        Assert.Null(Slot(app, "Battle"));
        app.AssertNoErrors();
    }

    [Fact]
    public void Workspace_TheSlotListHasTheDefaultAndSavedSlots()
    {
        using AppSession app = StartOnSlots();
        ComboBox combo = app.Find("PersistentSlotComboBox").AsComboBox();
        combo.Expand();
        Thread.Sleep(400);
        string[] items = combo.Items.Select(item => item.Name).ToArray();
        combo.Collapse();
        // The Default slot is seeded from the Mod's own values; the active slot is marked.
        Assert.Equal(4, items.Length);
        Assert.StartsWith(app.Text("PersistentSlots.DefaultSlotName") + " ·", items[0]);
        Assert.Contains(items, item => item.StartsWith("Everyday ·", StringComparison.Ordinal) && item.EndsWith(" · 当前", StringComparison.Ordinal));
        // Each deployed Mod gets its Default slot: TestModA's three plus its Default, and TestModB's Default.
        Assert.Equal(4, SlotCount(app, "TestModA"));
        Assert.Equal(1, SlotCount(app, "TestModB"));
        app.AssertNoErrors();
    }

    [Fact]
    public void Workspace_RestoreWritesOnlyTheSlotsValuesAndMarksItCurrent()
    {
        using AppSession app = StartOnSlots();
        ChooseSlot(app, "Battle");
        AppSession.Invoke(app.Find("RestorePersistentRuntimeButton"));
        app.FindByName(app.Text("Common.IHaveFullyClosedTheGame"), TimeSpan.FromSeconds(10)).Patterns.Toggle.Pattern.Toggle();
        AppSession.Invoke(app.Find("PrimaryButton"));

        WaitUntil(() => Value(app, "TestModA", "hair") == "2", "hair written");
        Assert.Equal("1", Value(app, "TestModA", "coat"));
        AssertOthersUntouched(app);
        WaitUntil(() => Slot(app, "Battle")?["ActivatedAtUtc"] is not null, "Battle marked as the current slot");
        Assert.False(File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly));
        app.AssertNoErrors();
    }

    [Fact]
    public void Workspace_AnUnsupportedSlotIsRefusedAndNothingIsWritten()
    {
        using AppSession app = StartOnSlots(validSlots: false);
        string before = File.ReadAllText(UserIni(app));
        ChooseSlot(app, "Battle");
        AppSession.Invoke(app.Find("RestorePersistentRuntimeButton"));
        app.FindByName(app.Text("PersistentSlots.RestoreFailedCheckBackups"), TimeSpan.FromSeconds(10));
        AppSession.Invoke(app.Find("CloseButton"));

        Assert.Equal(before, File.ReadAllText(UserIni(app)));
        Assert.Null(Slot(app, "Battle")!["ActivatedAtUtc"]);
        app.AssertNoErrors();
    }

    [Fact]
    public void Workspace_CaptureSavesTheDeclaredPersistentValues()
    {
        using AppSession app = StartOnSlots();
        AppSession.Invoke(app.Find("CapturePersistentSlotButton"));
        app.Find("PromptTextBox", TimeSpan.FromSeconds(10)).Patterns.Value.Pattern.SetValue("Pinned");
        AppSession.Invoke(app.Find("PrimaryButton"));

        WaitUntil(() => Slot(app, "Pinned") is not null, "the new slot saved");
        JsonArray values = Slot(app, "Pinned")!["Values"]!.AsArray();
        // Only the Mod's "global persist" variables, with the values d3dx_user.ini has now.
        Assert.Equal(["$coat=0", "$hair=1"], values.Select(value => $"{value!["Variable"]}={value["Value"]}").Order().ToArray());
        Assert.Equal(5, SlotCount(app, "TestModA"));
        AssertOthersUntouched(app);
        app.AssertNoErrors();
    }

    private static Window OpenOverlay(AppSession app)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        // The slots are on the Presets page (OV-03).
        AppSession.ShowOverlayPage(overlay!, "OverlayPresetsTab");
        return overlay!;
    }

    // A result is behind the status icon; a failure is in the notice above the save button.
    private static string StatusText(Window overlay)
    {
        if (overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayStatusBar")) is { IsOffscreen: false } bar)
            return "error: " + string.Join(" ", bar.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(text => text.Properties.Name.ValueOrDefault));
        return overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayStatusButton"))?.HelpText ?? string.Empty;
    }

    // OV-02: with slots saved and hot switching off, the overlay says so and turns it on in one click. That is the
    // Shortcuts page's setting, saved; it only lists the slots: nothing is written and no key is sent.
    [Fact]
    public void Overlay_WithSlotsSavedAndSwitchingOffOneClickTurnsItOnAndSendsNothing()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            shell["OverlaySlotSwitchEnabled"] = false;
        }).Start();
        string before = File.ReadAllText(UserIni(app));
        Window overlay = OpenOverlay(app);
        AutomationElement header = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySlotHeader"), "slot header");
        // The three samples and the Mod's automatic default slot.
        Assert.Equal(string.Format(app.Text("Overlay.SlotsSwitchingOff"), SlotCount(app, "TestModA")), header.Properties.Name.ValueOrDefault);
        Assert.Null(overlay.FindFirstDescendant(cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button))));

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySlotSwitchOnButton"), "turn-on button"));

        AppSession.FindIn(overlay, cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)), "Battle slot");
        app.WaitForSaved(shell => (bool?)shell["OverlaySlotSwitchEnabled"] == true, "Slot switching should be saved as on");
        Assert.Equal(before, File.ReadAllText(UserIni(app)));
        Assert.Null(Slot(app, "Battle")!["ActivatedAtUtc"]);
        app.AssertNoErrors();
    }

    // OV-02: turning slot switching on in the overlay is the Shortcuts page's switch: the page shows it on, it is still on
    // after a restart, and turning it off on the page takes the slots out of the open overlay again.
    [Fact]
    public void Overlay_SlotSwitchingTurnedOnThereFollowsThePageAndARestart()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            shell["OverlaySlotSwitchEnabled"] = false;
        }).Start();
        Window overlay = OpenOverlay(app);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySlotSwitchOnButton"), "turn-on button"));
        app.WaitForSaved(shell => (bool?)shell["OverlaySlotSwitchEnabled"] == true, "Slot switching should be saved as on");

        app.Restart();
        overlay = OpenOverlay(app);
        AppSession.FindIn(overlay, cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)), "Battle slot after the restart");
        Assert.Null(overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlaySlotSwitchOnButton")));

        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        app.FindByName(string.Format(app.Text("ShortcutPanel.ReadBindingsInGameConditionsAre"), 2), TimeSpan.FromSeconds(15));
        app.Expand("ShortcutsSlotsExpander");
        AutomationElement toggle = app.Find("ShortcutSlotSwitchToggle", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(toggle);
        Assert.Equal(ToggleState.On, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
        toggle.Patterns.Toggle.Pattern.Toggle();

        string switchedOff = string.Format(app.Text("Overlay.SlotsSwitchingOff"), SlotCount(app, "TestModA"));
        WaitUntil(() => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlaySlotHeader"))?.Properties.Name.ValueOrDefault == switchedOff
            && overlay.FindFirstDescendant(cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button))) is null,
            "the overlay without its slots once switching is off on the page");
        AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySlotSwitchOnButton"), "turn-on button again");
        app.WaitForSaved(shell => (bool?)shell["OverlaySlotSwitchEnabled"] == false, "Slot switching should be saved as off");
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_ASlotButtonWithoutSendingChangesNothing()
    {
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        string before = File.ReadAllText(UserIni(app));
        Window overlay = OpenOverlay(app);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)), "Battle slot"));

        WaitUntil(() => StatusText(overlay) == app.Text("HotReload.NotArmed"), "the not-armed hint");
        Assert.Equal(before, File.ReadAllText(UserIni(app)));
        Assert.Null(Slot(app, "Battle")!["ActivatedAtUtc"]);
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_ASlotButtonWritesTheSlotAndSendsTheReloadKey()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(ValidSlots).Start();
        Window overlay = OpenOverlay(app);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRefreshTargetsButton"), "refresh windows"));
        ComboBox picker = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTargetPicker"), "target picker").AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        AutomationElement send = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySendSwitch"), "send switch");
        send.Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => send.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, "sending on");

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)), "Battle slot"));

        string expected = "Battle · " + app.Text("HotReload.ReloadSent");
        WaitUntil(() => (_lastSeen = StatusText(overlay)) == expected, "the reload sent");
        Assert.Equal("2", Value(app, "TestModA", "hair"));
        Assert.Equal("1", Value(app, "TestModA", "coat"));
        AssertOthersUntouched(app);
        Assert.NotNull(Slot(app, "Battle")!["ActivatedAtUtc"]);
        // Read-only only while the loader reloads.
        WaitUntil(() => !File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly), "d3dx_user.ini writable again", 20);
        app.AssertNoErrors();
    }

    // Chooses the test target window in the overlay and turns sending on.
    private static void ArmTarget(Window overlay)
    {
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRefreshTargetsButton"), "refresh windows"));
        ComboBox picker = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTargetPicker"), "target picker").AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        AutomationElement send = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySendSwitch"), "send switch");
        if (send.Patterns.Toggle.Pattern.ToggleState.Value != ToggleState.On) send.Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => send.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, "sending on");
    }

    // The overlay's apply bar (OV-08): its title is "<slot> · <stage>", its help text the message.
    private static (string Title, string Message) HotApplyBar(Window overlay)
        => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayHotApplyBar")) is { } bar
            ? (bar.Properties.Name.ValueOrDefault ?? string.Empty, bar.Properties.HelpText.ValueOrDefault ?? string.Empty)
            : (string.Empty, string.Empty);

    private static AutomationElement? RetryReloadButton(Window overlay)
        => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayRetryReloadButton")) is { IsOffscreen: false } button ? button : null;

    // OV-08: F10 out and the file kept is as far as the overlay can tell; it asks to check in game and offers no retry.
    [Fact]
    public void Overlay_ASentReloadAsksToCheckInGameWithoutClaimingItApplied()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(ValidSlots).Start();
        Window overlay = OpenOverlay(app);
        ArmTarget(overlay);

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)), "Battle slot"));

        string title = "Battle · " + app.Text("Overlay.HotApplyCheckInGame");
        WaitUntil(() => (_lastSeen = HotApplyBar(overlay).Title) == title, "the check-in-game stage");
        Assert.Equal(app.Text("Overlay.HotApplyCheckInGameText"), HotApplyBar(overlay).Message);
        Assert.Null(RetryReloadButton(overlay));
        Assert.Equal("2", Value(app, "TestModA", "hair"));
        app.AssertNoErrors();
    }

    // OV-23: a hotkey switches to the previous slot from the game window: its values are written and F10 is sent once the
    // hotkey's own Ctrl and Alt are up. Held down, it switches once.
    [Fact]
    public void Overlay_AHotkeySwitchesToThePreviousSlotOnce_AndRefreshesTheGame()
    {
        string keys = Path.Combine(Path.GetTempPath(), "imm-ui-keys-" + Guid.NewGuid().ToString("N") + ".txt");
        using var target = TestTargetWindow.Start(keys);
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            ValidSlots(shell, session);
            shell["OverlayActionHotkeys"] = new JsonArray(new JsonObject { ["Action"] = 3, ["Modifiers"] = 7, ["Key"] = 0x75 },
                new JsonObject { ["Action"] = 8, ["Modifiers"] = 7, ["Key"] = 0x76 });
        }).Start();
        Window overlay = OpenOverlay(app);
        ArmTarget(overlay);
        var panel = overlay.BoundingRectangle;
        TestTargetWindow.BringToFront(panel.Left > 700 ? panel.Left - 660 : panel.Right + 40, panel.Top + 60);
        _lastSeen = TestTargetWindow.InFront();
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front");
        Thread.Sleep(600);

        // By name before "Everyday", the current one, comes "Casual".
        using (Keyboard.Pressing(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT))
        {
            Keyboard.Press(VirtualKeyShort.F6);
            Thread.Sleep(900);
            Keyboard.Release(VirtualKeyShort.F6);
        }
        string title = "Casual · " + app.Text("Overlay.HotApplyCheckInGame");
        WaitUntil(() => (_lastSeen = HotApplyBar(overlay).Title) == title, "the switch by hotkey");
        Assert.Equal("0", Value(app, "TestModA", "hair"));
        Assert.Equal(1, TestTargetWindow.KeysIn(keys).Count(key => key == "F10"));
        Thread.Sleep(1500);
        Assert.Equal(title, HotApplyBar(overlay).Title);

        // The random slot's hotkey (OV-33) does the same with a slot that is not the current one.
        WaitUntil(() => !File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly), "ready for the next", 20);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT, VirtualKeyShort.F7);
        WaitUntil(() => (_lastSeen = HotApplyBar(overlay).Title) != title && _lastSeen.EndsWith(" · " + app.Text("Overlay.HotApplyCheckInGame"), StringComparison.Ordinal),
            "a random slot by hotkey");
        Assert.Equal(2, TestTargetWindow.KeysIn(keys).Count(key => key == "F10"));
        AssertOthersUntouched(app);
        app.AssertNoErrors();
        File.Delete(keys);
    }

    // OV-33: the random slot button goes through the Mod's other slots, each once, and changes values only: no file of the
    // loader's Mods folder is written.
    [Fact]
    public void Overlay_ARandomSlotIsAnotherEachTime_AndDeploysNothing()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(ValidSlots).Start();
        string mods = Path.Combine(app.TestData, "Loader", "Mods");
        string Deployed() => string.Join("|", new DirectoryInfo(mods).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .Select(entry => entry.FullName + entry.LastWriteTimeUtc.Ticks + entry.CreationTimeUtc.Ticks).Order(StringComparer.Ordinal));
        string before = Deployed();
        Window overlay = OpenOverlay(app);
        ArmTarget(overlay);
        AutomationElement shuffle = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySlotShuffle"), "the random slot button");

        // Everyday is the current one; Battle, Casual and the automatic Default slot come before it does again.
        string check = " · " + app.Text("Overlay.HotApplyCheckInGame");
        var picks = new List<string> { "Everyday" };
        for (int turn = 0; turn < 3; turn++)
        {
            WaitUntil(() => shuffle.IsEnabled && !File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly), "ready for the next", 20);
            Thread.Sleep(400);
            shuffle.Click();
            WaitUntil(() => (_lastSeen = HotApplyBar(overlay).Title).EndsWith(check, StringComparison.Ordinal) && _lastSeen != picks[^1] + check, "another slot", 20);
            picks.Add(_lastSeen![..^check.Length]);
        }
        Assert.Equal(4, picks.Distinct().Count());
        Assert.Equal(before, Deployed());
        AssertOthersUntouched(app);
        app.AssertNoErrors();
    }

    // OV-08: F10 that did not go out (the window closed) is a failure, not "applied"; the values stay written and
    // "Send F10 again" sends only the key, without writing the file again.
    [Fact]
    public void Overlay_AReloadKeyThatDidNotGoOutIsSentAgainWithoutWriting()
    {
        using AppSession app = AppSession.Configured(ValidSlots).Start();
        Window overlay = OpenOverlay(app);
        using (TestTargetWindow.Start())
        {
            ArmTarget(overlay);
        }
        Thread.Sleep(500);

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)), "Battle slot"));

        string failed = "Battle · " + app.Text("Overlay.HotApplyFailed");
        WaitUntil(() => (_lastSeen = HotApplyBar(overlay).Title) == failed, "the failed stage");
        string keyNotSent = app.Text("HotReload.KeyNotSent");
        Assert.StartsWith(keyNotSent[..keyNotSent.IndexOf("{0}", StringComparison.Ordinal)], HotApplyBar(overlay).Message);
        Assert.NotNull(RetryReloadButton(overlay));
        Assert.Null(Slot(app, "Battle")!["ActivatedAtUtc"]);
        Assert.Null(app.ReadSaved()["OverlayRecentUses"]);
        // Written all the same: only F10 is missing.
        Assert.Equal("2", Value(app, "TestModA", "hair"));
        WaitUntil(() => !File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly), "d3dx_user.ini writable again", 20);
        DateTime written = File.GetLastWriteTimeUtc(UserIni(app));

        using var target = TestTargetWindow.Start();
        ArmTarget(overlay);
        AppSession.Invoke(RetryReloadButton(overlay)!);

        string check = "Battle · " + app.Text("Overlay.HotApplyCheckInGame");
        WaitUntil(() => (_lastSeen = HotApplyBar(overlay).Title) == check, "the check-in-game stage after the retry", 20);
        Assert.Equal(written, File.GetLastWriteTimeUtc(UserIni(app)));
        Assert.NotNull(Slot(app, "Battle")!["ActivatedAtUtc"]);
        // OV-06: listed as recently used only now that the key went out.
        JsonNode recent = Assert.Single(app.ReadSaved()["OverlayRecentUses"]!.AsArray())!;
        Assert.Equal((string?)Slot(app, "Battle")!["Id"], (string?)recent["PresetId"]);
        Assert.Equal(@"TestCharacter\TestModA", (string?)recent["ModPath"]);
        AssertOthersUntouched(app);
        app.AssertNoErrors();
    }
}
