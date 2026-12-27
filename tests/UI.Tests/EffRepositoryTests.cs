using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace IntegratedModManager.UI.Tests;

// Endfield's EFF beside EFMI, on a made-up game folder: the setup that also helps to install EFF, one loader making way
// for the other and coming back, and what the user changed in a copied Mod outliving its removal.
public sealed class EffRepositoryTests
{
    private const string EffIni = "[Mod]\nformat=3\nid=Test_{0}\ncontrols=ini\n\n[Constants]\npersist $style=0\n\n[KeyStyle]\nkey=Ctrl+1\ntype=cycle\n$style=0,1,2\n\n"
        + "[Replace{0}]\ntarget.path=assets/a.prefab\ntarget.asset={0}\n";

    private static void WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    private static void Link(string link, string target)
    {
        using Process mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        mklink.WaitForExit();
        Assert.True(new DirectoryInfo(link).LinkTarget is not null, "the link");
    }

    private static string Game(AppSession app, bool installed)
    {
        string game = Path.Combine(app.TestData, "Endfield Game");
        Directory.CreateDirectory(Path.Combine(game, "plugin"));
        File.WriteAllText(Path.Combine(game, "Endfield.exe"), "not a program");
        if (installed) InstallEff(game);
        return game;
    }

    private static void InstallEff(string game)
    {
        foreach (string file in new[] { @"plugin\eff.dll", "d3dcompiler_47.dll", "vulkan-1.dll" }) File.WriteAllText(Path.Combine(game, file), "not a library");
        File.WriteAllText(Path.Combine(game, "plugin", "eff.ini"), "[Hotkeys]\nreload=F10\n");
    }

    // The first repository as EFMI's, with a link for each Mod: how this app sets one up.
    private static void MakeEfmi(JsonObject shell, AppSession app, string game)
    {
        JsonObject efmi = shell["Repositories"]![0]!.AsObject();
        efmi["Name"] = "Endfield EFMI";
        efmi["OnlineGameName"] = "Arknights: Endfield";
        efmi["OnlineCategoryId"] = "42770";
        efmi["EndfieldGamePath"] = Path.Combine(game, "Endfield.exe");
        efmi["UseDirectoryLinks"] = true;
        foreach (string name in new[] { "TestModA", "TestModB" })
        {
            string source = Path.Combine(app.TestData, "ModRepository", "TestCharacter", name), target = Path.Combine(app.TestData, "Loader", "Mods", name);
            File.WriteAllText(Path.Combine(source, "body.ib"), "x");
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        }
        Link(Path.Combine(app.TestData, "Loader", "Mods", "TestModA"), Path.Combine(app.TestData, "ModRepository", "TestCharacter", "TestModA"));
    }

    [Fact]
    public void TheSetupLeadsFromNoEffToARepository()
    {
        string game = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            game = Game(session, installed: false);
            MakeEfmi(shell, session, game);
        });
        string mods = Path.Combine(game, "plugin", "mods"), gone = Directory.CreateDirectory(Path.Combine(app.TestData, "gone")).FullName;
        app.Start();

        app.Find("AddRepositoryButton").Patterns.ExpandCollapse.Pattern.Expand();
        app.InvokeByName(app.Text("Eff.RepositoryName"));
        Assert.Equal(game, app.Find("EffGameFolderBox", TimeSpan.FromSeconds(10)).AsTextBox().Text);
        app.FindByName(app.Text("Eff.StateNotInstalled"));
        app.FindByName(app.Text("Eff.OpenManagerPage"));
        app.Capture("eff-setup-not-installed");

        // Installed meanwhile, over a mods link another tool left behind.
        InstallEff(game);
        Link(mods, gone);
        Directory.Delete(gone);
        app.InvokeByName(app.Text("Eff.LookAgain"));
        app.FindByName(app.Text("Eff.StateLinkBroken"));
        app.InvokeByName(app.Text("Eff.MakeModsFolder"));
        app.FindByName(app.Text("Eff.StateReady"));
        Assert.True(Directory.Exists(mods) && new DirectoryInfo(mods).LinkTarget is null, "a folder instead of the broken link");
        app.Capture("eff-setup-ready");

        string source = app.Find("EffSourceBox").AsTextBox().Text;
        Assert.Equal(Path.Combine(app.TestData, "ModRepository-EFF"), source);
        app.InvokeByName(app.Text("Eff.CreateRepository"));
        JsonNode saved = app.WaitForSaved(node => node["Repositories"]!.AsArray().Count == 2, "the EFF repository is saved")["Repositories"]![1]!;
        Assert.Equal(("eff", source, mods, Path.Combine(game, "plugin", "eff.ini")),
            ((string)saved["ModLoader"]!, (string)saved["SourcePath"]!, (string)saved["TargetPath"]!, (string)saved["PersistentUserIniPath"]!));
        Assert.True(Directory.Exists(source));
        Assert.Equal("ui-repository", (string)app.ReadSaved()["Repositories"]![0]!["Id"]!);
        app.AssertNoErrors();
    }

    [Fact]
    public void OneLoaderMakesWayForTheOtherAndComesBack()
    {
        string game = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            game = Game(session, installed: true);
            Directory.CreateDirectory(Path.Combine(game, "plugin", "mods"));
            MakeEfmi(shell, session, game);
            string library = Path.Combine(session.TestData, "EffRepository");
            foreach (string name in new[] { "Coat", "Hat" })
            {
                string mod = Directory.CreateDirectory(Path.Combine(library, "TestCharacter", name)).FullName;
                File.WriteAllText(Path.Combine(mod, "mod.ini"), string.Format(System.Globalization.CultureInfo.InvariantCulture, EffIni, name));
            }
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = library, ["TargetPath"] = Path.Combine(game, "plugin", "mods"),
                ["PersistentUserIniPath"] = Path.Combine(game, "plugin", "eff.ini"), ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield",
                ["OnlineCategoryId"] = "42770", ["EndfieldGamePath"] = Path.Combine(game, "Endfield.exe")
            });
            shell["SelectedRepositoryId"] = "ui-eff";
            shell["CurrentPrimarySection"] = "repository";
        });
        string effMods = Path.Combine(game, "plugin", "mods"), coat = Path.Combine(effMods, "Coat"), hat = Path.Combine(effMods, "Hat");
        string efmiMods = Path.Combine(app.TestData, "Loader", "Mods"), efmiLink = Path.Combine(efmiMods, "TestModA");
        app.Start();

        // Declined: nothing changed on either side.
        Choose(app, "Coat");
        AppSession.Invoke(app.Find("ToggleCopyButton"));
        string confirm = string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("Eff.SwitchConfirm"), "EFMI");
        app.FindByName(confirm, TimeSpan.FromSeconds(15));
        app.Capture("eff-switch");
        app.InvokeByName(app.Text("Common.Cancel"));
        Thread.Sleep(800);
        Assert.True(Directory.Exists(efmiLink) && !Directory.Exists(coat), "nothing changes without the user's yes");

        AppSession.Invoke(app.Find("ToggleCopyButton"));
        app.InvokeByName(confirm, TimeSpan.FromSeconds(15));
        WaitUntil(() => File.Exists(Path.Combine(coat, "mod.ini")), "the EFF Mod is copied");
        Assert.False(Directory.Exists(efmiLink), "EFMI's link is gone");
        Assert.True(File.Exists(Path.Combine(app.TestData, "ModRepository", "TestCharacter", "TestModA", "body.ib")), "EFMI's library is untouched");
        Assert.Null(new DirectoryInfo(coat).LinkTarget);
        app.WaitForSaved(node => node["Repositories"]![0]!["PausedMods"]?.AsArray().Count == 1, "EFMI's Mod is remembered");

        // What the game and the user changed in the copy outlives another Mod taking its place, and comes back with it.
        const string State = "; EFF Mod ID: Test_Coat\n[Values]\nstyle=2\n";
        string edited = string.Format(System.Globalization.CultureInfo.InvariantCulture, EffIni, "Coat").Replace("Ctrl+1", "Ctrl+5", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(coat, "state.ini"), State);
        File.WriteAllText(Path.Combine(coat, "mod.ini"), edited);
        Thread.Sleep(1500);
        Choose(app, "Hat");
        AppSession.Invoke(app.Find("ToggleCopyButton"));
        WaitUntil(() => File.Exists(Path.Combine(hat, "mod.ini")) && !Directory.Exists(coat), "the second Mod takes the first one's place");
        Thread.Sleep(1500);
        Choose(app, "Coat");
        AppSession.Invoke(app.Find("ToggleCopyButton"));
        WaitUntil(() => File.Exists(Path.Combine(coat, "state.ini")) && !Directory.Exists(hat), "the first Mod is back with its settings");
        Assert.Equal((State, edited), (File.ReadAllText(Path.Combine(coat, "state.ini")), File.ReadAllText(Path.Combine(coat, "mod.ini"))));
        Assert.False(File.Exists(Path.Combine(app.TestData, "EffRepository", "TestCharacter", "Coat", "state.ini")), "the library stays the author's");
        app.Capture("eff-repository");

        // Back to EFMI from the notice there.
        app.Restart(() =>
        {
            string path = Path.Combine(app.AppFolder, "beta-shell.json");
            JsonNode shell = JsonNode.Parse(File.ReadAllText(path))!;
            shell["SelectedRepositoryId"] = "ui-repository";
            File.WriteAllText(path, shell.ToJsonString());
        });
        app.Find("LoaderNoticeButton", TimeSpan.FromSeconds(15));
        app.Capture("efmi-paused");
        AppSession.Invoke(app.Find("LoaderNoticeButton"));
        app.InvokeByName(string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("Eff.SwitchConfirm"), "EFF"), TimeSpan.FromSeconds(15));
        WaitUntil(() => Directory.Exists(efmiLink) && !Directory.Exists(coat), "EFMI's Mod is back and EFF's is out", 30);
        Assert.NotNull(new DirectoryInfo(efmiLink).LinkTarget);
        app.WaitForSaved(node => node["Repositories"]![0]!["PausedMods"] is null or JsonArray { Count: 0 }
            && node["Repositories"]![1]!["PausedMods"]?.AsArray().Count == 1, "only EFF's Mods wait now");
        app.AssertNoErrors();
    }

    // The samples answered as the site does: the first Mod's archive holds an EFF Mod, the second one's an EFMI Mod.
    private static void AddLoaderSamples(AppSession app)
    {
        string folder = Path.Combine(app.TestData, "OnlineFixtures"), index = Path.Combine(folder, "fixtures.json");
        JsonNode fixtures = JsonNode.Parse(File.ReadAllText(index))!;
        void Answer(string prefix, string file, string text)
        {
            File.WriteAllText(Path.Combine(folder, file), text);
            fixtures["responses"]!.AsArray().Add(new JsonObject { ["prefix"] = prefix, ["file"] = file });
        }
        Answer("https://api.gamebanana.com/Core/Item/Data?itemtype%5B%5D=Mod&itemid%5B%5D=990100&fields%5B%5D=Files().aFiles()", "loader-files.json",
            "[" + string.Join(",", Enumerable.Range(0, 12).Select(mod => $"{{\"Files().aFiles()\":{{\"{770000 + mod}\":{{\"_sFile\":\"sample.zip\",\"_bIsArchived\":false}}}}}}")) + "]");
        Answer("https://gamebanana.com/apiv11/File/", "loader-efmi.txt", "Sample/mod.ini\nSample/Body.ib\n");
        Answer("https://gamebanana.com/apiv11/File/770000/", "loader-eff.txt", "Sample/mod.ini\nSample/meshes/Body.effres\n");
        File.WriteAllText(index, fixtures.ToJsonString());
    }

    [Fact]
    public void OnlineShowsTheLoaderAndPutsADownloadInItsRepository()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            string game = Game(session, installed: true);
            Directory.CreateDirectory(Path.Combine(game, "plugin", "mods"));
            JsonObject efmi = shell["Repositories"]![0]!.AsObject();
            (efmi["Name"], efmi["OnlineCategoryId"], efmi["OnlineGameName"]) = ("Endfield EFMI", "90001", "Arknights: Endfield");
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = Directory.CreateDirectory(Path.Combine(session.TestData, "EffRepository")).FullName,
                ["TargetPath"] = Path.Combine(game, "plugin", "mods"), ["PersistentUserIniPath"] = Path.Combine(game, "plugin", "eff.ini"),
                ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield", ["OnlineCategoryId"] = "90001"
            });
            shell["CurrentPrimarySection"] = "online";
            AddLoaderSamples(session);
        });
        Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", Path.Combine(app.TestData, "OnlineFixtures"));
        try { app.Start(); }
        finally { Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", null); }
        app.Resize(1400, 900);
        OnlineTests.Visible(app, "Sample Mod 01");
        string[] Tags() => [.. app.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("OnlineLoaderTag")).Where(tag => !tag.IsOffscreen).Select(tag => tag.Name)];
        try { WaitUntil(() => Tags() is var tags && tags.Count(tag => tag == "EFF") == 1 && tags.Contains("EFMI"), "a tag on each Mod"); }
        catch (TimeoutException ex)
        {
            app.Capture("online-loaders-missing");
            throw new TimeoutException($"{ex.Message}; shown: {string.Join(", ", Tags())}; the app reported:\n"
                + string.Join("\n", File.ReadAllLines(Path.Combine(app.AppFolder, "app-errors.log")).Where(line => line.Contains("loaders", StringComparison.Ordinal) || line.Contains("Core/Item/Data?itemtype%5B", StringComparison.Ordinal) || line.Contains("RawFileList", StringComparison.Ordinal))));
        }
        app.Capture("online-loaders");

        FlaUI.Core.Input.Mouse.Click(OnlineTests.Visible(app, "Sample Mod 01").GetClickablePoint());
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("OnlineDetailPaneTitleTextBlock"))?.Name == "Sample Mod 01", "the details");
        WaitUntil(() => app.Find("OnlineDetailPaneStatusTextBlock").Name.Contains(app.Text("Eff.TagEff"), StringComparison.Ordinal), "the loader in the details");
        AppSession.Invoke(app.Find("DownloadOnlineDetailButton"));
        app.FindByName(app.Text("Eff.DownloadTitleEff"), TimeSpan.FromSeconds(10));
        app.Capture("online-download-eff");
        app.InvokeByName(string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("Eff.DownloadTo"), "Endfield EFF"));
        // Then the usual question for the character's folder, now in the EFF repository.
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName(app.Text("Eff.DownloadTitleEff"))) is null, "the question answered");
        AppSession.Invoke(app.Find("PrimaryButton", TimeSpan.FromSeconds(10)));
        WaitUntil(() => Directory.EnumerateFiles(Path.Combine(app.TestData, "EffRepository"), "mod.ini", SearchOption.AllDirectories).Any(), "the Mod in the EFF repository", 30);
        Assert.False(Directory.Exists(Path.Combine(app.TestData, "ModRepository", "Sample Hero Aster")), "nothing in the EFMI repository");
        Assert.True(app.IsRunning);
    }

    [Fact]
    public void BothAtOnceIsASettingThatIsOff()
    {
        using AppSession app = AppSession.Configured((shell, _) =>
        {
            shell["CurrentPrimarySection"] = "updates";
            shell["UpdatesView"] = "recovery";
        }).Start();
        AutomationElement search = app.OpenSearch();
        search.AsTextBox().Text = "EFF";
        app.InvokeByName(app.Text("Eff.AllowBoth"), TimeSpan.FromSeconds(10));
        AutomationElement toggle = app.Find("BothLoadersToggleSwitch", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(toggle);
        app.Capture("eff-allow-both");
        Assert.Equal(ToggleState.Off, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
        toggle.Patterns.Toggle.Pattern.Toggle();
        app.WaitForSaved(node => (bool?)node["AllowBothEndfieldLoaders"] == true, "the setting is saved");
        app.AssertNoErrors();
    }

    private static void Choose(AppSession app, string mod)
    {
        AutomationElement row = app.FindByName(mod, TimeSpan.FromSeconds(15));
        for (AutomationElement? item = row; item is not null; item = item.Parent)
        {
            if (!item.Patterns.SelectionItem.IsSupported) continue;
            item.Patterns.SelectionItem.Pattern.Select();
            break;
        }
        Thread.Sleep(1200);
    }
}
