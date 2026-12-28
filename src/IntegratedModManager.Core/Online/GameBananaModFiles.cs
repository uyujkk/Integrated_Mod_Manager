using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Eff;

namespace IntegratedModManager.Core.Online;

/// <param name="Words">Its name and description, which may name the loader when the file list does not tell.</param>
/// <param name="Added">When it was uploaded, if the site says.</param>
public sealed record OnlineModFile(string Id, string Words, bool Archived, DateTimeOffset? Added = null);

/// <summary>
/// Which of Endfield's loaders an online Mod is for, without downloading it. The site gives the files of many Mods in one
/// request and the names inside one archive in another; a file never changes under its id, so each is asked about once.
/// </summary>
public sealed class GameBananaModFiles(string? cachePath = null)
{
    public const int MaxBatch = 40;

    /// <summary>EFF was first released on 17 September 2026; no file from before this day is for it.</summary>
    public static readonly DateTimeOffset EffStart = new(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
    private const int ParallelRequests = 4;
    private readonly ConcurrentDictionary<string, ModLoaderKind> _files = Load(cachePath);
    private readonly ConcurrentDictionary<int, ModLoaderKind> _mods = new();
    private readonly SemaphoreSlim _requests = new(ParallelRequests);
    private int _asked;

    /// <summary>How many requests went to the site so far, for a caller that has to keep a pace.</summary>
    public int Asked => _asked;

    /// <summary>Null while the Mod was not looked at.</summary>
    public ModLoaderKind? KindOf(int itemId) => _mods.TryGetValue(itemId, out ModLoaderKind kind) ? kind : null;

    public ModLoaderKind? KindOfFile(string? fileId) => fileId is not null && _files.TryGetValue(fileId, out ModLoaderKind kind) ? kind : null;

    /// <summary>
    /// Looks at the Mods not looked at yet; <paramref name="found"/> is called as each becomes known, from any thread. A Mod
    /// with several files is for every loader its present files are for. With <paramref name="since"/> a Mod whose present files
    /// are all older is passed over and stays unknown.
    /// </summary>
    public async Task LookAsync(HttpClient client, IReadOnlyList<(int Id, string Title)> mods, Action<int>? found = null, CancellationToken cancellationToken = default,
        DateTimeOffset? since = null)
    {
        foreach ((int Id, string Title)[] batch in mods.Where(mod => mod.Id > 0 && !_mods.ContainsKey(mod.Id)).DistinctBy(mod => mod.Id).Chunk(MaxBatch))
        {
            IReadOnlyDictionary<int, IReadOnlyList<OnlineModFile>> files =
                ParseFiles(await GetAsync(client, BatchUrl([.. batch.Select(mod => mod.Id)]), cancellationToken), [.. batch.Select(mod => mod.Id)]);
            // What was found is kept also when the site stops answering in the middle.
            try
            {
                await Task.WhenAll(batch.Where(mod => files.ContainsKey(mod.Id)).Select(async mod =>
                {
                    OnlineModFile[] present = [.. files[mod.Id].Where(file => !file.Archived)];
                    if (present.Length == 0) present = [.. files[mod.Id]];
                    if (since is { } day && present.All(file => file.Added < day)) return;
                    ModLoaderKind[] kinds = await Task.WhenAll(present.Select(file => LookAtFileAsync(client, file.Id, cancellationToken)));
                    _mods[mod.Id] = ModLoaderDetection.Combine(Together(kinds), mod.Title + "\n" + string.Join("\n", present.Select(file => file.Words)));
                    found?.Invoke(mod.Id);
                }));
            }
            finally { Save(); }
        }
    }

    /// <summary>One file, from the names inside it.</summary>
    public async Task<ModLoaderKind> LookAtFileAsync(HttpClient client, string fileId, CancellationToken cancellationToken = default)
    {
        if (KindOfFile(fileId) is { } known) return known;
        await _requests.WaitAsync(cancellationToken);
        try
        {
            ModLoaderKind kind = ModLoaderDetection.OfFileNames((await GetAsync(client, FileListUrl(fileId), cancellationToken)).Split('\n'));
            // A list that tells nothing may only not be there yet: it is asked for again another time.
            if (kind != ModLoaderKind.Unknown) _files[fileId] = kind;
            return kind;
        }
        finally { _requests.Release(); }
    }

    public static string FileListUrl(string fileId) => fileId.Length is > 0 and < 20 && fileId.All(char.IsAsciiDigit)
        ? $"https://gamebanana.com/apiv11/File/{fileId}/RawFileList" : throw new ArgumentException("Not a file id.", nameof(fileId));

    public static string BatchUrl(IReadOnlyList<int> itemIds)
    {
        if (itemIds.Count is 0 or > MaxBatch || itemIds.Any(id => id <= 0)) throw new ArgumentOutOfRangeException(nameof(itemIds));
        var url = new StringBuilder("https://api.gamebanana.com/Core/Item/Data?");
        foreach (int id in itemIds)
            url.Append("itemtype%5B%5D=Mod&itemid%5B%5D=").Append(id.ToString(CultureInfo.InvariantCulture)).Append("&fields%5B%5D=Files().aFiles()&");
        return url.Append("return_keys=true&format=json_min").ToString();
    }

    /// <summary>Maps the answer back by position; a Mod the site gives an error for is left out.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<OnlineModFile>> ParseFiles(string json, IReadOnlyList<int> itemIds)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() != itemIds.Count)
            throw new InvalidDataException("The answer does not match the requested Mods.");
        var mods = new Dictionary<int, IReadOnlyList<OnlineModFile>>();
        int index = 0;
        foreach (JsonElement entry in document.RootElement.EnumerateArray())
        {
            int id = itemIds[index++];
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Files().aFiles()", out JsonElement files) || files.ValueKind != JsonValueKind.Object) continue;
            mods[id] = [.. files.EnumerateObject().Where(file => file.Value.ValueKind == JsonValueKind.Object && file.Name.All(char.IsAsciiDigit)).Select(file =>
                new OnlineModFile(file.Name, Text(file.Value, "_sFile") + "\n" + Text(file.Value, "_sDescription"),
                    file.Value.TryGetProperty("_bIsArchived", out JsonElement archived) && archived.ValueKind == JsonValueKind.True,
                    file.Value.TryGetProperty("_tsDateAdded", out JsonElement added) && added.ValueKind == JsonValueKind.Number && added.TryGetInt64(out long time)
                        && time is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(time) : null))];
        }
        return mods;

        static string Text(JsonElement file, string name) => file.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
    }

    private static ModLoaderKind Together(IReadOnlyCollection<ModLoaderKind> kinds)
    {
        bool eff = kinds.Any(kind => kind is ModLoaderKind.Eff or ModLoaderKind.Both), efmi = kinds.Any(kind => kind is ModLoaderKind.Efmi or ModLoaderKind.Both);
        return eff && efmi ? ModLoaderKind.Both : eff ? ModLoaderKind.Eff : efmi ? ModLoaderKind.Efmi : ModLoaderKind.Unknown;
    }

    private async Task<string> GetAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _asked);
        using HttpResponseMessage response = await client.GetAsync(url, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests) throw new OnlineRateLimitException(response.Headers.RetryAfter?.Delta);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    private static ConcurrentDictionary<string, ModLoaderKind> Load(string? path)
    {
        try
        {
            if (path is not null && File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, ModLoaderKind>>(File.ReadAllText(path)) is { } saved) return new(saved);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    // A cache: when it cannot be written, the site is asked again next time.
    private void Save()
    {
        if (cachePath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            File.WriteAllText(cachePath, JsonSerializer.Serialize(new Dictionary<string, ModLoaderKind>(_files)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
