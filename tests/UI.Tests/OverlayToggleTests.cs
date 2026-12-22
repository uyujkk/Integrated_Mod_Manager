using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-14 and OV-15: enabling and disabling a Mod from the overlay's Mods page, through the main window's deploy service,
// in copy and in link mode. The check comes first; cancelling writes nothing; a folder changed while the check is shown
// stops the change; disabling never removes a repository folder or a folder IMM did not make. OV-16: in a character
// that allows one Mod, enabling another replaces the one enabled, in both modes, and leaves folders IMM did not make.
// OV-18: restoring a character's original look disables all its Mods IMM put there, in one change. OV-17: previous and
// next go round the character's Mods and switch to each, skipping one whose folder is gone. OV-19: the last change can
// be undone, but never over a folder changed since. OV-24: a random Mod, each once in a round. OV-06: only switches that succeeded are listed as recently used.
public sealed class OverlayToggleTests
{
    private static void WaitUntil(Func<bool> condition, string what, int seconds = 20, Func<string>? state = null)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    // What the Mods page shows, for a timeout's message.
    private static string State(AppSession app, Window overlay)
    {
        AutomationElement? toggle = Find(overlay, "OverlayModToggle");
        return $"toggle: {toggle?.Name} enabled={toggle?.IsEnabled}; lines: {string.Join(" / ", Lines(overlay))}; errors: {string.Join(" / ", app.Errors())}";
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

    private static string WriteMod(AppSession session, string name, string ini)
    {
        string path = Path.Combine(session.TestData, "ModRepository", "TestCharacter", name);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "mod.ini"), ini);
        return path;
    }

    private static AutomationElement Row(Window overlay, string name)
        => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName(name)), name);

    private static void Browse(AppSession app, Window overlay, string name)
    {
        AppSession.Invoke(Row(overlay, name));
        WaitUntil(() => Row(overlay, name).HelpText.StartsWith(app.Text("Overlay.ModStateBrowsing"), StringComparison.Ordinal), name + " browsed");
    }

    private static string[] Lines(Window overlay)
        => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModCheckLine")).Select(line => line.Name).ToArray();

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));

    private static AutomationElement Toggle(Window overlay) => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModToggle"), "toggle");

    // Clicks Enable or Disable and waits until the check or the result is shown.
    private static string[] Click(AppSession app, Window overlay, string expected)
    {
        AutomationElement toggle = Toggle(overlay);
        WaitUntil(() => toggle.IsEnabled && (expected.Length == 0 || toggle.Name == expected), "the " + expected + " button", state: () => State(app, overlay));
        AppSession.Invoke(toggle);
        string[] lines = [];
        WaitUntil(() => (lines = Lines(overlay)).Length > 0 && !lines[0].StartsWith(app.Text("Overlay.ToggleChecking"), StringComparison.Ordinal)
            && !lines[0].StartsWith(Running(app), StringComparison.Ordinal) && Toggle(overlay).IsEnabled, "the check or its result", state: () => State(app, overlay));
        return lines;
    }

    private static string[] Confirm(AppSession app, Window overlay)
    {
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModConfirm"), "confirm"));
        string[] lines = [];
        WaitUntil(() => Find(overlay, "OverlayModConfirm") is null && (lines = Lines(overlay)).Length > 0
            && !lines[0].StartsWith(Running(app), StringComparison.Ordinal) && Toggle(overlay).IsEnabled, "the result", state: () => State(app, overlay));
        return lines;
    }

    private static string Running(AppSession app) => app.Text("Overlay.ToggleRunning").Split("{0}")[0];

    private static string Files(string folder) => string.Join("|", Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal).Select(file => Path.GetRelativePath(folder, file) + "=" + File.ReadAllText(file)));

    private static bool IsLink(string path) => Directory.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    [Fact]
    public void Overlay_EnablesAndDisablesInCopyMode_AfterTheCheck()
    {
        string sourceC = string.Empty, sourceD = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            // TestModA and TestModB are both enabled: the character allows several Mods, so this is enabling, not a replace.
            shell["Repositories"]![0]!["AllowMultipleModsPerCharacter"] = true;
            // TestModC uses TestModA's keys, so enabling it shows the conflicts first. TestModD has a folder of its name
            // in the loader that IMM did not make (other content, no record).
            sourceC = WriteMod(session, "TestModC", File.ReadAllText(Path.Combine(session.TestData, "ModRepository", "TestCharacter", "TestModA", "mod.ini")));
            sourceD = WriteMod(session, "TestModD", "[TextureOverrideD]\nhash = 1234abcd\n");
            string foreign = Path.Combine(session.TestData, "Loader", "Mods", "TestModD");
            Directory.CreateDirectory(foreign);
            File.WriteAllText(Path.Combine(foreign, "mod.ini"), "; put here by hand\n");
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repositoryBefore = Files(Path.Combine(app.TestData, "ModRepository"));
        string foreignBefore = Files(Path.Combine(loader, "TestModD"));
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 4, "four Mods");

        // Enabling TestModC: the conflicts first; cancelling writes nothing.
        Browse(app, overlay, "TestModC");
        string[] check = Click(app, overlay, app.Text("Overlay.EnableMod"));
        Assert.Equal(app.Text("Overlay.ToggleCheckEnable").Replace("{0}", "TestModC"), check[0]);
        Assert.True(check.Length > 1, "the conflicts are listed");
        Assert.NotNull(Find(overlay, "OverlayModConfirm"));
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCancel"), "cancel"));
        WaitUntil(() => Lines(overlay).SequenceEqual([app.Text("Overlay.ToggleCancelled")]), "cancelled");
        Assert.False(Directory.Exists(Path.Combine(loader, "TestModC")));

        // Going on copies it in and records the copy; the gallery shows it enabled.
        Click(app, overlay, app.Text("Overlay.EnableMod"));
        Confirm(app, overlay);
        Assert.Equal(Files(sourceC), Files(Path.Combine(loader, "TestModC")));
        Assert.False(IsLink(Path.Combine(loader, "TestModC")));
        app.WaitForSaved(shell => shell["CopyDeployments"]!.AsArray().Any(record => (string?)record!["SourceRelativePath"] == @"TestCharacter\TestModC"),
            "TestModC's copy recorded");
        WaitUntil(() => Row(overlay, "TestModC").HelpText.EndsWith(app.Text("Overlay.ModStateEnabled"), StringComparison.Ordinal), "TestModC enabled");

        // Disabling IMM's own copy needs no check: the copy goes, the repository folder stays.
        string[] removed = Click(app, overlay, app.Text("Overlay.DisableMod"));
        Assert.Null(Find(overlay, "OverlayModConfirm"));
        Assert.Single(removed);
        WaitUntil(() => !Directory.Exists(Path.Combine(loader, "TestModC")), "TestModC's copy removed");
        WaitUntil(() => Row(overlay, "TestModC").HelpText.EndsWith(app.Text("Overlay.ModStateNotEnabled"), StringComparison.Ordinal), "TestModC not enabled");

        // A folder IMM did not make is left to the main window, whichever way the gallery counts it: only Close, and
        // nothing changes.
        Browse(app, overlay, "TestModD");
        string[] external = Click(app, overlay, string.Empty);
        Assert.Contains(app.Text("Overlay.ToggleExternalFolder").Replace("{0}", Path.Combine(loader, "TestModD")), external);
        Assert.Null(Find(overlay, "OverlayModConfirm"));
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCancel"), "close"));
        WaitUntil(() => Lines(overlay).Length == 0, "the check closed");

        Assert.Equal(foreignBefore, Files(Path.Combine(loader, "TestModD")));
        Assert.Equal(repositoryBefore, Files(Path.Combine(app.TestData, "ModRepository")));
        Assert.True(Directory.Exists(sourceD));
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_EnablesAndDisablesInLinkMode_AndStopsWhenTheTargetChangesDuringTheCheck()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
            // An empty loader folder: nothing enabled yet.
            string loader = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(loader)) Directory.Delete(folder, recursive: true);
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repository = Path.Combine(app.TestData, "ModRepository");
        string repositoryBefore = Files(repository);
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 2, "two Mods");

        // Nothing to know: TestModA is linked at once.
        Browse(app, overlay, "TestModA");
        Click(app, overlay, app.Text("Overlay.EnableMod"));
        WaitUntil(() => IsLink(Path.Combine(loader, "TestModA")), "TestModA linked");
        Assert.Equal(Path.Combine(repository, "TestCharacter", "TestModA"),
            Directory.ResolveLinkTarget(Path.Combine(loader, "TestModA"), returnFinalTarget: false)!.FullName.TrimEnd('\\'));

        // TestModB replaces the character's link; a folder put at its target while the check is shown stops the change
        // before anything is written.
        Browse(app, overlay, "TestModB");
        string[] check = Click(app, overlay, app.Text("Overlay.ReplaceMod"));
        Assert.Equal(app.Text("Overlay.ToggleCheckReplace").Replace("{0}", "TestModB"), check[0]);
        Assert.Contains(app.Text("Overlay.ToggleReplacesSiblings").Replace("{0}", "TestModA"), check);
        Assert.Equal(app.Text("Overlay.ToggleConfirmReplace"), AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModConfirm"), "confirm").Name);
        string intruder = Path.Combine(loader, "TestModB");
        Directory.CreateDirectory(intruder);
        File.WriteAllText(Path.Combine(intruder, "note.txt"), "made meanwhile");
        string[] stopped = Confirm(app, overlay);
        Assert.StartsWith(app.Text("LocalLibrary.StoppedBeforeAnyChange"), stopped[0], StringComparison.Ordinal);
        Assert.True(IsLink(Path.Combine(loader, "TestModA")), "TestModA's link stays");
        Assert.Equal("made meanwhile", File.ReadAllText(Path.Combine(intruder, "note.txt")));

        // Checked again without it: TestModA's link goes and TestModB's comes.
        Directory.Delete(intruder, recursive: true);
        Click(app, overlay, app.Text("Overlay.ReplaceMod"));
        Confirm(app, overlay);
        Assert.True(IsLink(Path.Combine(loader, "TestModB")), "TestModB linked");
        Assert.False(Directory.Exists(Path.Combine(loader, "TestModA")), "TestModA's link replaced");

        // Disabling removes only the link; the repository keeps every file.
        Click(app, overlay, app.Text("Overlay.DisableMod"));
        WaitUntil(() => !Directory.Exists(Path.Combine(loader, "TestModB")), "TestModB's link removed");
        Assert.Equal(repositoryBefore, Files(repository));
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_ReplacesTheCharactersCopy_AndLeavesWeaponsOtherCharactersAndForeignFolders()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = false;
            string loader = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(loader)) Directory.Delete(folder, recursive: true);
            // TestModX has a folder of its name in the loader that IMM did not make; a weapon of another folder and
            // another character's Mod are enabled by hand.
            WriteMod(session, "TestModX", "[TextureOverrideX]\nhash = 5678abcd\n");
            string foreign = Path.Combine(loader, "TestModX");
            Directory.CreateDirectory(foreign);
            File.WriteAllText(Path.Combine(foreign, "mod.ini"), "; put here by hand\n");
            foreach (string other in new[] { "Sword", "Coat" })
            {
                string deployed = Path.Combine(loader, other);
                Directory.CreateDirectory(deployed);
                File.WriteAllText(Path.Combine(deployed, "mod.ini"), "; " + other + "\n");
            }
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repository = Path.Combine(app.TestData, "ModRepository");
        string repositoryBefore = Files(repository);
        string othersBefore = string.Join("#", new[] { "TestModX", "Sword", "Coat" }.Select(name => Files(Path.Combine(loader, name))));
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 3, "three Mods");

        // Nothing of the character enabled: enabling TestModA replaces nothing, and the folder IMM did not make is named
        // first, since it may still change how the character looks.
        Browse(app, overlay, "TestModA");
        string[] first = Click(app, overlay, app.Text("Overlay.EnableMod"));
        Assert.Equal(app.Text("Overlay.ToggleCheckEnable").Replace("{0}", "TestModA"), first[0]);
        Assert.Contains(app.Text("Overlay.ToggleKeepsSiblings").Replace("{0}", "TestModX"), first);
        Confirm(app, overlay);
        WaitUntil(() => Directory.Exists(Path.Combine(loader, "TestModA")), "TestModA copied");
        app.WaitForSaved(shell => shell["CopyDeployments"]!.AsArray().Any(record => (string?)record!["SourceRelativePath"] == @"TestCharacter\TestModA"),
            "TestModA's copy recorded");

        // TestModB replaces it: the button says so, the check names what goes and what stays, and one change does both.
        Browse(app, overlay, "TestModB");
        string[] check = Click(app, overlay, app.Text("Overlay.ReplaceMod"));
        Assert.Equal(app.Text("Overlay.ToggleCheckReplace").Replace("{0}", "TestModB"), check[0]);
        Assert.Contains(app.Text("Overlay.ToggleReplacesSiblings").Replace("{0}", "TestModA"), check);
        Assert.Contains(app.Text("Overlay.ToggleKeepsSiblings").Replace("{0}", "TestModX"), check);
        Assert.True(Directory.Exists(Path.Combine(loader, "TestModA")), "nothing changes before the confirmation");
        Confirm(app, overlay);

        Assert.False(Directory.Exists(Path.Combine(loader, "TestModA")), "TestModA's copy replaced");
        Assert.Equal(Files(Path.Combine(repository, "TestCharacter", "TestModB")), Files(Path.Combine(loader, "TestModB")));
        app.WaitForSaved(shell => shell["CopyDeployments"]!.AsArray() is var records
                && records.Any(record => (string?)record!["SourceRelativePath"] == @"TestCharacter\TestModB")
                && records.All(record => (string?)record!["SourceRelativePath"] != @"TestCharacter\TestModA"),
            "TestModB recorded, TestModA's record gone");
        WaitUntil(() => Row(overlay, "TestModB").HelpText.EndsWith(app.Text("Overlay.ModStateEnabled"), StringComparison.Ordinal), "TestModB enabled");
        Assert.Equal(othersBefore, string.Join("#", new[] { "TestModX", "Sword", "Coat" }.Select(name => Files(Path.Combine(loader, name)))));
        Assert.Equal(repositoryBefore, Files(repository));
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_RestoresTheCharactersOriginalLook_AfterListingWhatGoesAndWhatStays()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            // TestModA and TestModB are IMM's copies (the character allows several Mods). TestModX has a folder of its
            // name that IMM did not make. Coat, another character's Mod, uses one of TestModA's game resources.
            OverlaySamples.Apply(shell, session);
            shell["Repositories"]![0]!["AllowMultipleModsPerCharacter"] = true;
            string loader = Path.Combine(session.TestData, "Loader", "Mods");
            const string shared = "\n[TextureOverrideShared]\nhash = 0badf00d\n";
            File.AppendAllText(Path.Combine(loader, "TestModA", "mod.ini"), shared);
            WriteMod(session, "TestModX", "[TextureOverrideX]\nhash = 5678abcd\n");
            string foreign = Path.Combine(loader, "TestModX");
            Directory.CreateDirectory(foreign);
            File.WriteAllText(Path.Combine(foreign, "mod.ini"), "; put here by hand\n");
            string coat = Path.Combine(loader, "Coat");
            Directory.CreateDirectory(coat);
            File.WriteAllText(Path.Combine(coat, "mod.ini"), shared);
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repository = Path.Combine(app.TestData, "ModRepository");
        string repositoryBefore = Files(repository);
        string othersBefore = string.Join("#", new[] { "TestModX", "Coat" }.Select(name => Files(Path.Combine(loader, name))));
        string separator = app.Text("Common.ListSeparator");
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 3, "three Mods");
        AutomationElement restore = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRestoreOriginal"), "original look");

        string[] Check()
        {
            WaitUntil(() => restore.IsEnabled, "the original look button");
            AppSession.Invoke(restore);
            string[] lines = [];
            WaitUntil(() => (lines = Lines(overlay)).Length > 1 && Find(overlay, "OverlayModConfirm") is not null, "the restore check",
                state: () => State(app, overlay));
            return lines;
        }

        // The check lists what goes, what stays and what shares its resources; cancelling writes nothing.
        string[] check = Check();
        Assert.Equal(app.Text("Overlay.RestoreCheckTitle").Replace("{0}", "TestCharacter"), check[0]);
        Assert.Contains(app.Text("Overlay.RestoreWillDisable").Replace("{0}", "TestModA" + separator + "TestModB"), check);
        Assert.Contains(app.Text("Overlay.ToggleKeepsSiblings").Replace("{0}", "TestModX"), check);
        Assert.Contains(app.Text("Overlay.RestoreShared").Replace("{0}", "Coat"), check);
        Assert.Equal(app.Text("Overlay.RestoreConfirm"), AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModConfirm"), "confirm").Name);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCancel"), "cancel"));
        WaitUntil(() => Lines(overlay).SequenceEqual([app.Text("Overlay.ToggleCancelled")]), "cancelled");
        Assert.True(Directory.Exists(Path.Combine(loader, "TestModA")) && Directory.Exists(Path.Combine(loader, "TestModB")), "nothing disabled");

        // TestModB changed while the check was shown: nothing is disabled, TestModA included.
        Check();
        File.AppendAllText(Path.Combine(loader, "TestModB", "mod.ini"), "; edited meanwhile\n");
        string[] stopped = Confirm(app, overlay);
        Assert.StartsWith(app.Text("LocalLibrary.StoppedBeforeAnyChange"), stopped[0], StringComparison.Ordinal);
        Assert.True(Directory.Exists(Path.Combine(loader, "TestModA")), "TestModA stays");
        Assert.EndsWith("; edited meanwhile\n", File.ReadAllText(Path.Combine(loader, "TestModB", "mod.ini")), StringComparison.Ordinal);

        // Checked again: both of IMM's copies go in one change, their records with them; everything else stays.
        Check();
        string[] done = Confirm(app, overlay);
        Assert.Equal(app.Text("Overlay.RestoreDone").Replace("{0}", "TestCharacter").Replace("{1}", "TestModA" + separator + "TestModB"), done[0]);
        Assert.False(Directory.Exists(Path.Combine(loader, "TestModA")), "TestModA disabled");
        Assert.False(Directory.Exists(Path.Combine(loader, "TestModB")), "TestModB disabled");
        app.WaitForSaved(shell => shell["CopyDeployments"]!.AsArray().All(record =>
                (string?)record!["SourceRelativePath"] is not (@"TestCharacter\TestModA" or @"TestCharacter\TestModB")),
            "the copies' records gone");
        Assert.Equal(othersBefore, string.Join("#", new[] { "TestModX", "Coat" }.Select(name => Files(Path.Combine(loader, name)))));
        Assert.Equal(repositoryBefore, Files(repository));
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_PreviousAndNext_GoRoundTheCharactersMods_AndSwitchToEach()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
            string loader = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(loader)) Directory.Delete(folder, recursive: true);
            WriteMod(session, "TestModC", "[TextureOverrideC]\nhash = 9abc1234\n");
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repository = Path.Combine(app.TestData, "ModRepository");
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 3, "three Mods");
        AutomationElement next = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModNext"), "next");
        AutomationElement previous = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModPrevious"), "previous");
        string Position() => Find(overlay, "OverlayModPosition")?.Name ?? string.Empty;
        string Position2(int index) => app.Text("Overlay.ModPosition").Replace("{0}", index.ToString()).Replace("{1}", "3");

        // Only the Mod stepped to is linked, at once: a switch with nothing else to know.
        void Step(AutomationElement button, string expected)
        {
            WaitUntil(() => button.IsEnabled, "the step button", state: () => State(app, overlay));
            AppSession.Invoke(button);
            WaitUntil(() => IsLink(Path.Combine(loader, expected))
                    && Directory.GetDirectories(loader).Length == 1 && Toggle(overlay).IsEnabled && button.IsEnabled,
                expected + " alone linked", state: () => State(app, overlay) + "; loader: " + string.Join(",", Directory.GetDirectories(loader).Select(Path.GetFileName)));
            Assert.Null(Find(overlay, "OverlayModConfirm"));
        }

        Browse(app, overlay, "TestModA");
        WaitUntil(() => Position() == Position2(1), "position 1/3", state: () => Position());
        Click(app, overlay, app.Text("Overlay.EnableMod"));
        WaitUntil(() => IsLink(Path.Combine(loader, "TestModA")), "TestModA linked");

        Step(next, "TestModB");
        WaitUntil(() => Position() == Position2(2), "position 2/3", state: () => Position());
        Step(next, "TestModC");
        // From the last back round to the first, and back again.
        Step(next, "TestModA");
        Step(previous, "TestModC");

        // TestModB's folder goes: stepping back from TestModC skips it.
        Directory.Delete(Path.Combine(repository, "TestCharacter", "TestModB"), recursive: true);
        Step(previous, "TestModA");
        Assert.True(Directory.Exists(Path.Combine(repository, "TestCharacter", "TestModA")));
        app.AssertNoErrors();
    }

    // OV-24: three random switches bring each of the character's Mods once. Left out, starred only or alone, a Mod comes or
    // does not as set, the reason is given when none can come, and a blocked pick changes nothing.
    [Fact]
    public void Overlay_SwitchesToARandomMod_EachOnceInARound_AndSaysWhenNoneCanCome()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
            string mods = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(mods)) Directory.Delete(folder, recursive: true);
            WriteMod(session, "TestModC", "[TextureOverrideC]\nhash = 9abc1234\n");
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repositoryBefore = Files(Path.Combine(app.TestData, "ModRepository"));
        string[] Loaded() => [.. Directory.GetDirectories(loader).Select(path => Path.GetFileName(path)!)];
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 3, "three Mods");
        AutomationElement shuffle = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModShuffle"), "shuffle");

        string Shuffle()
        {
            string before = string.Join(",", Loaded());
            WaitUntil(() => shuffle.IsEnabled && Toggle(overlay).IsEnabled, "shuffle ready", state: () => State(app, overlay));
            shuffle.Patterns.Invoke.Pattern.Invoke();
            WaitUntil(() => Loaded() is { Length: 1 } now && now[0] != before && IsLink(Path.Combine(loader, now[0])) && Toggle(overlay).IsEnabled,
                "another Mod", state: () => State(app, overlay) + "; loaded " + string.Join(",", Loaded()));
            return Loaded()[0];
        }
        string[] round = [Shuffle(), Shuffle(), Shuffle()];
        Assert.Equal(["TestModA", "TestModB", "TestModC"], round.Order());
        string current = round[2], other = round[0], left = round[1];

        // The options, in the arrow's flyout.
        AutomationElement[] Options(string id) => overlay.FindAllDescendants(cf => cf.ByAutomationId(id)) is { Length: > 0 } inside ? inside
            : overlay.Automation.GetDesktop().FindAllDescendants(cf => cf.ByAutomationId(id));
        void Set(string id, string? name)
        {
            shuffle.Patterns.ExpandCollapse.Pattern.Expand();
            AutomationElement? box = null;
            WaitUntil(() => (box = Options(id).FirstOrDefault(option => name is null || option.Name == name)) is not null, id + " " + name);
            box!.Patterns.Toggle.Pattern.Toggle();
            Thread.Sleep(300);
            shuffle.Patterns.ExpandCollapse.Pattern.Collapse();
            Thread.Sleep(400);
        }
        string Reason()
        {
            shuffle.Patterns.Invoke.Pattern.Invoke();
            string[] lines = [];
            WaitUntil(() => (lines = Lines(overlay)).Length > 0, "a reason", state: () => State(app, overlay));
            return string.Join(" ", lines);
        }

        // One left out: only the other can come. Its place taken by a folder of someone else's, nothing changes.
        Set("OverlayShuffleMod", left);
        app.WaitForSaved(shell => shell["OverlayShuffleExcluded"]?.AsArray() is [{ } only] && (string?)only["RelativePath"] == @"TestCharacter\" + left, "the exclusion saved");
        string foreign = Path.Combine(loader, other);
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "note.txt"), "mine");
        Assert.Contains(app.Text("Overlay.ToggleExternalFolder").Split("{0}")[0], Reason(), StringComparison.Ordinal);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(foreign, "note.txt")));
        Assert.True(IsLink(Path.Combine(loader, current)), "the Mod in use stays");
        Directory.Delete(foreign, recursive: true);
        Assert.Equal(other, Shuffle());

        // Both others out: only the one in use is left. Starred only, with no star: none.
        Set("OverlayShuffleMod", current);
        Assert.Equal(app.Text("Overlay.ShuffleOnlyCurrent").Replace("{0}", "TestCharacter"), Reason());
        Set("OverlayShuffleFavoritesOnly", null);
        WaitUntil(() => Reason() == app.Text("Overlay.ShuffleNoFavorites").Replace("{0}", "TestCharacter"), "no favourite", state: () => State(app, overlay));
        Assert.Equal([other], Loaded());
        Assert.Equal(repositoryBefore, Files(Path.Combine(app.TestData, "ModRepository")));
        app.AssertNoErrors();
    }

    // OV-06: A, B and A again list A first and once; a cancelled and a stopped switch to C are not listed, nor is another
    // repository's use. A combination is shown on the Presets page. Clearing forgets the list and changes no file.
    [Fact]
    public void Overlay_ListsWhatWasSwitchedToLast_NewestFirst_WithoutCancelledOrStoppedOnes()
    {
        static JsonObject Use(string repository, int kind, string mod, string preset, string name) => new()
        {
            ["RepositoryId"] = repository, ["Kind"] = kind, ["ModPath"] = mod, ["PresetId"] = preset, ["Name"] = name, ["UsedAtUtc"] = "2026-12-01T10:00:00Z"
        };
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
            string loader = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(loader)) Directory.Delete(folder, recursive: true);
            WriteMod(session, "TestModC", "[TextureOverrideC]\nhash = 9abc1234\n");
            shell["ConfigurationProfiles"] = new JsonArray(new JsonObject
            {
                ["Id"] = "with-b", ["RepositoryId"] = "ui-repository", ["Name"] = "With B", ["ModRelativePaths"] = new JsonArray(@"TestCharacter\TestModB"),
                ["IncludesPersistentState"] = false, ["PersistentStates"] = new JsonArray()
            });
            shell["OverlayRecentUses"] = new JsonArray(
                Use("other-repository", 0, @"TestCharacter\TestModC", "", @"TestCharacter\TestModC"),
                Use("ui-repository", 2, "", "with-b", "Its old name"),
                Use("ui-repository", 1, @"TestCharacter\TestModA", "deleted-slot", "Old look"));
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repository = Path.Combine(app.TestData, "ModRepository");
        string repositoryBefore = Files(repository);
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 3, "three Mods");

        void Enable(string name, string button)
        {
            Browse(app, overlay, name);
            Click(app, overlay, app.Text(button));
            if (Find(overlay, "OverlayModConfirm") is not null) Confirm(app, overlay);
            WaitUntil(() => IsLink(Path.Combine(loader, name)) && Toggle(overlay).IsEnabled, name + " linked", state: () => State(app, overlay));
        }
        Enable("TestModA", "Overlay.EnableMod");
        Enable("TestModB", "Overlay.ReplaceMod");
        Enable("TestModA", "Overlay.ReplaceMod");

        // C once cancelled, once stopped by a folder that appeared during the check.
        Browse(app, overlay, "TestModC");
        Click(app, overlay, app.Text("Overlay.ReplaceMod"));
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModCancel"), "cancel"));
        Click(app, overlay, app.Text("Overlay.ReplaceMod"));
        Directory.CreateDirectory(Path.Combine(loader, "TestModC"));
        Assert.StartsWith(app.Text("LocalLibrary.StoppedBeforeAnyChange"), Confirm(app, overlay)[0], StringComparison.Ordinal);
        Directory.Delete(Path.Combine(loader, "TestModC"));

        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModRecent"), "recent"));
        string[] Mods() => [.. overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Select(row => row.Name)];
        WaitUntil(() => Mods().SequenceEqual(["TestCharacter · TestModA", "TestCharacter · TestModB"]), "A then B", state: () => string.Join(",", Mods()));
        Assert.EndsWith(app.Text("Overlay.RecentKindMod"), Row(overlay, "TestCharacter · TestModA").HelpText, StringComparison.Ordinal);
        Assert.Equal(app.Text("Overlay.RecentGone").Replace("{0}", "Old look").Replace("{1}", app.Text("Overlay.RecentKindSlot")),
            AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModRecentGone"), "the deleted slot").Name);
        app.WaitForSaved(shell => shell["OverlayRecentUses"]!.AsArray().Select(use => (string?)use!["Name"]).SequenceEqual(
            [@"TestCharacter\TestModA", @"TestCharacter\TestModB", @"TestCharacter\TestModC", "Its old name", "Old look"]), "A and B saved first, C only of the other repository");

        // A combination has its name of now, and opens on the Presets page; nothing is applied.
        AutomationElement preset = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModRecentPreset"), "the combination");
        Assert.Equal("With B", preset.Name);
        AppSession.Invoke(preset);
        AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayCombinationDetails").Or(cf.ByAutomationId("OverlayCombinationMod")), "its Mods on the Presets page");
        Assert.True(IsLink(Path.Combine(loader, "TestModA")));
        Assert.Single(Directory.GetDirectories(loader));

        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModRecentClear"), "clear"));
        WaitUntil(() => Find(overlay, "OverlayModsEmptyText")?.Name == app.Text("Overlay.NoRecent"), "the empty list");
        app.WaitForSaved(shell => shell["OverlayRecentUses"]?.AsArray() is { Count: 1 } left && (string?)left[0]!["RepositoryId"] == "other-repository",
            "only the other repository's use left");
        Assert.Equal(repositoryBefore, Files(repository));
        Assert.True(IsLink(Path.Combine(loader, "TestModA")), "clearing disables nothing");
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_UndoesTheLastSwitch_ButNotOverAFolderChangedSince()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            shell["Repositories"]![0]!["UseDirectoryLinks"] = false;
            string loader = Path.Combine(session.TestData, "Loader", "Mods");
            foreach (string folder in Directory.GetDirectories(loader)) Directory.Delete(folder, recursive: true);
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string repository = Path.Combine(app.TestData, "ModRepository");
        string repositoryBefore = Files(repository);
        Window overlay = OpenModsPage(app);
        WaitUntil(() => overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Length == 2, "two Mods");
        AutomationElement next = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModNext"), "next");
        AutomationElement undo = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayUndoLast"), "undo");
        bool Only(string name) => Directory.Exists(Path.Combine(loader, name)) && Directory.GetDirectories(loader).Length == 1;

        void SwitchToB()
        {
            WaitUntil(() => next.IsEnabled, "next");
            AppSession.Invoke(next);
            WaitUntil(() => Only("TestModB") && Toggle(overlay).IsEnabled, "TestModB alone", state: () => State(app, overlay));
        }

        string[] CheckUndo()
        {
            WaitUntil(() => undo.IsEnabled, "undo");
            AppSession.Invoke(undo);
            string[] lines = [];
            WaitUntil(() => (lines = Lines(overlay)).Length > 1 && !lines[0].StartsWith(app.Text("Overlay.ToggleChecking"), StringComparison.Ordinal),
                "the undo check", state: () => State(app, overlay));
            return lines;
        }

        Browse(app, overlay, "TestModA");
        Click(app, overlay, app.Text("Overlay.EnableMod"));
        WaitUntil(() => Only("TestModA"), "TestModA copied");
        string copyA = Files(Path.Combine(loader, "TestModA"));
        SwitchToB();

        // The check says what it undoes; going on puts TestModA's copy and its record back.
        string[] check = CheckUndo();
        Assert.Equal(app.Text("Overlay.UndoCheckTitle"), check[0]);
        Assert.StartsWith(app.Text("Overlay.UndoWill").Split("{0}")[0], check[1], StringComparison.Ordinal);
        Assert.Contains("TestModB", check[1], StringComparison.Ordinal);
        Assert.Equal(app.Text("Overlay.UndoConfirm"), AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModConfirm"), "confirm").Name);
        string[] done = Confirm(app, overlay);
        Assert.StartsWith(app.Text("Overlay.UndoDone").Split("{0}")[0], done[0], StringComparison.Ordinal);
        WaitUntil(() => Only("TestModA"), "TestModA back alone");
        Assert.Equal(copyA, Files(Path.Combine(loader, "TestModA")));
        app.WaitForSaved(shell => shell["CopyDeployments"]!.AsArray() is var records
                && records.Any(record => (string?)record!["SourceRelativePath"] == @"TestCharacter\TestModA")
                && records.All(record => (string?)record!["SourceRelativePath"] != @"TestCharacter\TestModB"),
            "TestModA recorded again, TestModB not");

        // Switched again and TestModB edited by hand: the overlay refuses, says why, and changes nothing.
        SwitchToB();
        File.AppendAllText(Path.Combine(loader, "TestModB", "mod.ini"), "; my edit\n");
        string[] refused = CheckUndo();
        Assert.Contains(app.Text("Overlay.UndoChangedSince").Replace("{0}", "TestModB"), refused);
        Assert.Null(Find(overlay, "OverlayModConfirm"));
        Assert.True(Only("TestModB"), "nothing undone");
        Assert.EndsWith("; my edit\n", File.ReadAllText(Path.Combine(loader, "TestModB", "mod.ini")), StringComparison.Ordinal);
        Assert.Equal(repositoryBefore, Files(repository));
        app.AssertNoErrors();
    }
}
