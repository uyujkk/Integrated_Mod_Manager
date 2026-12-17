using System.Text;

namespace IntegratedModManager.Core.Online;

/// <summary>A character-follow reference file larger than <see cref="CharacterFollowProfileFile.MaxBytes"/>.</summary>
public sealed class CharacterFollowProfileTooLargeException(string path, long bytes, long limit)
    : IOException($"The character references are {bytes} bytes, more than the {limit} bytes they may hold: {path}")
{
    public string Path { get; } = path;
    public long Limit { get; } = limit;
}

/// <summary>
/// Reads and writes a repository's character-follow references with one size limit. Reading had a limit writing did
/// not: a file written past it read back as empty, and the next save replaced every reference with the new one alone
/// (external review P2-20). A file over the limit is now refused both ways, and kept as it is.
/// </summary>
public static class CharacterFollowProfileFile
{
    /// <summary>
    /// Far more than any game's roster needs: a reference is about 2.3 KB as JSON, and a character keeps at most
    /// <see cref="CharacterImageMatcher.MaxReferencesPerCharacter"/> of them.
    /// </summary>
    public const long MaxBytes = 8L * 1024 * 1024;

    /// <summary>The file's text, or null when there is none. Throws, keeping the file, when it is over the limit.</summary>
    public static string? Read(string path) => Read(path, MaxBytes);

    internal static string? Read(string path, long maxBytes)
    {
        if (!File.Exists(path)) return null;
        long length = new FileInfo(path).Length;
        if (length > maxBytes) throw new CharacterFollowProfileTooLargeException(path, length, maxBytes);
        return File.ReadAllText(path);
    }

    /// <summary>Replaces the file with <paramref name="json"/> whole; throws, leaving the file as it was, when it is over the limit.</summary>
    public static void Write(string path, string json) => Write(path, json, MaxBytes);

    internal static void Write(string path, string json, long maxBytes)
    {
        byte[] bytes = new UTF8Encoding(false).GetBytes(json);
        if (bytes.LongLength > maxBytes) throw new CharacterFollowProfileTooLargeException(path, bytes.LongLength, maxBytes);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, true);
    }
}
