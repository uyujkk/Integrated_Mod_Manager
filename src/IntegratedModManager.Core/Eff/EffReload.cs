using System.Collections.Concurrent;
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
public sealed record EffReloadResult(EffReloadStatus Status, string? Detail, IReadOnlyList<string> Skipped)
{
    /// <summary>EFF wrote that none of the characters on the screen is concerned.</summary>
    public bool NothingShown { get; init; }
}

/// <summary>
/// Makes a running EFF read its Mods again. Unlike EFMI, EFF says in eff_log.txt what came of it, so a result here is
/// what EFF answered and not a guess.
/// <para>
/// On its reload key EFF keeps the values it has in memory for a Mod that was there before, whatever state.ini says. For a
/// Mod whose character is on the screen the new ones are therefore set by a key that its mod.ini has for a moment, see
/// <see cref="EffValueKeys"/>: two reloads that change the controls alone, so EFF does not touch the character.
/// </para>
/// <para>
/// Every other Mod takes two reloads as well, one with the Mod out of EFF's sight and one with it back and the values
/// written, since a Mod EFF did not have reads the file. Its mod.ini gets another name for that, which is also how EFF Mod
/// Manager turns a Mod off: the folder itself cannot be renamed while the game has the character's textures open. A link is
/// renamed itself, so that nothing changes in the library.
/// </para>
/// <para>
/// That way EFF builds the character anew twice. On the game's character page it gives the new one the place the old one has
/// at that moment, which in the middle of a movement is a wrong one, and after a few times in a row the character is out of
/// the picture although EFF calls it ready. So such a reload is waited for to its end, and the next key keeps some distance.
/// </para>
/// </summary>
public static partial class EffReload
{
    public const string HoldPrefix = ".imm-hold-";
    public const string HeldName = EffModManifest.FileName + ".imm-hold";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);
    /// <summary>How long after characters were built again no key goes out. Building them takes 0.1 to 0.35 seconds.</summary>
    public static readonly TimeSpan DefaultRest = TimeSpan.FromMilliseconds(500);
    /// <summary>The key that sets values, see <see cref="EffValueKeys"/>.</summary>
    public const ushort ValueKey = EffValueKeys.Key;
    private static readonly TimeSpan LongestRebuild = TimeSpan.FromSeconds(3), LongestSave = TimeSpan.FromSeconds(1);
    private const string Taken = "[DEMAND-F10-COMMIT]", Settled = "[DEMAND-F10-SETTLED]";
    // When the characters of the game with this log were last built again, by Environment.TickCount64.
    private static readonly ConcurrentDictionary<string, long> RebuiltAt = new(StringComparer.OrdinalIgnoreCase);

    public static string LogBeside(string anchor) => Path.Combine(Path.GetDirectoryName(anchor) ?? string.Empty, "eff_log.txt");

    /// <summary>How long EFF's log is now, for <see cref="HasBegunAReload"/>.</summary>
    public static long LogLength(string anchor) => LengthOf(LogBeside(anchor));

    /// <summary>EFF's log says something of a reload since it had this length: the key arrived.</summary>
    public static bool HasBegunAReload(string anchor, long from)
        => ReadFrom(LogBeside(anchor), LogLength(anchor) < from ? 0 : from).Contains("[DEMAND-F10-", StringComparison.Ordinal);

    /// <summary>
    /// Sends the key and waits for EFF's answer. With <paramref name="again"/> the key goes out up to twice more while EFF's log
    /// says nothing of a reload: while the user holds Alt, the keyboard's own repeats of it can hide the key.
    /// It returns once the characters on the screen are built again, and waits <paramref name="rest"/> after that before the next key.
    /// </summary>
    public static async Task<EffReloadResult> SendAsync(string anchor, Func<CancellationToken, Task> sendKey, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default, TimeSpan? poll = null, TimeSpan? again = null, TimeSpan? rest = null)
    {
        string log = LogBeside(anchor);
        if (RebuiltAt.TryGetValue(log, out long rebuilt) && (rest ?? DefaultRest) - TimeSpan.FromMilliseconds(Environment.TickCount64 - rebuilt) is var early && early > TimeSpan.Zero)
            await Task.Delay(early, cancellationToken);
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
            if (Answer(gained) is { } answer) return await RebuiltAsync(answer);
            if (again is not { } pause || repeats == 2 || clock.Elapsed < pause * (repeats + 1) || gained.Contains("[DEMAND-F10-", StringComparison.Ordinal)) continue;
            repeats++;
            try { await sendKey(cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return new(EffReloadStatus.KeyNotSent, ex.Message, []); }
        }
        // The last key may have gone out just before the time was up, with its answer already there.
        return Answer(ReadFrom(log, LengthOf(log) < from ? 0 : from)) is { } late ? await RebuiltAsync(late) : new(EffReloadStatus.NoAnswer, null, []);

        // The answer stands also when EFF does not say that it is done.
        async Task<EffReloadResult> RebuiltAsync(EffReloadResult answer)
        {
            if (answer.Status != EffReloadStatus.Confirmed || answer.NothingShown) return answer;
            var building = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan longest = timeout < LongestRebuild ? timeout.Value : LongestRebuild;
            while (!HasSettled(ReadFrom(log, LengthOf(log) < from ? 0 : from)) && building.Elapsed < longest)
                await Task.Delay(poll ?? TimeSpan.FromMilliseconds(50), cancellationToken);
            RebuiltAt[log] = Environment.TickCount64;
            return answer;
        }
    }

    // One from the reload before can still come in between the key and its answer.
    private static bool HasSettled(string log)
        => log.LastIndexOf(Taken, StringComparison.Ordinal) is >= 0 and var at && log.IndexOf(Settled, at, StringComparison.Ordinal) >= 0;

    /// <summary>
    /// Has EFF read the values of Mods it has loaded: see the class. <paramref name="written"/> are the state files with the
    /// values. <paramref name="setKey"/> sends <see cref="ValueKey"/>, and may stop as soon as the function it gets says that EFF
    /// has it; without it every Mod goes out and comes back. Everything has its name back whatever happens.
    /// </summary>
    public static async Task<EffReloadResult> ReadValuesAgainAsync(string anchor, IReadOnlyList<ModPersistentFileEdit> written,
        Func<CancellationToken, Task> sendKey, TimeSpan? timeout = null, CancellationToken cancellationToken = default, TimeSpan? poll = null, TimeSpan? again = null,
        TimeSpan? rest = null, Func<Func<bool>, CancellationToken, Task>? setKey = null)
    {
        string modsRoot = Path.TrimEndingDirectorySeparator(EffStateEngine.ModsRoot(anchor));
        written = [.. written.Where(edit => TopFolder(modsRoot, edit.Path) is { } folder && Directory.Exists(folder))];
        if (setKey is not null)
        {
            (EffReloadResult? failed, written) = await SetByKeyAsync(anchor, written, sendKey, setKey, timeout, cancellationToken, poll, again, rest);
            if (failed is not null) return failed;
        }
        string[] folders = [.. written.Select(edit => TopFolder(modsRoot, edit.Path)!).Distinct(StringComparer.OrdinalIgnoreCase)];
        return folders.Length == 0 ? await SendAsync(anchor, sendKey, timeout, cancellationToken, poll, again, rest)
            : await TakeOutAndBackAsync(anchor, modsRoot, folders, written, sendKey, timeout, cancellationToken, poll, again, rest);
    }

    // The files whose Mods still need to go out and come back. The ones done need one more reload, with their own mod.ini.
    private static async Task<(EffReloadResult? Failed, IReadOnlyList<ModPersistentFileEdit> Left)> SetByKeyAsync(string anchor, IReadOnlyList<ModPersistentFileEdit> written,
        Func<CancellationToken, Task> sendKey, Func<Func<bool>, CancellationToken, Task> setKey, TimeSpan? timeout, CancellationToken cancellationToken, TimeSpan? poll, TimeSpan? again, TimeSpan? rest)
    {
        int mark = Random.Shared.Next(1, 1_000_000);
        EffValueKeys[] mods = [.. written.Select(edit => EffValueKeys.For(edit, mark)).OfType<EffValueKeys>()];
        if (mods.Length == 0) return (null, written);
        var held = new List<(string Path, string Hold)>();
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            try
            {
                foreach (EffValueKeys mod in mods)
                {
                    string hold = Path.Combine(Path.GetDirectoryName(mod.Ini)!, HeldName), next = hold + "-next";
                    if (File.Exists(hold)) return (null, written);
                    try
                    {
                        await File.WriteAllBytesAsync(next, mod.Text, cancellationToken);
                        if (!await MoveAsync(mod.Ini, hold, cancellationToken)) return (null, written);
                        held.Add((mod.Ini, hold));
                        File.Move(next, mod.Ini);
                    }
                    finally { File.Delete(next); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, written); }
            EffReloadResult read = await SendAsync(anchor, sendKey, timeout, cancellationToken, poll, again, rest);
            if (read.Status is EffReloadStatus.KeyNotSent or EffReloadStatus.NoAnswer) return (read, written);
            if (read.Status != EffReloadStatus.Confirmed) return (null, written);
            try { await setKey(() => mods.Any(mod => mod.Taken(mark) is not null), cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return (new(EffReloadStatus.KeyNotSent, ex.Message, []), written); }
            // EFF saves within a few frames. A Mod whose character is not on the screen never answers.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (mods.Any(mod => mod.Taken(mark) is null) && clock.Elapsed < (timeout < LongestSave ? timeout.Value : LongestSave))
                await Task.Delay(poll ?? TimeSpan.FromMilliseconds(50), cancellationToken);
            foreach (EffValueKeys mod in mods.Where(mod => mod.Taken(mark) == true))
            {
                // Without the mark.
                EffStateEngine.WriteWhole(mod.State, written.First(edit => edit.Path == mod.State).UpdatedBytes);
                done.Add(mod.State);
            }
        }
        finally { await PutBackAsync(held); }
        return (null, [.. written.Where(edit => !done.Contains(edit.Path))]);
    }

    private static async Task<EffReloadResult> TakeOutAndBackAsync(string anchor, string modsRoot, string[] folders, IReadOnlyList<ModPersistentFileEdit> written,
        Func<CancellationToken, Task> sendKey, TimeSpan? timeout, CancellationToken cancellationToken, TimeSpan? poll, TimeSpan? again, TimeSpan? rest)
    {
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
            EffReloadResult without = await SendAsync(anchor, sendKey, timeout, cancellationToken, poll, again, rest);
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
        finally { await PutBackAsync(held); }
        return await SendAsync(anchor, sendKey, timeout, cancellationToken, poll, again, rest);
    }

    private static async Task PutBackAsync(IEnumerable<(string Path, string Hold)> held)
    {
        var missing = new List<string>();
        foreach ((string path, string hold) in held)
            // Only a mod.ini of EffValueKeys can be in the way.
            if (!await MoveAsync(hold, path, CancellationToken.None, overwrite: true)) missing.Add(hold);
        // Never report a successful reload while any manifest is still set aside.
        if (missing.Count > 0) throw new IOException(string.Join(Environment.NewLine, missing));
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
        IEnumerable<string> linked = Directory.GetDirectories(modsRoot).Where(DirectoryLinkDeployment.IsDirectoryLink).Select(link => Path.Combine(link, HeldName)).Where(File.Exists);
        foreach (string hold in Directory.EnumerateFiles(modsRoot, HeldName, new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Concat(linked).ToArray())
        {
            string path = Path.Combine(Path.GetDirectoryName(hold)!, EffModManifest.FileName);
            if (File.Exists(path) && !EffValueKeys.IsIn(path)) continue;
            File.Move(hold, path, overwrite: true);
            recovered++;
        }
        return recovered;
    }

    /// <summary>EFF's answer to a reload in what its log gained; null while there is none.</summary>
    public static EffReloadResult? Answer(string log)
    {
        var skipped = new List<string>();
        // EFF may be in the middle of its last line.
        foreach (string line in log[..(log.LastIndexOf('\n') + 1)].Split('\n'))
        {
            if (Skipped(line) is { } mod) skipped.Add(mod);
            else if (line.Contains("[DEMAND-F10-REJECT]", StringComparison.Ordinal))
                return new(EffReloadStatus.Refused, RejectPattern().Match(line).Groups["reason"].Value.Trim(), skipped);
            else if (line.Contains(Taken, StringComparison.Ordinal))
                return new(EffReloadStatus.Confirmed, null, skipped) { NothingShown = $"{line.TrimEnd()} ".Contains(" owners=0 ", StringComparison.Ordinal) };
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

    private static async Task<bool> MoveAsync(string from, string to, CancellationToken cancellationToken, bool overwrite = false)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(from)) File.Move(from, to, overwrite);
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
