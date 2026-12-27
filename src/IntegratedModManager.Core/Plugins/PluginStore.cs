using System.IO.Compression;
using System.Text.Json;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Plugins;

/// <summary>A plugin of the list, with the file it is installed from.</summary>
public sealed record PluginOffer(PluginInfo Plugin, EffReleaseFile File);

/// <summary>
/// The plugins of the project's own plugin repository, and those the user installed. Each is a folder with its program; what
/// it downloads and keeps lies apart, so an update of the plugin leaves that alone and removing the plugin removes it too.
/// </summary>
/// <param name="folder">Where the plugins' programs go.</param>
/// <param name="dataRoots">Where what they download may go, the best place first; see <see cref="DataRoots"/>.</param>
public sealed class PluginStore(string folder, IReadOnlyList<string> dataRoots)
{
    public const string ProjectUrl = "https://github.com/uyujkk/Integrated_Mod_Manager_Plugins";
    public const string ListUrl = "https://raw.githubusercontent.com/uyujkk/Integrated_Mod_Manager_Plugins/main/plugins.json";
    private const string DownloadRoot = ProjectUrl + "/releases/download/";
    private const string Manifest = "plugin.json";
    private const long MaxBytes = 200L * 1024 * 1024, MaxUnpackedBytes = 500L * 1024 * 1024;

    private string Programs => Path.Combine(folder, "installed");

    public string ProgramFolder(string id) => Path.Combine(Programs, id);

    /// <summary>
    /// Places for gigabytes of other programs' files. Those have long paths of their own (Blender's alone more than 140
    /// characters), and Windows usually ends at 260: so not below the app's folder but beside it at the root of its drive,
    /// or with the user's own files when that is the system drive or nothing can be made there.
    /// </summary>
    public static IReadOnlyList<string> DataRoots(string appFolder, string systemFolder, string userData)
    {
        string own = Path.Combine(userData, "IMM"), drive = Path.GetPathRoot(Path.GetFullPath(appFolder)) ?? string.Empty;
        bool besides = drive.Length == 3 && drive[1] == ':' && !string.Equals(drive, Path.GetPathRoot(Path.GetFullPath(systemFolder)), StringComparison.OrdinalIgnoreCase);
        return besides ? [Path.Combine(drive, "IMM-Plugins"), own] : [own];
    }

    /// <summary>Where what a plugin downloads and keeps is, or will be.</summary>
    public string DataFolder(string id) => FindData(id) ?? Path.Combine(dataRoots[0], id);

    private string? FindData(string id) => dataRoots.Select(root => Path.Combine(root, id)).FirstOrDefault(Directory.Exists);

    /// <summary>Makes that folder, in the first place that allows it.</summary>
    public string MakeDataFolder(string id)
    {
        if (FindData(id) is { } there) return there;
        foreach (string root in dataRoots.SkipLast(1))
        {
            try { return Directory.CreateDirectory(Path.Combine(root, id)).FullName; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return Directory.CreateDirectory(Path.Combine(dataRoots[^1], id)).FullName;
    }

    public static async Task<IReadOnlyList<PluginOffer>> ListAsync(HttpClient client, CancellationToken cancellationToken = default)
    {
        using HttpResponseMessage response = await client.GetAsync(ListUrl, cancellationToken);
        response.EnsureSuccessStatusCode();
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return ParseList(document.RootElement);
    }

    /// <summary>The plugins this app can use whose file lies in the plugin repository's releases and has a checksum; others are left out.</summary>
    public static IReadOnlyList<PluginOffer> ParseList(JsonElement root)
    {
        var offers = new List<PluginOffer>();
        foreach (JsonElement item in PluginInfo.Items(root, "plugins"))
        {
            if (PluginInfo.Parse(item) is not { } plugin || !item.TryGetProperty("file", out JsonElement file) || offers.Any(offer => offer.Plugin.Id == plugin.Id)) continue;
            string url = PluginInfo.String(file, "url"), sha = PluginInfo.String(file, "sha256");
            if (!url.StartsWith(DownloadRoot, StringComparison.Ordinal) || sha.Length != 64 || !sha.All(char.IsAsciiHexDigit)
                || !file.TryGetProperty("size", out JsonElement size) || size.ValueKind != JsonValueKind.Number || !size.TryGetInt64(out long bytes) || bytes is <= 0 or > MaxBytes) continue;
            offers.Add(new(plugin, new(plugin.Id + ".zip", url, bytes, sha.ToLowerInvariant())));
        }
        return offers;
    }

    public IReadOnlyList<PluginInfo> Installed()
        => !Directory.Exists(Programs) ? [] : [.. Directory.GetDirectories(Programs).Select(Read).OfType<PluginInfo>().OrderBy(plugin => plugin.Id, StringComparer.Ordinal)];

    // Only a whole plugin in the folder of its own name counts.
    private static PluginInfo? Read(string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(path, Manifest)));
            return PluginInfo.Parse(document.RootElement) is { } plugin && plugin.Id == Path.GetFileName(path) && File.Exists(Path.Combine(path, plugin.Program)) ? plugin : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Downloads, checks and installs a plugin, also over an older version. What is there stays until the new one is whole.</summary>
    public async Task InstallAsync(HttpClient client, PluginOffer offer, Action<long, long?>? progress, CancellationToken cancellationToken = default)
    {
        string package = await EffReleases.DownloadAsync(client, offer.File, Path.Combine(folder, "downloads"), progress, cancellationToken);
        try { await Task.Run(() => Unpack(package, offer.Plugin), cancellationToken); }
        finally { File.Delete(package); }
    }

    private void Unpack(string package, PluginInfo expected)
    {
        string target = ProgramFolder(expected.Id), fresh = Path.Combine(folder, "downloads", Guid.NewGuid().ToString("N"), expected.Id), old = Path.Combine(Path.GetDirectoryName(fresh)!, "old");
        try
        {
            using (ZipArchive zip = ZipFile.OpenRead(package))
            {
                long total = 0;
                foreach (ZipArchiveEntry entry in zip.Entries.Where(entry => !Path.EndsInDirectorySeparator(entry.FullName)))
                {
                    if ((total += entry.Length) > MaxUnpackedBytes) throw new InvalidDataException("The plugin is too large.");
                    string path = PathSafety.ResolveInsideDirectory(fresh, entry.FullName.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                }
            }
            if (Read(fresh) is not { } plugin || plugin.Version != expected.Version) throw new InvalidDataException("The downloaded file is not the plugin the list names.");
            Directory.CreateDirectory(Programs);
            if (Directory.Exists(target)) Directory.Move(target, old);
            try { Directory.Move(fresh, target); }
            catch
            {
                if (Directory.Exists(old)) Directory.Move(old, target);
                throw;
            }
        }
        finally
        {
            string temporary = Path.GetDirectoryName(fresh)!;
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    /// <summary>Removes a plugin with everything it downloaded. The Mods it made stay.</summary>
    public void Remove(string id)
    {
        // The program last: should its files not all go, the plugin is still listed and can be removed again.
        foreach (string root in dataRoots.Where(Directory.Exists))
        {
            if (Directory.Exists(Path.Combine(root, id))) Directory.Delete(Path.Combine(root, id), recursive: true);
            if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
        }
        if (Directory.Exists(ProgramFolder(id))) Directory.Delete(ProgramFolder(id), recursive: true);
    }

    /// <summary>How much a plugin's downloads take.</summary>
    public long DataBytes(string id)
        => !Directory.Exists(DataFolder(id)) ? 0 : new DirectoryInfo(DataFolder(id))
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(file => file.Length);
}
