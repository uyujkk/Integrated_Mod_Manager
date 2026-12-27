using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Eff;

namespace IntegratedModManager.Core.Updates;

public sealed record ModUpdateSnapshot(string Repository, string ModPath, string Fingerprint);
/// <param name="PreservedImages">Top-level preview images carried over from the old folder (file names in the new folder).</param>
public sealed record ModUpdateReplacementResult(string ModPath, string BackupPath, IReadOnlyList<string> PreservedImages);

/// <summary>
/// The update could not be put in place and the original could not be moved back either (external review P2-27): the
/// Mod's folder is missing or partial, and the original files are in <see cref="BackupPath"/>.
/// </summary>
public sealed class ModUpdateRollbackFailedException(string backupPath, Exception replaceError, Exception rollbackError)
    : IOException("The update could not be put in place, and the original could not be moved back. The original files are in: " + backupPath,
        new AggregateException(replaceError, rollbackError))
{
    public string BackupPath { get; } = backupPath;
}

/// <summary>Stage a complete replacement, retain the original, and refuse stale or linked inputs.</summary>
public static class ModUpdateReplacement
{
    public static ModUpdateSnapshot Capture(string repository, string modPath)
    {
        repository = FullPath(repository);
        modPath = FullPath(modPath);
        if (!Inside(modPath, repository)) throw new IOException("The Mod must be inside its original repository.");
        RejectLinkedAncestors(modPath);
        return new(repository, modPath, Fingerprint(modPath));
    }

    /// <summary>
    /// The one repository whose source folder holds <paramref name="modPath"/>, by its index in
    /// <paramref name="repositorySources"/>; -1 when none or more than one does (review finding 15). An update is
    /// replaced in the repository the Mod lives in, never in whichever one is selected.
    /// </summary>
    public static int OwningRepository(IReadOnlyList<string?> repositorySources, string modPath)
    {
        string mod;
        try { mod = FullPath(modPath); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return -1; }
        int found = -1;
        for (int i = 0; i < repositorySources.Count; i++)
        {
            string? source = repositorySources[i];
            if (string.IsNullOrWhiteSpace(source)) continue;
            string root;
            try { root = FullPath(source); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!Inside(mod, root)) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }

    /// <param name="keepEffState">The Mod is linked into EFF's folder: what the player set in the game is in its own state.ini.</param>
    public static ModUpdateReplacementResult Replace(
        ModUpdateSnapshot snapshot, string payload, string backupRoot,
        string trackingRecord, CancellationToken cancellationToken = default, bool keepEffState = false)
        => Replace(snapshot, payload, backupRoot, trackingRecord, Directory.Move, cancellationToken, keepEffState);

    // To the Mod with the same id, whose variables they are; its author's own file goes behind the player's.
    private static void CarryOverEffState(string old, string stage)
    {
        ILookup<string, string> fresh = EffModManifest.FindRoots(stage).ToLookup(root => EffModManifest.Read(root)!.Id, StringComparer.Ordinal);
        foreach (string root in EffModManifest.FindRoots(old))
        {
            string state = Path.Combine(root, EffStateEngine.StateFileName), id = EffModManifest.Read(root)!.Id;
            if (File.Exists(state) && EffStateEngine.BelongsTo(state, id) && fresh[id].FirstOrDefault() is { } target)
                File.Copy(state, Path.Combine(target, EffStateEngine.StateFileName), overwrite: true);
        }
    }

    // move renames a folder; tests make the second and third moves fail.
    internal static ModUpdateReplacementResult Replace(
        ModUpdateSnapshot snapshot, string payload, string backupRoot,
        string trackingRecord, Action<string, string> move, CancellationToken cancellationToken = default, bool keepEffState = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        payload = FullPath(payload);
        backupRoot = FullPath(backupRoot);
        if (Inside(payload, snapshot.ModPath) || Inside(snapshot.ModPath, payload) || string.Equals(payload, snapshot.ModPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The payload must be separate from the existing Mod.");
        if (Inside(backupRoot, snapshot.Repository) || Inside(snapshot.Repository, backupRoot) || string.Equals(backupRoot, snapshot.Repository, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The backup folder must be outside the repository.");
        RejectLinkedAncestors(backupRoot);
        RejectLinkedAncestors(payload);
        _ = Capture(snapshot.Repository, snapshot.ModPath);
        string parent = Path.GetDirectoryName(snapshot.ModPath)!;
        string stage = Path.Combine(parent, ".imm-update-stage-" + Guid.NewGuid().ToString("N"));
        string backup = Path.Combine(backupRoot, Guid.NewGuid().ToString("N"));
        if (Directory.Exists(stage) || File.Exists(stage)) throw new IOException("The staging path already exists.");
        bool ownsStage = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entries = Inventory(payload);
            if (!entries.Any(entry => !entry.Directory)) throw new InvalidDataException("The replacement contains no files.");
            Directory.CreateDirectory(stage);
            ownsStage = true;
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string target = Path.Combine(stage, entry.Relative);
                if (entry.Directory) Directory.CreateDirectory(target);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(Path.Combine(payload, entry.Relative), target);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (Fingerprint(stage) != Fingerprint(payload)) throw new IOException("The replacement changed during staging.");
            if (Capture(snapshot.Repository, snapshot.ModPath).Fingerprint != snapshot.Fingerprint)
                throw new IOException("The original Mod changed after the update was confirmed. Check your edits and retry.");
            // Previews (downloaded or user-chosen) live beside the Mod files; most update archives carry none.
            IReadOnlyList<string> preserved = CarryOverPreviewImages(snapshot.ModPath, stage, cancellationToken);
            if (keepEffState) CarryOverEffState(snapshot.ModPath, stage);
            Directory.CreateDirectory(backup);
            File.WriteAllText(Path.Combine(backup, "update.json"), JsonSerializer.Serialize(new
            {
                snapshot.Repository, snapshot.ModPath, snapshot.Fingerprint,
                CreatedUtc = DateTimeOffset.UtcNow, TrackingRecord = trackingRecord
            }));
            string originalBackup = Path.Combine(backup, "original");
            cancellationToken.ThrowIfCancellationRequested();
            // Both moves leave the original path intact on failure; the backup is never deleted. When the original
            // cannot be moved back either, the error names where it is (external review P2-27).
            move(snapshot.ModPath, originalBackup);
            try { move(stage, snapshot.ModPath); }
            catch (Exception replaceError)
            {
                try { move(originalBackup, snapshot.ModPath); }
                catch (Exception rollbackError) { throw new ModUpdateRollbackFailedException(originalBackup, replaceError, rollbackError); }
                throw;
            }
            return new(snapshot.ModPath, originalBackup, preserved);
        }
        finally
        {
            if (ownsStage && Directory.Exists(stage))
            {
                // Delete only this operation's private staging tree. Unexpected links are retained.
                try { _ = Inventory(stage); Directory.Delete(stage, true); }
                // A staging folder that cannot be removed now is left for the next run; it never replaces the update result.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static readonly HashSet<string> PreviewImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

    /// <summary>
    /// Copies the old folder's top-level images into the staged update. An image the update lacks is
    /// copied as is; a same-named image with different content keeps the update's file and the old one
    /// is saved as "name.before-update.ext". Subfolders (textures) are never touched.
    /// </summary>
    private static IReadOnlyList<string> CarryOverPreviewImages(string original, string stage, CancellationToken cancellationToken)
    {
        var preserved = new List<string>();
        foreach (string source in Directory.EnumerateFiles(original).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!PreviewImageExtensions.Contains(Path.GetExtension(source))) continue;
            string name = Path.GetFileName(source);
            string target = Path.Combine(stage, name);
            if (!File.Exists(target) && !Directory.Exists(target))
            {
                File.Copy(source, target);
                preserved.Add(name);
                continue;
            }
            if (File.Exists(target) && SameContent(source, target)) continue;
            string kept = UniqueName(stage, Path.GetFileNameWithoutExtension(name) + ".before-update", Path.GetExtension(name));
            File.Copy(source, Path.Combine(stage, kept));
            preserved.Add(kept);
        }
        return preserved;
    }

    private static string UniqueName(string directory, string stem, string extension)
    {
        string candidate = stem + extension;
        for (int index = 2; File.Exists(Path.Combine(directory, candidate)) || Directory.Exists(Path.Combine(directory, candidate)); index++)
            candidate = $"{stem} ({index}){extension}";
        return candidate;
    }

    private static bool SameContent(string first, string second)
    {
        if (new FileInfo(first).Length != new FileInfo(second).Length) return false;
        using FileStream a = File.OpenRead(first), b = File.OpenRead(second);
        return SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b));
    }

    private static string FullPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool Inside(string path, string root) => path.StartsWith(
        root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void RejectLinkedAncestors(string path)
    {
        for (DirectoryInfo? current = new(path); current is not null; current = current.Parent)
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked Mod, payload or backup directories cannot be replaced automatically.");
    }

    private sealed record Entry(string Relative, bool Directory, string Hash);

    private static List<Entry> Inventory(string root)
    {
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var result = new List<Entry>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out string? directory))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new IOException("Directory links are not supported in update inputs.");
            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("File and directory links are not supported in update inputs.");
                string relative = Path.GetRelativePath(root, path);
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    result.Add(new(relative, true, string.Empty));
                    pending.Push(path);
                }
                else
                {
                    using var stream = File.OpenRead(path);
                    result.Add(new(relative, false, Convert.ToHexString(SHA256.HashData(stream))));
                }
            }
        }
        return result.OrderBy(entry => entry.Relative, StringComparer.Ordinal).ToList();
    }

    private static string Fingerprint(string root) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Inventory(root)))));
}
