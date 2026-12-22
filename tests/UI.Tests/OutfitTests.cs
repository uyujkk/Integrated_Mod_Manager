using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-30: outfits of one character, clothes with a weapon, on synthetic data. TestCharacter has two and Mia one, which has
// the name of another and shares a weapon. Whatever TestCharacter changes to, from the overlay or the workspace, Mia's
// Mods and values stay as they are; a missing Mod is named and blocks the change.
public sealed class OutfitTests
{
    private static string Mods(AppSession app) => Path.Combine(app.TestData, "Loader", "Mods");
    private static string UserIni(AppSession app) => Path.Combine(app.TestData, "Loader", "d3dx_user.ini");
    private static string[] Loaded(AppSession app) => [.. Directory.GetDirectories(Mods(app)).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    private static string Value(AppSession app, string mod, string variable, string ini = "mod.ini")
    {
        string prefix = $@"$\Mods\{mod}\{ini}\{variable} = ";
        return File.ReadAllLines(UserIni(app)).Single(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))[prefix.Length..].Trim();
    }

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    private static JsonObject Outfit(string id, string character, string name, string[] mods, params (string Mod, string Variable, string Value)[] values) => new()
    {
        ["Id"] = id, ["RepositoryId"] = "ui-repository", ["Character"] = character, ["Name"] = name,
        ["ModRelativePaths"] = new JsonArray([.. mods.Select(mod => (JsonNode)mod)]), ["IncludesPersistentState"] = values.Length > 0,
        ["PersistentStates"] = values.Length == 0 ? new JsonArray() : new JsonArray([.. mods.Select(mod => (JsonNode)new JsonObject
        {
            ["ModRelativePath"] = mod,
            ["Values"] = new JsonArray([.. values.Where(value => mod.EndsWith(@"\" + value.Mod, StringComparison.Ordinal)).Select(value => (JsonNode)new JsonObject
            {
                ["RelativeIniPath"] = "mod.ini", ["Variable"] = "$" + value.Variable, ["RuntimeKey"] = $@"$\Mods\{value.Mod}\mod.ini\{value.Variable}", ["Value"] = value.Value
            })])
        })])
    };

    // Link mode; TestCharacter wears one outfit, Mia hers, and both outfits of TestCharacter are saved.
    private static AppSession Start(string[] enabled, Action<JsonObject>? configure = null)
    {
        AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["CurrentPrimarySection"] = "repository";
            shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
            string repository = Path.Combine(session.TestData, "ModRepository"), loader = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(loader)) Directory.Delete(folder, recursive: true);
            foreach ((string mod, string ini) in new[]
            {
                (@"Weapons\Sword", "; a sword\n"), (@"Weapons\Umbrella", "; an umbrella\n"), (@"Mia\Coat", "[Constants]\nglobal persist $color = 0\n")
            })
            {
                string path = Directory.CreateDirectory(Path.Combine(repository, mod)).FullName;
                // Each its own file name, so that nothing here is a conflict.
                File.WriteAllText(Path.Combine(path, Path.GetFileName(mod).ToLowerInvariant() + ".ini"), ini);
            }
            foreach (string mod in enabled)
            {
                using Process link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(loader, Path.GetFileName(mod))}\" \"{Path.Combine(repository, mod)}\"")
                { CreateNoWindow = true, UseShellExecute = false })!;
                link.WaitForExit();
            }
            string userIni = Path.Combine(session.TestData, "Loader", "d3dx_user.ini");
            File.AppendAllText(userIni, "$\\Mods\\Coat\\coat.ini\\color = 4\n");
            shell["Repositories"]![0]!["PersistentUserIniPath"] = userIni;
            shell["CharacterOutfits"] = new JsonArray(
                Outfit("battle", "TestCharacter", "Battle", [@"TestCharacter\TestModA", @"Weapons\Sword"], ("TestModA", "hair", "2"), ("TestModA", "coat", "1")),
                Outfit("casual", "TestCharacter", "Casual", [@"TestCharacter\TestModB", @"Weapons\Umbrella"]),
                Outfit("mia-casual", "Mia", "Casual", [@"Mia\Coat", @"Weapons\Sword"]));
            configure?.Invoke(shell);
        });
        try { return app.Start(); }
        catch { app.Dispose(); throw; }
    }

    [Fact]
    public void Overlay_ChangesOnlyTheCharactersOutfit_KeepsWhatIsShared_AndNamesWhatIsMissing()
    {
        using AppSession app = Start([@"TestCharacter\TestModA", @"Weapons\Sword", @"Mia\Coat"]);
        byte[] userIni = File.ReadAllBytes(UserIni(app));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? opened = null;
        WaitUntil(() => (opened = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Window overlay = opened!;
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        ComboBox characters = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCharacterPicker"), "characters").AsComboBox();
        if (characters.SelectedItem?.Name != "TestCharacter")
        {
            characters.Expand();
            Thread.Sleep(400);
            characters.Items.First(item => item.Name == "TestCharacter").Patterns.SelectionItem.Pattern.Select();
            characters.Collapse();
        }
        AutomationElement[] Chips() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayOutfit"));
        string[] Lines() => [.. overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Select(line => line.Name)];
        string State() => $"loaded {string.Join(",", Loaded(app))}; outfits {string.Join(",", Chips().Select(chip => chip.Name + "=" + chip.HelpText))}; lines {string.Join(" / ", Lines())}; errors {string.Join(" / ", app.Errors())}";
        string[] Check(string name)
        {
            WaitUntil(() => Chips().FirstOrDefault(chip => chip.Name == name) is { IsEnabled: true }, name + " ready", State);
            AppSession.Invoke(Chips().First(chip => chip.Name == name));
            WaitUntil(() => Lines() is { Length: > 0 } lines && lines[0] != app.Text("Overlay.ToggleChecking"), "the check of " + name, State);
            return Lines();
        }
        AutomationElement? Confirm() => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayModConfirm"));

        // Only TestCharacter's two, the one worn marked; Mia's outfit of the same name is not here.
        WaitUntil(() => Chips().Select(chip => chip.Name).SequenceEqual(["Battle", "Casual"]) && Chips()[0].HelpText == app.Text("Outfits.Worn"), "the outfits", State);

        string[] check = Check("Casual");
        Assert.Equal(app.Text("Outfits.CheckTitle").Replace("{0}", "Casual"), check[0]);
        Assert.Contains(app.Text("Outfits.WillEnable").Replace("{0}", "TestModB" + app.Text("Common.ListSeparator") + "Umbrella"), check);
        Assert.Contains(app.Text("Outfits.WillDisable").Replace("{0}", "TestModA"), check);
        Assert.Contains(app.Text("Outfits.WillKeepShared").Replace("{0}", "Sword").Replace("{1}", "Mia"), check);
        Assert.Equal(["Coat", "Sword", "TestModA"], Loaded(app));
        Assert.Equal(app.Text("Outfits.Confirm"), Confirm()!.Name);
        AppSession.Invoke(Confirm()!);
        WaitUntil(() => Loaded(app).SequenceEqual(["Coat", "Sword", "TestModB", "Umbrella"]) && Chips().Any(chip => chip.Name == "Casual" && chip.HelpText == app.Text("Outfits.Worn")),
            "Casual worn", State);
        Assert.Equal(userIni, File.ReadAllBytes(UserIni(app)));

        // One undo takes the whole outfit back.
        WaitUntil(() => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayUndoLast")) is { IsEnabled: true }, "undo", State);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayUndoLast"), "undo"));
        WaitUntil(() => Confirm() is not null && Lines()[0] == app.Text("Overlay.UndoCheckTitle"), "the undo check", State);
        AppSession.Invoke(Confirm()!);
        WaitUntil(() => Loaded(app).SequenceEqual(["Coat", "Sword", "TestModA"]), "Battle back", State);

        // A Mod gone from the repository: named, and nothing can be confirmed.
        Directory.Delete(Path.Combine(app.TestData, "ModRepository", "Weapons", "Umbrella"), recursive: true);
        WaitUntil(() => Lines().Length > 0, "the result", State);
        string[] missing = Check("Casual");
        Assert.Contains(missing, line => line.StartsWith(app.Text("Outfits.WillMiss").Split("{0}")[0] + @"Weapons\Umbrella", StringComparison.Ordinal));
        Assert.Null(Confirm());
        Assert.Equal(["Coat", "Sword", "TestModA"], Loaded(app));

        // Saved in the overlay, without values here: what is enabled, the shared weapon of her outfits chosen, Mia's coat not.
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayOutfitSave"), "save an outfit"));
        AppSession.FindIn(overlay, cf => cf.ByAutomationId("OutfitNameBox"), "the name").Patterns.Value.Pattern.SetValue("Street");
        AutomationElement values = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OutfitIncludeValuesCheckBox"), "values");
        if (values.Patterns.Toggle.Pattern.ToggleState.Value == FlaUI.Core.Definitions.ToggleState.On) values.Patterns.Toggle.Pattern.Toggle();
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("PrimaryButton"), "save"));
        app.WaitForSaved(shell => shell["CharacterOutfits"]!.AsArray().FirstOrDefault(outfit => (string?)outfit!["Name"] == "Street") is { } street
            && street["ModRelativePaths"]!.AsArray().Select(mod => (string?)mod).Order().SequenceEqual([@"TestCharacter\TestModA", @"Weapons\Sword"])
            && !(bool)street["IncludesPersistentState"]!, "saved from the overlay");
        WaitUntil(() => Chips().Any(chip => chip.Name == "Street" && chip.HelpText == app.Text("Outfits.Worn")), "the new outfit shown as worn", State);
        app.AssertNoErrors();
    }

    [Fact]
    public void Workspace_AppliesAnOutfitWithItsValues_SavesUnderAFreeName_AndDeletesOnlyTheRecord()
    {
        using AppSession app = Start([@"TestCharacter\TestModB", @"Weapons\Umbrella", @"Mia\Coat"]);
        app.Resize(1600, 1000);
        app.InvokeByName("TestCharacter", TimeSpan.FromSeconds(15));
        string State() => $"loaded {string.Join(",", Loaded(app))}; errors {string.Join(" / ", app.Errors())}";
        AutomationElement InMenu(string id)
        {
            AutomationElement? found = null;
            WaitUntil(() => (found = app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(id))
                ?? app.MainWindow.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(id))) is not null, "menu item " + id);
            return found!;
        }
        void Choose(string outfit, string id)
        {
            AppSession.Invoke(app.Find("CharacterOutfitsButton"));
            InMenu("OutfitMenuItem");
            AutomationElement entry = app.FindByName(outfit);
            if (entry.Patterns.ExpandCollapse.IsSupported) entry.Patterns.ExpandCollapse.Pattern.Expand(); else entry.Click();
            Thread.Sleep(400);
            AppSession.Invoke(InMenu(id));
        }

        // Clothes, weapon and values of TestCharacter; the preview lists only hers, and Mia keeps everything.
        Choose("Battle", "OutfitApply");
        app.FindByName(app.Text("Outfits.OthersKept"), TimeSpan.FromSeconds(15));
        app.FindByName(app.Text("Common.IHaveFullyClosedTheGame")).Patterns.Toggle.Pattern.Toggle();
        AppSession.Invoke(app.FindByName(app.Text("CombinationPresets.BackUpAndRestore")));
        app.FindByName(app.Text("CombinationPresets.CombinationRestored"), TimeSpan.FromSeconds(30));
        AppSession.Invoke(app.Find("CloseButton"));
        Assert.Equal(["Coat", "Sword", "TestModA"], Loaded(app));
        Assert.Equal(["2", "1"], [Value(app, "TestModA", "hair"), Value(app, "TestModA", "coat")]);
        Assert.Equal(["4", "2"], [Value(app, "Coat", "color", "coat.ini"), Value(app, "TestModB", "style")]);
        app.WaitForSaved(shell => shell["OverlayRecentUses"]?.AsArray()[0] is { } use && (int?)use["Kind"] == 3 && (string?)use["ModPath"] == "TestCharacter", "listed as used last");

        // What is enabled now as a new outfit: a name of hers is refused, the weapon of an outfit is chosen already.
        AppSession.Invoke(app.Find("CharacterOutfitsButton"));
        AppSession.Invoke(InMenu("OutfitSaveCurrent"));
        AutomationElement name = app.Find("OutfitNameBox", TimeSpan.FromSeconds(10));
        name.Patterns.Value.Pattern.SetValue("casual");
        app.FindByName(app.Text("Outfits.NameTaken").Replace("{0}", "TestCharacter"));
        Assert.False(app.Find("PrimaryButton").IsEnabled);
        name.Patterns.Value.Pattern.SetValue("Night");
        WaitUntil(() => app.Find("PrimaryButton").IsEnabled, "a free name", State);
        AppSession.Invoke(app.Find("PrimaryButton"));
        app.WaitForSaved(shell => shell["CharacterOutfits"]!.AsArray().Any(outfit => (string?)outfit!["Name"] == "Night"), "the outfit saved");
        JsonNode night = app.ReadSaved()["CharacterOutfits"]!.AsArray().Single(outfit => (string?)outfit!["Name"] == "Night")!;
        Assert.Equal("TestCharacter", (string?)night["Character"]);
        Assert.Equal([@"TestCharacter\TestModA", @"Weapons\Sword"], night["ModRelativePaths"]!.AsArray().Select(mod => (string?)mod).Order());
        Assert.Contains(night["PersistentStates"]!.AsArray().SelectMany(state => state!["Values"]!.AsArray()), value => (string?)value!["Variable"] == "$hair" && (string?)value["Value"] == "2");

        Choose("Night", "OutfitDelete");
        AppSession.Invoke(app.Find("PrimaryButton", TimeSpan.FromSeconds(10)));
        app.WaitForSaved(shell => shell["CharacterOutfits"]!.AsArray().All(outfit => (string?)outfit!["Name"] != "Night"), "the record deleted");
        Assert.Equal(["Coat", "Sword", "TestModA"], Loaded(app));
        app.AssertNoErrors();
    }

    // OV-31: two characters' outfits of one name get a picture from the same file. Clearing one leaves the other's, the
    // file and both outfits as they were. Stars put an outfit first and count for "only favourites".
    [Fact]
    public void Outfits_HaveTheirOwnPicturesAndStars_WhateverTheirNames()
    {
        using AppSession app = Start([@"TestCharacter\TestModA", @"Weapons\Sword", @"Mia\Coat"]);
        app.Resize(1600, 1000);
        string original = Path.Combine(app.AppFolder, "original.png");
        File.Copy(Path.Combine(app.TestData, "OnlineFixtures", "img", "mod-01.png"), original);
        byte[] originalBytes = File.ReadAllBytes(original);
        string Picture(string id) => Path.Combine(app.AppFolder, "snapshots", "preset-previews", "ui-repository", id + ".jpg");
        string[] Outfits() => [.. app.ReadSaved()["CharacterOutfits"]!.AsArray().Select(outfit => $"{outfit!["Id"]}:{outfit["Name"]}:{outfit["ModRelativePaths"]!.ToJsonString()}:{outfit["PersistentStates"]!.ToJsonString()}")];
        string[] before = Outfits();
        AutomationElement InMenu(string id)
        {
            AutomationElement? found = null;
            WaitUntil(() => (found = app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(id))
                ?? app.MainWindow.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(id))) is not null, "menu item " + id);
            return found!;
        }
        void Open(AutomationElement entry)
        {
            if (entry.Patterns.ExpandCollapse.IsSupported) entry.Patterns.ExpandCollapse.Pattern.Expand(); else entry.Click();
            Thread.Sleep(400);
        }
        void SetPicture(string character, string outfit)
        {
            app.InvokeByName(character, TimeSpan.FromSeconds(15));
            Thread.Sleep(500);
            AppSession.Invoke(app.Find("CharacterOutfitsButton"));
            InMenu("OutfitMenuItem");
            Open(app.FindByName(outfit));
            Open(InMenu("OutfitPicture"));
            FileDialogs.Choose(app, InMenu("PresetPreviewFromFile"), original);
        }
        SetPicture("TestCharacter", "Casual");
        WaitUntil(() => File.Exists(Picture("casual")), "a picture for TestCharacter's");
        SetPicture("Mia", "Casual");
        WaitUntil(() => File.Exists(Picture("mia-casual")), "a picture for Mia's");
        byte[] mias = File.ReadAllBytes(Picture("mia-casual"));

        // The overlay shows it; the star and the picture are in the right-click menu.
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? opened = null;
        WaitUntil(() => (opened = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Window overlay = opened!;
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        ComboBox characters = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCharacterPicker"), "characters").AsComboBox();
        characters.Expand();
        Thread.Sleep(400);
        characters.Items.First(item => item.Name == "TestCharacter").Patterns.SelectionItem.Pattern.Select();
        characters.Collapse();
        AutomationElement[] Chips() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayOutfit"));
        int Pictures() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayOutfitPicture")).Length;
        WaitUntil(() => Chips().Select(chip => chip.Name).SequenceEqual(["Battle", "Casual"]) && Pictures() == 1, "one outfit with a picture");
        void FromContext(string outfit, string id)
        {
            Chips().First(chip => chip.Name == outfit).RightClick();
            Thread.Sleep(500);
            AutomationElement? item = null;
            WaitUntil(() => (item = overlay.FindFirstDescendant(cf => cf.ByAutomationId(id))
                ?? overlay.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(id))) is not null, "menu item " + id);
            AppSession.Invoke(item!);
        }
        FromContext("Casual", "OverlayOutfitStar");
        WaitUntil(() => Chips().Select(chip => chip.Name).SequenceEqual(["Casual", "Battle"]), "the starred one first", () => string.Join(",", Chips().Select(chip => chip.Name)));
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModFavoritesOnly"), "favourites only"));
        WaitUntil(() => Chips().Select(chip => chip.Name).SequenceEqual(["Casual"]), "only the starred one");

        FromContext("Casual", "OverlayOutfitPictureClear");
        WaitUntil(() => !File.Exists(Picture("casual")) && Pictures() == 0, "the picture cleared");
        Assert.Equal(mias, File.ReadAllBytes(Picture("mia-casual")));
        Assert.Equal(originalBytes, File.ReadAllBytes(original));
        Assert.Equal(before, Outfits());
        Assert.Equal(["casual"], app.ReadSaved()["CharacterOutfits"]!.AsArray().Where(outfit => (bool?)outfit!["Favorite"] == true).Select(outfit => (string?)outfit!["Id"]));
        Assert.Equal(["Coat", "Sword", "TestModA"], Loaded(app));
        app.AssertNoErrors();
    }

    // OV-32: exported and read again, an outfit is the same, under a free name and beside the first. For a character
    // without its Mods they are named and kept; a file that leaves the repository adds nothing.
    [Fact]
    public void Outfits_ExportedAndImportedAgain_AreTheSame_AndNeverReplaceOne()
    {
        using AppSession app = Start([@"TestCharacter\TestModA", @"Weapons\Sword", @"Mia\Coat"]);
        app.Resize(1600, 1000);
        string folder = Directory.CreateDirectory(Path.Combine(app.AppFolder, "exported")).FullName;
        JsonNode[] Outfits() => [.. app.ReadSaved()["CharacterOutfits"]!.AsArray().Select(outfit => outfit!)];
        AutomationElement InMenu(string id)
        {
            AutomationElement? found = null;
            WaitUntil(() => (found = app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(id))
                ?? app.MainWindow.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(id))) is not null, "menu item " + id);
            return found!;
        }
        app.InvokeByName("TestCharacter", TimeSpan.FromSeconds(15));
        Thread.Sleep(500);
        AppSession.Invoke(app.Find("CharacterOutfitsButton"));
        InMenu("OutfitMenuItem");
        AutomationElement battle = app.FindByName("Battle");
        if (battle.Patterns.ExpandCollapse.IsSupported) battle.Patterns.ExpandCollapse.Pattern.Expand(); else battle.Click();
        Thread.Sleep(400);
        FileDialogs.Choose(app, InMenu("OutfitExport"), folder);
        string file = Path.Combine(folder, "TestCharacter - Battle.imm-outfit.json");
        WaitUntil(() => File.Exists(file), "the exported file");
        Assert.DoesNotContain(app.TestData, File.ReadAllText(file).Replace(@"\\", @"\"), StringComparison.OrdinalIgnoreCase);

        void Import(string path)
        {
            AppSession.Invoke(app.Find("CharacterOutfitsButton"));
            AutomationElement import = InMenu("OutfitImport");
            // A real click, on the menu's second and third opening too: a menu whose items were made again as it opened
            // swallowed the first click from then on, which an automation Invoke never showed.
            Thread.Sleep(500);
            FileDialogs.Choose(app, import, path);
        }
        Import(file);
        AutomationElement name = app.Find("OutfitNameBox", TimeSpan.FromSeconds(10));
        Assert.Equal("Battle (2)", name.Patterns.Value.Pattern.Value.Value);
        name.Patterns.Value.Pattern.SetValue("Battle");
        WaitUntil(() => !app.Find("PrimaryButton").IsEnabled, "a taken name refused");
        name.Patterns.Value.Pattern.SetValue("Battle again");
        WaitUntil(() => app.Find("PrimaryButton").IsEnabled, "a free name");
        AppSession.Invoke(app.Find("PrimaryButton"));
        app.WaitForSaved(shell => shell["CharacterOutfits"]!.AsArray().Count == 4, "the imported outfit saved");
        string Content(JsonNode outfit) => $"{outfit["Character"]}|{outfit["ModRelativePaths"]!.ToJsonString()}|{outfit["IncludesPersistentState"]}|{outfit["PersistentStates"]!.ToJsonString()}";
        Assert.Equal(Content(Outfits().Single(outfit => (string?)outfit["Name"] == "Battle")), Content(Outfits().Single(outfit => (string?)outfit["Name"] == "Battle again")));

        // For Mia: the character's own Mod moves to her folder, where there is none of it.
        Import(file);
        ComboBox characters = app.Find("OutfitImportCharacter", TimeSpan.FromSeconds(10)).AsComboBox();
        characters.Expand();
        Thread.Sleep(400);
        characters.Items.First(item => item.Name == "Mia").Patterns.SelectionItem.Pattern.Select();
        characters.Collapse();
        WaitUntil(() => app.Find("OutfitImportMissing").Name.Contains("Mia/TestModA", StringComparison.Ordinal), "the missing Mod named");
        AppSession.Invoke(app.Find("PrimaryButton"));
        app.WaitForSaved(shell => shell["CharacterOutfits"]!.AsArray().Count == 5, "Mia's outfit saved");
        JsonNode hers = Outfits().Single(outfit => (string?)outfit["Character"] == "Mia" && (string?)outfit["Name"] == "Battle");
        Assert.Equal([@"Mia\TestModA", @"Weapons\Sword"], hers["ModRelativePaths"]!.AsArray().Select(mod => (string?)mod));

        string evil = Path.Combine(folder, "evil.imm-outfit.json");
        File.WriteAllText(evil, File.ReadAllText(file).Replace("Weapons/Sword", "../Sword", StringComparison.Ordinal));
        Import(evil);
        app.FindByName(app.Text("OutfitShare.NotImported"), TimeSpan.FromSeconds(10));
        AppSession.Invoke(app.Find("CloseButton"));
        Assert.Equal(5, Outfits().Length);
        Assert.Equal(["Coat", "Sword", "TestModA"], Loaded(app));
    }

    // OV-33: a random outfit is one of the shown character's with all its Mods, and its check comes first. With only
    // favourites to pick from and none, it says so; another character's outfits are never among them.
    [Fact]
    public void Overlay_ARandomOutfitSkipsMissingOnes_ShowsItsCheck_AndFollowsTheCharacter()
    {
        using AppSession app = Start([@"TestCharacter\TestModA", @"Weapons\Sword", @"Mia\Coat"], shell => shell["CharacterOutfits"]!.AsArray().Add(
            Outfit("lost", "TestCharacter", "Lost", [@"TestCharacter\Gone"])));
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? opened = null;
        WaitUntil(() => (opened = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Window overlay = opened!;
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        void Show(string character)
        {
            ComboBox characters = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCharacterPicker"), "characters").AsComboBox();
            characters.Expand();
            Thread.Sleep(400);
            characters.Items.First(item => item.Name == character).Patterns.SelectionItem.Pattern.Select();
            characters.Collapse();
            Thread.Sleep(600);
        }
        AutomationElement? Find(string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));
        string[] Lines() => [.. overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Select(line => line.Name)];
        string State() => $"loaded {string.Join(",", Loaded(app))}; lines {string.Join(" / ", Lines())}; errors {string.Join(" / ", app.Errors())}";
        void Shuffle()
        {
            WaitUntil(() => Find("OverlayOutfitShuffle") is { IsEnabled: true }, "the random outfit button", State);
            Find("OverlayOutfitShuffle")!.Click();
        }

        // Battle is worn and Lost has a missing Mod: Casual, also when asked again over its check.
        Show("TestCharacter");
        string title = app.Text("Outfits.CheckTitle").Replace("{0}", "Casual");
        for (int turn = 0; turn < 2; turn++)
        {
            Shuffle();
            WaitUntil(() => Lines() is [{ } first, ..] && first == title && Find("OverlayModConfirm") is not null, "the check of Casual", State);
        }
        Assert.Equal(["Coat", "Sword", "TestModA"], Loaded(app));

        // Another character: the check belongs to the first and goes; with one outfit there is nothing to pick.
        Show("Mia");
        WaitUntil(() => Lines().Length == 0 && Find("OverlayOutfitShuffle") is null, "nothing of TestCharacter's", State);

        Show("TestCharacter");
        Shuffle();
        WaitUntil(() => Find("OverlayModConfirm") is not null, "the check again", State);
        Find("OverlayModConfirm")!.Click();
        WaitUntil(() => Loaded(app).SequenceEqual(["Coat", "Sword", "TestModB", "Umbrella"]), "Casual worn", State);
        Thread.Sleep(800);
        AutomationElement options = Find("OverlayModShuffle")!;
        options.Patterns.ExpandCollapse.Pattern.Expand();
        Thread.Sleep(800);
        (Find("OverlayShuffleFavoritesOnly") ?? overlay.Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId("OverlayShuffleFavoritesOnly"))).Click();
        Thread.Sleep(300);
        options.Patterns.ExpandCollapse.Pattern.Collapse();
        Thread.Sleep(600);
        Shuffle();
        WaitUntil(() => Lines().SequenceEqual([app.Text("Outfits.ShuffleNoFavorites").Replace("{0}", "TestCharacter")]), "no starred outfit", State);
        Assert.Equal(["Coat", "Sword", "TestModB", "Umbrella"], Loaded(app));
        app.AssertNoErrors();
    }

    // OV-33: the random outfit's hotkey, from the game window. With nothing shared or in conflict it is worn at once and the
    // overlay stays closed; with a Mod another character's outfit uses, the overlay opens with the check and nothing changes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Overlay_TheRandomOutfitHotkey_ChangesAtOnce_OrAsksWhenAModIsShared(bool shared)
    {
        using var target = TestTargetWindow.Start();
        using AppSession app = Start([@"TestCharacter\TestModA", @"Weapons\Sword"], shell =>
        {
            if (!shared) shell["CharacterOutfits"]!.AsArray().RemoveAt(2);
            shell["OverlayActionHotkeys"] = new JsonArray(new JsonObject { ["Action"] = 9, ["Modifiers"] = 7, ["Key"] = 0x74 });
        });
        Window? Overlay() => app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal));
        string[] Lines() => Overlay()?.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Select(line => line.Name).ToArray() ?? [];
        string State() => $"loaded {string.Join(",", Loaded(app))}; lines {string.Join(" / ", Lines())}; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";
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
        ComboBox characters = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCharacterPicker"), "characters").AsComboBox();
        characters.Expand();
        Thread.Sleep(400);
        characters.Items.First(item => item.Name == "TestCharacter").Patterns.SelectionItem.Pattern.Select();
        characters.Collapse();
        Thread.Sleep(600);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("TestModA")), "TestModA"));
        var panel = overlay.BoundingRectangle;
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayCloseButton"), "close"));
        TestTargetWindow.BringToFront(panel.Left > 700 ? panel.Left - 660 : panel.Right + 40, panel.Top + 60);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front", State);
        Thread.Sleep(600);

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.SHIFT, VirtualKeyShort.F5);
        if (shared)
        {
            WaitUntil(() => Lines() is [{ } first, ..] && first == app.Text("Outfits.CheckTitle").Replace("{0}", "Casual"), "the check on the overlay", State);
            Assert.Equal(["Sword", "TestModA"], Loaded(app));
        }
        else
        {
            WaitUntil(() => Loaded(app).SequenceEqual(["TestModB", "Umbrella"]), "Casual worn at once", State);
            Thread.Sleep(800);
            Assert.True(Overlay() is null or { IsOffscreen: true }, "the overlay stayed closed — " + State());
        }
        app.AssertNoErrors();
    }
}
