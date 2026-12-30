using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// What the overlay's and the Shortcuts page's actions do, written before stage J finish step 8b moves the shortcut and
// overlay code out of the window: sending a binding, saving presets from the overlay, the slot picture gallery,
// character follow without a region, and reading a Mod's bindings from its files. Only the test's own copy changes;
// keys, the reload key (F10) included, go to TestTargetWindow only.
public sealed class ShortcutActionTests
{
    private static string UserIni(AppSession app) => Path.Combine(app.TestData, "Loader", "d3dx_user.ini");

    private static void WaitUntil(Func<bool> condition, string what, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    // TestModA's slots with the "$" capturing saves (as StateSlotTests.ValidSlots).
    private static void ValidSlots(JsonObject shell, AppSession app)
    {
        OverlaySamples.Apply(shell, app);
        foreach (JsonNode? slot in shell["ModPersistentSlots"]!.AsArray())
            foreach (JsonNode? value in slot!["Values"]!.AsArray())
                value!["Variable"] = "$" + (string?)value["Variable"];
    }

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

    // A result is behind the status icon; a failure is in the notice above the save button.
    private static string StatusText(Window overlay)
    {
        if (overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayStatusBar")) is { IsOffscreen: false } bar)
            return "error: " + string.Join(" ", bar.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(text => text.Properties.Name.ValueOrDefault));
        return overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayStatusButton"))?.HelpText ?? string.Empty;
    }

    private static void ArmOnTestWindow(Window overlay)
    {
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRefreshTargetsButton"), "refresh windows"));
        ComboBox picker = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTargetPicker"), "target picker").AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        AutomationElement send = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySendSwitch"), "send switch");
        send.Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => send.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On, "sending on");
    }

    private static void ChooseSaveMenuItem(AppSession app, Window overlay, string textKey)
    {
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        AutomationElement save = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySavePresetButton"), "save preset button");
        save.Patterns.ExpandCollapse.Pattern.Expand();
        Thread.Sleep(500);
        AutomationElement item = AppSession.FindIn(overlay, cf => cf.ByName(app.Text(textKey)).And(cf.ByControlType(ControlType.MenuItem)), textKey);
        AppSession.Invoke(item);
    }

    // The test window writes nothing after F10, so the overlay asks whether to save from d3dx_user.ini as it is.
    private static void ReadTheExistingFile(AppSession app, Window overlay)
    {
        AutomationElement? read = null;
        WaitUntil(() => (read = overlay.FindFirstDescendant(cf => cf.ByName(app.Text("ShortcutCapture.ReadExisting")).And(cf.ByControlType(ControlType.Button)))) is not null,
            "the read-existing question", 20);
        AppSession.Invoke(read!);
    }

    [Fact]
    public void Overlay_ABindingIsSentToTheChosenWindow()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        Window overlay = OpenOverlay(app);
        ArmOnTestWindow(overlay);
        AutomationElement hair = AppSession.FindIn(overlay, cf => cf.ByControlType(ControlType.Button).And(cf.ByName("H", FlaUI.Core.Definitions.PropertyConditionFlags.MatchSubstring)), "the H binding");
        Assert.StartsWith("H · ", hair.Name, StringComparison.Ordinal);
        string before = File.ReadAllText(UserIni(app));

        AppSession.Invoke(hair);

        string seen = string.Empty;
        WaitUntil(() => (seen = StatusText(overlay)).StartsWith("H · ", StringComparison.Ordinal), "the send report");
        Assert.DoesNotContain("error:", seen, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(UserIni(app)));
        app.AssertNoErrors();
    }

    // Asked for by a user: there is no pause to keep between clicks. Each one is a press of its own, also while the one before
    // is still being sent.
    [Fact]
    public void Overlay_FastClicksAreAllSent_OnePressEach()
    {
        string log = Path.Combine(Path.GetTempPath(), "imm-ui-keys-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            using var target = TestTargetWindow.Start(keyLog: log);
            using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
            Window overlay = OpenOverlay(app);
            ArmOnTestWindow(overlay);
            AutomationElement hair = AppSession.FindIn(overlay, cf => cf.ByControlType(ControlType.Button).And(cf.ByName("H", FlaUI.Core.Definitions.PropertyConditionFlags.MatchSubstring)), "the H binding");
            var invoke = hair.Patterns.Invoke.Pattern;
            for (int click = 0; click < 5; click++)
            {
                invoke.Invoke();
                Thread.Sleep(60);
            }
            int Presses() => TestTargetWindow.KeysIn(log).Count(line => line == "H");
            WaitUntil(() => Presses() >= 5, $"five presses, {StatusText(overlay)}");
            Thread.Sleep(1000);
            Assert.Equal(5, Presses());
            Assert.DoesNotContain("error:", StatusText(overlay), StringComparison.Ordinal);
            app.AssertNoErrors();
        }
        finally { File.Delete(log); }
    }

    // Keep the pointer gesture held until both clicks have actually arrived with exactly the requested modifiers.
    [Theory]
    [InlineData("h", "None/H")]
    [InlineData("ctrl l", "Control/L")]
    [InlineData("alt 5", "Alt/D5")]
    public void Overlay_ClicksWorkBeforeAltIsReleased(string binding, string expected)
    {
        string log = Path.Combine(Path.GetTempPath(), "imm-ui-keys-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            using var target = TestTargetWindow.Start(keyLog: log, chords: true);
            using AppSession app = AppSession.Configured((shell, session) =>
            {
                OverlaySamples.Apply(shell, session);
                foreach (string root in new[] { @"ModRepository\TestCharacter", @"Loader\Mods" })
                {
                    string ini = Path.Combine(session.TestData, root, "TestModA", "mod.ini");
                    File.WriteAllText(ini, File.ReadAllText(ini).Replace("key = h", "key = " + binding));
                }
            }).Start();
            Window overlay = OpenOverlay(app);
            ArmOnTestWindow(overlay);
            string key = binding.Split(' ')[^1].ToUpperInvariant();
            AutomationElement hair = AppSession.FindIn(overlay, cf => cf.ByControlType(ControlType.Button).And(cf.ByName(key + " · ", FlaUI.Core.Definitions.PropertyConditionFlags.MatchSubstring)), "the binding");
            HeldAlt held = new();
            try
            {
                hair.Patterns.Invoke.Pattern.Invoke();
                hair.Patterns.Invoke.Pattern.Invoke();
                Assert.True(SpinWait.SpinUntil(() => TestTargetWindow.KeysIn(log).Count(line => line == expected) >= 2, 5000), "Received " + string.Join(", ", TestTargetWindow.KeysIn(log)) + " " + StatusText(overlay));
                Thread.Sleep(500);
                Assert.True((GetAsyncKeyState(0x12) & 0x8000) != 0, "Alt must still be down");
                Assert.DoesNotContain("error:", StatusText(overlay), StringComparison.Ordinal);
            }
            finally { held.Dispose(); }
            Thread.Sleep(400);
            Assert.Equal([expected, expected], TestTargetWindow.KeysIn(log).Where(line => line.EndsWith(expected[expected.IndexOf('/')..], StringComparison.Ordinal)));
            app.AssertNoErrors();
        }
        finally { File.Delete(log); }
    }

    // Alt as a hand holds it: the keyboard presses it again every 33 ms. Reported from the game, where every click failed.
    private sealed class HeldAlt : IDisposable
    {
        private readonly CancellationTokenSource _up = new();
        private readonly Thread _keyboard;

        public HeldAlt()
        {
            Keyboard.Press(VirtualKeyShort.ALT);
            _keyboard = new(() => { while (!_up.Token.WaitHandle.WaitOne(33)) Keyboard.Press(VirtualKeyShort.ALT); });
            _keyboard.Start();
            Thread.Sleep(300);
        }

        public void Dispose()
        {
            _up.Cancel();
            _keyboard.Join();
            Keyboard.Release(VirtualKeyShort.ALT);
            _up.Dispose();
        }
    }

    // Asked for by a user: in the open world, where Alt shows the pointer, a Mod's keys are the game's too. An EFF switch
    // clicked then changes by its value; only the reload key reaches the game. Without Alt its key is sent as before.
    [Fact]
    public void Overlay_AnEffSwitchClickedWithAltHeldSendsNoneOfItsKeys()
    {
        string log = Path.Combine(Path.GetTempPath(), "imm-ui-keys-" + Guid.NewGuid().ToString("N") + ".txt"), plugin = string.Empty;
        using var done = new CancellationTokenSource();
        Thread? eff = null;
        try
        {
            using var target = TestTargetWindow.Start(keyLog: log, chords: true, pullsPointer: true);
            using AppSession app = AppSession.Configured((shell, session) =>
            {
                plugin = Path.Combine(session.TestData, "Endfield Game", "plugin");
                string library = Path.Combine(session.TestData, "EffRepository");
                foreach (string folder in new[] { Path.Combine(library, "TestCharacter", "Coat"), Path.Combine(plugin, "mods", "Coat") })
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "mod.ini"), "[Mod]\nformat=3\nid=Test_Coat\ncontrols=ini\n\n[Constants]\npersist $style=0\n\n[KeyStyle]\nkey=Ctrl+Shift+1\ntype=cycle\n"
                        + "$style=0,1,2\nlabel=skirt\n\n[ReplaceCoat]\ntarget.path=assets/a.prefab\ntarget.asset=Coat\n");
                }
                File.WriteAllText(Path.Combine(plugin, "eff.ini"), "[Hotkeys]\nreload=F10\n");
                shell["Repositories"]!.AsArray().Add(new JsonObject
                {
                    ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = library, ["TargetPath"] = Path.Combine(plugin, "mods"),
                    ["PersistentUserIniPath"] = Path.Combine(plugin, "eff.ini"), ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield",
                    ["OnlineCategoryId"] = "42770"
                });
                shell["SelectedRepositoryId"] = "ui-eff";
                shell["CopyDeployments"] = new JsonArray(new JsonObject
                {
                    ["RepositoryId"] = "ui-eff", ["SourceRelativePath"] = @"TestCharacter\Coat", ["DeployedPath"] = Path.Combine(plugin, "mods", "Coat"), ["Origin"] = "Copied"
                });
            }).Start();
            string state = Path.Combine(plugin, "mods", "Coat", "state.ini"), style = string.Empty;
            int away = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var heard = new System.Collections.Concurrent.ConcurrentQueue<string>();
            // EFF's part: it answers each reload key in its log, and saves what the key in the mod.ini it has read sets.
            eff = new(() =>
            {
                string loaded = string.Empty;
                for (int answered = 0; !done.Token.WaitHandle.WaitOne(30);)
                    foreach (string key in TestTargetWindow.KeysIn(log).Skip(answered).ToArray())
                    {
                        answered++;
                        heard.Enqueue($"{clock.ElapsedMilliseconds} {key}{(File.Exists(Path.Combine(plugin, "mods", "Coat", "mod.ini")) ? string.Empty : " without mod.ini")}");
                        if (key.EndsWith("/F10", StringComparison.Ordinal))
                        {
                            string ini = Path.Combine(plugin, "mods", "Coat", "mod.ini");
                            if (!File.Exists(ini)) away++;
                            loaded = File.Exists(ini) ? File.ReadAllText(ini) : string.Empty;
                            File.AppendAllText(Path.Combine(plugin, "eff_log.txt"), $"[DEMAND-F10-COMMIT] generation={answered} changed=1 owners=0\n");
                        }
                        else if (key.EndsWith("/F24", StringComparison.Ordinal) && loaded.Contains("key=F24", StringComparison.Ordinal))
                            File.WriteAllLines(state, ["; EFF Mod ID: Test_Coat", "[Values]", .. loaded.Split("\n[").Where(section => section.Contains("key=F24", StringComparison.Ordinal))
                                .Select(section => section.Split('\n').Single(line => line.StartsWith('$')))]);
                    }
            });
            eff.Start();
            Window overlay = OpenOverlay(app);
            ArmOnTestWindow(overlay);
            AppSession.ShowOverlayPage(overlay, "OverlayKeysTab");
            Assert.Equal(app.Text("Eff.WorldKeysNote"), AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayWorldKeysNote"), "the note on the keys").Name);
            AutomationElement skirt = AppSession.FindIn(overlay, cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Ctrl+Shift+1 · ", PropertyConditionFlags.MatchSubstring)), "the switch");
            app.Capture("eff-keys-note");
            bool OwnFileIsBack() => File.Exists(Path.Combine(plugin, "mods", "Coat", "mod.ini")) && !File.ReadAllText(Path.Combine(plugin, "mods", "Coat", "mod.ini")).Contains("F24", StringComparison.Ordinal);
            string Style() => File.Exists(state) ? File.ReadAllLines(state).LastOrDefault(line => line.StartsWith("$style=", StringComparison.Ordinal)) ?? string.Empty : string.Empty;

            System.Drawing.Rectangle row = skirt.BoundingRectangle;
            var place = new System.Drawing.Point(row.Left + row.Width / 3, row.Top + row.Height / 2);
            using (new HeldAlt())
            {
                Mouse.Position = place;
                skirt.Patterns.Invoke.Pattern.Invoke();
                skirt.Patterns.Invoke.Pattern.Invoke();
                WaitUntil(() => (style = Style()) == "$style=2" && StatusText(overlay).Contains(app.Text("Eff.ReloadConfirmed"), StringComparison.Ordinal), $"both steps, {style}, {StatusText(overlay)}");
                // The game pulls the pointer to its middle for each reload key, also when Alt is back already. Reported from the game.
                Thread.Sleep(1000);
                System.Drawing.Point now = Mouse.Position;
                Assert.True(Math.Abs(now.X - place.X) <= 3 && Math.Abs(now.Y - place.Y) <= 3, $"the pointer is at {now} instead of {place}");
                // The character stays as it is on the screen: its Mod is never out of EFF's sight. The app gives EFF a second to save
                // before it takes the Mod out after all, and on a slow test machine this EFF can need longer, so another step may show it.
                for (int more = 0; away > 0 && more < 4; more++)
                {
                    away = 0;
                    string was = Style();
                    skirt.Patterns.Invoke.Pattern.Invoke();
                    WaitUntil(() => Style() is { Length: > 0 } step && step != was && OwnFileIsBack(), "another step after " + was);
                    Thread.Sleep(1500);
                }
            }
            string sent = Path.Combine(app.AppFolder, "diagnostics", "shortcut-input.jsonl");
            WaitUntil(() => File.ReadAllLines(sent).Any(line => line.Contains("\"PointerPutBack\":", StringComparison.Ordinal)), "the note on the pointer");
            Assert.DoesNotContain(File.ReadAllLines(sent), line => line.Contains("\"PointerPutBack\":0,", StringComparison.Ordinal));
            Assert.True(away == 0, "The Mod was out of sight: " + string.Join(", ", heard));
            WaitUntil(OwnFileIsBack, "the Mod's own mod.ini");
            Assert.DoesNotContain(TestTargetWindow.KeysIn(log), line => line.EndsWith("/D1", StringComparison.Ordinal) || line.EndsWith("/ShiftKey", StringComparison.Ordinal) || line.EndsWith("/ControlKey", StringComparison.Ordinal));

            skirt.Patterns.Invoke.Pattern.Invoke();
            WaitUntil(() => TestTargetWindow.KeysIn(log).Contains("Shift, Control/D1"), "the key itself without Alt: " + string.Join(", ", TestTargetWindow.KeysIn(log)));
            app.AssertNoErrors();
        }
        finally
        {
            done.Cancel();
            eff?.Join();
            File.Delete(log);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    // OV-03: the Mods, Presets and Keys pages share the Mod, the window and sending at the top. Switching pages, also in
    // the compact view, changes none of them, choosing a Mod on the Mods page deploys nothing, and the keys still send.
    [Fact]
    public void Overlay_PagesKeepTheModWindowAndSendingAndTheKeysStillSend()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        Window overlay = OpenOverlay(app);
        ArmOnTestWindow(overlay);
        const string ModA = @"TestCharacter\TestModA", ModB = @"TestCharacter\TestModB";
        string deployments = app.ReadSaved()["CopyDeployments"]!.ToJsonString();
        AutomationElement? Key() => overlay.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("H · ", PropertyConditionFlags.MatchSubstring)));
        AutomationElement? BattleSlot() => overlay.FindFirstDescendant(cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)));
        string ChosenMod() => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModPicker"), "Mod picker").AsComboBox().SelectedItem?.Name ?? string.Empty;
        void AssertArmed()
        {
            ComboBox picker = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTargetPicker"), "target picker").AsComboBox();
            Assert.Contains(TestTargetWindow.Title, picker.SelectedItem?.Name ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(ToggleState.On, AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlaySendSwitch"), "send switch").Patterns.Toggle.Pattern.ToggleState.Value);
        }

        // The keys first, as before the pages; the slots are on Presets, the keys only on Keys.
        Assert.NotNull(Key());
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        WaitUntil(() => BattleSlot() is not null && Key() is null, "the slots without the keys");
        AssertArmed();

        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        AutomationElement[] mods = overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem"));
        Assert.Equal(["TestModA", "TestModB"], mods.Select(mod => mod.Name).ToArray());
        AppSession.Invoke(mods[1]);
        WaitUntil(() => ChosenMod() == ModB, "TestModB chosen on the Mods page");
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("TestModA")), "TestModA"));
        WaitUntil(() => ChosenMod() == ModA, "TestModA chosen again");
        AssertArmed();
        Assert.Equal(deployments, app.ReadSaved()["CopyDeployments"]!.ToJsonString());

        // The compact view keeps the pages and its way back in the ⋯ menu.
        AppSession.Invoke(SmokeTests.OverlayMenuItem(app, overlay, "OverlayCompactButton"));
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        WaitUntil(() => BattleSlot() is not null, "the slots in the compact view");
        AppSession.ShowOverlayPage(overlay, "OverlayKeysTab");
        WaitUntil(() => Key() is not null, "the keys in the compact view");
        AppSession.Invoke(SmokeTests.OverlayMenuItem(app, overlay, "OverlayCompactButton"));
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        AssertArmed();

        AppSession.Invoke(Key()!);
        string seen = string.Empty;
        WaitUntil(() => (seen = StatusText(overlay)).StartsWith("H · ", StringComparison.Ordinal), "the send report");
        Assert.DoesNotContain("error:", seen, StringComparison.Ordinal);
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_RefreshGameSendsTheLoadersReloadKeyOnlyToTheArmedWindow()
    {
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        string d3dx = Path.Combine(app.TestData, "Loader", "d3dx.ini"), keyLog = Path.Combine(app.Root, "target-keys.log");
        string[] Keys() => TestTargetWindow.KeysIn(keyLog);
        Window overlay = OpenOverlay(app);
        void RefreshGame(string expected, string what)
        {
            AppSession.Invoke(SmokeTests.OverlayMenuItem(app, overlay, "OverlayRefreshGameButton"));
            string seen = string.Empty;
            try { WaitUntil(() => (seen = StatusText(overlay)).Contains(expected, StringComparison.Ordinal), what); }
            catch (TimeoutException) { throw new TimeoutException($"{what}: the status says \"{seen}\""); }
        }

        // No d3dx.ini beside d3dx_user.ini: nothing is sent, and the status says where it looked.
        RefreshGame(string.Format(app.Text("Overlay.RefreshGameNoKey"), d3dx), "no reload key");
        File.WriteAllText(d3dx, "[Hunting]\r\nhunting = 0\r\nreload_config = no_modifiers VK_F10\r\n");
        RefreshGame(string.Format(app.Text("Overlay.RefreshGameNotArmed"), "no_modifiers VK_F10"), "not armed");

        // Armed: the key goes to the chosen window.
        var target = TestTargetWindow.Start(keyLog);
        try
        {
            ArmOnTestWindow(overlay);
            RefreshGame(string.Format(app.Text("Overlay.RefreshGameSent"), "no_modifiers VK_F10"), "the reload key sent");
            WaitUntil(() => Keys().Contains("F10"), "F10 at the target");
            int received = Keys().Length;

            // A key the overlay cannot send is not sent.
            File.WriteAllText(d3dx, "[Hunting]\r\nreload_config = VK_LBUTTON\r\n");
            RefreshGame(string.Format(app.Text("Overlay.RefreshGameUnsupported"), "VK_LBUTTON"), "an unsupported key");
            Thread.Sleep(500);
            Assert.Equal(received, Keys().Length);
            File.WriteAllText(d3dx, "[Hunting]\r\nreload_config = no_modifiers VK_F10\r\n");
        }
        finally { target.Dispose(); }

        // The window is gone: not sent, and what to press by hand.
        RefreshGame(app.Text("Overlay.RefreshGameNotSent").Split("{0}")[0], "the target gone");
        Assert.Contains("no_modifiers VK_F10", StatusText(overlay), StringComparison.Ordinal);
        app.AssertNoErrors();
    }

    // A 1x1 PNG: a Mod picture the app can decode.
    private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    [Fact]
    public void Overlay_ModsPageBrowsesACharactersModsWithPicturesWithoutDeploying()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            // TestModA has a picture, TestModB a damaged one; a second character (after TestCharacter, so the overlay still
            // opens on TestModA) has a Mod of the same name, not enabled and without a picture, so TestCharacter's
            // picture must never turn up on it.
            string repository = Path.Combine(session.TestData, "ModRepository"), own = Path.Combine(repository, "TestCharacter");
            File.WriteAllBytes(Path.Combine(own, "TestModA", "preview.png"), Convert.FromBase64String(OnePixelPng));
            File.WriteAllBytes(Path.Combine(own, "TestModB", "preview.png"), [1, 2, 3, 4]);
            string other = Path.Combine(repository, "WinterCharacter", "TestModA");
            Directory.CreateDirectory(other);
            File.Copy(Path.Combine(own, "TestModA", "mod.ini"), Path.Combine(other, "mod.ini"));
        }).Start();
        Window overlay = OpenOverlay(app);
        string deployments = app.ReadSaved()["CopyDeployments"]!.ToJsonString();
        string[] Names() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Select(row => row.Name).ToArray();
        AutomationElement Row(string name) => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName(name)), name);
        bool HasPicture(string name) => Row(name).FindFirstDescendant(cf => cf.ByAutomationId("OverlayModPicture")) is not null;
        ComboBox Characters() => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCharacterPicker"), "character picker").AsComboBox();
        string Details() => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModDetails"), "details").Name;
        string ChosenMod() => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModPicker"), "Mod picker").AsComboBox().SelectedItem?.Name ?? string.Empty;

        // The page opens on the shown Mod's character; switching character at once leaves no late picture behind.
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        string[] seen = [];
        try { WaitUntil(() => (seen = Names()).SequenceEqual(["TestModA", "TestModB"]), "TestCharacter's Mods"); }
        catch (TimeoutException) { throw new TimeoutException($"Rows: {string.Join(", ", seen)}; Mod: {ChosenMod()}; character: {Characters().SelectedItem?.Name}; details: {Details()}"); }
        Assert.Equal("TestCharacter", Characters().SelectedItem?.Name);
        Characters().Select("WinterCharacter");
        WaitUntil(() => Names().SequenceEqual(["TestModA"]), "WinterCharacter's Mods");
        Thread.Sleep(1500);
        Assert.False(HasPicture("TestModA"), "TestCharacter's picture showed on WinterCharacter's TestModA");
        Assert.Equal(app.Text("Overlay.ModStateNotEnabled"), Row("TestModA").HelpText);

        // Back on TestCharacter: the picture, the placeholder for the damaged one, and browsing apart from enabled.
        Characters().Select("TestCharacter");
        WaitUntil(() => Names().SequenceEqual(["TestModA", "TestModB"]) && HasPicture("TestModA"), "TestModA's picture");
        Assert.False(HasPicture("TestModB"), "a damaged picture is shown as the placeholder");
        Assert.Equal(app.Text("Overlay.ModStateBrowsing") + " · " + app.Text("Overlay.ModStateEnabled"), Row("TestModA").HelpText);
        Assert.Equal(app.Text("Overlay.ModStateEnabled"), Row("TestModB").HelpText);

        // A search finds a Mod by name under every character; choosing one only browses it.
        AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModSearch"), "search box").Patterns.Value.Pattern.SetValue("moda");
        WaitUntil(() => Names().SequenceEqual(["TestCharacter · TestModA", "WinterCharacter · TestModA"]), "TestModA of both characters");
        AppSession.Invoke(Row("WinterCharacter · TestModA"));
        WaitUntil(() => ChosenMod().Contains(@"WinterCharacter\TestModA", StringComparison.Ordinal), "WinterCharacter's TestModA browsed");
        WaitUntil(() => Details().Contains(app.Text("Overlay.ModStateNotEnabled"), StringComparison.Ordinal), "the details saying it is not enabled");
        Assert.True(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModOpenFolder"), "open folder").IsEnabled);
        Assert.Equal(deployments, app.ReadSaved()["CopyDeployments"]!.ToJsonString());

        // Clearing the search shows the browsed Mod's character.
        AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModSearch"), "search box").Patterns.Value.Pattern.SetValue(string.Empty);
        WaitUntil(() => Names().SequenceEqual(["TestModA"]) && Characters().SelectedItem?.Name == "WinterCharacter", "WinterCharacter followed");
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_SingleModPresetIsSavedFromTheFileWhenTheLoaderWritesNothing()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(ValidSlots).Start();
        Window overlay = OpenOverlay(app);
        ArmOnTestWindow(overlay);

        ChooseSaveMenuItem(app, overlay, "ShortcutPanel.SaveSingleModPreset");
        AutomationElement? name = null;
        WaitUntil(() => (name = overlay.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit))) is not null, "the preset name box");
        name!.Patterns.Value.Pattern.SetValue("Overlay pinned");
        AutomationElement saveSlot = AppSession.FindIn(overlay, cf => cf.ByName(app.Text("PersistentSlots.SaveSlot")).And(cf.ByControlType(ControlType.Button)), "save slot");
        WaitUntil(() => saveSlot.IsEnabled, "the save button enabled");
        AppSession.Invoke(saveSlot);
        ReadTheExistingFile(app, overlay);

        JsonNode saved = app.WaitForSaved(shell => shell["ModPersistentSlots"]!.AsArray().Any(slot => (string?)slot!["Name"] == "Overlay pinned"), "the overlay's slot saved");
        JsonNode slot = saved["ModPersistentSlots"]!.AsArray().First(item => (string?)item!["Name"] == "Overlay pinned")!;
        Assert.Equal(@"TestCharacter\TestModA", (string?)slot["ModRelativePath"]);
        Assert.Equal(["$coat=0", "$hair=1"], slot["Values"]!.AsArray().Select(value => $"{value!["Variable"]}={value["Value"]}").Order().ToArray());
        WaitUntil(() => !File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly), "d3dx_user.ini writable", 20);
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_CombinationPresetIsSavedFromTheFileWhenTheLoaderWritesNothing()
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = AppSession.Configured(ValidSlots).Start();
        int before = app.ReadSaved()["ConfigurationProfiles"]?.AsArray().Count ?? 0;
        Window overlay = OpenOverlay(app);
        ArmOnTestWindow(overlay);

        ChooseSaveMenuItem(app, overlay, "Overlay.SaveCombinationPreset");
        ReadTheExistingFile(app, overlay);

        JsonNode saved = app.WaitForSaved(shell => (shell["ConfigurationProfiles"]?.AsArray().Count ?? 0) == before + 1, "the combination preset saved");
        JsonNode profile = saved["ConfigurationProfiles"]!.AsArray().Last()!;
        Assert.Equal((string?)profile["Id"], (string?)saved["SelectedConfigurationProfileId"]);
        WaitUntil(() => !File.GetAttributes(UserIni(app)).HasFlag(FileAttributes.ReadOnly), "d3dx_user.ini writable", 20);
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_TheSlotGalleryShowsEverySlotAndChoosingOneWithoutSendingWritesNothing()
    {
        using AppSession app = AppSession.Configured(ValidSlots).Start();
        string before = File.ReadAllText(UserIni(app));
        Window overlay = OpenOverlay(app);
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");
        string noPicture = app.Text("PresetPreview.NoPicture");

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByName(app.Text("PresetPreview.PickByPicture")).And(cf.ByControlType(ControlType.Button)), "pick by picture"));
        // The automatic Default slot and the three saved ones.
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByName(noPicture)).Length == 4, "four slot cards without pictures");
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByName(app.Text("Common.Cancel")).And(cf.ByControlType(ControlType.Button)), "cancel"));
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByName(noPicture)).Length == 0, "the gallery closed");

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByName(app.Text("PresetPreview.PickByPicture")).And(cf.ByControlType(ControlType.Button)), "pick by picture"));
        AutomationElement? casual = null;
        WaitUntil(() => (casual = overlay.FindAllDescendants(cf => cf.ByName("Casual").And(cf.ByControlType(ControlType.Button)))
            .FirstOrDefault(button => button.FindFirstDescendant(cf => cf.ByName(noPicture)) is not null)) is not null, "the Casual card");
        AppSession.Invoke(casual!);

        WaitUntil(() => StatusText(overlay) == app.Text("HotReload.NotArmed"), "the not-armed hint");
        Assert.Equal(before, File.ReadAllText(UserIni(app)));
        Assert.Null(app.ReadSaved()["ModPersistentSlots"]!.AsArray().First(slot => (string?)slot!["Name"] == "Casual")!["ActivatedAtUtc"]);
        app.AssertNoErrors();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    // One turn right after the pointer came can be lost on a busy computer; a user would turn the wheel again.
    private static void TurnWheel(System.Drawing.Point place, int lines, Func<bool> done, string what, Func<string> state)
    {
        for (int turn = 0; turn < 8; turn++)
        {
            Mouse.Position = new System.Drawing.Point(place.X + turn % 2, place.Y);
            Thread.Sleep(200);
            Mouse.Scroll(lines);
            for (int look = 0; look < 15; look++)
            {
                if (done()) return;
                Thread.Sleep(100);
            }
        }
        throw new TimeoutException($"{what}: {state()}, pointer {Mouse.Position}");
    }

    // Picture mode (slots not shown as text only): the overlay's slots are portrait cards of 150 x 200 DIP. Asked for by a
    // user: the panel is as wide as on its other pages, and the cards slide sideways.
    [Fact]
    public void Overlay_PictureModeShowsLargeSlotCardsThatSlideInAPanelOfTheSameWidth()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            ValidSlots(shell, session);
            shell["OverlayCompactSlots"] = false;
            foreach (JsonNode? slot in shell["ModPersistentSlots"]!.AsArray())
                if ((string?)slot!["Id"] is "sample-battle" or "sample-casual") slot["PreviewFile"] = $"ui-repository/{slot["Id"]}.jpg";
        });
        string previews = Path.Combine(app.AppFolder, "snapshots", "preset-previews", "ui-repository");
        Directory.CreateDirectory(previews);
        byte[] picture = File.ReadAllBytes(Path.Combine(app.TestData, "OnlineFixtures", "img", "mod-01.png"));
        foreach (string id in new[] { "sample-battle", "sample-casual" }) File.WriteAllBytes(Path.Combine(previews, id + ".jpg"), picture);
        app.Start();
        Window overlay = OpenOverlay(app);
        double scale = GetDpiForWindow(overlay.Properties.NativeWindowHandle.Value) / 96.0;
        double Width() => overlay.Properties.BoundingRectangle.Value.Width;
        double width = Width();
        AppSession.ShowOverlayPage(overlay, "OverlayPresetsTab");

        AutomationElement? battle = null;
        WaitUntil(() => (battle = overlay.FindAllDescendants(cf => cf.ByName("Battle").And(cf.ByControlType(ControlType.Button)))
            .FirstOrDefault(button => button.FindFirstDescendant(cf => cf.ByControlType(ControlType.Image)) is not null)) is not null, "the Battle picture card");
        Thread.Sleep(400);
        Assert.Equal(width, Width());
        app.Capture("preset-pictures");
        // The picture fills its 150 x 200 card along the edge that limits it (this one is wider than tall).
        var image = battle!.FindFirstDescendant(cf => cf.ByControlType(ControlType.Image))!.Properties.BoundingRectangle.Value;
        Assert.InRange(image.Width, 148 * scale, 151 * scale);
        Assert.True(image.Height <= 201 * scale, $"image height {image.Height}");
        // The slot without a picture (the current one, marked with a dot) stays a text button.
        Assert.Contains(overlay.FindAllDescendants(cf => cf.ByName("● Everyday").And(cf.ByControlType(ControlType.Button))),
            button => button.FindFirstDescendant(cf => cf.ByControlType(ControlType.Image)) is null);

        // Watched on the second card. The slots are sorted as the system's language does, so on an English system Battle comes
        // first, and UI Automation gives only the visible part of a card: at the row's edge its left side never moves.
        AutomationElement casual = overlay.FindAllDescendants(cf => cf.ByName("Casual").And(cf.ByControlType(ControlType.Button)))
            .First(button => button.FindFirstDescendant(cf => cf.ByControlType(ControlType.Image)) is not null);
        double Left() => casual.Properties.BoundingRectangle.Value.X;
        double left = Left();
        var middle = new System.Drawing.Point((int)(image.X + image.Width / 2), (int)(image.Y + image.Height / 2));
        TurnWheel(middle, -1, () => Left() < left - 20, "the cards slid with the wheel", () => $"left {left} -> {Left()}");
        TurnWheel(middle, 1, () => Math.Abs(Left() - left) < 2, "and back", () => $"left {left} -> {Left()}");
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_CharacterRecognitionWithoutARegionTurnsItselfOffAndSaysWhy()
    {
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        Window overlay = OpenOverlay(app);
        AutomationElement toggle = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayFollowSwitch"), "the recognition switch");
        Assert.NotNull(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRememberCharacterButton"), "the remember button"));
        Assert.Equal(ToggleState.Off, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
        toggle.Patterns.Toggle.Pattern.Toggle();

        string expected = app.Text("CharacterFollow.SelectARegionAndSaveReferences");
        WaitUntil(() => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayFollowStatus"))?.Properties.Name.ValueOrDefault == expected, "the reason in the overlay");
        WaitUntil(() => toggle.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off, "the switch back off");
        app.AssertNoErrors();
    }

    // The loader's shader cache: asked once when turned on, only that number changes, and a backup stays beside the file.
    [Fact]
    public void Shortcuts_TheLoadersShaderCacheIsTurnedOnAfterAsking_AndOffAgain()
    {
        const string Off = "[Rendering]\r\n; cache_shaders = 1\r\ncache_shaders = 0\r\n[System]\r\nsettings_auto_save_interval = 60\r\n";
        string On = Off.Replace("\r\ncache_shaders = 0", "\r\ncache_shaders = 1");
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        string loader = Path.Combine(app.TestData, "Loader"), d3dx = Path.Combine(loader, "d3dx.ini");
        File.WriteAllText(d3dx, Off);
        app.Resize(1400, 1000);
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        app.FindByName(string.Format(app.Text("ShortcutPanel.ReadBindingsInGameConditionsAre"), 2), TimeSpan.FromSeconds(15));
        app.Expand("ShortcutsSendingExpander");
        AutomationElement toggle = app.Find("ShortcutShaderCacheToggle", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(toggle);
        ToggleState State() => app.Find("ShortcutShaderCacheToggle").Patterns.Toggle.Pattern.ToggleState.Value;
        WaitUntil(() => toggle.IsEnabled, "the switch ready to use");
        Assert.Equal(ToggleState.Off, State());

        // Asked, and a no changes nothing.
        toggle.Patterns.Toggle.Pattern.Toggle();
        AppSession.Invoke(app.Find("CloseButton", TimeSpan.FromSeconds(10)));
        WaitUntil(() => State() == ToggleState.Off, "the switch still off after a no");
        Assert.Equal(Off, File.ReadAllText(d3dx));
        Assert.Empty(Directory.GetFiles(loader, "d3dx.ini.imm-*"));

        app.Find("ShortcutShaderCacheToggle").Patterns.Toggle.Pattern.Toggle();
        AppSession.Invoke(app.Find("PrimaryButton", TimeSpan.FromSeconds(10)));
        WaitUntil(() => File.ReadAllText(d3dx) == On, "only that number changed to 1");
        WaitUntil(() => State() == ToggleState.On, "the switch on");
        Assert.Equal(Off, File.ReadAllText(Assert.Single(Directory.GetFiles(loader, "d3dx.ini.imm-*"))));

        // Off needs no question: nothing new is written beside the Mods then. The backups' names count seconds.
        Thread.Sleep(1100);
        app.Find("ShortcutShaderCacheToggle").Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => File.ReadAllText(d3dx) == Off, "the number back to 0");
        WaitUntil(() => State() == ToggleState.Off, "the switch off again");
        app.AssertNoErrors();
    }

    [Fact]
    public void Shortcuts_CharacterFollowWithoutARegionTurnsItselfOff()
    {
        using AppSession app = AppSession.Configured(OverlaySamples.Apply).Start();
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        app.FindByName(string.Format(app.Text("ShortcutPanel.ReadBindingsInGameConditionsAre"), 2), TimeSpan.FromSeconds(15));
        app.Expand("ShortcutsFollowExpander");
        AutomationElement toggle = app.Find("ShortcutCharacterFollowToggle", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(toggle);
        toggle.Patterns.Toggle.Pattern.Toggle();

        app.FindByName(app.Text("CharacterFollow.SelectARegionAndSaveReferences"), TimeSpan.FromSeconds(10));
        WaitUntil(() => toggle.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off, "the switch back off");
        app.AssertNoErrors();
    }

    [Fact]
    public void Workspace_SelectingAModWithoutBindingsReadsThemFromItsFiles()
    {
        using AppSession app = AppSession.Configured((shell, _) => shell["CurrentPrimarySection"] = "repository").Start();
        string source = Path.Combine(app.TestData, "ModRepository", "TestCharacter", "TestModA");
        string prefix = "binding=" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(source)) + "\t";
        string config = Path.Combine(app.AppFolder, "config.ini");
        Assert.DoesNotContain(File.ReadAllLines(config), line => line.StartsWith(prefix, StringComparison.Ordinal));

        app.Resize(1600, 1000);
        app.InvokeByName("TestCharacter");
        // TestModB has no key sections; choosing it first makes choosing TestModA a change of selection.
        foreach (string name in new[] { "TestModB", "TestModA" })
        {
            AutomationElement? mod = app.FindByName(name, TimeSpan.FromSeconds(10));
            while (mod is not null && mod.ControlType != ControlType.ListItem) mod = mod.Parent;
            Assert.NotNull(mod);
            mod.Patterns.SelectionItem.Pattern.Select();
            Thread.Sleep(800);
        }

        WaitUntil(() =>
        {
            try { return File.ReadAllLines(config).Count(line => line.StartsWith(prefix, StringComparison.Ordinal)) == 2; }
            catch (IOException) { return false; }
        }, "TestModA's two bindings in config.ini");
        app.AssertNoErrors();
    }
}
