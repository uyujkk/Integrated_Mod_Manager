using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;
using IntegratedModManager.Core.Updates;

namespace IntegratedModManager.Core.Tests.Eff;

public sealed class EffTests : IDisposable
{
    private const string Ini = """
        [Mod]
        format=3
        id=Test_Coat
        controls=ini

        [Constants]
        persist $style=0
        $temporary=5

        [KeyStyle]
        key=Ctrl+1
        type=cycle
        $style=0,1,2

        [ParameterGlow]
        variable=$glow
        type=bool
        default=true
        persist=true

        [ParameterAlpha]
        variable=$alpha
        default=0.80
        persist=true

        [ParameterComputed]
        variable=$computed
        value=$alpha * 2
        persist=true

        [RuleCoat]
        target=PartCoat
        do=
            $style = 9
            persist $fake=1

        [ReplaceCoat]
        target.path=assets/a.prefab
        target.asset=coat
        parts=PartCoat
        """;

    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "imm-eff-" + Guid.NewGuid().ToString("N"))).FullName;

    public EffTests() => EffStateEngine.BackupRoot = Path.Combine(_root, "backups");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void SharedBindingsCheckOnlyLoadedEffModsAndRespectTheWholeChord()
    {
        string mods = Path.GetDirectoryName(Deployed())!;
        Mod(Deployed(), Ini.Replace("Ctrl+1", "CTRL+SHIFT+1"));
        Mod(Deployed(".hidden"), Ini.Replace("Ctrl+1", "CTRL+SHIFT+1"));
        Mod(Deployed("Other"));
        Assert.True(ShortcutKeyPlan.TryCreate("CTRL+SHIFT+1", out var keys));
        Assert.Empty(ModShortcutScanner.SharedEffBindings(mods, keys!));
        Mod(Deployed("Hat"), Ini.Replace("Ctrl+1", "Shift+Ctrl+1").Replace("Test_Coat", "Test_Hat"));
        Assert.Equal(["Coat", "Hat"], ModShortcutScanner.SharedEffBindings(mods, keys!).Order());
    }

    private string Anchor => Path.Combine(_root, "plugin", "eff.ini");

    private string Deployed(string name = "Coat") => Path.Combine(_root, "plugin", "mods", name);

    private string Mod(string folder, string ini = Ini, string? state = null)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "mod.ini"), ini);
        if (state is not null) File.WriteAllText(Path.Combine(folder, "state.ini"), state);
        return folder;
    }

    private void Install()
    {
        Directory.CreateDirectory(Path.Combine(_root, "plugin", "mods"));
        File.WriteAllText(Anchor, "[Hotkeys]\nreload=Ctrl+F9\n");
    }

    private static string State(string values, string id = "Test_Coat") => $"; EFF runtime preferences, not Mod actions\n; EFF Mod ID: {id}\n[Values]\n{values}";

    [Fact]
    public void ManifestNamesWhatTheGameSaves()
    {
        EffModManifest manifest = EffModManifest.Parse(Ini)!;
        Assert.Equal(("Test_Coat", 3, true, false), (manifest.Id, manifest.Format, manifest.DeclaresVariables, manifest.NeedsConversion));
        Assert.Equal([new("$style", "0"), new("$glow", "1"), new("$alpha", "0.8")], manifest.Variables);
        Assert.Equal([("ReplaceCoat", "assets/a.prefab#coat")], manifest.Targets);
    }

    [Theory]
    [InlineData("[Constants]\nglobal persist $x = 1\n[TextureOverrideA]\nhash=12345678")]
    [InlineData("[Mod]\nname=Something\n")]
    [InlineData("")]
    public void AnEfmiIniIsNoEffMod(string ini) => Assert.Null(EffModManifest.Parse(ini));

    [Theory]
    [InlineData(ModLoaderKind.Eff, "Si/mod.ini", "Si/meshes/Body.effres", "Si/textures/D.dds")]
    [InlineData(ModLoaderKind.Efmi, "Mod/mod.ini", "Mod/Body.ib", "Mod/Body.vb0", "Mod/D.dds")]
    [InlineData(ModLoaderKind.Efmi, @"Mod\Position.buf")]
    [InlineData(ModLoaderKind.Both, "EFMI/a.buf", "EFF/a.effres")]
    [InlineData(ModLoaderKind.Unknown, "tool.exe", "readme.md")]
    [InlineData(ModLoaderKind.Unknown, "inner.zip")]
    [InlineData(ModLoaderKind.Unknown)]
    public void FileNamesTellTheLoader(ModLoaderKind expected, params string[] names) => Assert.Equal(expected, ModLoaderDetection.OfFileNames(names));

    [Fact]
    public void WordsCountOnlyWhenTheFilesSayNothing()
    {
        Assert.Equal(ModLoaderKind.Efmi, ModLoaderDetection.Combine(ModLoaderKind.Efmi, "needs EFF"));
        Assert.Equal(ModLoaderKind.MaybeEff, ModLoaderDetection.Combine(ModLoaderKind.Unknown, "Please download the latest version of EFF (2.0.17)"));
        Assert.Equal(ModLoaderKind.Unknown, ModLoaderDetection.Combine(ModLoaderKind.Unknown, "glow effects, 100% effort"));
        Assert.Equal(ModLoaderKind.Unknown, ModLoaderDetection.Combine(ModLoaderKind.Unknown, "Sleepy Stitch | EFMI Version. My EFF one is elsewhere"));
    }

    [Fact]
    public void AFolderIsRecognisedByItsManifestToo()
    {
        Assert.Equal(ModLoaderKind.Eff, ModLoaderDetection.OfFolder(Mod(Path.Combine(_root, "logic", "inner"))));
        Assert.Equal(ModLoaderKind.Efmi, ModLoaderDetection.OfFolder(WithBuffer("efmi")));
        Assert.Equal(ModLoaderKind.Unknown, ModLoaderDetection.OfFolder(Path.Combine(_root, "missing")));
        Assert.True(ModLoaderDetection.Fits(ModLoaderKind.Eff, effRepository: true));
        Assert.False(ModLoaderDetection.Fits(ModLoaderKind.Eff, effRepository: false));
        Assert.False(ModLoaderDetection.Fits(ModLoaderKind.Efmi, effRepository: true));

        string WithBuffer(string name)
        {
            string folder = Mod(Path.Combine(_root, name), "[TextureOverrideA]\nhash=12345678\n");
            File.WriteAllText(Path.Combine(folder, "a.buf"), "x");
            return folder;
        }
    }

    [Fact]
    public void FolderRootsFollowEffsOwnRules()
    {
        string mod = Mod(Path.Combine(_root, "pack"));
        Mod(Path.Combine(mod, "props", "Fan"));
        Mod(Path.Combine(mod, ".hidden"));
        Assert.Equal([mod, Path.Combine(mod, "props", "Fan")], EffModManifest.FindRoots(mod));
    }

    [Fact]
    public void SavedValuesComeBeforeTheAuthorsDefaults()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat"));
        Mod(Deployed(), state: State("$style=2\n$alpha=0.29999999999999999\n"));
        IReadOnlyList<ModPersistentValue> values = ModPersistentPresetEngine.CaptureCombination([(source, "Coat")], Anchor).Single().Values;
        Assert.Equal([("$style", "2"), ("$glow", "1"), ("$alpha", "0.3")], values.Select(value => (value.Variable, value.Value)));
        Assert.All(values, value => Assert.Equal("mod.ini", value.RelativeIniPath));
    }

    [Fact]
    public void AnotherModsStateIsNotThisOnes()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat"));
        Mod(Deployed(), state: State("$style=2\n", "Someone_Else"));
        Assert.Equal("0", ModPersistentPresetEngine.Capture(source, "Coat", Anchor)[0].Value);
    }

    [Fact]
    public void ARestoreChangesOnlyTheNamedValuesOfThatMod()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat"));
        string before = State("$alpha=0.80000000000000004\n$style=0\n\n[Settings]\nkey_switch_enabled=0\n\n[Stage]\nmode=free\n");
        Mod(Deployed(), state: before);
        Mod(Deployed("Other"), state: State("$style=1\n"));
        ModPersistentValue[] values = [.. ModPersistentPresetEngine.DeclaredDefaults(source, "Coat").Where(value => value.Variable != "$glow")
            .Select(value => value.Variable == "$style" ? value with { Value = "2" } : value)];

        ModPersistentRuntimeRestorePlan plan = ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor, values);
        Assert.Equal((1, 0, 1), (plan.ChangedCount, plan.AddedCount, plan.UnchangedCount));
        string? backup = ModPersistentPresetEngine.ApplyRuntimeRestore(plan);

        string state = Path.Combine(Deployed(), "state.ini");
        Assert.Equal(before.Replace("$style=0", "$style=2"), File.ReadAllText(state));
        Assert.Equal(State("$style=1\n"), File.ReadAllText(Path.Combine(Deployed("Other"), "state.ini")));
        Assert.Equal("[Hotkeys]\nreload=Ctrl+F9\n", File.ReadAllText(Anchor));
        Assert.Equal(["mod.ini", "state.ini"], Directory.GetFiles(Deployed()).Select(Path.GetFileName).Order());

        ModPersistentPresetEngine.RollbackRuntimeRestore(plan, backup!);
        Assert.Equal(before, File.ReadAllText(state));
    }

    // EFF's author may change what is in the file: a slot saves it whole and puts it back byte by byte.
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ASlotPutsTheWholeFileBack(string newline)
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat")), state = Path.Combine(Deployed(), "state.ini");
        string saved = State("$alpha=0.80000000000000004\n$style=1\n\n[Settings]\nkey_switch_enabled=0\n\n[Later]\nunknown = kept\n").Replace("\n", newline);
        Mod(Deployed(), state: saved);
        IReadOnlyList<ModPersistentValue> slot = ModPersistentPresetEngine.Capture(source, "Coat", Anchor);
        Assert.Equal(saved, Assert.Single(slot, value => value.StateFile is not null).StateFile);
        // As the app's settings keep it.
        slot = System.Text.Json.JsonSerializer.Deserialize<ModPersistentValue[]>(System.Text.Json.JsonSerializer.Serialize(slot))!;

        string now = State("$style=2\n$glow=0\n\n[Settings]\nkey_switch_enabled=1\n");
        File.WriteAllText(state, now);
        var plan = ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor, [.. slot]);
        string? backup = ModPersistentPresetEngine.ApplyRuntimeRestore(plan);
        Assert.Equal(saved, File.ReadAllText(state));
        ModPersistentPresetEngine.RollbackRuntimeRestore(plan, backup!);
        Assert.Equal(now, File.ReadAllText(state));
    }

    [Fact]
    public void AValueLeftOutOfASlotStaysAsItIs()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat")), state = Path.Combine(Deployed(), "state.ini");
        Mod(Deployed(), state: State("$style=1\n$glow=0\n\n[Settings]\na=1\n"));
        ModPersistentValue[] slot = [.. ModPersistentPresetEngine.Capture(source, "Coat", Anchor).Where(value => value.Variable != "$glow")];
        File.WriteAllText(state, State("$style=2\n$glow=1\n"));
        ModPersistentPresetEngine.ApplyRuntimeRestore(ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor, slot));
        Assert.Equal(State("$style=1\n$glow=1\n\n[Settings]\na=1\n"), File.ReadAllText(state));

        // A value of the slot changed by hand counts, the rest of the file stays.
        slot = [.. slot.Select(value => value.Variable == "$style" ? value with { Value = "0" } : value)];
        ModPersistentPresetEngine.ApplyRuntimeRestore(ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor, slot));
        Assert.Equal(State("$style=0\n$glow=1\n\n[Settings]\na=1\n"), File.ReadAllText(state));
    }

    [Fact]
    public void AnotherModsWholeFileIsNotWritten()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat")), state = Path.Combine(Deployed(), "state.ini");
        string now = State("$style=1\n\n[Settings]\na=1\n");
        Mod(Deployed(), state: now);
        ModPersistentValue[] slot = [ModPersistentPresetEngine.DeclaredDefaults(source, "Coat")[0] with { Value = "2", StateFile = "; EFF Mod ID: Somebody.Else\n[Values]\n$style=2\n[Settings]\na=9\n" }];
        ModPersistentPresetEngine.ApplyRuntimeRestore(ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor, slot));
        Assert.Equal(now.Replace("$style=1", "$style=2"), File.ReadAllText(state));
    }

    [Fact]
    public void WhatIsSharedHasNoFilesInIt()
    {
        ModPersistentValue value = new("mod.ini", "$style", @"$\eff\coat\style", "1") { StateFile = "[Values]\n$style=1\n" };
        string json = PresetShareService.Serialize("Set", "Endfield", true, [new("A/Coat", [value])]);
        Assert.DoesNotContain("StateFile", json, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Assert.Single(Assert.Single(PresetShareService.Parse(json).Mods).Values).StateFile);
        string withFile = json.Replace("\"variable\"", "\"stateFile\": \"[Values]\", \"variable\"");
        Assert.NotEqual(json, withFile);
        Assert.Throws<InvalidDataException>(() => PresetShareService.Parse(withFile));
    }

    [Fact]
    public void ANewStateFileNamesItsMod()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat"));
        Mod(Deployed());
        var plan = ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor, ModPersistentPresetEngine.DeclaredDefaults(source, "Coat"));
        string? backup = ModPersistentPresetEngine.ApplyRuntimeRestore(plan);
        Assert.Equal(State("$style=0\n$glow=1\n$alpha=0.8\n"), File.ReadAllText(Path.Combine(Deployed(), "state.ini")));
        ModPersistentPresetEngine.RollbackRuntimeRestore(plan, backup!);
        Assert.False(File.Exists(Path.Combine(Deployed(), "state.ini")));
    }

    [Fact]
    public void AStateSavedMeanwhileIsNotWrittenOver()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat"));
        Mod(Deployed(), state: State("$style=0\n"));
        var plan = ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor,
            [ModPersistentPresetEngine.DeclaredDefaults(source, "Coat")[0] with { Value = "2" }]);
        File.WriteAllText(Path.Combine(Deployed(), "state.ini"), State("$style=1\n"));
        Assert.Throws<IOException>(() => ModPersistentPresetEngine.ApplyRuntimeRestore(plan));
        Assert.Equal(State("$style=1\n"), File.ReadAllText(Path.Combine(Deployed(), "state.ini")));
    }

    [Fact]
    public void AValueTheModNoLongerHasStopsTheRestore()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat"));
        ModPersistentValue value = ModPersistentPresetEngine.DeclaredDefaults(source, "Coat")[0];
        Assert.Throws<InvalidDataException>(() => ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor,
            [value with { Variable = "$gone", RuntimeKey = value.RuntimeKey + "x" }]));
    }

    [Fact]
    public void EfmiFilesStayEfmis()
    {
        string mod = Directory.CreateDirectory(Path.Combine(_root, "efmi")).FullName;
        File.WriteAllText(Path.Combine(mod, "a.ini"), "[Constants]\nglobal persist $swap = 1\n");
        string userIni = Path.Combine(_root, "d3dx_user.ini");
        File.WriteAllText(userIni, "[Constants]\n$\\mods\\efmi\\a.ini\\swap = 3\n");
        Assert.False(EffStateEngine.Handles(userIni));
        ModPersistentValue value = Assert.Single(ModPersistentPresetEngine.Capture(mod, "efmi", userIni));
        Assert.Equal((@"$\mods\efmi\a.ini\swap", "3"), (value.RuntimeKey, value.Value));
    }

    [Fact]
    public void ValuesOutliveTheCopyAndGoBeforeTheAuthorsOwn()
    {
        var store = new CopiedModSettings(Path.Combine(_root, "store"));
        Mod(Deployed(), state: State("$style=2\n"));
        Mod(Path.Combine(Deployed(), "props", "Fan"), Ini.Replace("Test_Coat", "Test_Fan"), State("$style=1\n", "Test_Fan"));
        Assert.Equal(2, store.Keep("repo", @"Si\Coat", Deployed()));

        string next = Mod(Path.Combine(_root, "next"), state: State("$style=0\n"));
        Mod(Path.Combine(next, "props", "Fan"), Ini.Replace("Test_Coat", "Another_Fan"), State("$style=0\n", "Another_Fan"));
        // The Fan is another Mod now: what was kept for the old one is not given to it.
        CopiedSettingsResult result = store.PutInto("repo", @"Si\Coat", next);
        Assert.Equal(["state.ini"], result.Put);
        Assert.Equal([Path.Combine("props", "Fan", "state.ini")], result.NotPut);
        Assert.Equal(State("$style=2\n"), File.ReadAllText(Path.Combine(next, "state.ini")));
        Assert.Equal(State("$style=0\n", "Another_Fan"), File.ReadAllText(Path.Combine(next, "props", "Fan", "state.ini")));
        Assert.Empty(store.PutInto("other", @"Si\Coat", next).Put);

        store.RenameCharacter("repo", "Si", "Sisi");
        Assert.Equal(["state.ini"], store.PutInto("repo", @"Sisi\Coat", next).Put);
    }

    [Fact]
    public void StateWrittenByTheGameDoesNotMakeItAnotherFolder()
    {
        string mod = Mod(Path.Combine(_root, "mod"));
        string before = ModInstallTransactions.StateOf(mod);
        File.WriteAllText(Path.Combine(mod, "state.ini"), State("$style=2\n"));
        Assert.Equal(before, ModInstallTransactions.StateOf(mod));
        File.WriteAllText(Path.Combine(mod, "note.txt"), "x");
        Assert.NotEqual(before, ModInstallTransactions.StateOf(mod));

        // An EFMI Mod's file of that name is a file like any other.
        string efmi = Mod(Path.Combine(_root, "efmi"), "[TextureOverrideA]\nhash=12345678\n");
        before = ModInstallTransactions.StateOf(efmi);
        File.WriteAllText(Path.Combine(efmi, "state.ini"), "x");
        Assert.NotEqual(before, ModInstallTransactions.StateOf(efmi));
    }

    [Theory]
    [InlineData("[Hotkeys]\nreload=Ctrl+F9\n", "Ctrl+F9", LoaderReloadKeyStatus.Configured)]
    [InlineData("[Graphics]\nreload=F2\n", "F10", LoaderReloadKeyStatus.Configured)]
    [InlineData(null, null, LoaderReloadKeyStatus.NoFile)]
    public void TheReloadKeyIsEffsOwn(string? ini, string? key, LoaderReloadKeyStatus status)
    {
        LoaderReloadKeySetting setting = LoaderReloadKeySetting.ParseEff(ini);
        Assert.Equal((status, key), (setting.Status, setting.Expression));
        Assert.Equal(key is not null, setting.Plan is not null);
    }

    [Fact]
    public void TheLogAnswersAReload()
    {
        const string Skip = "[14:38] [pid=1 tid=2] [DEMAND-AUTHOR-MOD-SKIP] mod=X root=F:/Game One/plugin/mods/Old Coat reason=runtime accepts format 3 Mods only otherModsContinue=1\n";
        Assert.Null(EffReload.Answer(Skip));
        EffReloadResult done = EffReload.Answer(Skip + "[14:38] [DEMAND-F10-COMMIT] generation=2 mods=1\n")!;
        Assert.Equal((EffReloadStatus.Confirmed, "Old Coat: runtime accepts format 3 Mods only"), (done.Status, done.Skipped.Single()));
        EffReloadResult refused = EffReload.Answer("[x] [DEMAND-F10-REJECT] phase=prepare reason=duplicate id previousGenerationRetained=1 resourcePayloadBytesRead=0\n")!;
        Assert.Equal((EffReloadStatus.Refused, "duplicate id"), (refused.Status, refused.Detail));
    }

    [Fact]
    public async Task NewValuesAreReadByTakingTheModOutForOneReload()
    {
        Install();
        string log = Path.Combine(_root, "plugin", "eff_log.txt");
        File.WriteAllText(log, "[DEMAND-F10-COMMIT] an old one\n");
        Mod(Deployed(), state: State("$style=2\n"));
        // The game has the textures of a character on the screen open, and shares them for renaming, as EFF does.
        Directory.CreateDirectory(Path.Combine(Deployed(), "textures"));
        File.WriteAllText(Path.Combine(Deployed(), "textures", "body.dds"), "a picture");
        using var open = new FileStream(Path.Combine(Deployed(), "textures", "body.dds"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] wanted = File.ReadAllBytes(Path.Combine(Deployed(), "state.ini"));
        var seen = new List<string>();
        Task Key(CancellationToken _)
        {
            seen.Add(string.Join(",", EffModManifest.FindRoots(Path.Combine(_root, "plugin", "mods")).Select(Path.GetFileName)));
            // A game that saves its old value over the file as the Mod leaves.
            if (seen.Count == 1) File.WriteAllText(Path.Combine(_root, "plugin", "mods", "Coat", "state.ini"), State("$style=0\n"));
            File.AppendAllText(log, "[DEMAND-F10-COMMIT] generation\n");
            return Task.CompletedTask;
        }
        EffReloadResult result = await EffReload.ReadValuesAgainAsync(Anchor, [new(Path.Combine(Deployed(), "state.ini"), [], wanted)], Key,
            TimeSpan.FromSeconds(5), poll: TimeSpan.FromMilliseconds(10));
        Assert.Equal(EffReloadStatus.Confirmed, result.Status);
        Assert.Equal(["", "Coat"], seen);
        Assert.Equal(wanted, File.ReadAllBytes(Path.Combine(Deployed(), "state.ini")));
        Assert.Single(Directory.GetDirectories(Path.Combine(_root, "plugin", "mods")));
    }

    [Fact]
    public async Task WithoutAnAnswerTheModIsBackUnderItsName()
    {
        Install();
        Mod(Deployed(), state: State("$style=2\n"));
        EffReloadResult result = await EffReload.ReadValuesAgainAsync(Anchor, [new(Path.Combine(Deployed(), "state.ini"), [], [])],
            _ => Task.CompletedTask, TimeSpan.FromMilliseconds(80), poll: TimeSpan.FromMilliseconds(10));
        Assert.Equal(EffReloadStatus.NoAnswer, result.Status);
        Assert.True(File.Exists(Path.Combine(Deployed(), "mod.ini")));

        Directory.Move(Deployed(), Path.Combine(_root, "plugin", "mods", EffReload.HoldPrefix + "Coat"));
        Assert.Equal(1, EffReload.Recover(Path.Combine(_root, "plugin", "mods")));
        Assert.True(Directory.Exists(Deployed()));
        File.Move(Path.Combine(Deployed(), "mod.ini"), Path.Combine(Deployed(), EffReload.HeldName));
        Assert.Equal(1, EffReload.Recover(Path.Combine(_root, "plugin", "mods")));
        Assert.True(File.Exists(Path.Combine(Deployed(), "mod.ini")));
    }

    [Fact]
    public void AModWhoseTexturesTheGameHasOpenIsRemovedAndPutBack()
    {
        Install();
        string mods = Path.Combine(_root, "plugin", "mods"), library = Directory.CreateDirectory(Path.Combine(_root, "library")).FullName;
        Mod(Deployed());
        Directory.CreateDirectory(Path.Combine(Deployed(), "textures", "deep"));
        string picture = Path.Combine(Deployed(), "textures", "deep", "body.dds");
        File.WriteAllText(picture, "a picture");
        string before = ModInstallTransactions.StateOf(Deployed());
        string backup = ModInstallTransactions.Create(Path.Combine(_root, "kept"), "Disable", "eff", mods, library, [Deployed()]);
        using (new FileStream(picture, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Assert.Throws<IOException>(() => Directory.Move(Deployed(), Deployed("Other")));
            Assert.Equal(new TargetRemoval(true, null), ModInstallTransactions.RemoveAsBackedUp(backup, Deployed()));
            Assert.Empty(Directory.GetFileSystemEntries(mods));
        }
        ModInstallTransactions.Rollback(backup, ModInstallTransactions.ReadManifest(backup), mods, library);
        Assert.Equal(before, ModInstallTransactions.StateOf(Deployed()));

        // An undo while it is open, and a program that shares nothing: then all of it stays.
        using (new FileStream(picture, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            ModInstallTransactions.Rollback(backup, ModInstallTransactions.ReadManifest(backup), mods, library);
        Assert.Equal(["Coat"], Directory.GetFileSystemEntries(mods).Select(Path.GetFileName));
        using (new FileStream(picture, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => ModInstallTransactions.RemoveAsBackedUp(backup, Deployed()));
        Assert.Equal(before, ModInstallTransactions.StateOf(Deployed()));
        Assert.Equal(["Coat"], Directory.GetFileSystemEntries(mods).Select(Path.GetFileName));
    }

    [Fact]
    public void AModLeftAsideIsOutOfEffsSight()
    {
        Install();
        string mods = Path.Combine(_root, "plugin", "mods"), library = Directory.CreateDirectory(Path.Combine(_root, "library")).FullName;
        Mod(Deployed());
        string backup = ModInstallTransactions.Create(Path.Combine(_root, "kept"), "Disable", "eff", mods, library, [Deployed()]);
        TargetRemoval removal = ModInstallTransactions.RemoveAsBackedUp(backup, Deployed(), _ => throw new IOException("in use"));
        Assert.True(removal.Removed && Directory.Exists(removal.LeftAt));
        Assert.Empty(EffModManifest.FindLoaded(mods));
    }

    [Fact]
    public void ASwitchIsCalledWhatTheModCallsIt()
    {
        string ini = Ini.Replace("type=cycle\n", "type=cycle\nlabel=skirt\n").Replace("type=cycle\r\n", "type=cycle\r\nlabel=skirt\r\n");
        Assert.Equal("skirt", ModShortcutScanner.ParseText(ini).Single(item => item.Section == "KeyStyle").Target);
        Assert.Equal("style", ModShortcutScanner.ParseText(Ini).Single(item => item.Section == "KeyStyle").Target);
    }

    [Theory]
    [InlineData("[Compatibility]\n; note\nallow_mod_junctions=false\nlegacy_lua_panels=false\n", "[Compatibility]\n; note\nallow_mod_junctions=true\nlegacy_lua_panels=false\n")]
    [InlineData("[Hotkeys]\r\nreload=F10\r\n\r\n[Compatibility]\r\nlegacy_lua_panels=false\r\n", "[Hotkeys]\r\nreload=F10\r\n\r\n[Compatibility]\r\nallow_mod_junctions=true\r\nlegacy_lua_panels=false\r\n")]
    [InlineData("[Hotkeys]\nreload=F10\n", "[Hotkeys]\nreload=F10\n\n[Compatibility]\nallow_mod_junctions=true\n")]
    [InlineData("[Other]\nallow_mod_junctions=true\n", "[Other]\nallow_mod_junctions=true\n\n[Compatibility]\nallow_mod_junctions=true\n")]
    public void LinksAreAllowedByOneLine(string before, string after)
    {
        Assert.False(EffLinks.IsAllowed(before));
        Assert.Equal(after, EffLinks.Allow(before));
        Assert.True(EffLinks.IsAllowed(after));

        string settings = Path.Combine(_root, "eff.ini"), backups = Path.Combine(_root, "kept");
        File.WriteAllText(settings, before);
        EffLinks.SwitchOn(settings, backups);
        EffLinks.SwitchOn(settings, backups);
        Assert.Equal(after, File.ReadAllText(settings));
        Assert.Equal(before, File.ReadAllText(Assert.Single(Directory.GetFiles(backups))));
    }

    [Fact]
    public async Task ALinkedModKeepsItsValuesInTheLibrary()
    {
        Install();
        string source = Mod(Path.Combine(_root, "library", "Coat"), state: State("$style=1\n\n[Settings]\na=1\n")), mods = Path.Combine(_root, "plugin", "mods");
        Directory.CreateDirectory(mods);
        DirectoryLinkDeployment.CreateJunction(Path.Combine(mods, "Coat"), source);
        Assert.True(EffLinks.CanBeLinked(source));
        Assert.Equal([Path.Combine(mods, "Coat")], EffModManifest.FindLoaded(mods));

        IReadOnlyList<ModPersistentValue> slot = ModPersistentPresetEngine.Capture(source, "Coat", Anchor);
        File.WriteAllText(Path.Combine(source, "state.ini"), State("$style=2\n"));
        var plan = ModPersistentPresetEngine.PlanRuntimeRestore(source, "Coat", Anchor, [.. slot]);
        ModPersistentPresetEngine.ApplyRuntimeRestore(plan);
        Assert.Equal(State("$style=1\n\n[Settings]\na=1\n"), File.ReadAllText(Path.Combine(source, "state.ini")));

        // A reload takes the link out, not what it leads to.
        string log = Path.Combine(_root, "plugin", "eff_log.txt");
        var seen = new List<int>();
        EffReloadResult result = await EffReload.ReadValuesAgainAsync(Anchor, plan.Files, _ =>
        {
            seen.Add(EffModManifest.FindLoaded(mods).Count);
            Assert.True(File.Exists(Path.Combine(source, "mod.ini")));
            File.AppendAllText(log, "[DEMAND-F10-COMMIT] generation\n");
            return Task.CompletedTask;
        }, TimeSpan.FromSeconds(5), poll: TimeSpan.FromMilliseconds(10));
        Assert.Equal(EffReloadStatus.Confirmed, result.Status);
        Assert.Equal([0, 1], seen);
        Assert.True(DirectoryLinkDeployment.PointsTo(Path.Combine(mods, "Coat"), source));
        DirectoryLinkDeployment.RemoveLink(Path.Combine(mods, "Coat"));
    }

    [Fact]
    public void AModInAnInnerFolderCannotBeLinked()
    {
        string inner = Path.Combine(_root, "library", "Hat", "Hat v2");
        Mod(inner);
        Assert.False(EffLinks.CanBeLinked(Path.Combine(_root, "library", "Hat")));
        Assert.True(EffLinks.CanBeLinked(inner + "\\"));
        Assert.Equal("Hat: target has no mod.ini", Assert.Single(EffReload.SkippedIn("[x] [MOD-JUNCTION-SKIP] entry=Hat reason=target has no mod.ini\n")));
    }

    // A linked Mod's own folder holds what the player set: an update brings the new files and leaves that.
    [Theory]
    [InlineData(true, "$style=2\n")]
    [InlineData(false, "$style=0\n")]
    public void AnUpdateOfALinkedModKeepsWhatThePlayerSet(bool linked, string expected)
    {
        string library = Path.Combine(_root, "library"), mod = Path.Combine(library, "Coat"), payload = Path.Combine(_root, "payload");
        Mod(mod, state: State("$style=2\n"));
        Mod(payload, state: State("$style=0\n"));
        File.WriteAllText(Path.Combine(payload, "new.txt"), "new");
        ModUpdateReplacement.Replace(ModUpdateReplacement.Capture(library, mod), payload, Path.Combine(_root, "updates"), "{}", keepEffState: linked);
        Assert.True(File.Exists(Path.Combine(mod, "new.txt")));
        Assert.Equal(State(expected), File.ReadAllText(Path.Combine(mod, "state.ini")));
    }

    [Fact]
    public void AnInstallIsLookedAtFromAnyOfItsPaths()
    {
        string game = Directory.CreateDirectory(Path.Combine(_root, "Endfield Game")).FullName;
        Assert.Equal(EffInstallState.NoGame, EffInstallation.Inspect(game).State);
        File.WriteAllText(Path.Combine(game, "Endfield.exe"), "x");
        Assert.Equal(EffInstallState.NotInstalled, EffInstallation.Inspect(game).State);
        Directory.CreateDirectory(Path.Combine(game, "plugin"));
        File.WriteAllText(Path.Combine(game, "plugin", "eff.dll"), "x");
        Assert.Equal(EffInstallState.NotInstalled, EffInstallation.Inspect(game).State);
        File.WriteAllText(Path.Combine(game, "vulkan-1.dll"), "x");
        EffInstallation found = EffInstallation.Inspect(game);
        Assert.Equal((EffInstallState.NoModsFolder, true), (found.State, found.MissesDirect3D11));

        string elsewhere = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
        string mods = Path.Combine(game, "plugin", "mods");
        DirectoryLinkDeployment.CreateJunction(mods, elsewhere);
        found = EffInstallation.Inspect(Path.Combine(game, "Endfield.exe"));
        Assert.Equal((EffInstallState.Ready, elsewhere), (found.State, found.ModsFolder));
        Directory.Delete(elsewhere);
        found = EffInstallation.Inspect(game);
        Assert.Equal((EffInstallState.ModsLinkBroken, elsewhere), (found.State, found.BrokenLinkTarget));
        Directory.Delete(mods);
        Directory.CreateDirectory(mods);
        found = EffInstallation.Inspect(mods);
        Assert.Equal((EffInstallState.Ready, mods, Path.Combine(game, "plugin", "eff.ini")), (found.State, found.ModsFolder, found.SettingsFile));
    }

    [Fact]
    public void OnlyABrokenLinkGoesForANewModsFolder()
    {
        string game = Directory.CreateDirectory(Path.Combine(_root, "Endfield Game")).FullName;
        Directory.CreateDirectory(Path.Combine(game, "plugin"));
        foreach (string file in new[] { "Endfield.exe", @"plugin\eff.dll", "vulkan-1.dll", "d3dcompiler_47.dll" }) File.WriteAllText(Path.Combine(game, file), "x");
        string mods = Path.Combine(game, "plugin", "mods"), elsewhere = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
        DirectoryLinkDeployment.CreateJunction(mods, elsewhere);
        Directory.Delete(elsewhere);
        EffInstallation broken = EffInstallation.Inspect(game);

        // The target is back since it was looked at: the link works again and stays.
        Directory.CreateDirectory(elsewhere);
        Assert.Throws<InvalidOperationException>(() => EffInstallation.MakeModsFolder(broken));
        Assert.NotNull(new DirectoryInfo(mods).LinkTarget);

        Directory.Delete(elsewhere);
        EffInstallation.MakeModsFolder(broken);
        Assert.Null(new DirectoryInfo(mods).LinkTarget);
        EffInstallation ready = EffInstallation.Inspect(game);
        Assert.Equal(EffInstallState.Ready, ready.State);
        Assert.Throws<InvalidOperationException>(() => EffInstallation.MakeModsFolder(ready));
    }

    [Fact]
    public void TheCheckNamesWhatKeepsAModFromWorking()
    {
        Install();
        string library = Path.Combine(_root, "library");
        string Source(string name, string ini) => Mod(Path.Combine(library, name), ini);
        string Copy(string name, string ini) => Mod(Deployed(name), ini);
        string fine = Ini, needs = Ini.Replace("id=Test_Coat", "id=Test_Hat\nrequires=Test_Coat,Test_Shoes"), old = Ini.Replace("format=3", "format=2").Replace("Test_Coat", "Test_Old");
        string efmi = Directory.CreateDirectory(Path.Combine(library, "Efmi")).FullName;
        File.WriteAllText(Path.Combine(efmi, "body.ib"), "x");
        string off = Copy("Off", fine.Replace("Test_Coat", "Test_Off"));
        File.Move(Path.Combine(off, "mod.ini"), Path.Combine(off, EffModCheck.TurnedOffName));
        (string, string, string?)[] mods =
        [
            ("Coat", Source("Coat", fine), Copy("Coat", fine)), ("Hat", Source("Hat", needs), Copy("Hat", needs)), ("Old", Source("Old", old), null),
            ("Efmi", efmi, null), ("Off", Source("Off", fine.Replace("Test_Coat", "Test_Off")), off)
        ];
        string log = Path.Combine(_root, "plugin", "eff_log.txt");
        // What a reload before the last one said is past.
        File.WriteAllText(log, "[DEMAND-AUTHOR-MOD-SKIP] root=C:/g/plugin/mods/Hat reason=old\n[DEMAND-F10-COMMIT] a\n"
            + "[DEMAND-AUTHOR-MOD-SKIP] root=C:/g/plugin/mods/Coat reason=missing resource\n[DEMAND-F10-COMMIT] b\n");

        Assert.Equal(
        [
            ("Coat", EffModIssue.LeftOutByEff, "missing resource"), ("Hat", EffModIssue.MissingRequirement, "Test_Shoes"), ("Old", EffModIssue.OldFormat, "2"),
            ("Efmi", EffModIssue.MadeForEfmi, ""), ("Off", EffModIssue.TurnedOffElsewhere, "")
        ], EffModCheck.Check(mods, Path.Combine(_root, "plugin", "mods"), log).Select(problem => (problem.Mod, problem.Issue, problem.Detail)));
    }

    [Fact]
    public void ModsThatReplaceTheSamePartAreInEachOthersWay()
    {
        string first = Mod(Path.Combine(_root, "library", "A")), second = Mod(Path.Combine(_root, "library", "B"), Ini.Replace("Test_Coat", "Test_Other"));
        string other = Mod(Path.Combine(_root, "library", "C"), Ini.Replace("target.asset=coat", "target.asset=hat"));
        // They share their key as well, which is told apart from what they replace.
        ModIniConflictSummary found = Assert.Single(ModIniConflictDetector.FindConflicts(ModIniConflictDetector.ScanDirectory(first),
            [("B", ModIniConflictDetector.ScanDirectory(second)), ("C", ModIniConflictDetector.ScanDirectory(other))]), summary => summary.Example.Contains('#'));
        Assert.Equal("B", found.InstalledModName);
        Assert.Contains("a.prefab#coat", found.Example, StringComparison.Ordinal);
        Assert.Empty(ModIniConflictDetector.ParseText("[ReplaceCoat]\ntarget.path=assets/a.prefab\ntarget.asset=coat").Overrides);
    }

    [Fact]
    public void AShapeAnimationsKeyIsAShortcutOfAnEffModOnly()
    {
        const string Section = "\n[ShapeAnimationWave]\nkey=Ctrl+7\n";
        Assert.Contains(ModShortcutScanner.ParseText(Ini + Section), shortcut => shortcut.Section.Contains("ShapeAnimationWave", StringComparison.Ordinal));
        Assert.Empty(ModShortcutScanner.ParseText("[TextureOverride]\nhash=1" + Section));
    }

    [Fact]
    public void ARunningGameHoldsTheLogsLock()
    {
        Install();
        Assert.False(EffInstallation.IsRunning(Anchor));
        string path = Path.Combine(_root, "plugin", "eff_log.lock");
        using (new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) Assert.True(EffInstallation.IsRunning(Anchor));
        Assert.False(EffInstallation.IsRunning(Anchor));
    }

    [Fact]
    public void ASwitchStepsThroughItsValuesWithoutItsKey()
    {
        string cycle = ModShortcutScanner.ParseText(Ini).Single(item => item.Section == "KeyStyle").Cycle;
        Assert.Equal("$style=0,1,2", cycle);
        ModPersistentValue Now(string variable, string value) => new("mod.ini", variable, @"$\eff\coat\" + variable[1..], value) { StateFile = "whole" };
        string? Next(string at) => EffSwitch.Next(cycle, [Now("$other", "7"), Now("$style", at)])?.Single().Value;
        Assert.Equal(["1", "2", "0", null], new[] { "0", "1.0", "2", "5" }.Select(Next));
        // Not told apart, or not there: the key has to do it.
        Assert.Null(EffSwitch.Next(cycle, [Now("$style", "0"), Now("$style", "1")]));
        Assert.Null(EffSwitch.Next(cycle, []));

        IReadOnlyList<ModPersistentValue> both = EffSwitch.Next("$a=0,1\n$b=1,0", [Now("$b", "1"), Now("$a", "0")])!;
        Assert.Equal([("$a", "1"), ("$b", "0")], both.Select(value => (value.Variable, value.Value)));
        // Only these are written, not the file a slot keeps.
        Assert.All(both, value => Assert.Null(value.StateFile));
    }

    [Theory]
    [InlineData("type=cycle\n$a=0,1\nlabel=hat", "$a=0,1")]
    [InlineData("type=cycle\n$a=0,1\n$b=2,3", "$a=0,1\n$b=2,3")]
    [InlineData("type=cycle\n$a=0,1\n$b=2,3,4", "")]
    [InlineData("type=cycle\n$a=0,1\ncondition=$b == 1", "")]
    [InlineData("type=cycle\n$a=0,$b", "")]
    [InlineData("type=hold\n$a=0,1", "")]
    [InlineData("type=toggle\n$a=1", "")]
    public void OnlyPlainSwitchesAreSetByValue(string body, string expected) => Assert.Equal(expected, EffSwitch.Read(body.Split('\n')));

    [Theory]
    [InlineData("CTRL+COMMA", 0xBC)]
    [InlineData("CTRL+LEFTBRACKET", 0xDB)]
    public void EffsNamesOfKeysCanBeSent(string key, int code)
    {
        Assert.True(ShortcutKeyPlan.TryCreate(key, out ShortcutKeyPlan? plan));
        Assert.Equal([(ushort)0x11, (ushort)code], plan!.Keys);
    }

    // Held down, the keyboard repeats Alt, which can hide the reload key from EFF.
    [Theory]
    [InlineData(false, 3, EffReloadStatus.NoAnswer)]
    [InlineData(true, 2, EffReloadStatus.Confirmed)]
    public async Task AHiddenReloadKeyGoesOutAgain(bool answered, int sends, EffReloadStatus expected)
    {
        Install();
        int sent = 0;
        EffReloadResult result = await EffReload.SendAsync(Anchor, _ =>
        {
            if (++sent == 2 && answered) File.AppendAllText(EffReload.LogBeside(Anchor), "[DEMAND-F10-COMMIT] generation=2\n");
            return Task.CompletedTask;
        }, TimeSpan.FromSeconds(3), poll: TimeSpan.FromMilliseconds(10), again: TimeSpan.FromMilliseconds(100));
        Assert.Equal((expected, sends), (result.Status, sent));
    }

    // A busy computer: the wait ends while the second key is on its way.
    [Fact]
    public async Task AnAnswerThatComesAsTheTimeEndsStillCounts()
    {
        Install();
        int sent = 0;
        EffReloadResult result = await EffReload.SendAsync(Anchor, async token =>
        {
            if (++sent != 2) return;
            await Task.Delay(400, token);
            File.AppendAllText(EffReload.LogBeside(Anchor), "[DEMAND-F10-COMMIT] generation=2\n");
        }, TimeSpan.FromMilliseconds(300), poll: TimeSpan.FromMilliseconds(10), again: TimeSpan.FromMilliseconds(1));
        Assert.Equal((EffReloadStatus.Confirmed, 2), (result.Status, sent));
    }

    // It has begun: a second key would only start another reload.
    [Fact]
    public async Task AReloadThatHasBegunGetsNoSecondKey()
    {
        Install();
        int sent = 0;
        await EffReload.SendAsync(Anchor, _ =>
        {
            sent++;
            File.AppendAllText(EffReload.LogBeside(Anchor), "[DEMAND-F10-PREPARED] generation=2\n");
            return Task.CompletedTask;
        }, TimeSpan.FromMilliseconds(500), poll: TimeSpan.FromMilliseconds(10), again: TimeSpan.FromMilliseconds(50));
        Assert.Equal(1, sent);
    }
}
