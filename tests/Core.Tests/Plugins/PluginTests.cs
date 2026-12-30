using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using IntegratedModManager.Core.Plugins;

namespace IntegratedModManager.Core.Tests.Plugins;

public sealed class PluginTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("imm-plugins-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private const string Url = PluginStore.ProjectUrl + "/releases/download/test-1/";

    private static string Manifest(string id = "test-plugin", string version = "1.0.0", string program = "test.exe") => $$"""
        {"protocol": 1, "id": "{{id}}", "version": "{{version}}", "program": "{{program}}",
         "name": {"zh-CN": "测试", "en-US": "Test"}, "text": {"en-US": "Does nothing."},
         "credits": [{"name": "Tool", "author": "Someone", "license": "AGPL-3.0", "url": "https://github.com/someone/tool"}, {"name": "No address"}],
         "actions": [{"id": "convert", "on": "mod", "from": "efmi", "to": "eff", "label": {"zh-CN": "转"} }, {"id": "other", "on": "window"}]}
        """;

    private static string WithFile(string manifest, string url, string sha256, long size)
        => manifest.TrimEnd()[..^1] + ", \"file\": " + JsonSerializer.Serialize(new { url, size, sha256 }) + "}";

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static byte[] Package(string manifest, params string[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in files.Prepend("plugin.json"))
            {
                using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                if (!file.EndsWith('\\')) writer.Write(file == "plugin.json" ? manifest : "made up");
            }
        }
        return stream.ToArray();
    }

    private static PluginOffer Offer(byte[] package, string manifest)
        => Assert.Single(PluginStore.ParseList(Json("{\"plugins\": [" + WithFile(manifest, Url + "a.zip", Convert.ToHexString(SHA256.HashData(package)), package.Length) + "]}")));

    private sealed class Sends(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    [Fact]
    public void APluginSaysWhatItIsInTheUsersLanguage()
    {
        PluginInfo plugin = PluginInfo.Parse(Json(Manifest()))!;
        Assert.Equal(("test-plugin", new Version(1, 0, 0), "test.exe"), (plugin.Id, plugin.Version, plugin.Program));
        Assert.Equal(("测试", "Test", "Does nothing."), (PluginInfo.Pick(plugin.Name, "zh"), PluginInfo.Pick(plugin.Name, "ru"), PluginInfo.Pick(plugin.Text, "zh")));
        Assert.Equal("Someone", Assert.Single(plugin.Credits).Author);
        Assert.Equal(("efmi", "eff"), (Assert.Single(plugin.Actions).From, plugin.Actions[0].To));
    }

    [Fact]
    public void AnOptionSaysWhereItBelongsAndWhetherTheGameMayRun()
    {
        const string yes = "\"name\": {\"en-US\": \"Yes\"}", options = "\"options\": [{\"id\": \"care\", " + yes + ", \"repair\": true, \"choices\": [{\"value\": \"usual\", " + yes + "}, {\"value\": \"careful\", " + yes + "}]}, "
            + "{\"id\": \"spare\", " + yes + ", \"advanced\": true, \"choices\": [{\"value\": \"on\", \"besideGame\": true, " + yes + "}, {\"value\": \"off\", \"besideGame\": \"true\", " + yes + "}]}, "
            + "{\"id\": \"later\", " + yes + ", \"advanced\": true, \"unavailable\": true, \"choices\": [{\"value\": \"off\", " + yes + "}, {\"value\": \"on\", " + yes + "}]}]";
        PluginAction action = PluginInfo.Parse(Json(Manifest().Replace("\"to\": \"eff\",", "\"to\": \"eff\", " + options + ",", StringComparison.Ordinal)))!.Actions[0];
        Assert.Equal([(true, false, false), (false, true, false), (false, true, true)], action.Options.Select(option => (option.Repair, option.Advanced, option.Unavailable)));
        // Without a word about it the first value counts.
        Assert.True(action.RunsBesideGame([]));
        Assert.True(action.RunsBesideGame(["care=careful", "spare=on"]));
        Assert.False(action.RunsBesideGame(["spare=off"]));
        Assert.False(PluginInfo.Parse(Json(Manifest()))!.Actions[0].RunsBesideGame([]));
    }

    [Theory]
    [InlineData("../up", "test.exe", 1)]
    [InlineData("Test", "test.exe", 1)]
    [InlineData("test", @"..\test.exe", 1)]
    [InlineData("test", "test.cmd", 1)]
    [InlineData("test", "test.exe", 2)]
    public void WhatThisAppCannotUseIsNoPlugin(string id, string program, int protocol)
        => Assert.Null(PluginInfo.Parse(Json($$"""{"protocol": {{protocol}}, "id": "{{id}}", "version": "1.0.0", "program": {{JsonSerializer.Serialize(program)}}, "name": {"en-US": "Test"} }""")));

    [Fact]
    public void OnlyFilesOfThePluginRepositoryAreOffered()
    {
        string sha = new('a', 64);
        string[] entries =
        [
            WithFile(Manifest("good"), Url + "a.zip", sha, 5), WithFile(Manifest("elsewhere"), "https://example.org/a.zip", sha, 5), WithFile(Manifest("unchecked"), Url + "a.zip", "", 5),
            WithFile(Manifest("empty"), Url + "a.zip", sha, 0), WithFile(Manifest("good"), Url + "b.zip", sha, 5), Manifest("no-file"), "7"
        ];
        IReadOnlyList<PluginOffer> offers = PluginStore.ParseList(Json("{\"plugins\": [" + string.Join(", ", entries) + "]}"));
        Assert.Equal(Url + "a.zip", Assert.Single(offers).File.Url);
        Assert.Empty(PluginStore.ParseList(Json("[]")));
    }

    [Fact]
    public async Task ARejectedUpdateKeepsTheInstalledPluginAndCleansUp()
    {
        var store = new PluginStore(Path.Combine(_root, "plugins"), [Path.Combine(_root, "data")]);
        async Task Install(string version, string extra)
        {
            string manifest = Manifest(version: version);
            byte[] bytes = Package(manifest, "test.exe", extra);
            using var client = new HttpClient(new Sends(bytes));
            await store.InstallAsync(client, Offer(bytes, manifest), null);
        }
        await Install("1.0.0", "extra/keep.txt");
        foreach (string entry in new[] { "../outside.txt", @"sub\..\..\outside.txt", "sub/../alias.txt", "file.txt:stream", "C:relative.txt" })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Install("1.1.0", entry));
            Assert.Equal(new Version(1, 0, 0), Assert.Single(store.Installed()).Version);
            Assert.True(File.Exists(Path.Combine(store.ProgramFolder("test-plugin"), "extra", "keep.txt")));
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "plugins", "downloads")));
        }
    }

    [Fact]
    public async Task APluginIsInstalledUpdatedAndRemovedWhole()
    {
        var store = new PluginStore(Path.Combine(_root, "plugins"), [Path.Combine(_root, "data")]);
        Assert.Empty(store.Installed());
        async Task Install(string version, params string[] files)
        {
            byte[] package = Package(Manifest(version: version), files);
            await store.InstallAsync(new HttpClient(new Sends(package)), Offer(package, Manifest(version: version)), null);
        }
        // Folders with backslashes come from older packing tools.
        await Install("1.0.0", "test.exe", "old.txt", @"inner\", @"inner\file.txt");
        Assert.True(File.Exists(Path.Combine(store.ProgramFolder("test-plugin"), "inner", "file.txt")));
        File.WriteAllText(Path.Combine(store.MakeDataFolder("test-plugin"), "tool"), "12345");
        await Install("1.1.0", "test.exe");
        Assert.Equal(new Version(1, 1, 0), Assert.Single(store.Installed()).Version);
        Assert.False(File.Exists(Path.Combine(store.ProgramFolder("test-plugin"), "old.txt")));
        // What it had downloaded is still there.
        Assert.Equal(5, store.DataBytes("test-plugin"));

        // Without its program, or another version than the list says: the one that works stays.
        await Assert.ThrowsAsync<InvalidDataException>(() => Install("1.2.0"));
        byte[] other = Package(Manifest(version: "1.3.0"), "test.exe");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.InstallAsync(new HttpClient(new Sends(other)), Offer(other, Manifest(version: "1.4.0")), null));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.InstallAsync(new HttpClient(new Sends([1, 2, 3])), Offer(other, Manifest(version: "1.3.0")), null));
        Assert.Equal(new Version(1, 1, 0), Assert.Single(store.Installed()).Version);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_root, "plugins", "downloads")));

        store.Remove("test-plugin");
        Assert.Empty(store.Installed());
        Assert.False(Directory.Exists(Path.Combine(_root, "data")));
    }

    [Theory]
    [InlineData(@"D:\Games\Integrated Mod Manager\WinUI3", @"D:\IMM-Plugins", @"C:\Users\someone\AppData\Local\IMM")]
    [InlineData(@"C:\Users\someone\AppData\Local\Programs\IMM\WinUI3", @"C:\Users\someone\AppData\Local\IMM")]
    [InlineData(@"\\server\share\IMM\WinUI3", @"C:\Users\someone\AppData\Local\IMM")]
    public void WhatAPluginDownloadsLiesWhereLongPathsFit(string app, params string[] roots)
        => Assert.Equal(roots, PluginStore.DataRoots(app, @"C:\Windows\system32", @"C:\Users\someone\AppData\Local"));

    [Fact]
    public void WhereNothingCanBeMadeTheNextPlaceIsUsed()
    {
        // A file is in the way of the first place.
        string blocked = Path.Combine(_root, "blocked"), second = Path.Combine(_root, "second");
        File.WriteAllText(blocked, "a file");
        var store = new PluginStore(Path.Combine(_root, "plugins"), [blocked, second]);
        Assert.Equal(Path.Combine(second, "test-plugin"), store.MakeDataFolder("test-plugin"));
        Assert.Equal(Path.Combine(second, "test-plugin"), store.DataFolder("test-plugin"));
        store.Remove("test-plugin");
        Assert.True(File.Exists(blocked));
        Assert.False(Directory.Exists(second));
    }

    [Fact]
    public async Task AStoppedQueueDoesNotStartTheNextProgram()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PluginProgram.CallAsync(Path.Combine(_root, "not-installed.exe"), ["ask"], null, null, stop.Token));
    }

    [Fact]
    public async Task ItsProgramIsAskedLineByLine()
    {
        string program = Path.Combine(_root, "plugin.cmd");
        File.WriteAllText(program, "@echo off\r\nif \"%1\"==\"crash\" (echo no reason 1>&2 & exit /b 3)\r\nif \"%1\"==\"slow\" (ping -n 60 127.0.0.1 >nul)\r\n"
            + "echo noise\r\necho {\"progress\": 40, \"text\": \"half\"}\r\necho {\"result\": \"partly\", \"text\": \"%~2 %HTTPS_PROXY%\", \"folder\": \"x\"}\r\n");
        var steps = new List<int?>();
        PluginAnswer answer = await PluginProgram.CallAsync(program, ["run", "a b"], new Uri("http://127.0.0.1:7890"), step => steps.Add(step.Progress));
        Assert.Equal((PluginAnswer.Partly, "a b http://127.0.0.1:7890/", "x"), (answer.Result, answer.Text, answer.Folder));
        Assert.Equal([40, null], steps);

        PluginAnswer crash = await PluginProgram.CallAsync(program, ["crash"], null, null);
        Assert.Equal((PluginAnswer.Failed, "no reason"), (crash.Result, crash.Detail));

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PluginProgram.CallAsync(program, ["slow"], null, null, stop.Token));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(12));
    }

    [Fact]
    public void WhatWasMadeOfAFolderWithSeveralModsIsFoundAgain()
    {
        string library = Path.Combine(_root, "eff"), hero = Directory.CreateDirectory(Path.Combine(library, "Hero")).FullName;
        string Source(params string[] parts) => Directory.CreateDirectory(Path.Combine([_root, "efmi", .. parts])).FullName;
        string coats = Source("Coats"), coat = Source("Coat");
        Source("Coats", "Download", "Red");
        Assert.False(PluginResults.Exists(library, "Hero", coats));
        Assert.False(PluginResults.Exists(library, "Nobody", coats));

        string red = PluginResults.Place(hero, "Coats", "Red");
        Assert.Equal(Path.Combine(hero, "Coats - Red"), red);
        Directory.CreateDirectory(red);
        Assert.True(PluginResults.Exists(library, "Hero", coats));
        Assert.Equal(Path.Combine(hero, "Coats - Red (2)"), PluginResults.Place(hero, "Coats", "Red"));

        // A Mod of its own with such a name is not one made of "Coat".
        Directory.CreateDirectory(Path.Combine(hero, "Coat - Blue"));
        Assert.False(PluginResults.Exists(library, "Hero", coat));
        Directory.CreateDirectory(PluginResults.Place(hero, "Coat", string.Empty));
        Assert.True(PluginResults.Exists(library, "Hero", coat));
    }

    [Fact]
    public void OnlyWhatThePluginMadeIsReplacedAndOnlyAnOlderOneIsOffered()
    {
        PluginAction Action(string more) => PluginInfo.Parse(Json(Manifest().Replace("\"to\": \"eff\",", "\"to\": \"eff\", " + more, StringComparison.Ordinal)))!.Actions[0];
        PluginAction action = Action("\"mark\": \".made.json\", \"renew\": \"1.2.0\",");
        string hero = Directory.CreateDirectory(Path.Combine(_root, "made", "Hero")).FullName, coat = Directory.CreateDirectory(Path.Combine(hero, "Coat")).FullName;
        // One of the same name that the user got elsewhere.
        Assert.Null(PluginResults.Replaceable(hero, "Coat", string.Empty, action));
        Assert.False(PluginResults.IsOutdated(coat, action));

        File.WriteAllText(Path.Combine(coat, ".made.json"), "{}");
        Assert.Equal(coat, PluginResults.Replaceable(hero, "Coat", string.Empty, action));
        Assert.Null(PluginResults.Replaceable(hero, "Coat", "Red", action));
        Assert.True(PluginResults.IsOutdated(coat, action));
        foreach ((string version, bool outdated) in new[] { ("1.1.9", true), ("1.2.0", false), ("1.10.0", false), ("?", true) })
        {
            PluginResults.WriteStamp(coat, new("test", version, ["physics=on"]));
            Assert.Equal(outdated, PluginResults.IsOutdated(coat, action));
        }
        Assert.Equal(["physics=on"], PluginResults.ReadStamp(coat)!.Options);
        File.WriteAllText(Path.Combine(coat, PluginResults.StampFile), "not json");
        Assert.True(PluginResults.IsOutdated(coat, action));

        // A plugin that does not say so, or names a path, replaces nothing.
        foreach (PluginAction other in new[] { Action(string.Empty), Action("\"mark\": \"../x.json\", \"renew\": \"1.2.0\",") })
        {
            Assert.Equal(string.Empty, other.Mark);
            Assert.Null(PluginResults.Replaceable(hero, "Coat", string.Empty, other));
            Assert.False(PluginResults.IsOutdated(coat, other));
        }
    }

    [Fact]
    public void AnAnswerIsReadyOrAsksFirst()
    {
        Assert.True(PluginAnswer.Parse("""{"ready": true}""")!.Ready);
        Assert.Equal((false, "Download?"), (PluginAnswer.Parse("""{"ready": false, "question": "Download?"}""")!.Ready!.Value, PluginAnswer.Parse("""{"ready": false, "question": "Download?"}""")!.Question));
        PluginAnswer step = PluginAnswer.Parse("""{"progress": 40, "text": "Textures", "step": 3, "steps": 5, "log": "12 textures"}""")!;
        Assert.Equal((40, "Textures", 3, 5, "12 textures"), (step.Progress!.Value, step.Text, step.Step, step.Steps, step.Log));
        // A step that cannot be is left out, and a plugin that does not know the question has no modules.
        PluginAnswer odd = PluginAnswer.Parse("""{"text": "x", "step": 6, "steps": 5}""")!;
        Assert.Equal((0, 0, null), (odd.Step, odd.Steps, odd.Modules));
        Assert.Equal([new PluginModule("Studio", "1.8.0", ""), new PluginModule("Tools", "", "2.0.41")],
            PluginAnswer.Parse("""{"result": "done", "modules": [{"name": "Studio", "version": "1.8.0"}, {"name": "Tools", "version": "", "newest": "2.0.41"}, {"version": "3"}]}""")!.Modules!);
        // Several Mods of one folder; one whose name leads elsewhere is not taken.
        Assert.Equal([new PluginMod("Long Coat", "C:/made/a")],
            PluginAnswer.Parse("""{"result": "done", "folder": "C:/made/a", "mods": [{"name": "Long Coat", "folder": "C:/made/a"}, {"name": "..\\other", "folder": "C:/made/b"}, {"name": "Short"}]}""")!.Mods);
        Assert.Empty(step.Mods);
        Assert.Null(PluginAnswer.Parse("{broken"));
        Assert.Null(PluginAnswer.Parse("text"));
    }
}
