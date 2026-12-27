using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Eff;

namespace IntegratedModManager.Core.Tests.Eff;

// Installing EFF, on made-up packages and game folders.
public sealed class EffInstallerTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "imm-eff-install-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Game => Path.Combine(_root, "game");
    private string Backups => Path.Combine(_root, "backups");
    private string InGame(string path) => Path.Combine(Game, path);
    private string Read(string path) => File.ReadAllText(InGame(path));

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(InGame(path))!);
        File.WriteAllText(InGame(path), text);
    }

    private string Package(params (string Name, string Text)[] more)
    {
        string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string name, string text) in ((string, string)[])[("plugin/eff.dll", "new eff"), ("plugin/eff.ini", "[Hotkeys]\nreload=F10\n"),
            ("d3dcompiler_47.dll", "new d3d"), ("vulkan-1.dll", "new vulkan"), .. more])
        {
            using Stream stream = zip.CreateEntry(name).Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
        zip.CreateEntry("plugin/mods/");
        return path;
    }

    [Fact]
    public void AFirstInstallPutsEverythingInItsPlace()
    {
        Write("Endfield.exe", "game");
        Write("d3dcompiler_47.dll", "the game's own");
        EffInstallResult result = EffInstaller.Install(Package(), Game, Backups);
        Assert.Equal(EffInstallState.Ready, EffInstallation.Inspect(Game).State);
        Assert.Equal(("new eff", "new d3d", "new vulkan", "[Hotkeys]\nreload=F10\n"), (Read(@"plugin\eff.dll"), Read("d3dcompiler_47.dll"), Read("vulkan-1.dll"), Read(@"plugin\eff.ini")));
        Assert.Equal(["d3dcompiler_47.dll"], result.Replaced);
        Assert.Equal("the game's own", File.ReadAllText(Path.Combine(result.Backup!, "d3dcompiler_47.dll")));
        Assert.Empty(Directory.GetFiles(Game, "*.imm-new", SearchOption.AllDirectories));
    }

    [Fact]
    public void AnUpdateLeavesTheSettingsAndTheMods()
    {
        Write("Endfield.exe", "game");
        Write(@"plugin\eff.dll", "old eff");
        Write(@"plugin\eff.ini", "[Hotkeys]\nreload=F2\n");
        Write(@"plugin\mods\Coat\state.ini", "mine");
        Write("vulkan-1.dll", "new vulkan");
        EffInstallResult result = EffInstaller.Install(Package(), Game, Backups);
        Assert.Equal(("new eff", "[Hotkeys]\nreload=F2\n", "mine"), (Read(@"plugin\eff.dll"), Read(@"plugin\eff.ini"), Read(@"plugin\mods\Coat\state.ini")));
        // One that is the same already is not replaced.
        Assert.Equal([@"plugin\eff.dll"], result.Replaced);
        Assert.Null(EffInstaller.Install(Package(), Game, Backups).Backup);
    }

    [Fact]
    public void AFileInUseStopsItBeforeAnythingChanges()
    {
        Write("Endfield.exe", "game");
        Write(@"plugin\eff.dll", "old eff");
        Write("vulkan-1.dll", "old vulkan");
        using (new FileStream(InGame("vulkan-1.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<EffFilesInUseException>(() => EffInstaller.Install(Package(), Game, Backups));
        Assert.Equal(("old eff", "old vulkan"), (Read(@"plugin\eff.dll"), Read("vulkan-1.dll")));
        Assert.False(File.Exists(InGame("d3dcompiler_47.dll")));
        Assert.Empty(Directory.GetFiles(Game, "*.imm-new", SearchOption.AllDirectories));
    }

    [Fact]
    public void OneFileThatCannotBeWrittenPutsTheOthersBack()
    {
        Write("Endfield.exe", "game");
        Write(@"plugin\eff.dll", "old eff");
        // A folder where the last file belongs.
        Directory.CreateDirectory(InGame("vulkan-1.dll"));
        Assert.ThrowsAny<Exception>(() => EffInstaller.Install(Package(), Game, Backups));
        Assert.Equal("old eff", Read(@"plugin\eff.dll"));
        Assert.False(File.Exists(InGame("d3dcompiler_47.dll")));
        Assert.Empty(Directory.GetFiles(Game, "*.imm-new", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("../outside.dll")]
    [InlineData("plugin/../../outside.dll")]
    [InlineData("plugin/mods/Coat/mod.ini")]
    [InlineData("Endfield.exe")]
    [InlineData("C:/outside.dll")]
    public void APackageWithAnythingElseInItIsNotUnpacked(string name)
    {
        Write("Endfield.exe", "game");
        Assert.Throws<InvalidDataException>(() => EffInstaller.Install(Package((name, "x")), Game, Backups));
        Assert.Equal(["Endfield.exe"], Directory.GetFileSystemEntries(Game).Select(Path.GetFileName));
    }

    [Fact]
    public void AnotherFolderIsNotAGame()
    {
        Directory.CreateDirectory(Game);
        Assert.Throws<DirectoryNotFoundException>(() => EffInstaller.Install(Package(), Game, Backups));
        Assert.Empty(Directory.GetFileSystemEntries(Game));
    }

    private static string Release(string name, string url, long size, string digest)
        => $$"""{"tag_name":"v2.0.40","assets":[{"name":"{{name}}","browser_download_url":"{{url}}","size":{{size}},"digest":"{{digest}}"}]}""";

    private static readonly string Hash = new('a', 64);
    private const string Place = "https://github.com/ssice-a/EFF/releases/download/v2.0.40/";

    [Fact]
    public void AReleaseNamesItsPackages()
    {
        string json = $$"""
            {"tag_name":"v2.0.40","assets":[
              {"name":"eff-native-tools.json","browser_download_url":"{{Place}}eff-native-tools.json","size":773,"digest":"sha256:{{Hash}}"},
              {"name":"EFF_Shared_Native_Tools_v2.0.40.zip","browser_download_url":"{{Place}}EFF_Shared_Native_Tools_v2.0.40.zip","size":97500528,"digest":"sha256:{{Hash}}"},
              {"name":"EFF_v2.0.40_dll.zip","browser_download_url":"{{Place}}EFF_v2.0.40_dll.zip","size":4222251,"digest":"sha256:{{Hash}}"}]}
            """;
        EffRelease release = EffReleases.Parse(JsonDocument.Parse(json).RootElement);
        Assert.Equal((new Version(2, 0, 40), "EFF_v2.0.40_dll.zip", 97500528L), (release.Version, release.Loader.Name, release.Tools!.Size));
    }

    [Theory]
    [InlineData("EFF_v2.0.40_dll.zip", "https://example.com/EFF_v2.0.40_dll.zip", 10, "sha256:")]
    [InlineData("EFF_v2.0.40_dll.zip", Place + "EFF_v2.0.40_dll.zip", 10, "md5:")]
    [InlineData("EFF_v2.0.40_dll.zip", Place + "EFF_v2.0.40_dll.zip", 0, "sha256:")]
    [InlineData("EFF_v2.0.40_dll.exe", Place + "EFF_v2.0.40_dll.exe", 10, "sha256:")]
    public void AFileFromElsewhereOrWithoutAChecksumIsNoPackage(string name, string url, long size, string digest)
        => Assert.Throws<InvalidDataException>(() => EffReleases.Parse(JsonDocument.Parse(Release(name, url, size, digest + Hash)).RootElement));

    private sealed class Answer(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    [Fact]
    public async Task OnlyTheFileTheReleaseNamesIsKept()
    {
        byte[] body = Encoding.UTF8.GetBytes("a package");
        using var client = new HttpClient(new Answer(body));
        var file = new EffReleaseFile("EFF_v2.0.40_dll.zip", Place + "EFF_v2.0.40_dll.zip", body.Length, Convert.ToHexString(SHA256.HashData(body)));
        string folder = Path.Combine(_root, "downloads");
        Assert.Equal(body, File.ReadAllBytes(await EffReleases.DownloadAsync(client, file, folder, null)));
        File.Delete(Path.Combine(folder, file.Name));
        await Assert.ThrowsAsync<InvalidDataException>(() => EffReleases.DownloadAsync(client, file with { Sha256 = Hash }, folder, null));
        await Assert.ThrowsAsync<InvalidDataException>(() => EffReleases.DownloadAsync(client, file with { Size = 3 }, folder, null));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void TheNewestToolsAreUsedAndOlderOnesGo()
    {
        string tools = Path.Combine(_root, "tools"), package = Path.Combine(_root, "tools.zip"), bad = Path.Combine(_root, "bad.zip");
        using (ZipArchive zip = ZipFile.Open(package, ZipArchiveMode.Create)) zip.CreateEntry("EFF_Native_Tools/nativepack/eff_author_assets.dll");
        using (ZipArchive zip = ZipFile.Open(bad, ZipArchiveMode.Create)) zip.CreateEntry("../outside.dll");
        Assert.Null(EffTools.FindLibrary(tools));
        Directory.CreateDirectory(tools);
        Assert.Contains("tools-v2.0.9", EffTools.Unpack(package, new(2, 0, 9), tools), StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => EffTools.Unpack(bad, new(2, 0, 10), tools));
        Assert.False(File.Exists(Path.Combine(tools, "outside.dll")));
        Assert.Empty(Directory.GetDirectories(tools, "unpacking-*"));
        Assert.Contains("tools-v2.0.9", EffTools.FindLibrary(tools)!, StringComparison.Ordinal);
        Assert.Contains("tools-v2.0.40", EffTools.Unpack(package, new(2, 0, 40), tools), StringComparison.Ordinal);
        Assert.Contains("tools-v2.0.40", EffTools.FindLibrary(tools)!, StringComparison.Ordinal);
        Assert.Equal(["tools-v2.0.40"], Directory.GetDirectories(tools).Select(Path.GetFileName));
    }

    [Fact]
    public void AToolPackageCannotInstallALinkAsItsLibrary()
    {
        string tools = Path.Combine(_root, "tools"), package = Path.Combine(_root, "link.zip");
        using (ZipArchive zip = ZipFile.Open(package, ZipArchiveMode.Create))
            zip.CreateEntry("EFF_Native_Tools/nativepack/eff_author_assets.dll").ExternalAttributes = unchecked((int)0xA0000000);
        Assert.Throws<InvalidDataException>(() => EffTools.Unpack(package, new(2, 0, 10), tools));
        Assert.Null(EffTools.FindLibrary(tools));
    }

    [Fact]
    public void TheCheckAnswersForEachMod()
    {
        Dictionary<string, string> refused = EffTools.Answers(["A", "B", "C"], ["0\tFORMAT3-DECLARATIONS-VALID resources=1", "1\tFAIL declared resource is missing: meshes/A.effres", "-1\t"]);
        Assert.Equal([("B", "declared resource is missing: meshes/A.effres"), ("C", "")], refused.Select(pair => (pair.Key, pair.Value)));
    }
}
