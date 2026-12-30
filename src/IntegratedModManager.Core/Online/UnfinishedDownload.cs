using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntegratedModManager.Core.Online;

/// <summary>A stretch of a file that is still missing: from <paramref name="At"/> up to, but not including, <paramref name="End"/>.</summary>
public sealed record MissingPart(long At, long End);

/// <summary>
/// What is known about an archive that is not complete yet. It lies beside the data, so that a later attempt gets only what
/// is missing. <paramref name="Tag"/> is how the server names this version of the file: another version starts anew.
/// </summary>
public sealed record UnfinishedDownload(int Version, string Url, long Size, string Tag, MissingPart[] Missing)
{
    private const int CurrentVersion = 1;

    internal static UnfinishedDownload Of(string url, long size, string tag, MissingPart[] missing) => new(CurrentVersion, url, size, tag, missing);

    [JsonIgnore]
    public long Done => Size - Missing.Sum(part => part.End - part.At);

    /// <summary>Where the data of a download lies until it is complete; the same for each attempt.</summary>
    public static string PathFor(string folder, string url)
        => Path.Combine(folder, ".imm-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32].ToLowerInvariant() + ".download");

    private static string RecordOf(string file) => file + ".json";

    /// <summary>What an earlier attempt left; null when there is nothing that can be used.</summary>
    internal static UnfinishedDownload? Read(string file, string url)
    {
        try
        {
            if (!File.Exists(file) || !File.Exists(RecordOf(file))) return null;
            var read = JsonSerializer.Deserialize<UnfinishedDownload>(File.ReadAllBytes(RecordOf(file)));
            if (read is null || read.Version != CurrentVersion || read.Url != url || string.IsNullOrEmpty(read.Tag) || read.Missing is not { Length: > 0 }
                || new FileInfo(file).Length != read.Size) return null;
            long before = 0;
            foreach (MissingPart part in read.Missing)
            {
                if (part is null || part.At < before || part.End <= part.At || part.End > read.Size) return null;
                before = part.End;
            }
            return read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    /// <summary>Never half written: the app may end at any time.</summary>
    internal void Save(string file)
    {
        string fresh = RecordOf(file) + ".new";
        File.WriteAllBytes(fresh, JsonSerializer.SerializeToUtf8Bytes(this));
        File.Move(fresh, RecordOf(file), overwrite: true);
    }

    internal static void DeleteRecord(string file)
    {
        TryDelete(RecordOf(file));
        TryDelete(RecordOf(file) + ".new");
    }

    /// <summary>Whether a later attempt would go on where this one ended.</summary>
    public static bool Exists(string folder, string url) => Read(PathFor(folder, url), url) is not null;

    /// <summary>Removes what an attempt left. One that is running keeps its file: it is open.</summary>
    public static void Discard(string folder, string url)
    {
        string file = PathFor(folder, url);
        if (!File.Exists(file) || TryDelete(file)) DeleteRecord(file);
    }

    /// <summary>Removes what was left in a folder and not touched for <paramref name="age"/>, also by versions that could not go on with it.</summary>
    public static void DiscardOld(string folder, TimeSpan age)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string file in Directory.GetFiles(folder, ".imm-*.download"))
                if (Path.GetFileName(file).Length == ".imm-.download".Length + 32 && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > age && TryDelete(file)) DeleteRecord(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool TryDelete(string file)
    {
        try { File.Delete(file); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
