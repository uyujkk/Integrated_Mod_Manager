using System.Net;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class GameBananaModFilesTests
{
    private sealed class Site(Func<string, string?> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.AbsoluteUri;
            lock (Asked) Asked.Add(url);
            return Task.FromResult(answer(url) is { } text ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) }
                : new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        }
    }

    private static string File(string id, string name, string description = "", bool archived = false)
        => $"\"{id}\":{{\"_idRow\":{id},\"_sFile\":\"{name}\",\"_sDescription\":\"{description}\",\"_bIsArchived\":{(archived ? "true" : "false")}}}";

    private static string Mod(params string[] files) => "{\"Files().aFiles()\":{" + string.Join(",", files) + "}}";

    [Fact]
    public async Task ModsAreToldApartByTheNamesInTheirFiles()
    {
        var site = new Site(url => url.Contains("Core/Item/Data")
            ? "[" + string.Join(",", Mod(File("11", "a.zip")), Mod(File("21", "b.zip")), Mod(File("31", "old.zip", archived: true), File("32", "c-efmi.zip"), File("33", "c-eff.zip")),
                Mod(File("41", "outer.zip", "EFF version")), "{\"error\":\"gone\"}") + "]"
            : url.Contains("/11/") ? "A/mod.ini\nA/meshes/Body.effres" : url.Contains("/21/") ? "B/b.ini\nB/Body.ib" : url.Contains("/32/") ? "C/c.buf"
            : url.Contains("/33/") ? "C/c.effres" : url.Contains("/41/") ? "" : throw new InvalidOperationException(url));
        using var client = new HttpClient(site);
        string cache = Path.Combine(Path.GetTempPath(), "imm-loaders-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var files = new GameBananaModFiles(cache);
            var found = new System.Collections.Concurrent.ConcurrentBag<int>();
            (int, string)[] mods = [(1, "One"), (2, "Two (EFF one is elsewhere)"), (3, "Three"), (4, "Four"), (5, "Five")];
            await files.LookAsync(client, mods, found.Add);
            Assert.Equal([ModLoaderKind.Eff, ModLoaderKind.Efmi, ModLoaderKind.Both, ModLoaderKind.MaybeEff], new[] { 1, 2, 3, 4 }.Select(id => files.KindOf(id)!.Value));
            Assert.Null(files.KindOf(5));
            Assert.Equal([1, 2, 3, 4], found.Order());
            // The archived file was not asked about; nothing known is asked about again, not even after a restart.
            Assert.Equal(6, site.Asked.Count);
            await files.LookAsync(client, mods[..4]);
            Assert.Equal(6, site.Asked.Count);
            Assert.Equal(ModLoaderKind.Eff, new GameBananaModFiles(cache).KindOfFile("11"));
        }
        finally { System.IO.File.Delete(cache); }
    }

    // Looking for EFF Mods, the many files from before EFF are not asked about.
    [Fact]
    public async Task ModsWithOnlyOlderFilesArePassedOver()
    {
        static string Dated(string id, DateTimeOffset day) => File(id, id + ".zip").Replace("\"_bIsArchived\"", $"\"_tsDateAdded\":{day.ToUnixTimeSeconds()},\"_bIsArchived\"");
        DateTimeOffset start = GameBananaModFiles.EffStart;
        var site = new Site(url => url.Contains("Core/Item/Data")
            ? "[" + string.Join(",", Mod(Dated("11", start.AddDays(-1))), Mod(Dated("21", start.AddDays(-1)), Dated("22", start.AddDays(1))), Mod(File("31", "undated.zip"))) + "]"
            : "A/meshes/Body.effres");
        using var client = new HttpClient(site);
        var files = new GameBananaModFiles();
        (int, string)[] mods = [(1, "One"), (2, "Two"), (3, "Three")];
        await files.LookAsync(client, mods, since: start);
        Assert.Null(files.KindOf(1));
        Assert.Equal((ModLoaderKind.Eff, ModLoaderKind.Eff), (files.KindOf(2)!.Value, files.KindOf(3)!.Value));
        Assert.Equal((4, 4), (site.Asked.Count, files.Asked));
        // Without the day it is looked at, and it alone is still unknown.
        using var again = new HttpClient(new Site(url => url.Contains("Core/Item/Data") ? "[" + Mod(Dated("11", start.AddDays(-1))) + "]" : "A/meshes/Body.effres"));
        await files.LookAsync(again, mods);
        Assert.Equal(ModLoaderKind.Eff, files.KindOf(1));
    }

    [Fact]
    public async Task ALimitOfTheSiteIsPassedOn()
    {
        using var client = new HttpClient(new Site(_ => null));
        await Assert.ThrowsAsync<OnlineRateLimitException>(() => new GameBananaModFiles().LookAsync(client, [(1, "One")]));
        Assert.Throws<ArgumentException>(() => GameBananaModFiles.FileListUrl("1/../2"));
        Assert.Throws<ArgumentOutOfRangeException>(() => GameBananaModFiles.BatchUrl([]));
    }
}
