using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

/// <summary>The optional plugins, with a made-up one: installing it, what it adds to a Mod's menu, its result, and removing it.</summary>
public sealed class PluginTests
{
    private const string Project = "https://github.com/uyujkk/Integrated_Mod_Manager_Plugins", Id = "test-plugin";

    // Answers as a plugin does: asks before the first use, then makes an EFF Mod, and loses a switch.
    private const string Program = """
        using System; using System.IO; using System.Text; using System.Threading;
        static class Program {
            static int Main(string[] a) {
                Console.OutputEncoding = new UTF8Encoding(false);
                Func<string, string> value = name => a[Array.IndexOf(a, name) + 1];
                string tool = Path.Combine(value("--data"), "tool");
                if (a[0] == "ask") Console.WriteLine(File.Exists(tool) ? "{\"ready\": true}" : "{\"ready\": false, \"question\": \"May the test tool be downloaded?\"}");
                if (a[0] == "prepare") { Directory.CreateDirectory(value("--data")); File.WriteAllText(tool, new string('x', 3000000)); Console.WriteLine("{\"result\": \"done\", \"text\": \"Ready\"}"); }
                if (a[0] == "clean") { File.Delete(tool); Console.WriteLine("{\"result\": \"done\", \"text\": \"The test tool is gone\"}"); }
                if (a[0] == "state") Console.WriteLine("{\"result\": \"done\", \"modules\": [{\"name\": \"Test Studio\", \"version\": \"1.2.3\"}, {\"name\": \"Test Tools\", \"version\": \"" + (File.Exists(tool) ? "2.0" : "") + "\", \"newest\": \"" + (File.Exists(tool) ? "" : "2.0") + "\"}]}");
                if (a[0] != "run") return 0;
                if (value("--mod").EndsWith("OtherMod")) {
                    for (int line = 1; line <= 30; line++) Console.WriteLine("{\"progress\": " + line + ", \"text\": \"Reading textures\", \"step\": 3, \"steps\": 5, \"log\": \"Texture " + line + " read\"}");
                    Console.WriteLine("{\"progress\": 5, \"text\": \"Reading textures\", \"step\": 3, \"steps\": 5}");
                    Thread.Sleep(1500);
                    while (File.Exists(Path.Combine(value("--data"), "hold"))) Thread.Sleep(50);
                }
                Console.WriteLine("{\"progress\": 40, \"text\": \"Working on it\"}");
                Thread.Sleep(1500);
                while (File.Exists(Path.Combine(value("--data"), "hold"))) Thread.Sleep(50);
                if (value("--mod").EndsWith("TestModA") && Array.IndexOf(a, "care=careful") < 0) { Console.WriteLine("{\"result\": \"failed\", \"text\": \"This one cannot be converted\", \"detail\": \"made up\", \"hints\": \"care=careful other=x\"}"); return 1; }
                string made = Path.Combine(value("--out"), "made"); Directory.CreateDirectory(made); File.WriteAllText(Path.Combine(made, ".made-by-test.json"), "{}");
                File.WriteAllText(Path.Combine(made, "mod.ini"), "[Mod]\nformat=3\nid=made\ncontrols=ini\n\n[ReplaceMade]\ntarget.path=assets/a.prefab\ntarget.asset=Made\n\n[KeySwitch1]\nkey=ALT+1\ntype=cycle\n$coat=0,1\nlabel=toggle_1\n\n[Parameter_coat]\nvariable=$coat\ndefault=0\npersist=true\n");
                if (Array.IndexOf(a, "--several") >= 0 && Directory.Exists(Path.Combine(value("--mod"), "Red"))) {
                    string blue = Path.Combine(value("--out"), "blue"); Directory.CreateDirectory(blue); File.WriteAllText(Path.Combine(blue, "mod.ini"), File.ReadAllText(Path.Combine(made, "mod.ini")).Replace("id=made", "id=blue"));
                    Console.WriteLine("{\"result\": \"done\", \"text\": \"2 of 2 Mods converted\", \"mods\": [{\"name\": \"Red\", \"folder\": \"" + made.Replace("\\", "/") + "\"}, {\"name\": \"Blue\", \"folder\": \"" + blue.Replace("\\", "/") + "\"}]}");
                    return 0;
                }
                Console.WriteLine("{\"result\": \"partly\", \"text\": \"Converted, but without 1 switch\", \"folder\": \"" + made.Replace("\\", "/") + "\"}");
                return 0;
            }
        }
        """;

    private static void WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    // The plugin repository's list and one release, as GitHub would send them.
    private static void AddPlugin(AppSession app)
    {
        string folder = Path.Combine(app.TestData, "OnlineFixtures"), index = Path.Combine(folder, "fixtures.json"), source = Path.Combine(app.TestData, "plugin.cs"),
            program = Path.Combine(app.TestData, "test-plugin.exe"), package = Path.Combine(folder, "plugin.zip"), url = Project + "/releases/download/test-plugin-1.0.0/test-plugin.zip";
        File.WriteAllText(source, Program);
        string compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using (Process process = Process.Start(new ProcessStartInfo(compiler, $"/nologo /out:\"{program}\" \"{source}\"") { CreateNoWindow = true, UseShellExecute = false })!) process.WaitForExit();
        JsonObject Describe() => new()
        {
            ["protocol"] = 1, ["id"] = Id, ["version"] = "1.0.0", ["program"] = "test-plugin.exe",
            ["name"] = new JsonObject { ["en-US"] = "Test plugin" }, ["text"] = new JsonObject { ["en-US"] = "Makes EFF Mods of EFMI Mods, for this test." },
            ["credits"] = new JsonArray(new JsonObject { ["name"] = "Test Studio", ["author"] = "Somebody", ["license"] = "AGPL-3.0", ["url"] = "https://github.com/somebody/test" }),
            ["actions"] = new JsonArray(new JsonObject { ["id"] = "convert", ["on"] = "mod", ["from"] = "efmi", ["to"] = "eff", ["mark"] = ".made-by-test.json", ["renew"] = "1.0.0", ["label"] = new JsonObject { ["en-US"] = "Convert for the test" },
                ["options"] = new JsonArray(new JsonObject
                {
                    ["id"] = "care", ["name"] = new JsonObject { ["en-US"] = "Care" }, ["text"] = new JsonObject { ["en-US"] = "How careful it is." },
                    ["choices"] = new JsonArray(new JsonObject { ["value"] = "usual", ["name"] = new JsonObject { ["en-US"] = "Usual" } }, new JsonObject { ["value"] = "careful", ["name"] = new JsonObject { ["en-US"] = "Careful" } })
                }, new JsonObject
                {
                    ["id"] = "spare", ["advanced"] = true, ["name"] = new JsonObject { ["en-US"] = "Leave the graphics card alone" },
                    ["choices"] = new JsonArray(new JsonObject { ["value"] = "off", ["name"] = new JsonObject { ["en-US"] = "Off" } }, new JsonObject { ["value"] = "on", ["besideGame"] = true, ["name"] = new JsonObject { ["en-US"] = "On" } })
                }, new JsonObject
                {
                    ["id"] = "later", ["advanced"] = true, ["unavailable"] = true, ["name"] = new JsonObject { ["en-US"] = "Not yet" }, ["text"] = new JsonObject { ["en-US"] = "Cannot be chosen for now." },
                    ["choices"] = new JsonArray(new JsonObject { ["value"] = "off", ["name"] = new JsonObject { ["en-US"] = "Off" } }, new JsonObject { ["value"] = "on", ["name"] = new JsonObject { ["en-US"] = "On" } })
                }) })
        };
        using (ZipArchive zip = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(program, "test-plugin.exe");
            using var writer = new StreamWriter(zip.CreateEntry("plugin.json").Open());
            writer.Write(Describe().ToJsonString());
        }
        JsonObject offered = Describe();
        offered["file"] = new JsonObject { ["url"] = url, ["size"] = new FileInfo(package).Length, ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(package))) };
        File.WriteAllText(Path.Combine(folder, "plugins.json"), new JsonObject { ["plugins"] = new JsonArray(offered) }.ToJsonString());
        JsonNode fixtures = JsonNode.Parse(File.ReadAllText(index))!;
        fixtures["responses"]!.AsArray().Add(new JsonObject { ["prefix"] = url, ["file"] = "plugin.zip" });
        fixtures["responses"]!.AsArray().Add(new JsonObject { ["prefix"] = "https://raw.githubusercontent.com/uyujkk/Integrated_Mod_Manager_Plugins/main/plugins.json", ["file"] = "plugins.json" });
        File.WriteAllText(index, fixtures.ToJsonString());
    }

    // The size of a download is compared with the one the page names, so it must not shrink in the archive.
    private static string Noise(int length) => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(length));

    private static void AddDownload(AppSession app, string url, params (string Name, string Text)[] files)
    {
        string folder = Path.Combine(app.TestData, "OnlineFixtures"), index = Path.Combine(folder, "fixtures.json"), name = url[(url.LastIndexOf('/') + 1)..];
        using (ZipArchive zip = ZipFile.Open(Path.Combine(folder, name), ZipArchiveMode.Create))
            foreach ((string file, string text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                writer.Write(text);
            }
        JsonNode fixtures = JsonNode.Parse(File.ReadAllText(index))!;
        fixtures["responses"]!.AsArray().Add(new JsonObject { ["prefix"] = url, ["file"] = name, ["contentType"] = "application/zip" });
        File.WriteAllText(index, fixtures.ToJsonString());
    }

    // The plugin as if it had been installed before.
    private static void InstallFiles(AppSession app)
        => ZipFile.ExtractToDirectory(Path.Combine(app.TestData, "OnlineFixtures", "plugin.zip"), Directory.CreateDirectory(Path.Combine(app.AppFolder, "cache", "plugins", "installed", Id)).FullName);

    // An EFMI repository, which is shown, and one of EFF.
    private static AppSession WithBothLoaders(out string library, Action<JsonObject>? more = null)
    {
        string eff = string.Empty;
        AppSession app = AppSession.Configured((shell, session) =>
        {
            string game = Path.Combine(session.TestData, "Endfield Game");
            Directory.CreateDirectory(Path.Combine(game, "plugin", "mods"));
            foreach (string file in new[] { "Endfield.exe", @"plugin\eff.dll", @"plugin\eff.ini", "d3dcompiler_47.dll", "vulkan-1.dll" }) File.WriteAllText(Path.Combine(game, file), "[Hotkeys]\nreload=F10\n");
            JsonObject efmi = shell["Repositories"]![0]!.AsObject();
            (efmi["OnlineGameName"], efmi["OnlineCategoryId"], efmi["EndfieldGamePath"]) = ("Arknights: Endfield", "42770", Path.Combine(game, "Endfield.exe"));
            eff = Directory.CreateDirectory(Path.Combine(session.TestData, "EffRepository")).FullName;
            shell["Repositories"]!.AsArray().Add(new JsonObject
            {
                ["Id"] = "ui-eff", ["Name"] = "Endfield EFF", ["ModLoader"] = "eff", ["SourcePath"] = eff, ["TargetPath"] = Path.Combine(game, "plugin", "mods"),
                ["PersistentUserIniPath"] = Path.Combine(game, "plugin", "eff.ini"), ["EndfieldGamePath"] = Path.Combine(game, "Endfield.exe"),
                ["OnlineSourceSite"] = "GameBanana", ["OnlineGameName"] = "Arknights: Endfield", ["OnlineCategoryId"] = "42770"
            });
            shell["CurrentPrimarySection"] = "plugins";
            AddPlugin(session);
            more?.Invoke(shell);
        });
        library = eff;
        return app;
    }

    private static void Start(AppSession app)
    {
        Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", Path.Combine(app.TestData, "OnlineFixtures"));
        Environment.SetEnvironmentVariable("IMM_PLUGIN_DATA", Path.Combine(app.TestData, "PluginData"));
        try { app.Start(); }
        finally
        {
            Environment.SetEnvironmentVariable("IMM_ONLINE_FIXTURES", null);
            Environment.SetEnvironmentVariable("IMM_PLUGIN_DATA", null);
        }
    }

    private static void ConvertMod(AppSession app, string mod)
    {
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("TestCharacter")), "the character");
        app.FindByName(mod, TimeSpan.FromSeconds(10)).RightClick();
        app.InvokeByName("Convert for the test");
    }

    // One click opens the list: the navigation took the focus back at once, which closed it again.
    private static void OpenDownloads(AppSession app)
    {
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PluginJobText")) is null, "the dialog closes");
        Thread.Sleep(500);
        app.Find("NavTasksButton").Click();
        app.Find("NavTasksTitleTextBlock", TimeSpan.FromSeconds(3));
    }

    private static string Shown(AppSession app) => app.Find("PluginJobText", TimeSpan.FromSeconds(10)).Name;

    [Fact]
    public void APluginIsInstalledWorksOnAModAndIsRemoved()
    {
        using AppSession app = WithBothLoaders(out string library);
        Start(app);
        string Format(string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, app.Text(key), values);

        AutomationElement install = app.Find("PluginInstall_" + Id, TimeSpan.FromSeconds(20));
        app.FindByName(Format("Plugins.Credit", "Test Studio", "Somebody", "AGPL-3.0"));
        app.Capture("plugins-offered");
        AppSession.Invoke(install);
        app.Find("PluginRemove_" + Id, TimeSpan.FromSeconds(20));
        Assert.Equal(Format("Plugins.Installed", "1.0.0"), app.Find("PluginStatus_" + Id).Name);

        // The first use asks before anything is downloaded; the result is one sentence, and leads to the new Mod.
        AppSession.Invoke(app.Find("RepositoryNavButton"));
        ConvertMod(app, "TestModB");
        WaitUntil(() => Shown(app) == "May the test tool be downloaded?", "the question");
        app.Capture("plugin-question");
        Keyboard.Type(VirtualKeyShort.ENTER);
        WaitUntil(() => Shown(app) == "Working on it", "the progress");
        app.Capture("plugin-progress");
        // The focus has left the button that now says “Stop”.
        WaitUntil(() => app.FindByName(app.Text("Plugins.InBackground")).Properties.HasKeyboardFocus.ValueOrDefault, "the focus is on the harmless button", 5);
        WaitUntil(() => Shown(app) == "Converted, but without 1 switch", "the result");
        app.Capture("plugin-result");
        string character = Path.Combine(library, "TestCharacter");
        Assert.Equal(["TestModB"], Directory.GetFileSystemEntries(character).Select(Path.GetFileName));
        Assert.True(File.Exists(Path.Combine(character, "TestModB", "mod.ini")));
        app.InvokeByName(app.Text("Plugins.Open"));
        WaitUntil(() => app.ShellConfig()["SelectedRepositoryId"]?.GetValue<string>() == "ui-eff", "the EFF repository opens");

        // Its downloads can be deleted, and the plugin with them; the Mod stays.
        AppSession.Invoke(app.Find("PluginsNavButton"));
        AppSession.Invoke(app.Find("PluginClean_" + Id, TimeSpan.FromSeconds(10)));
        app.FindByName("The test tool is gone", TimeSpan.FromSeconds(10));
        app.Capture("plugins-installed");
        AppSession.Invoke(app.Find("PluginRemove_" + Id, TimeSpan.FromSeconds(10)));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("PrimaryButton")).FirstOrDefault(), "the confirmation");
        app.Find("PluginInstall_" + Id, TimeSpan.FromSeconds(10));
        Assert.False(Directory.Exists(Path.Combine(app.TestData, "PluginData")));
        Assert.True(File.Exists(Path.Combine(character, "TestModB", "mod.ini")));
    }

    [Fact]
    public void WhatCannotBeConvertedOrIsStoppedLeavesNothing()
    {
        using AppSession app = WithBothLoaders(out string library);
        Start(app);
        AppSession.Invoke(app.Find("PluginInstall_" + Id, TimeSpan.FromSeconds(20)));
        app.Find("PluginRemove_" + Id, TimeSpan.FromSeconds(20));
        AppSession.Invoke(app.Find("RepositoryNavButton"));

        ConvertMod(app, "TestModA");
        WaitUntil(() => Shown(app) == "May the test tool be downloaded?", "the question");
        app.InvokeByName(app.Text("Plugins.Start"));
        WaitUntil(() => Shown(app) == "This one cannot be converted", "the refusal");
        app.InvokeByName(app.Text("Common.Close"));

        ConvertMod(app, "TestModB");
        WaitUntil(() => Shown(app) == "Working on it", "the progress, without another question");
        app.InvokeByName(app.Text("Plugins.Stop"));
        WaitUntil(() => Shown(app) == app.Text("Plugins.Canceled"), "it stops");
        app.InvokeByName(app.Text("Common.Close"));
        WaitUntil(() => !Directory.EnumerateFileSystemEntries(library).Any(), "nothing is left in the library");
    }

    [Fact]
    public void AnotherCharacterCanQueueAConversionWhileTheFirstRuns()
    {
        using AppSession app = WithBothLoaders(out string library);
        // It needs no download, and works until the test lets it end.
        string data = Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, hold = Path.Combine(data, "hold");
        File.WriteAllText(Path.Combine(data, "tool"), "x");
        File.WriteAllText(hold, "x");
        string other = Directory.CreateDirectory(Path.Combine(app.TestData, "ModRepository", "OtherCharacter", "OtherMod")).FullName;
        File.WriteAllText(Path.Combine(other, "other.ini"), "[TextureOverrideOther]\nhash=12345678");
        Start(app);
        AppSession.Invoke(app.Find("PluginInstall_" + Id, TimeSpan.FromSeconds(20)));
        app.Find("PluginRemove_" + Id, TimeSpan.FromSeconds(20));
        AppSession.Invoke(app.Find("RepositoryNavButton"));
        ConvertMod(app, "TestModB");
        WaitUntil(() => Shown(app) == "Working on it", "the progress");
        app.InvokeByName(app.Text("Plugins.InBackground"));

        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("OtherCharacter")), "another character");
        var label = app.FindByName("OtherMod", TimeSpan.FromSeconds(10));
        var row = label;
        while (row.ControlType != FlaUI.Core.Definitions.ControlType.ListItem) row = row.Parent;
        var box = row.BoundingRectangle;
        // The item padding and empty space between the name and the status are also part of the row.
        foreach (int x in new[] { box.Left + 3, box.Left + box.Width / 2, box.Right - 28 })
        {
            Mouse.RightClick(new System.Drawing.Point(x, box.Top + box.Height / 2));
            app.FindByName("Convert for the test", TimeSpan.FromSeconds(3));
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            Thread.Sleep(300);
        }
        label.RightClick();
        app.InvokeByName("Convert for the test");
        OpenDownloads(app);
        app.FindByName("Convert for the test · OtherMod", TimeSpan.FromSeconds(10));
        app.FindByName(app.Text("Plugins.Waiting"));
        File.Delete(hold);
        WaitUntil(() => File.Exists(Path.Combine(library, "OtherCharacter", "OtherMod", "mod.ini")), "the queued Mod");
        Assert.True(File.Exists(Path.Combine(library, "TestCharacter", "TestModB", "mod.ini")));
    }

    [Fact]
    public void WorkInTheBackgroundIsFollowedAmongTheDownloads()
    {
        using AppSession app = WithBothLoaders(out string library);
        // It needs no download, and works until the test lets it end.
        string data = Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, hold = Path.Combine(data, "hold");
        File.WriteAllText(Path.Combine(data, "tool"), "x");
        File.WriteAllText(hold, "x");
        Start(app);
        AppSession.Invoke(app.Find("PluginInstall_" + Id, TimeSpan.FromSeconds(20)));
        app.Find("PluginRemove_" + Id, TimeSpan.FromSeconds(20));
        AppSession.Invoke(app.Find("RepositoryNavButton"));
        ConvertMod(app, "TestModB");
        WaitUntil(() => Shown(app) == "Working on it", "the progress");
        app.InvokeByName(app.Text("Plugins.InBackground"));

        OpenDownloads(app);
        app.FindByName("Convert for the test · TestModB", TimeSpan.FromSeconds(10));
        app.FindByName("Working on it · 40%");
        app.Capture("plugin-in-downloads");
        app.InvokeByName(app.Text("Common.Cancel"));
        app.FindByName(app.Text("Plugins.Canceled"), TimeSpan.FromSeconds(10));

        // Started again from the list, it leads to the folder of what it made.
        File.Delete(hold);
        app.InvokeByName(app.Text("DownloadTasks.Retry"));
        WaitUntil(() => Shown(app) == "Converted, but without 1 switch", "the result");
        app.InvokeByName(app.Text("Common.Close"));
        OpenDownloads(app);
        app.FindByName("Converted, but without 1 switch", TimeSpan.FromSeconds(10));
        Assert.True(app.FindByName(app.Text("DownloadTasks.OpenFolder")).IsEnabled);
        app.Capture("plugin-done-in-downloads");
        Assert.True(File.Exists(Path.Combine(library, "TestCharacter", "TestModB", "mod.ini")));
        // The journal is for downloads.
        string journal = Path.Combine(app.AppFolder, "backups", "download-queue", "tasks.json");
        Assert.True(!File.Exists(journal) || !File.ReadAllText(journal).Contains("TestModB", StringComparison.Ordinal));
    }

    // The list above the boxes may still be closing and take the first click.
    private static void SetBox(AppSession app, string name, ToggleState wanted)
    {
        AutomationElement? Box() => app.MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.CheckBox).And(cf.ByName(name)));
        bool IsSet() => Box()?.Patterns.Toggle.PatternOrDefault?.ToggleState.ValueOrDefault == wanted;
        for (int click = 0; click < 5; click++)
        {
            AppSession.ClickWhenReachable(Box, name);
            for (int look = 0; look < 10; look++)
            {
                if (IsSet()) return;
                Thread.Sleep(100);
            }
        }
        throw new TimeoutException($"The box {name} did not become {wanted}");
    }

    private static void ConvertBatch(AppSession app, bool onlyB = false)
    {
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("BatchModsButton")), "the batch button");
        app.Find("BatchActionBox", TimeSpan.FromSeconds(10)).AsComboBox().Select("Convert for the test");
        // Only a real click selects all: the pattern does not raise the event.
        SetBox(app, app.Text("LocalTags.SelectAllListedMods"), ToggleState.On);
        if (onlyB) SetBox(app, "TestModA", ToggleState.Off);
        else app.Capture("plugin-batch");
        app.InvokeByName(app.Text("BatchMods.Run"));
    }

    [Fact]
    public void TheConvertPageListsAllCharactersAndShowsTheStepTheLogAndTheModules()
    {
        using AppSession app = WithBothLoaders(out string library);
        string data = Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, hold = Path.Combine(data, "hold");
        File.WriteAllText(hold, "x");
        string other = Directory.CreateDirectory(Path.Combine(app.TestData, "ModRepository", "OtherCharacter", "OtherMod")).FullName;
        File.WriteAllText(Path.Combine(other, "other.ini"), "[TextureOverrideOther]\nhash=12345678");
        Start(app);
        string Format(string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, app.Text(key), values);

        // The page is there once the plugin is, and says what that still needs.
        AutomationElement install = app.Find("PluginInstall_" + Id, TimeSpan.FromSeconds(20));
        Assert.False(app.Shows("ConvertNavButton"));
        AppSession.Invoke(install);
        AppSession.Invoke(app.Find("ConvertNavButton", TimeSpan.FromSeconds(20)));
        app.FindByName(Format("Convert.FirstTime", "2.0"), TimeSpan.FromSeconds(20));
        app.FindByName("OtherMod");
        app.FindByName("TestModA");
        app.Capture("convert-page");
        AppSession.Invoke(app.Find("ConvertToolsUpdate"));
        WaitUntil(() => app.MainWindow.FindAllDescendants(cf => cf.ByName(app.Text("Convert.UpToDate"))).Length == 3, "the plugin and its two modules are up to date");

        app.Find("ConvertSearchBox").AsTextBox().Text = "Other";
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("TestModA")) is null, "the search");
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ConvertSelectAllButton")), "select all");
        WaitUntil(() => app.Find("ConvertStartButton").Name == Format("Convert.Start", 1), "one is chosen");
        AppSession.Invoke(app.Find("ConvertStartButton"));
        WaitUntil(() => Shown(app) == Format("Plugins.StepOf", 3, 5, "Reading textures"), "the step");
        WaitUntil(() => app.Find("PluginJobLog").Name.Contains("Texture 30 read", StringComparison.Ordinal), "the log");
        // The plugin counted back to 5; the bar does not.
        WaitUntil(() => app.MainWindow.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ProgressBar)).Any(bar => bar.Patterns.RangeValue.IsSupported && bar.Patterns.RangeValue.Pattern.Value.Value == 30), "the bar stays at 30");
        app.Capture("convert-running");
        File.Delete(hold);
        WaitUntil(() => File.Exists(Path.Combine(library, "OtherCharacter", "OtherMod", "mod.ini")), "the Mod");
        app.FindByName(app.Text("RepositoryWorkspace.NoMatchingModsTryAnotherSearch"), TimeSpan.FromSeconds(10));
        app.Capture("convert-done");

        // Without the plugin the page goes again.
        AppSession.Invoke(app.Find("PluginsNavButton"));
        AppSession.Invoke(app.Find("PluginRemove_" + Id, TimeSpan.FromSeconds(10)));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("PrimaryButton")).FirstOrDefault(), "the confirmation");
        WaitUntil(() => !app.Shows("ConvertNavButton"), "the page is gone");
    }

    [Fact]
    public void ModsConvertedByAnOlderVersionAreReplacedAndTheOldOnesCanBeCleanedUp()
    {
        using AppSession app = WithBothLoaders(out string library);
        InstallFiles(app);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, "tool"), "x");
        string old = Directory.CreateDirectory(Path.Combine(library, "TestCharacter", "TestModB")).FullName, ini = Path.Combine(old, "mod.ini"), backups = Path.Combine(app.TestData, ".imm-mod-update-backups");
        File.WriteAllText(ini, "[Mod]\nformat=3\nid=Older\ncontrols=ini\n\n[KeySwitch1]\nkey=CTRL+J\ntype=cycle\n$coat=0,1\nlabel=My coat\n\n[Parameter_coat]\nvariable=$coat\ntype=int\ndefault=1\npersist=true\n");
        File.WriteAllText(Path.Combine(old, ".made-by-test.json"), "{}");
        File.WriteAllText(Path.Combine(old, "older.txt"), "x");
        Start(app);
        string Format(string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, app.Text(key), values);

        AppSession.Invoke(app.Find("ConvertNavButton", TimeSpan.FromSeconds(20)));
        app.FindByName("TestModA", TimeSpan.FromSeconds(20));
        WaitUntil(() =>
        {
            try { app.Find("ConvertFilterBox").AsComboBox().Select(Format("Convert.CanRenew", 1)); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { return false; }
            return app.MainWindow.FindFirstDescendant(cf => cf.ByName("TestModB")) is not null && app.MainWindow.FindFirstDescendant(cf => cf.ByName("TestModA")) is null;
        }, "only the older one is listed");
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ConvertSelectAllButton")), "select all");
        WaitUntil(() => app.Find("ConvertStartButton").Name == Format("Convert.Renew", 1), "one is chosen");
        app.Capture("convert-renew");
        AppSession.Invoke(app.Find("ConvertStartButton"));
        app.FindByName(Format("Plugins.ReplaceTitle", 1), TimeSpan.FromSeconds(10));
        app.Capture("convert-replace-question");
        AppSession.Invoke(app.Find("PrimaryButton"));
        WaitUntil(() => File.Exists(Path.Combine(old, ".imm-plugin.json")), "the new one", 40);
        app.FindByName(app.Text("Convert.NoneOutdated"), TimeSpan.FromSeconds(20));

        // In the same place, with the id, the name, the key and the first value the old one had.
        string made = File.ReadAllText(ini);
        foreach (string kept in new[] { "id=Older", "key=CTRL+J", "label=My coat", "default=1", "[ReplaceMade]" }) Assert.Contains(kept, made, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(old, "older.txt")));
        Assert.Single(Directory.GetDirectories(Path.Combine(library, "TestCharacter")));
        string backup = Assert.Single(Directory.GetDirectories(backups));
        Assert.True(File.Exists(Path.Combine(backup, "original", "older.txt")));

        // The settings show what the older version takes, and clean it up.
        AppSession.Invoke(app.Find("SettingsNavButton"));
        app.Find("StorageExpander", TimeSpan.FromSeconds(10));
        app.Expand("StorageExpander");
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("StorageClear_OldMods")) is { IsEnabled: true }, "the older version is counted");
        app.Capture("settings-storage");
        AppSession.Invoke(app.Find("StorageClear_OldMods"));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("PrimaryButton")).FirstOrDefault(), "the confirmation");
        WaitUntil(() => !Directory.Exists(backup), "the older version is gone");
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("StorageClear_OldMods")) is { IsEnabled: false }, "nothing is left to clean up");
        Assert.True(File.Exists(ini));
        Assert.True(app.IsRunning);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void TheStorageBarShowsEveryPartAndLosesTheOneThatIsCleanedUp(string theme)
    {
        using AppSession app = WithBothLoaders(out _, shell => (shell["CurrentPrimarySection"], shell["ThemePreference"]) = ("settings", theme));
        InstallFiles(app);
        string Fill(int bytes, params string[] path)
        {
            string file = Path.Combine(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, new byte[bytes]);
            return file;
        }
        string old = Path.Combine(app.TestData, ".imm-mod-update-backups", Guid.NewGuid().ToString("N"));
        Fill(2, old, "update.json");
        string[] stays =
        [
            Fill(2_300_000, old, "original", "x.dds"), Fill(400_000, app.AppFolder, "backups", "mod-installs", "one", "x.dds"),
            Fill(700_000, app.Root, "backups", "updates", "one", "x.dll"), Fill(1_500_000, app.TestData, "PluginData", Id, "data", "x.bin")
        ];
        string picture = Fill(300_000, app.AppFolder, "cache", "online-images", "x.img");
        Start(app);
        app.Resize(1400, 1000);
        app.Find("StorageExpander", TimeSpan.FromSeconds(20));
        app.Expand("StorageExpander");
        AutomationElement? Button(string kind) => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("StorageClear_" + kind));
        int Named(string key) => app.MainWindow.FindAllDescendants(cf => cf.ByName(app.Text(key))).Length;
        WaitUntil(() => new[] { "OldMods", "Installs", "AppUpdates", "Online", "Conversion" }.All(kind => Button(kind) is { IsEnabled: true }), "each part is counted");
        Assert.Contains("MB", app.Find("StorageTotal").Name, StringComparison.Ordinal);
        AppSession.ScrollIntoView(app.Find("StorageClear_Conversion"));
        app.Capture("storage-" + theme);

        // Without its data a part is gone from the bar and from the names below it; the others stay.
        int online = Named("Storage.Online"), installs = Named("Storage.Installs");
        AppSession.Invoke(app.Find("StorageClear_Online"));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("PrimaryButton")).FirstOrDefault(), "the confirmation");
        WaitUntil(() => Button("Online") is { IsEnabled: false }, "the cache is cleaned up");
        WaitUntil(() => Named("Storage.Online") == online - 1, "its name is gone");
        Assert.Equal(installs, Named("Storage.Installs"));
        Assert.False(File.Exists(picture));
        Assert.All(stays, file => Assert.True(File.Exists(file), file));
        app.Resize(900, 800);
        AppSession.ScrollIntoView(app.Find("StorageClear_OldMods"));
        app.Capture("storage-narrow-" + theme);
        Assert.True(app.IsRunning);
    }

    [Fact]
    public void AnOnlineModIsDownloadedAndConvertedWithOneClick()
    {
        using AppSession app = WithBothLoaders(out string library, shell =>
        {
            foreach (JsonNode? repository in shell["Repositories"]!.AsArray()) repository!["OnlineCategoryId"] = "90001";
            shell["CurrentPrimarySection"] = "online";
        });
        EffRepositoryTests.AddLoaderSamples(app);
        AddDownload(app, "https://files.example.invalid/sample-990101.zip", ("Sample Mod 02/mod.ini", "[TextureOverrideBody]\nhash = 12345678\n"), ("Sample Mod 02/Body.ib", Noise(1500)));
        InstallFiles(app);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, "tool"), "x");
        Start(app);
        app.Resize(1400, 900);
        void Open(string mod) => OnlineTests.OpenDetails(app, mod);
        AutomationElement? Convert() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("ConvertOnlineDetailButton"));
        string originals = Path.Combine(app.TestData, "ModRepository");
        string[] Folders(string root) => [.. Directory.EnumerateDirectories(root).Where(path => Path.GetFileName(path).StartsWith("Sample Hero", StringComparison.Ordinal))
            .SelectMany(Directory.GetDirectories).Select(path => Path.GetRelativePath(root, path)).Where(path => !path.Contains(".imm-", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

        // The first is for EFF: there is nothing to convert.
        WaitUntil(() => app.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("OnlineLoaderTag")).Any(tag => tag.Name == "EFF"), "the loaders are known");
        Open("Sample Mod 01");
        WaitUntil(() => app.Find("OnlineDetailPaneStatusTextBlock").Name.Contains(app.Text("Eff.TagEff"), StringComparison.Ordinal), "the loader in the details");
        Assert.True(Convert() is null or { IsOffscreen: true });

        // A new character's folder is asked for as always; the rest goes by itself.
        Open("Sample Mod 02");
        WaitUntil(() => Convert() is { IsEnabled: true, IsOffscreen: false }, "the button");
        app.Capture("online-convert-button");
        AppSession.Invoke(Convert()!);
        AppSession.Invoke(app.Find("PrimaryButton", TimeSpan.FromSeconds(10)));
        WaitUntil(() => Folders(library).Length == 1 && File.Exists(Path.Combine(library, Folders(library)[0], "mod.ini")), "the Mod in the EFF repository", 40);
        Assert.Equal(Folders(originals), Folders(library));

        // Once more: neither a second download nor a second Mod.
        WaitUntil(() => Convert() is { IsEnabled: true }, "the button again");
        AppSession.Invoke(Convert()!);
        app.FindByName(app.Text("Plugins.AllThere"), TimeSpan.FromSeconds(15));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton")), "close");
        Assert.Single(Folders(originals));
        Assert.Single(Folders(library));

        // The converted one deleted, the download that is there is used.
        Directory.Delete(Path.Combine(library, Folders(library)[0]), recursive: true);
        WaitUntil(() => Convert() is { IsEnabled: true }, "the button once more");
        AppSession.Invoke(Convert()!);
        WaitUntil(() => Folders(library).Length == 1, "the Mod converted again", 40);
        Assert.Single(Folders(originals));
        Assert.True(app.IsRunning);
    }

    // In the EFF repository there is one button, and a batch takes Mods for EFMI as well: both are converted without a question.
    [Fact]
    public void InTheEffRepositoryADownloadConvertsByItself()
    {
        using AppSession app = WithBothLoaders(out string library, shell =>
        {
            foreach (JsonNode? repository in shell["Repositories"]!.AsArray()) repository!["OnlineCategoryId"] = "90001";
            (shell["SelectedRepositoryId"], shell["CurrentPrimarySection"]) = ("ui-eff", "online");
        });
        EffRepositoryTests.AddLoaderSamples(app);
        foreach ((int id, string mod) in new[] { (990101, "Sample Mod 02"), (990102, "Sample Mod 03") })
            AddDownload(app, $"https://files.example.invalid/sample-{id}.zip", (mod + "/mod.ini", "[TextureOverrideBody]\nhash = 12345678\n"), (mod + "/Body.ib", Noise(1500)));
        InstallFiles(app);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, "tool"), "x");
        Start(app);
        app.Resize(1400, 900);
        string originals = Path.Combine(app.TestData, "ModRepository");
        string[] Folders(string root) => [.. Directory.EnumerateDirectories(root).Where(path => Path.GetFileName(path).StartsWith("Sample Hero", StringComparison.Ordinal))
            .SelectMany(Directory.GetDirectories).Select(path => Path.GetRelativePath(root, path)).Where(path => !path.Contains(".imm-", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        string Button() => app.Find("DownloadOnlineDetailButton").Name;

        WaitUntil(() => app.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("OnlineLoaderTag")).Any(tag => tag.Name == "EFF"), "the loaders are known");
        OnlineTests.OpenDetails(app, "Sample Mod 01");
        WaitUntil(() => Button() == app.Text("Common.DownloadLatestArchive"), "one for EFF is only downloaded");
        OnlineTests.OpenDetails(app, "Sample Mod 02");
        WaitUntil(() => Button() == app.Text("Eff.DownloadAndConvert"), "the button says what it does");
        Assert.False(app.Shows("ConvertOnlineDetailButton"));
        app.Capture("online-eff-one-button");
        AppSession.Invoke(app.Find("DownloadOnlineDetailButton"));
        // Only the new character's folder is asked for.
        AppSession.Invoke(app.Find("PrimaryButton", TimeSpan.FromSeconds(10)));
        WaitUntil(() => Folders(library).Length == 1 && File.Exists(Path.Combine(library, Folders(library)[0], "mod.ini")), "the Mod in the EFF repository", 40);
        Assert.Equal(Folders(originals), Folders(library));

        OnlineTests.OpenDetails(app, "Sample Mod 03");
        AppSession.Invoke(app.Find("SaveOnlineDetailButton"));
        AppSession.Invoke(app.Find("OnlineSavedItemsButton"));
        AppSession.Invoke(app.FindByName(app.Text("AuthorWorkspace.SavedMods"), TimeSpan.FromSeconds(10)));
        AppSession.Invoke(app.FindByName(app.Text("AuthorWorkspace.SelectDownload") + "Sample Mod 03", TimeSpan.FromSeconds(10)));
        app.InvokeByName(app.Text("AuthorWorkspace.DownloadSelected"));
        app.FindByName(app.Text("Eff.ConvertedByItself"), TimeSpan.FromSeconds(20));
        app.Capture("online-eff-batch");
        WaitUntil(() => app.Find("PrimaryButton").IsEnabled, "it can be downloaded");
        AppSession.Invoke(app.Find("PrimaryButton"));
        WaitUntil(() => Folders(library).Length == 2 && Folders(library).All(mod => File.Exists(Path.Combine(library, mod, "mod.ini"))), "the second Mod in the EFF repository", 40);
        Assert.Equal(Folders(originals), Folders(library));
        Assert.True(app.IsRunning);
    }

    [Fact]
    public void AConversionWaitsForTheGameUnlessItLeavesTheCardAlone()
    {
        using AppSession app = WithBothLoaders(out string library, shell => shell["PluginChoices"] = new JsonObject { [Id + "/later"] = "on" });
        InstallFiles(app);
        string data = Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, hold = Path.Combine(data, "hold"), game = Path.Combine(app.Root, "Endfield.exe"),
            made = Path.Combine(library, "TestCharacter", "TestModB");
        File.WriteAllText(Path.Combine(data, "tool"), "x");
        File.Copy(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), game);
        Start(app);
        AppSession.Invoke(app.Find("RepositoryNavButton", TimeSpan.FromSeconds(20)));
        using (TestTargetWindow.Start(program: game))
        {
            ConvertMod(app, "TestModB");
            WaitUntil(() => Shown(app) == app.Text("Plugins.WaitingForGame"), "it waits");
            app.Capture("plugin-waits-for-game");
            Thread.Sleep(3000);
            Assert.False(Directory.Exists(library) && Directory.EnumerateFileSystemEntries(library).Any(), "nothing is done meanwhile");
            File.WriteAllText(hold, "x");
        }
        WaitUntil(() => Shown(app) == "Working on it", "it starts by itself");

        // The game started over it: it stops, leaves nothing, and begins again after the game.
        using (TestTargetWindow.Start(program: game))
        {
            WaitUntil(() => Shown(app) == app.Text("Plugins.WaitingForGame"), "it stops");
            WaitUntil(() => !Directory.EnumerateFileSystemEntries(library).Any(), "nothing is left");
            File.Delete(hold);
        }
        WaitUntil(() => Shown(app) == "Converted, but without 1 switch", "the result", 40);
        app.InvokeByName(app.Text("Common.Close"));
        Assert.True(File.Exists(Path.Combine(made, "mod.ini")));

        // A plugin that leaves the graphics card alone does not wait.
        AppSession.Invoke(app.Find("ConvertNavButton"));
        AutomationElement advanced = app.Find("ConvertAdvanced", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(advanced);
        advanced.Patterns.ExpandCollapse.Pattern.Expand();
        AutomationElement choice = app.Find("ConvertOption_spare", TimeSpan.FromSeconds(5));
        AppSession.ScrollIntoView(choice);
        // One that is not available is there, but not to be chosen; what was chosen before does not count.
        AutomationElement later = app.Find("ConvertOption_later");
        Assert.False(later.IsEnabled);
        Assert.Equal("Off", later.AsComboBox().SelectedItem?.Name);
        Assert.DoesNotContain("later", File.ReadAllText(Path.Combine(made, ".imm-plugin.json")), StringComparison.Ordinal);
        choice.AsComboBox().Select("On");
        app.WaitForSaved(saved => saved.ToJsonString().Contains("test-plugin/spare", StringComparison.Ordinal), "The choice should be saved");
        app.Capture("convert-advanced");
        AppSession.Invoke(app.Find("RepositoryNavButton"));
        using (TestTargetWindow.Start(program: game))
        {
            ConvertMod(app, "TestModB");
            // The one from before is there: another copy, not in its place.
            app.FindByName(string.Format(CultureInfo.InvariantCulture, app.Text("Plugins.ReplaceTitle"), 1), TimeSpan.FromSeconds(10));
            AppSession.Invoke(app.Find("SecondaryButton"));
            WaitUntil(() => Shown(app) == "Converted, but without 1 switch", "the result while the game runs");
        }
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(library, "TestCharacter")).Length);
    }

    [Fact]
    public void AnotherGameHasNoConvertPage()
    {
        using AppSession app = WithBothLoaders(out _, shell =>
        {
            JsonObject other = shell["Repositories"]![0]!.DeepClone().AsObject();
            (other["Id"], other["Name"], other["OnlineGameName"], other["OnlineCategoryId"]) = ("ui-other", "Another game", "Another Game", "1");
            other.Remove("EndfieldGamePath");
            shell["Repositories"]!.AsArray().Add(other);
            (shell["SelectedRepositoryId"], shell["CurrentPrimarySection"]) = ("ui-other", "convert");
        });
        InstallFiles(app);
        Start(app);
        // The Repositories page opens instead, without the menu of Endfield's loaders.
        app.Find("AllCharactersButton", TimeSpan.FromSeconds(20));
        Assert.False(app.Shows("LoaderMenuButton"));
        Assert.False(app.Shows("ConvertNavButton"));
        Assert.False(app.Shows("ConvertStartButton"));
    }

    [Fact]
    public void AnAssistantReadsTheFailureAndConvertsAgainOnceTheUserAgreed()
    {
        using AppSession app = WithBothLoaders(out string library, shell => shell["CurrentPrimarySection"] = "convert");
        InstallFiles(app);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, "tool"), "x");
        Start(app);
        using var assistant = new Assistant(app);
        Assert.Contains("Convert page", assistant.Call("conversion_status", new()), StringComparison.Ordinal);
        AppSession.ScrollIntoView(app.Find("ConvertAiSwitch", TimeSpan.FromSeconds(20)));
        app.Find("ConvertAiSwitch").AsToggleButton().Toggle();
        app.Find("ConvertAiCopyButton", TimeSpan.FromSeconds(5));
        app.Capture("convert-ai");

        Assert.Contains("\"careful\"", assistant.Call("conversion_status", new()), StringComparison.Ordinal);
        JsonObject Convert(string value) => new() { ["mod"] = "TestCharacter/TestModA", ["reason"] = "Try it", ["options"] = new JsonObject { ["care"] = value } };
        Assert.Contains("must be one of", assistant.Call("convert_mod", Convert("--other")), StringComparison.Ordinal);
        Assert.Contains("no such Mod", assistant.Call("convert_mod", new() { ["mod"] = "../TestModA", ["reason"] = "x" }), StringComparison.Ordinal);

        // Declined, nothing is made.
        Task<string> asked = Task.Run(() => assistant.Call("convert_mod", Convert("usual")));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton")), "decline");
        Assert.Contains("declined", asked.Result, StringComparison.Ordinal);

        // Agreed, it fails, the plugin suggests an option, and with that it works without another question.
        asked = Task.Run(() => assistant.Call("convert_mod", Convert("usual")));
        app.FindByName(app.Text("Ai.ConvertTitle"), TimeSpan.FromSeconds(10));
        app.Capture("convert-ai-question");
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PrimaryButton")), "agree");
        Assert.Contains("carried out", asked.Result, StringComparison.Ordinal);
        string failed = assistant.Call("read_conversion", new() { ["job"] = 1 });
        Assert.Contains("made up", failed, StringComparison.Ordinal);
        Assert.Contains("care=careful", failed, StringComparison.Ordinal);
        app.Find("ConvertHint_care", TimeSpan.FromSeconds(10));
        assistant.Call("convert_mod", Convert("careful"));
        Assert.Contains("\"finished\":true", assistant.Call("read_conversion", new() { ["job"] = 2 }), StringComparison.Ordinal);
        string made = Path.Combine(library, "TestCharacter", "TestModA", "mod.ini");
        Assert.True(File.Exists(made));

        // The switches of what it made: shown before they are changed, and put back.
        string before = File.ReadAllText(made);
        var change = new JsonObject { ["mod"] = "TestCharacter/TestModA", ["reason"] = "Clearer", ["changes"] = new JsonArray(new JsonObject { ["switch"] = "KeySwitch1", ["name"] = "Coat", ["key"] = "CTRL+J" }) };
        asked = Task.Run(() => assistant.Call("change_mod_settings", change));
        app.FindByName(app.Text("Ai.ChangeTitle"), TimeSpan.FromSeconds(10));
        app.Capture("convert-ai-change");
        Assert.Equal(before, File.ReadAllText(made));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PrimaryButton")), "apply");
        Assert.Contains("carried out", asked.Result, StringComparison.Ordinal);
        Assert.Contains("key=CTRL+J", File.ReadAllText(made), StringComparison.Ordinal);
        asked = Task.Run(() => assistant.Call("restore_mod_settings", new() { ["mod"] = "TestCharacter/TestModA" }));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PrimaryButton")), "restore");
        Assert.Contains("carried out", asked.Result, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(made));
    }

    // An assistant's program: starts the app's tools and speaks with them.
    private sealed class Assistant : IDisposable
    {
        private readonly Process _process;
        private int _id;

        public Assistant(AppSession app)
        {
            var utf8 = new System.Text.UTF8Encoding(false);
            _process = Process.Start(new ProcessStartInfo(Path.Combine(app.AppFolder, "ModFolderCopier.WinUI.exe"), "--ai-tools")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = utf8, StandardOutputEncoding = utf8
            })!;
        }

        public string Call(string tool, JsonObject arguments)
        {
            int id = ++_id;
            _process.StandardInput.WriteLine(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments.DeepClone() } }.ToJsonString());
            _process.StandardInput.Flush();
            JsonNode answer = JsonNode.Parse(_process.StandardOutput.ReadLine() ?? throw new InvalidOperationException("no answer"))!;
            Assert.Equal(id, answer["id"]!.GetValue<int>());
            return answer["result"]!["content"]![0]!["text"]!.GetValue<string>();
        }

        public void Dispose()
        {
            _process.StandardInput.Close();
            if (!_process.WaitForExit(5000)) _process.Kill();
            _process.Dispose();
        }
    }

    [Fact]
    public void SeveralModsAreConvertedOneAfterAnother()
    {
        using AppSession app = WithBothLoaders(out string library);
        string hold = Path.Combine(Directory.CreateDirectory(Path.Combine(app.TestData, "PluginData", Id)).FullName, "hold");
        File.WriteAllText(hold, "x");
        Start(app);
        string Format(string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, app.Text(key), values);
        AppSession.Invoke(app.Find("PluginInstall_" + Id, TimeSpan.FromSeconds(20)));
        app.Find("PluginRemove_" + Id, TimeSpan.FromSeconds(20));
        AppSession.Invoke(app.Find("RepositoryNavButton"));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("TestCharacter")), "the character");

        // One question for both; then one works and the other waits.
        ConvertBatch(app);
        WaitUntil(() => Shown(app) == "May the test tool be downloaded?", "the question");
        app.FindByName(Format("BatchMods.BundleName", 2));
        app.Capture("plugin-batch-question");
        app.InvokeByName(app.Text("Plugins.Start"));
        OpenDownloads(app);
        app.FindByName("Convert for the test · TestModA", TimeSpan.FromSeconds(10));
        app.FindByName("Convert for the test · TestModB");
        // The download before it was the first half of the work.
        app.FindByName("Working on it · 70%", TimeSpan.FromSeconds(10));
        app.FindByName(app.Text("Plugins.Waiting"));
        app.Capture("plugin-batch-in-downloads");
        app.InvokeByName(app.Text("Plugins.StopAll"));
        WaitUntil(() => app.MainWindow.FindAllDescendants(cf => cf.ByName(app.Text("Plugins.Canceled"))).Length == 2, "both stop");
        Assert.False(Directory.EnumerateFileSystemEntries(library).Any());
        Keyboard.Type(VirtualKeyShort.ESCAPE);

        // One that cannot be converted does not keep the next from its turn, and one sentence sums them up.
        File.Delete(hold);
        ConvertBatch(app);
        app.FindByName(Format("Plugins.RoundOver", Format("Plugins.RoundPartly", 1) + app.Text("Common.ListSeparator") + Format("Plugins.RoundFailed", 1)), TimeSpan.FromSeconds(20));
        app.Capture("plugin-batch-over");
        Assert.True(File.Exists(Path.Combine(library, "TestCharacter", "TestModB", "mod.ini")));

        // What is there already is left alone.
        ConvertBatch(app);
        app.FindByName(Format("Plugins.Finished", "TestModA", "This one cannot be converted"), TimeSpan.FromSeconds(20));
        ConvertBatch(app, onlyB: true);
        app.FindByName(app.Text("Plugins.AllThere"));
        Assert.Equal(["TestModB"], Directory.GetFileSystemEntries(Path.Combine(library, "TestCharacter")).Select(Path.GetFileName));

        // A folder with two Mods in it gives two, and is known as converted afterwards.
        Directory.Delete(Path.Combine(library, "TestCharacter", "TestModB"), recursive: true);
        foreach (string part in new[] { "Red", "Blue" }) Directory.CreateDirectory(Path.Combine(app.TestData, "ModRepository", "TestCharacter", "TestModB", part));
        AppSession.Invoke(app.FindByName(app.Text("Dialogs.OK")));
        ConvertBatch(app, onlyB: true);
        app.FindByName(Format("Plugins.Finished", "TestModB", "2 of 2 Mods converted"), TimeSpan.FromSeconds(20));
        Assert.Equal(["TestModB - Blue", "TestModB - Red"], Directory.GetFileSystemEntries(Path.Combine(library, "TestCharacter")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        ConvertBatch(app, onlyB: true);
        app.FindByName(app.Text("Plugins.AllThere"));
    }

    [Fact]
    public void WithoutAConnectionThePageSaysSo()
    {
        using AppSession app = AppSession.Configured((shell, _) => shell["CurrentPrimarySection"] = "plugins");
        Start(app);
        app.Find("PluginsRetryButton", TimeSpan.FromSeconds(20));
        app.FindByName(app.Text("Plugins.ListFailed"));
        app.Capture("plugins-offline");
    }
}
