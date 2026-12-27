using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntegratedModManager.Core.Updates;

namespace IntegratedModManager.Core.Eff;

/// <param name="Sha256">What GitHub says the file's SHA-256 is.</param>
public sealed record EffReleaseFile(string Name, string Url, long Size, string Sha256);

/// <param name="Loader">What goes beside the game: EFF_v…_dll.zip.</param>
/// <param name="Tools">The author's tools for checking and converting Mods; not every release has to have them.</param>
public sealed record EffRelease(Version Version, EffReleaseFile Loader, EffReleaseFile? Tools);

/// <summary>EFF's own releases, the only place its files are taken from.</summary>
public static partial class EffReleases
{
    public const string LatestApiUrl = "https://api.github.com/repos/ssice-a/EFF/releases/latest";
    private const string DownloadRoot = "https://github.com/ssice-a/EFF/releases/download/";
    private const long MaxBytes = 512L * 1024 * 1024;

    public static async Task<EffRelease> LatestAsync(HttpClient client, CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, LatestApiUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return Parse(document.RootElement);
    }

    /// <summary>A GitHub release object. Throws when it has no loader package with a checksum.</summary>
    public static EffRelease Parse(JsonElement root)
    {
        EffReleaseFile? loader = null, tools = null;
        Version? version = null;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string name = Text(asset, "name"), url = Text(asset, "browser_download_url"), digest = Text(asset, "digest");
                if (PackageName().Match(name) is not { Success: true } package || !url.StartsWith(DownloadRoot, StringComparison.Ordinal)
                    || !Digest().IsMatch(digest) || !asset.TryGetProperty("size", out JsonElement size) || !size.TryGetInt64(out long bytes) || bytes is <= 0 or > MaxBytes) continue;
                var file = new EffReleaseFile(name, url, bytes, digest["sha256:".Length..].ToLowerInvariant());
                if (package.Groups["tools"].Success) tools = file;
                else (loader, version) = (file, Version.Parse(package.Groups["version"].Value));
            }
        }
        return loader is null || version is null ? throw new InvalidDataException("EFF's latest release has no loader package.") : new(version, loader, tools);
    }

    /// <summary>
    /// Downloads one file and returns its path. Only a file of the size and SHA-256 the release names gets its name; anything
    /// else is deleted.
    /// </summary>
    public static async Task<string> DownloadAsync(HttpClient client, EffReleaseFile file, string folder, Action<long, long?>? progress, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, Path.GetFileName(file.Name)), part = path + ".part";
        try
        {
            await ApplicationUpdateClient.DownloadAsync(client, file.Url, part, (done, _) => progress?.Invoke(done, file.Size), cancellationToken);
            if (new FileInfo(part).Length != file.Size
                || !string.Equals(await UpdatePackageFile.ComputeSha256Async(part, cancellationToken), file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded file is not the one EFF's release names: " + file.Name);
            File.Move(part, path, overwrite: true);
            return path;
        }
        finally { File.Delete(part); }
    }

    private static string Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    [GeneratedRegex(@"^EFF_(?<tools>Shared_Native_Tools_)?v(?<version>\d{1,5}\.\d{1,5}\.\d{1,5})(?(tools)|_dll)\.zip$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageName();

    [GeneratedRegex("^sha256:[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Digest();
}
