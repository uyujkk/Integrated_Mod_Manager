using System.Text;
using System.Text.RegularExpressions;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Eff;

public enum EffReloadStatus
{
    /// <summary>EFF wrote that the Mods as they are now are the ones in use.</summary>
    Confirmed,

    /// <summary>EFF wrote that it kept what it had.</summary>
    Refused,

    /// <summary>The key went out and EFF wrote nothing about it in time.</summary>
    NoAnswer,
    KeyNotSent,

    /// <summary>The Mod could not be taken out for a moment: another program holds its mod.ini, or its link.</summary>
    FolderInUse
}

/// <param name="Detail">EFF's reason, or why the key did not go out.</param>
/// <param name="Skipped">Mods EFF left out with its reason, as "folder: reason".</param>
public sealed record EffReloadResult(EffReloadStatus Status, string? Detail, IReadOnlyList<string> Skipped);

/// <summary>
/// Makes a running EFF read its Mods again. Unlike EFMI, EFF says in eff_log.txt what came of it, so a result here is
/// what EFF answered and not a guess.
/// <para>
/// On its reload key EFF keeps the values it has in memory for a Mod that was there before, whatever state.ini says. Only
/// a Mod it did not have reads the file. New values therefore take two reloads: one with the Mod out of its sight, and one
/// with it back and the values written. Its mod.ini gets another name for that, which is also how EFF Mod Manager turns a
/// Mod off: the folder itself cannot be renamed while the game has the character's textures open. A link is renamed itself,
/// so that nothing changes in the library.
/// </para>
/// </summary>
public static partial class EffReload
{
    public const string HoldPrefix = ".imm-hold-";
    public const string HeldName = EffModManifest.FileName + ".imm-hold";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    public static string LogBeside(string anchor) => Path.Combine(Path.GetDirectoryName(anchor) ?? string.Empty, "eff_log.txt");

    /// <summary>How long EFF's log is now, for <see cref="HasBegunAReload"/>.</summary>
    public static long LogLength(string anchor) => LengthOf(LogBeside(anchor));

    /// <summary>EFF's log says something of a reload since it had this length: the key arrived.</summary>
    public static bool HasBegunAReload(string anchor, long from)
        => ReadFrom(LogBeside(anchor), LogLength(anchor) < from ? 0 : from).Contains("[DEMAND-F10-", StringComparison.Ordinal);

    /// <summary>
    /// Sends the key and waits for EFF's answer. With <paramref name="again"/> the key goes out up to twice more while EFF's log
    /// says nothing of a reload: while the user holds Alt, the keyboard's own repeats of it can hide the key.
    /// </summary>
    public static async Task<EffReloadResult> SendAsync(string anchor, Func<CancellationToken, Task> sendKey, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default, TimeSpan? poll = null, TimeSpan? again = null)
    {
        string log = LogBeside(anchor);
        long from = LengthOf(log);
        try { await sendKey(cancellationToken); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(EffReloadStatus.KeyNotSent, ex.Message, []); }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int repeats = 0;
        while (clock.Elapsed < (timeout ?? DefaultTimeout))
        {
            await Task.Delay(poll ?? TimeSpan.FromMilliseconds(50), cancellationToken);
            // A shorter file is a new one: EFF starts another when it is full.
            if (LengthOf(log) < from) from = 0;
            string gained = ReadFrom(log, from);
            if (Answer(gained) is { } answer) return answer;
            if (again is not { } pause || repeats == 2 || clock.Elapsed < pause * (repeats + 1) || gained.Contains("[DEMAND-F10-", StringComparison.Ordinal)) continue;
            repeats++;
            try { await sendKey(cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return new(EffReloadStatus.KeyNotSent, ex.Message, []); }
        }
        // The last key may have gone out just before the time was up, with its answer already there.
        return Answer(ReadFrom(log, LengthOf(log) < from ? 0 : from)) ?? new(EffReloadStatus.NoAnswer, null, []);
    }

    /// <summary>
    /// Has EFF read the values of Mods it has loaded: see the class. <paramref name="written"/> are the state files with the
    /// values; they are checked, and written again if EFF saved over them, while the Mods are out of its sight. Everything has
    /// its name back whatever happens.
    /// </summary>
    public static async Task<EffReloadResult> ReadValuesAgainAsync(string anchor, IReadOnlyList<ModPersistentFileEdit> written,
        Func<CancellationToken, Task> sendKey, TimeSpan? timeout = null, CancellationToken cancellationToken = default, TimeSpan? poll = null, TimeSpan? again = null)
    {
        string modsRoot = Path.TrimEndingDirectorySeparator(EffStateEngine.ModsRoot(anchor));
        string[] folders = [.. written.Select(edit => TopFolder(modsRoot, edit.Path)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists)];
        if (folders.Length == 0) return await SendAsync(anchor, sendKey, timeout, cancellationToken, poll, again);
        var held = new List<(string Path, string Hold)>();
        try
        {
            foreach (string folder in folders)
            {
                (string Path, string Hold)[] parts = DirectoryLinkDeployment.IsDirectoryLink(folder)
                    ? [(folder, Path.Combine(modsRoot, HoldPrefix + Path.GetFileName(folder)))]
                    : [.. EffModManifest.FindRoots(folder).Select(root => (Path.Combine(root, EffModManifest.FileName), Path.Combine(root, HeldName)))];
                foreach ((string path, string hold) in parts)
                {
                    if (!await MoveAsync(path, hold, cancellationToken)) return new(EffReloadStatus.FolderInUse, Path.GetFileName(folder), []);
                    held.Add((path, hold));
                }
            }
            EffReloadResult without = await SendAsync(anchor, sendKey, timeout, cancellationToken, poll, again);
            if (without.Status != EffReloadStatus.Confirmed) return without;
            foreach (ModPersistentFileEdit edit in written)
            {
                if (TopFolder(modsRoot, edit.Path) is not { } folder) continue;
                (string link, string hold) = held.FirstOrDefault(pair => string.Equals(pair.Path, folder, StringComparison.OrdinalIgnoreCase));
                string state = link is null ? edit.Path : Path.Combine(hold, Path.GetRelativePath(folder, edit.Path));
                if (!File.Exists(state) || !(await File.ReadAllBytesAsync(state, cancellationToken)).AsSpan().SequenceEqual(edit.UpdatedBytes))
                    await File.WriteAllBytesAsync(state, edit.UpdatedBytes, cancellationToken);
            }
        }
        finally
        {
            var missing = new List<string>();
            foreach ((string path, string hold) in held)
                if (!await MoveAsync(hold, path, CancellationToken.None)) missing.Add(hold);
            // Never report a successful reload while any manifest is still set aside.
            if (missing.Count > 0) throw new IOException(string.Join(Environment.NewLine, missing));
        }
        return await SendAsync(anchor, sendKey, timeout, cancellationToken, poll, again);
    }

    /// <summary>
    /// Puts back what a stopped run left under the other name, so a Mod is never missing for good. One whose name is taken
    /// again stays; both are then the user's to look at.
    /// </summary>
    public static int Recover(string modsRoot)
    {
        int recovered = 0;
        if (!Directory.Exists(modsRoot)) return 0;
        foreach (string hold in Directory.GetDirectories(modsRoot, HoldPrefix + "*"))
        {
            string folder = Path.Combine(modsRoot, Path.GetFileName(hold)[HoldPrefix.Length..]);
            if (Directory.Exists(folder)) continue;
            Directory.Move(hold, folder);
            recovered++;
        }
        foreach (string hold in Directory.EnumerateFiles(modsRoot, HeldName, new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).ToArray())
        {
            string path = Path.Combine(Path.GetDirectoryName(hold)!, EffModManifest.FileName);
            if (File.Exists(path)) continue;
            File.Move(hold, path);
            recovered++;
        }
        return recovered;
    }

    /// <summary>EFF's answer to a reload in what its log gained; null while there is none.</summary>
    public static EffReloadResult? Answer(string log)
    {
        var skipped = new List<string>();
        foreach (string line in log.Split('\n'))
        {
            if (Skipped(line) is { } mod) skipped.Add(mod);
            else if (line.Contains("[DEMAND-F10-REJECT]", StringComparison.Ordinal))
                return new(EffReloadStatus.Refused, RejectPattern().Match(line).Groups["reason"].Value.Trim(), skipped);
            // A line is whole once the next one has begun or its end is there.
            else if (line.Contains("[DEMAND-F10-COMMIT]", StringComparison.Ordinal)) return new(EffReloadStatus.Confirmed, null, skipped);
        }
        return null;
    }

    /// <summary>The Mods this part of the log says EFF left out, as "folder: reason".</summary>
    public static IEnumerable<string> SkippedIn(string log) => log.Split('\n').Select(Skipped).OfType<string>();

    private static string? Skipped(string line)
    {
        // The second is a link in the mods folder that EFF does not follow.
        if (!line.Contains("[DEMAND-AUTHOR-MOD-SKIP]", StringComparison.Ordinal) && !line.Contains("[MOD-JUNCTION-SKIP]", StringComparison.Ordinal)) return null;
        Match found = SkipPattern().Match(line);
        string root = found.Groups["root"].Value.Replace('/', '\\').TrimEnd('\\');
        return (root.Length > 0 ? root[(root.LastIndexOf('\\') + 1)..] : "?") + ": " + found.Groups["reason"].Value.Trim();
    }

    private static string? TopFolder(string modsRoot, string path)
    {
        string relative = Path.GetRelativePath(modsRoot, Path.GetFullPath(path));
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null
            : Path.Combine(modsRoot, relative.Split(Path.DirectorySeparatorChar)[0]);
    }

    private static async Task<bool> MoveAsync(string from, string to, CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(from)) File.Move(from, to);
                else Directory.Move(from, to);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 14) return false;
                await Task.Delay(200, cancellationToken);
            }
        }
    }

    private static long LengthOf(string path) => new FileInfo(path) is { Exists: true } file ? file.Length : 0;

    internal static string ReadFrom(string path, long from)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= from) return string.Empty;
            stream.Position = from;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return string.Empty; }
    }

    [GeneratedRegex(@"(?:\s(?:root|entry)=(?<root>.*?))?\sreason=(?<reason>.*?)(?:\sotherModsContinue=1)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SkipPattern();

    [GeneratedRegex(@"\sreason=(?<reason>.*?)(?:\spreviousGenerationRetained=1.*)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex RejectPattern();
}
