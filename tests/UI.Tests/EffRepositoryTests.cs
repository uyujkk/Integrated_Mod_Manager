using System.Diagnostics;
using System.IO.Compression;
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

    // EFF's latest release as GitHub names it, with made-up packages.
    private static void AddRelease(AppSession app)
    {
        string folder = Path.Combine(app.TestData, "OnlineFixtures"), index = Path.Combine(folder, "fixtures.json");
        JsonNode fixtures = JsonNode.Parse(File.ReadAllText(index))!;
        var assets = new JsonArray();
        void Add(string name, params string[] files)
        {
            string package = Path.Combine(folder, name), url = "https://github.com/ssice-a/EFF/releases/download/v9.8.7/" + name;
            using (ZipArchive zip = ZipFile.Open(package, ZipArchiveMode.Create))
            {
                foreach (string file in files)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                    writer.Write(file.EndsWith(".ini", StringComparison.Ordinal) ? "[Hotkeys]\nreload=F10\n" : "not a library");
                }
            }
            assets.Add(new JsonObject
            {
                ["name"] = name, ["browser_download_url"] = url, ["size"] = new FileInfo(package).Length,
                ["digest"] = "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(package)))
            });
            fixtures["responses"]!.AsArray().Add(new JsonObject { ["prefix"] = url, ["file"] = name });
        }
        Add("EFF_v9.8.7_dll.zip", "plugin/eff.dll", "plugin/eff.ini", "vulkan-1.dll", "d3dcompiler_47.dll");
        Add("EFF_Shared_Native_Tools_v9.8.7.zip", "EFF_Native_Tools/nativepack/eff_author_assets.dll");
        File.WriteAllText(Path.Combine(folder, "eff-release.json"), new JsonObject { ["tag_name"] = "v9.8.7", ["assets"] = assets }.ToJsonString());
        fixtures["responses"]!.AsArray().Add(new JsonObject { ["prefix"] = "https://api.github.com/repos/ssice-a/EFF/releases/latest", ["file"] = "eff-release.json" });
        File.WriteAllText(index, fixtures.ToJsonString());
    }

    // The author's tools are downloaded on the user's click and asked in a process of their own: one that cannot run, as
    // this made-up one, is said and leaves the app and the quick check as they are.
    [Fact]
    public void TheFullCheckGetsTheAuthorsToolsAndOutlivesThem()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            string game = Game(session, installed: true), library = Path.Combine(session.TestData, "EffRepository");
            Directory.CreateDirectory(Path.Combine(game, "plugin", "mods"));
            string mod = Directory.CreateDirectory(Path.Combine(library, "TestCharacter", "Coat")).FullName;
            File.WriteAllText(Path.Combine(mod, "mod.ini"), string.Format(System.Globalization.CultureInfo.InvariantCulture, EffIni, "Coat"));
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = library, ["TargetPath"] = Path.Combine(game, "plugin", "mods"),
                ["PersistentUserIniPath"] = Path.Combine(game, "plugin", "eff.ini"), ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield",
                ["OnlineCategoryId"] = "42770"
            });
            shell["SelectedRepositoryId"] = "ui-eff";
            shell["CurrentPrimarySection"] = "repository";
            AddRelease(session);
        });
        Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", Path.Combine(app.TestData, "OnlineFixtures"));
        try { app.Start(); }
        finally { Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", null); }
        string? tools = Environment.GetEnvironmentVariable("IMM_UI_EFF_TOOLS");
        string cache = Path.Combine(app.AppFolder, "cache", "eff");

        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("TestCharacter")) is not null, "the EFF Mods");
        app.InvokeLoaderMenu("Check");
        app.FindByName(app.Text("Eff.FullCheck"), TimeSpan.FromSeconds(15));
        app.Capture("eff-check-quick");
        app.InvokeByName(app.Text("Eff.FullCheck"));
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("EffToolsText"))?.Name.Contains("9.8.7", StringComparison.Ordinal) == true, "the size and version of the tools");
        Assert.False(Directory.Exists(cache), "nothing is downloaded before the click");
        app.Capture("eff-tools");
        app.InvokeByName(app.Text("Eff.ToolsDownload"));
        string failed = app.Text("Eff.FullCheckFailed").Split("{0}")[0];
        WaitUntil(() => app.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Properties.Name.ValueOrDefault?.Contains(failed, StringComparison.Ordinal) == true), "the check that could not run");
        app.Capture("eff-check-failed");
        Assert.Equal(["tools-v9.8.7"], Directory.GetFileSystemEntries(cache).Select(Path.GetFileName));
        app.InvokeByName(app.Text("Dialogs.OK"));
        if (tools is null) return;

        // On this PC only: the real library, on a folder with a Mod it accepts and one it does not.
        File.Copy(Path.Combine(tools, "eff_author_assets.dll"), Path.Combine(cache, "tools-v9.8.7", "EFF_Native_Tools", "nativepack", "eff_author_assets.dll"), overwrite: true);
        Thread.Sleep(800);
        app.InvokeLoaderMenu("Check");
        string full = app.Text("Eff.CheckedFully");
        WaitUntil(() => app.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Properties.Name.ValueOrDefault?.Contains(full, StringComparison.Ordinal) == true), "the full check");
        app.Capture("eff-check-full");
    }

    [Fact]
    public void TheSetupLeadsFromNoEffToARepository()
    {
        string game = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            game = Game(session, installed: false);
            File.WriteAllText(Path.Combine(game, "d3dcompiler_47.dll"), "the game's own");
            MakeEfmi(shell, session, game);
            AddRelease(session);
        });
        string mods = Path.Combine(game, "plugin", "mods"), gone = Directory.CreateDirectory(Path.Combine(app.TestData, "gone")).FullName;
        Link(mods, gone);
        Directory.Delete(gone);
        Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", Path.Combine(app.TestData, "OnlineFixtures"));
        try { app.Start(); }
        finally { Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", null); }

        app.Find("AddRepositoryButton").Patterns.ExpandCollapse.Pattern.Expand();
        app.InvokeByName(app.Text("Eff.RepositoryName"));
        app.FindByName(app.Text("Eff.StateNotInstalled"), TimeSpan.FromSeconds(10));
        AutomationElement start = app.FindByName(app.Text("Eff.InstallAndUse"));
        WaitUntil(() => start.IsEnabled, "the release is found");
        app.Capture("eff-setup-not-installed");
        // Where things are is there for who looks for it.
        app.Expand("EffMoreOptions");
        Assert.Equal(game, app.Find("EffGameFolderBox").AsTextBox().Text);
        string source = app.Find("EffSourceBox").AsTextBox().Text;
        Assert.Equal(Path.Combine(app.TestData, "ModRepository-EFF"), source);
        app.Capture("eff-setup-more");
        app.Collapse("EffMoreOptions");
        Assert.False(File.Exists(Path.Combine(game, "plugin", "eff.dll")), "nothing is installed before the click");

        // One click does the rest, also over a mods link another tool left behind.
        AppSession.Invoke(start);
        JsonNode saved = app.WaitForSaved(node => node["Repositories"]!.AsArray().Count == 2, "the EFF repository is saved")["Repositories"]![1]!;
        Assert.Equal(("eff", source, mods, Path.Combine(game, "plugin", "eff.ini")),
            ((string)saved["ModLoader"]!, (string)saved["SourcePath"]!, (string)saved["TargetPath"]!, (string)saved["PersistentUserIniPath"]!));
        Assert.True(Directory.Exists(source));
        Assert.True(Directory.Exists(mods) && new DirectoryInfo(mods).LinkTarget is null, "a folder instead of the broken link");
        Assert.Equal("not a library", File.ReadAllText(Path.Combine(game, "d3dcompiler_47.dll")));
        string backup = Assert.Single(Directory.GetDirectories(Path.Combine(app.AppFolder, "backups", "eff-install")));
        Assert.Equal("the game's own", File.ReadAllText(Path.Combine(backup, "d3dcompiler_47.dll")));
        app.Capture("eff-setup-done");
        Assert.Equal("ui-repository", (string)app.ReadSaved()["Repositories"]![0]!["Id"]!);
        // The samples have no answer for the rest of what the app asks at its start, which it notes.
        Assert.DoesNotContain(File.ReadAllLines(Path.Combine(app.AppFolder, "app-errors.log")), line => line.Contains("EFF", StringComparison.Ordinal));
    }

    // Found along with the app's own update check, shown above the Mods, and done with one click there and one in the dialog.
    [Fact]
    public void ANewerEffIsOfferedAndInstalled()
    {
        string game = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            game = Game(session, installed: true);
            Directory.CreateDirectory(Path.Combine(game, "plugin", "mods"));
            string source = Path.Combine(session.TestData, "eff.cs"), dll = Path.Combine(game, "plugin", "eff.dll");
            File.WriteAllText(source, "[assembly: System.Reflection.AssemblyInformationalVersion(\"1.2.3\")]");
            string compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
            using Process process = Process.Start(new ProcessStartInfo(compiler, $"/nologo /target:library /out:\"{dll}\" \"{source}\"") { CreateNoWindow = true, UseShellExecute = false })!;
            process.WaitForExit();
            AddRelease(session);
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = Directory.CreateDirectory(Path.Combine(session.TestData, "EffRepository")).FullName,
                ["TargetPath"] = Path.Combine(game, "plugin", "mods"), ["PersistentUserIniPath"] = Path.Combine(game, "plugin", "eff.ini"), ["EndfieldGamePath"] = Path.Combine(game, "Endfield.exe"),
                ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield", ["OnlineCategoryId"] = "42770"
            });
            (shell["SelectedRepositoryId"], shell["CurrentPrimarySection"], shell["CheckAppUpdatesOnStartup"]) = ("ui-eff", "repository", true);
        });
        Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", Path.Combine(app.TestData, "OnlineFixtures"));
        try { app.Start(); }
        finally { Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", null); }
        string offer = string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("Eff.NewVersion"), "9.8.7");
        app.FindByName(offer, TimeSpan.FromSeconds(20));
        app.Capture("eff-update-offered");
        AppSession.Invoke(app.Find("LoaderNoticeButton", TimeSpan.FromSeconds(10)));
        app.InvokeByName(string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("Eff.UpdateTo"), "9.8.7"));
        WaitUntil(() => File.ReadAllText(Path.Combine(game, "plugin", "eff.dll")) == "not a library", "the new EFF");
        WaitUntil(() => !app.Shows("LoaderNoticeButton"), "the notice goes");
        Assert.True(Directory.Exists(Path.Combine(game, "plugin", "mods")));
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

    // Whichever way the repository is switched, the page's header says which one it is and what that one still needs.
    [Fact]
    public void TheHeaderFollowsTheRepository()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            string game = Game(session, installed: false);
            MakeEfmi(shell, session, game);
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = Directory.CreateDirectory(Path.Combine(session.TestData, "EffRepository")).FullName,
                ["TargetPath"] = Path.Combine(game, "plugin", "mods"), ["PersistentUserIniPath"] = Path.Combine(game, "plugin", "eff.ini"), ["EndfieldGamePath"] = Path.Combine(game, "Endfield.exe"),
                ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield", ["OnlineCategoryId"] = "42770"
            });
            (shell["SelectedRepositoryId"], shell["CurrentPrimarySection"]) = ("ui-repository", "repository");
        }).Start();
        void Shows(string name, string loader)
        {
            WaitUntil(() => app.Find("RepositoryWorkspacePicker", TimeSpan.FromSeconds(20)).AsComboBox().SelectedItem?.Name == name, $"the picker on {name}");
            string menu = string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("LoaderMenu.Name"), loader);
            WaitUntil(() => app.Find("LoaderMenuButton").Name == menu, $"the menu of {loader}");
            // EFF is not installed here, which only its own repository says.
            WaitUntil(() => app.Shows("LoaderNoticeButton") == (loader == "EFF"), $"the notice of {loader}");
        }

        Shows("Endfield EFMI", "EFMI");
        app.Find("RepositoryWorkspacePicker").AsComboBox().Select("Endfield EFF");
        Shows("Endfield EFF", "EFF");
        app.InvokeLoaderMenu("Switch");
        Shows("Endfield EFMI", "EFMI");
        app.InvokeLoaderMenu("Switch");
        Shows("Endfield EFF", "EFF");
        app.Find("RepositoryWorkspacePicker").AsComboBox().Select("Endfield EFMI");
        Shows("Endfield EFMI", "EFMI");
        app.AssertNoErrors();
    }

    // The samples answered as the site does: the first Mod's archive holds an EFF Mod, the second one's an EFMI Mod.
    internal static void AddLoaderSamples(AppSession app)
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

        // The EFF zone shows only the EFF Mods of all pages; pressed again it gives the whole list back.
        AppSession.Invoke(app.Find("OnlineEffZoneButton"));
        WaitUntil(() => app.Find("OnlinePaginationTextBlock").Name == string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("OnlineZone.Page"), 1, 1, 12, 12), "the zone's page: " + app.Find("OnlinePaginationTextBlock").Name);
        WaitUntil(() => Tags() is ["EFF"], "the EFF Mod alone");
        app.Capture("online-eff-zone");
        AppSession.Invoke(app.Find("OnlineEffZoneButton"));
        WaitUntil(() => Tags().Contains("EFMI"), "the whole list again");

        OnlineTests.OpenDetails(app, "Sample Mod 01");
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

    // From EFF 2.0.41 on its Mods can be linked: the switch asks, sets eff.ini, and the next Mod enabled is a link.
    [Fact]
    public void LinksAreOffUntilTheUserSwitchesThemOn()
    {
        string game = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            game = Game(session, installed: true);
            Directory.CreateDirectory(Path.Combine(game, "plugin", "mods"));
            string library = Path.Combine(session.TestData, "EffRepository"), mod = Directory.CreateDirectory(Path.Combine(library, "TestCharacter", "Coat")).FullName;
            File.WriteAllText(Path.Combine(mod, "mod.ini"), string.Format(System.Globalization.CultureInfo.InvariantCulture, EffIni, "Coat"));
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = library, ["TargetPath"] = Path.Combine(game, "plugin", "mods"),
                ["PersistentUserIniPath"] = Path.Combine(game, "plugin", "eff.ini"), ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield",
                ["OnlineCategoryId"] = "42770"
            });
            shell["SelectedRepositoryId"] = "ui-eff";
        });
        string settings = Path.Combine(game, "plugin", "eff.ini"), dll = Path.Combine(game, "plugin", "eff.dll"), coat = Path.Combine(game, "plugin", "mods", "Coat");
        app.Start();
        bool Saved() => (bool)app.ReadSaved()["Repositories"]!.AsArray().First(item => (string)item!["Id"]! == "ui-eff")!["UseDirectoryLinks"]!;
        AutomationElement Toggle()
        {
            AutomationElement found = app.Find("LinkDeploymentToggleSwitch");
            AppSession.ScrollIntoView(found);
            return found;
        }
        app.Expand("DashboardPathsExpander");

        // This EFF does not say that it is new enough.
        Toggle().Patterns.Toggle.Pattern.Toggle();
        app.FindByName(app.Text("Eff.LinksTitle"), TimeSpan.FromSeconds(10));
        app.InvokeByName(app.Text("Dialogs.OK"));
        WaitUntil(() => Toggle().Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off, "the switch back at copies");
        Assert.Equal("[Hotkeys]\nreload=F10\n", File.ReadAllText(settings));

        // One that does: a library of this app, whose version is later.
        File.Copy(Path.Combine(app.AppFolder, "ModFolderCopier.WinUI.dll"), dll, overwrite: true);
        Thread.Sleep(600);
        Toggle().Patterns.Toggle.Pattern.Toggle();
        app.FindByName(app.Text("Eff.LinksUse"), TimeSpan.FromSeconds(10));
        app.Capture("eff-links");
        app.InvokeByName(app.Text("Eff.LinksUse"));
        WaitUntil(Saved, "links saved with the repository");
        Assert.Equal("[Hotkeys]\nreload=F10\n\n[Compatibility]\nallow_mod_junctions=true\n", File.ReadAllText(settings));

        AppSession.Invoke(app.Find("RepositoryNavButton"));
        Choose(app, "Coat");
        AppSession.Invoke(app.Find("ToggleCopyButton"));
        WaitUntil(() => Directory.Exists(coat) && new DirectoryInfo(coat).LinkTarget is not null, "the Mod as a link");
        app.Capture("eff-linked");
        AppSession.Invoke(app.Find("ToggleCopyButton"));
        WaitUntil(() => !Directory.Exists(coat), "the link gone");
        Assert.True(File.Exists(Path.Combine(app.TestData, "EffRepository", "TestCharacter", "Coat", "mod.ini")));
    }

    // The launch settings say which graphics mode the game starts in and what each is good for; what is XXMI's is not there for EFF.
    [Fact]
    public void TheLaunchSettingsSayWhichGraphicsModeIsUsed()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            string game = Game(session, installed: true), library = Directory.CreateDirectory(Path.Combine(session.TestData, "EffRepository")).FullName;
            Directory.CreateDirectory(Path.Combine(game, "Endfield_Data"));
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = library, ["TargetPath"] = Path.Combine(game, "plugin", "mods"),
                ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield", ["OnlineCategoryId"] = "42770",
                ["EndfieldGamePath"] = Path.Combine(game, "Endfield.exe"), ["EndfieldGameArguments"] = "-force-vulkan -popupwindow",
                ["UseEndfieldBridge"] = true, ["EndfieldRiskAccepted"] = true
            });
            shell["SelectedRepositoryId"] = "ui-eff";
        }).Start();
        string Label(string mode) => app.Text("EndfieldBridge.LaunchIntegratedEndfieldLaunchSettingsRisks") + " · " + app.Text(mode);
        string Now() => app.Find("EndfieldGraphicsNow").Name;
        app.Expand("DashboardPathsExpander");
        app.FindByName(Label("EndfieldGraphics.Vulkan"), TimeSpan.FromSeconds(10));
        app.Capture("eff-launch-card");
        // No launcher is chosen, and none is needed.
        Assert.True(app.Find("DashboardRunLauncherButton").IsEnabled);

        AppSession.ScrollIntoView(app.Find("BridgeOptionsButton"));
        AppSession.ClickWhenReachable(() => app.Find("BridgeOptionsButton"), "the launch card");
        AutomationElement box = app.Find("EndfieldGraphicsBox", TimeSpan.FromSeconds(10));
        string vulkan = string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("EndfieldGraphics.Now"), app.Text("EndfieldGraphics.Vulkan"));
        string direct = string.Format(System.Globalization.CultureInfo.InvariantCulture, app.Text("EndfieldGraphics.Now"), app.Text("EndfieldGraphics.Direct3D11"));
        WaitUntil(() => Now() == vulkan, "Vulkan named as the mode in use");
        app.FindByName(app.Text("EndfieldGraphics.About"));
        app.FindByName(app.Text("EndfieldGraphics.ForEff"));
        Assert.Null(app.MainWindow.FindFirstDescendant(cf => cf.ByName(app.Text("EndfieldBridge.BackUpAndSetUpEFMI"))));
        Assert.Null(app.MainWindow.FindFirstDescendant(cf => cf.ByName(app.Text("EndfieldBridge.LoadModsThroughXXMIEFMI"))));
        AppSession.ScrollIntoView(box);
        app.Capture("eff-launch-settings");

        box.AsComboBox().Select(app.Text("EndfieldGraphics.Direct3D11"));
        WaitUntil(() => Now() == direct, "DX11 named as the mode in use");
        app.InvokeByName(app.Text("Common.Save"));
        app.WaitForSaved(saved => (string?)saved["Repositories"]!.AsArray().First(item => (string)item!["Id"]! == "ui-eff")!["EndfieldGameArguments"]
            == "-force-d3d11 -popupwindow", "the mode saved with the user's other arguments");
        app.FindByName(Label("EndfieldGraphics.Direct3D11"), TimeSpan.FromSeconds(10));
        app.AssertNoErrors();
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
