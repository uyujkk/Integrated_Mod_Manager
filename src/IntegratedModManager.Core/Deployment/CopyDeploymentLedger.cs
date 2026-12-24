using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// A Mod folder the manager copied into the loader folder (issue #107). Kept in the manager's own settings, never
/// as a file in the Mod folder, where the loader could read it.
/// </summary>
public sealed class CopyDeploymentRecord
{
    public string RepositoryId { get; set; } = string.Empty;

    /// <summary>The source Mod as "character\Mod" in the repository.</summary>
    public string SourceRelativePath { get; set; } = string.Empty;

    /// <summary>The copied folder in the loader folder.</summary>
    public string DeployedPath { get; set; } = string.Empty;

    /// <summary>
    /// When the ledger wrote the record. A record read without one is the oldest there is, never "now": a review mark
    /// gives way only to a decision made after it (PR #197 re-check).
    /// </summary>
    public DateTimeOffset RecordedAtUtc { get; set; }

    /// <summary>How the folder became managed: copied by the manager, claimed by identical content, or taken over by the user.</summary>
    public string Origin { get; set; } = CopyDeploymentOrigin.Copied;
}

public static class CopyDeploymentOrigin
{
    public const string Copied = "copied";

    /// <summary>Claimed because every file's content was identical.</summary>
    public const string ClaimedByContent = "claimed-content";

    /// <summary>
    /// Claimed by 4.9.0 and earlier, by file names and sizes only. Such a record is checked again before it is trusted
    /// (PR #195 re-check).
    /// </summary>
    public const string ClaimedBySize = "claimed";

    public const string Adopted = "adopted";

    /// <summary>
    /// A folder a failed rollback may have left changed (PR #197 re-check). It is no Mod's: never claimed by its content
    /// and never removed or replaced as a managed copy, until the user takes it over or the manager deploys there again.
    /// The record names no source, so earlier versions, which own a recorded folder only for the source it names, leave
    /// it alone too.
    /// </summary>
    public const string NeedsReview = "review";
}

/// <summary>
/// Which copied folders in a loader folder belong to the manager. A folder with a repository Mod's name is the
/// manager's only when it was recorded, or, for copies made before the records existed, when its file list and
/// every file's content equal the repository Mod's (the user's choice A: strict); such a copy is recorded the first
/// time it is seen. Anything else is an external folder: it is shown, kept, and taken over only when the user says so.
/// </summary>
public sealed class CopyDeploymentLedger
{
    private readonly string _repositoryId;
    private readonly string _sourceRoot;
    // Several ledgers may share the settings' list (and the window reads it to save): it is the lock.
    private readonly IList<CopyDeploymentRecord> _records;
    private readonly Func<string, string, bool> _sameContent;

    /// <param name="sameContent">Compares a source Mod with a deployed folder; <see cref="SameContent"/> unless a test passes its own.</param>
    public CopyDeploymentLedger(string repositoryId, string sourceRoot, IList<CopyDeploymentRecord> records, Func<string, string, bool>? sameContent = null)
    {
        _repositoryId = repositoryId;
        _sourceRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceRoot));
        _records = records;
        _sameContent = sameContent ?? SameContent;
    }

    /// <summary>A record was added or removed; the settings need saving.</summary>
    public bool Changed { get; private set; }

    /// <summary>
    /// Whether <paramref name="deployedPath"/> is the manager's copy of <paramref name="sourcePath"/>. A recorded copy
    /// is, whatever was edited in it since; an unrecorded one is claimed when its content is identical. A record from
    /// an earlier version's claim by names and sizes is trusted only when the content is identical now; otherwise it is
    /// dropped and the folder counts as external: kept, and taken over only when the user says so.
    /// </summary>
    public bool Owns(string sourcePath, string deployedPath)
    {
        string relative = Relative(sourcePath);
        while (true)
        {
            // The content is compared outside the lock (it reads every file), so the record seen before is checked to
            // be still there, unchanged, before anything is written back; if another operation recorded, adopted,
            // forgot or rewrote it meanwhile, the question is asked again (PR #195 re-check).
            RecordState seen;
            lock (_records)
            {
                seen = RecordState.Of(Find(deployedPath));
                if (RecordedElsewhereSince(deployedPath, seen.Record)) return false;
                if (seen.Record is { } record)
                {
                    if (record.Origin == CopyDeploymentOrigin.NeedsReview) return false;
                    bool sameSource = string.Equals(record.SourceRelativePath, relative, StringComparison.OrdinalIgnoreCase);
                    if (!sameSource || record.Origin != CopyDeploymentOrigin.ClaimedBySize) return sameSource;
                }
            }

            bool same = _sameContent(sourcePath, deployedPath);
            // An unrecorded copy that two repository Mods match byte for byte is neither's: the first one asked would
            // otherwise claim it, so the order of the folders would decide (review finding 09). The user takes it over.
            bool ambiguous = same && seen.Record is null && OtherIdenticalSource(sourcePath, deployedPath);
            lock (_records)
            {
                if (RecordState.Of(Find(deployedPath)) != seen) continue;
                // Another repository's record or review mark made meanwhile is not part of the state above (PR #200 re-check).
                if (RecordedElsewhereSince(deployedPath, seen.Record)) return false;
                if (seen.Record is null)
                {
                    if (!same || ambiguous) return false;
                    AddLocked(relative, deployedPath, CopyDeploymentOrigin.ClaimedByContent);
                    return true;
                }

                if (same) seen.Record.Origin = CopyDeploymentOrigin.ClaimedByContent;
                else RemoveOwnLocked(deployedPath);
                Changed = true;
                return same;
            }
        }
    }

    /// <summary>
    /// Whether the records alone say <paramref name="deployedPath"/> is this repository's copy of
    /// <paramref name="sourcePath"/>: for showing a Mod's state, which reads no content and records nothing (external
    /// review P2-21). A folder with this Mod's name that no record gives to it, or that another repository's record or
    /// a review mark holds, is not shown as this Mod's copy; <see cref="Owns"/> decides when something is done with it.
    /// </summary>
    public bool OwnsByRecord(string sourcePath, string deployedPath)
    {
        string relative = Relative(sourcePath);
        lock (_records)
        {
            CopyDeploymentRecord? record = Find(deployedPath);
            return record is not null && record.Origin != CopyDeploymentOrigin.NeedsReview
                && string.Equals(record.SourceRelativePath, relative, StringComparison.OrdinalIgnoreCase)
                && !RecordedElsewhereSince(deployedPath, record);
        }
    }

    // Another enabled repository Mod with the deployed folder's name whose content equals it too.
    private bool OtherIdenticalSource(string sourcePath, string deployedPath)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(deployedPath));
        string self = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourcePath));
        try
        {
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
            return Directory.EnumerateDirectories(_sourceRoot, "*", options)
                .Where(character => !Path.GetFileName(character).StartsWith("DISABLED", StringComparison.OrdinalIgnoreCase))
                .Select(character => Path.Combine(character, name))
                .Where(candidate => Directory.Exists(candidate)
                    && !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate)), self, StringComparison.OrdinalIgnoreCase))
                .Any(candidate => _sameContent(candidate, deployedPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cannot tell: not claimed.
            return true;
        }
    }

    // A record and the fields Owns decides by, as they were when it looked.
    private readonly record struct RecordState(CopyDeploymentRecord? Record, string? SourceRelativePath, string? Origin)
    {
        public static RecordState Of(CopyDeploymentRecord? record) => new(record, record?.SourceRelativePath, record?.Origin);
    }

    /// <summary>The manager copied the Mod there.</summary>
    public void Record(string sourcePath, string deployedPath) => Add(sourcePath, deployedPath, CopyDeploymentOrigin.Copied);

    /// <summary>The user took over a folder the manager could not recognise.</summary>
    public void Adopt(string sourcePath, string deployedPath) => Add(sourcePath, deployedPath, CopyDeploymentOrigin.Adopted);

    /// <summary>
    /// Marks a folder for review (see <see cref="CopyDeploymentOrigin.NeedsReview"/>). Replaced by <see cref="Adopt"/> or
    /// <see cref="Record"/>.
    /// </summary>
    public void MarkForReview(string deployedPath)
    {
        lock (_records) AddLocked(string.Empty, deployedPath, CopyDeploymentOrigin.NeedsReview);
    }

    /// <summary>
    /// Whether the folder is marked for review: by this repository, or under another repository id after this one's
    /// own record (see <see cref="ReviewedElsewhereSince"/>).
    /// </summary>
    public bool NeedsReview(string deployedPath)
    {
        lock (_records)
        {
            CopyDeploymentRecord? own = Find(deployedPath);
            return own?.Origin == CopyDeploymentOrigin.NeedsReview || ReviewedElsewhereSince(deployedPath, own);
        }
    }

    // The caller holds the lock. A review mark is about the folder, wherever it came from: the repository that made it
    // may be gone, or back under a new id (settings lost, an older backup restored), or be another repository with the
    // same loader folder. So a mark for the same folder under any other id outweighs this repository's record from
    // before it, or no record at all; only a decision made after the mark (the user's take-over, a deploy) records the
    // folder anew and decides from then on (PR #200 re-checks). A record without a time is the oldest there is.
    private bool ReviewedElsewhereSince(string deployedPath, CopyDeploymentRecord? own)
    {
        string path = Normalize(deployedPath);
        return _records.Any(record => record.Origin == CopyDeploymentOrigin.NeedsReview
            && !string.Equals(record.RepositoryId, _repositoryId, StringComparison.Ordinal)
            && (own is null || record.RecordedAtUtc >= own.RecordedAtUtc)
            && SameFolder(record.DeployedPath, path));
    }

    // The caller holds the lock. One folder is one repository's at a time (PR #200 re-check): another repository's
    // record of it (a copy, a claim, a take-over or a review mark) made after this one's own record, or while this one
    // has none, means this one does not claim it by content; the user can still take it over, which records it for
    // this repository and ends the other's (AddLocked).
    private bool RecordedElsewhereSince(string deployedPath, CopyDeploymentRecord? own)
    {
        string path = Normalize(deployedPath);
        return _records.Any(record => !string.Equals(record.RepositoryId, _repositoryId, StringComparison.Ordinal)
            && (own is null || record.RecordedAtUtc >= own.RecordedAtUtc)
            && SameFolder(record.DeployedPath, path));
    }

    /// <summary>
    /// The copy was removed (or replaced by a link): call it only once the folder is gone. This repository's record goes,
    /// and so does any other repository's record that it is a copy of theirs, or one would take the next folder put there
    /// for its own (PR #200 re-check). Other repositories' review marks stay; an undo puts every record back by path.
    /// </summary>
    public void Forget(string deployedPath)
    {
        lock (_records)
        {
            string path = Normalize(deployedPath);
            foreach (CopyDeploymentRecord record in _records.Where(record => SameFolder(record.DeployedPath, path)
                && (string.Equals(record.RepositoryId, _repositoryId, StringComparison.Ordinal) || record.Origin != CopyDeploymentOrigin.NeedsReview)).ToArray())
            {
                _records.Remove(record);
                Changed = true;
            }
        }
    }

    /// <summary>
    /// A character of the repository was renamed (issue #108): its records now name the new source path, and a copy
    /// inside the character folder its new place. Each change goes into <paramref name="log"/>, so a failed rename
    /// puts the records back. Other repositories and characters are left alone.
    /// </summary>
    public static void RenameCharacter(IList<CopyDeploymentRecord> records, string repositoryId, CharacterRenamePlan plan, ReferenceUndoLog log)
    {
        lock (records)
        {
            foreach (CopyDeploymentRecord record in records.Where(record => string.Equals(record.RepositoryId, repositoryId, StringComparison.Ordinal)))
            {
                log.Rewrite(() => record.SourceRelativePath, value => record.SourceRelativePath = value, plan.MapRelative);
                log.Rewrite(() => record.DeployedPath, value => record.DeployedPath = value, plan.MapFullPath);
            }
        }
    }

    /// <summary>
    /// The repository Mod (character\Mod) whose deployed folder <paramref name="deployedPath"/> is, when exactly one has
    /// its name; null when none or several do. Linked character or Mod folders are not followed. Used when the user
    /// takes over external folders.
    /// </summary>
    public static string? SourceForDeployedFolder(string repositorySourcePath, string deployedPath)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(deployedPath));
        if (!Directory.Exists(repositorySourcePath)) return null;
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
        string[] matches = Directory.EnumerateDirectories(repositorySourcePath, "*", options)
            .SelectMany(character => Directory.EnumerateDirectories(character, "*", options))
            .Where(mod => string.Equals(Path.GetFileName(mod), name, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    /// <summary>
    /// The repository Mod a take-over gives <paramref name="deployedPath"/> to: the one the user chose for it, such as the
    /// Mod of that name in the preset being restored, when it is a Mod folder of the repository with the folder's name;
    /// otherwise the one Mod with that name (<see cref="SourceForDeployedFolder"/>). Two Mods with one name are then no
    /// longer a dead end: the preset says which (external review P2-22).
    /// </summary>
    public static string? SourceForTakeOver(string repositorySourcePath, string deployedPath, IReadOnlyDictionary<string, string>? chosen)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(deployedPath));
        if (chosen is not null
            && chosen.FirstOrDefault(pair => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pair.Key)), folder,
                StringComparison.OrdinalIgnoreCase)).Value is { } source)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositorySourcePath));
            string relative = Path.GetRelativePath(root, full);
            string[] parts = relative.Split(Path.DirectorySeparatorChar);
            bool isRepositoryMod = parts.Length == 2 && parts.All(part => part.Length > 0 && part != "..") && !Path.IsPathRooted(relative)
                && Directory.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0
                && string.Equals(Path.GetFileName(full), Path.GetFileName(folder), StringComparison.OrdinalIgnoreCase);
            return isRepositoryMod ? full : null;
        }
        return SourceForDeployedFolder(repositorySourcePath, deployedPath);
    }

    /// <summary>
    /// The same files, by relative path, with the same content. Links inside either folder are not followed, and a
    /// folder that cannot be read is not the same. Sizes alone let a copy edited without changing a file's length be
    /// claimed, and a later preset restore remove the user's folder (core review of 4.9.0, P1).
    /// </summary>
    public static bool SameContent(string sourcePath, string deployedPath)
    {
        try
        {
            if (!Directory.Exists(sourcePath) || !Directory.Exists(deployedPath)) return false;
            if ((File.GetAttributes(deployedPath) & FileAttributes.ReparsePoint) != 0) return false;
            Dictionary<string, long> source = Snapshot(sourcePath), deployed = Snapshot(deployedPath);
            return source.Count == deployed.Count
                && source.All(file => deployed.TryGetValue(file.Key, out long length) && length == file.Value)
                && source.Keys.All(relative => SameBytes(Path.Combine(sourcePath, relative), Path.Combine(deployedPath, relative)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool SameBytes(string first, string second)
    {
        const int BufferSize = 81920;
        using var a = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize);
        using var b = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize);
        if (a.Length != b.Length) return false;
        byte[] left = new byte[BufferSize], right = new byte[BufferSize];
        while (true)
        {
            int read = a.ReadAtLeast(left, BufferSize, throwOnEndOfStream: false);
            if (read == 0) return b.ReadByte() == -1;
            if (b.ReadAtLeast(right, read, throwOnEndOfStream: false) != read) return false;
            if (!left.AsSpan(0, read).SequenceEqual(right.AsSpan(0, read))) return false;
        }
    }

    private static Dictionary<string, long> Snapshot(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        return new DirectoryInfo(folder).EnumerateFiles("*", options)
            .ToDictionary(file => Path.GetRelativePath(folder, file.FullName), file => file.Length, StringComparer.OrdinalIgnoreCase);
    }

    private void Add(string sourcePath, string deployedPath, string origin)
    {
        string relative = Relative(sourcePath);
        lock (_records) AddLocked(relative, deployedPath, origin);
    }

    // The caller holds the lock.
    private void AddLocked(string sourceRelativePath, string deployedPath, string origin)
    {
        RemoveOwnLocked(deployedPath);
        string path = Normalize(deployedPath);
        // A deploy or take-over is the folder's owner from now on: another repository's record of it from before (the
        // two share the loader folder, or that one is this one's older self) no longer describes it, and would take
        // the folder back when that repository is selected again (PR #200 re-check). Review marks stay: they protect
        // the folder for the repositories that have no newer decision.
        if (origin is CopyDeploymentOrigin.Copied or CopyDeploymentOrigin.Adopted)
        {
            foreach (CopyDeploymentRecord stale in _records.Where(record => record.Origin != CopyDeploymentOrigin.NeedsReview
                && !string.Equals(record.RepositoryId, _repositoryId, StringComparison.Ordinal)
                && SameFolder(record.DeployedPath, path)).ToArray())
                _records.Remove(stale);
        }
        DateTimeOffset now = DateTimeOffset.UtcNow;
        // A decision is made after every review mark there is for the folder, even within one clock tick.
        if (origin != CopyDeploymentOrigin.NeedsReview)
            foreach (CopyDeploymentRecord mark in _records.Where(record => record.Origin == CopyDeploymentOrigin.NeedsReview
                && SameFolder(record.DeployedPath, path)))
                if (mark.RecordedAtUtc >= now) now = mark.RecordedAtUtc.AddTicks(1);
        _records.Add(new CopyDeploymentRecord
        {
            RepositoryId = _repositoryId,
            SourceRelativePath = sourceRelativePath,
            DeployedPath = path,
            RecordedAtUtc = now,
            Origin = origin
        });
        Changed = true;
    }

    // The caller holds the lock. This repository's record of the folder: the newest, if it has several. The loader
    // folder may have been reached by another path when a record was made (the repository's loader path changed to a
    // junction or link to the same folder, or back), so records are matched by the folder, not by the path; otherwise
    // an older record, or a review mark, under the other path would be missed now and decide again later.
    private CopyDeploymentRecord? Find(string deployedPath)
    {
        string path = Normalize(deployedPath);
        CopyDeploymentRecord? newest = null;
        foreach (CopyDeploymentRecord record in OwnLocked(path))
            if (newest is null || record.RecordedAtUtc > newest.RecordedAtUtc) newest = record;
        return newest;
    }

    // The caller holds the lock. Every record this repository has of the folder, by any path to it.
    private IEnumerable<CopyDeploymentRecord> OwnLocked(string normalizedPath) => _records.Where(record =>
        string.Equals(record.RepositoryId, _repositoryId, StringComparison.Ordinal) && SameFolder(record.DeployedPath, normalizedPath));

    // The caller holds the lock. A new decision about the folder replaces what this repository recorded of it, by any path.
    private void RemoveOwnLocked(string deployedPath)
    {
        foreach (CopyDeploymentRecord old in OwnLocked(Normalize(deployedPath)).ToArray())
        {
            _records.Remove(old);
            Changed = true;
        }
    }

    // Whether two deployed paths are one folder, for records across repositories (PR #200 re-check): two repositories
    // may reach one loader folder by different paths, one of them through a junction or link on the way. The folders
    // above the deployed one are followed; the deployed folder itself is not (in link mode it is a link to its Mod).
    private bool SameFolder(string recordPath, string normalizedPath)
    {
        string first = Normalize(recordPath);
        if (string.Equals(first, normalizedPath, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.Equals(Path.GetFileName(first), Path.GetFileName(normalizedPath), StringComparison.OrdinalIgnoreCase)) return false;
        return string.Equals(ResolvedParent(first), ResolvedParent(normalizedPath), StringComparison.OrdinalIgnoreCase);
    }

    private readonly Dictionary<string, string> _resolvedParents = new(StringComparer.OrdinalIgnoreCase);

    // The caller holds the lock (or owns the ledger alone).
    private string ResolvedParent(string path) => ResolvedParent(path, _resolvedParents);

    /// <summary>
    /// One folder's identity for records across repositories and for an undo's saved records: the path with the
    /// folders above the deployed one followed through links, the deployed folder itself not (in link mode it is a link
    /// to its Mod). Two paths to one loader folder, one through a junction, give one identity (PR #200 re-checks).
    /// <paramref name="cache"/> keeps resolved parents for one pass.
    /// </summary>
    public static string FolderIdentity(string path, IDictionary<string, string>? cache = null)
    {
        string full = Normalize(path);
        return Path.Combine(ResolvedParent(full, cache ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)), Path.GetFileName(full));
    }

    private static string ResolvedParent(string normalizedPath, IDictionary<string, string> cache)
    {
        string parent = Path.GetDirectoryName(normalizedPath) ?? normalizedPath;
        if (!cache.TryGetValue(parent, out string? resolved))
            cache[parent] = resolved = Path.TrimEndingDirectorySeparator(DeploymentPathSeparation.ResolveLinks(parent));
        return resolved;
    }

    private string Relative(string sourcePath) => Path.GetRelativePath(_sourceRoot, Normalize(sourcePath));

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
