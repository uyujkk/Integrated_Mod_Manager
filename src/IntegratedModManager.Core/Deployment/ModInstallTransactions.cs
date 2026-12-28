using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Deployment;

public enum InstallTransactionErrorKind
{
    /// <summary>A path to back up is not a folder directly in the loader's target folder.</summary>
    TargetOutsideTargetRoot,

    /// <summary>A directory junction to back up points outside the repository.</summary>
    LinkOutsideRepository,

    /// <summary>The transaction folder has no transaction.json.</summary>
    ManifestMissing,

    /// <summary>transaction.json is empty or an entry lacks its backup path.</summary>
    ManifestInvalid,

    /// <summary>A recorded target is not a folder directly in the current target folder; rollback stops before any change.</summary>
    RestoreTargetOutsideTargetRoot,

    /// <summary>The manifest names the same target twice.</summary>
    DuplicateTargets,

    /// <summary>A file now sits where a Mod folder must be restored.</summary>
    TargetOccupiedByFile,

    /// <summary>A recorded junction target is missing or outside the repository.</summary>
    InvalidLinkTarget,

    /// <summary>A recorded backup copy is missing from the transaction folder.</summary>
    BackupIncomplete,

    /// <summary>A recorded target has no parent directory.</summary>
    InvalidTargetPath,

    /// <summary>The temporary restore names next to a target are already taken.</summary>
    StagingUnavailable,

    /// <summary>
    /// The target folder leads to another place than when the backup was made (a junction on its way was pointed
    /// elsewhere), or, for an older backup, goes through a link and cannot be checked; rollback stops before any change.
    /// </summary>
    TargetRootChanged,

    /// <summary>
    /// A backup from an earlier version, which did not record where its target folder led, would replace or remove
    /// folders that are there now. Rollback stops before any change until the caller passes keepReplacedFolders.
    /// Detail: those folders, one per line.
    /// </summary>
    UnverifiedEarlierBackup,

    /// <summary>Conflict detection met an installed junction whose target cannot be read. Detail: the link path.</summary>
    UnresolvedInstalledLink,

    /// <summary>
    /// A restore failed, and putting some folders back failed too. Detail: each such folder and where its content
    /// from before the restore was left, one per line. The inner exception is the restore's own failure.
    /// </summary>
    RollbackIncomplete
}

/// <summary>
/// Backs up the loader-folder entries an install, removal or profile switch will touch, and
/// restores exactly that state on rollback. Copied Mods are backed up as files; junctions
/// are recorded by target. Rollback validates the whole manifest first, stages every restored
/// entry next to its target, then swaps them in and undoes the swaps if any move fails.
/// </summary>
public static class ModInstallTransactions
{
    public const string ManifestFileName = "transaction.json";

    /// <summary>Creates a transaction folder under <paramref name="backupRoot"/> and returns its path.</summary>
    public static string Create(
        string backupRoot,
        string description,
        string repositoryId,
        string targetRoot,
        string sourceRoot,
        IEnumerable<string> affectedTargets,
        Action<string, Exception>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupRoot);
        ArgumentNullException.ThrowIfNull(affectedTargets);
        string transactionPath = Path.Combine(backupRoot, $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(transactionPath);
        var transaction = new ModInstallTransaction
        {
            Description = description,
            RepositoryId = repositoryId,
            ResolvedTargetRoot = DeploymentPathSeparation.ResolveLinks(targetRoot)
        };

        try
        {
            int index = 0;
            foreach (string targetPath in affectedTargets.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string fullTargetPath = Path.GetFullPath(targetPath);
                // Every deployed Mod is a folder directly in the target root; never the root itself or deeper.
                if (!PathSafety.IsDirectChild(fullTargetPath, targetRoot))
                {
                    throw ErrorTags.Tag(
                        new InvalidOperationException("Refused to back up a path that is not a folder directly in the target folder."),
                        InstallTransactionErrorKind.TargetOutsideTargetRoot);
                }

                bool existed = Directory.Exists(fullTargetPath);
                bool wasDirectoryLink = existed && DirectoryLinkDeployment.IsDirectoryLink(fullTargetPath);
                string? linkTarget = wasDirectoryLink ? DirectoryLinkDeployment.TryGetTarget(fullTargetPath) : null;
                if (wasDirectoryLink
                    && (string.IsNullOrWhiteSpace(linkTarget) || !DirectoryLinkDeployment.IsInsideRepository(linkTarget, sourceRoot)))
                {
                    throw ErrorTags.Tag(
                        new InvalidOperationException("Refused to back up a directory junction that points outside the repository."),
                        InstallTransactionErrorKind.LinkOutsideRepository);
                }

                string backupRelativePath = existed && !wasDirectoryLink
                    ? Path.Combine("files", index.ToString("D4"))
                    : string.Empty;
                var entry = new ModInstallBackupEntry
                {
                    TargetPath = fullTargetPath,
                    ExistedBefore = existed,
                    BackupRelativePath = backupRelativePath,
                    LinkTarget = linkTarget
                };
                transaction.Entries.Add(entry);
                if (existed && !wasDirectoryLink)
                {
                    string copy = Path.Combine(transactionPath, backupRelativePath);
                    SafeDirectoryTree.Copy(fullTargetPath, copy);
                    // The copy is read back and compared with the folder: a backup that does not hold what the folder
                    // held is no backup, and its state is kept so a restore can tell it lost files since (P2-08).
                    string state = StateOf(copy);
                    if (state.StartsWith(UnreadablePrefix, StringComparison.Ordinal) || state != StateOf(fullTargetPath))
                    {
                        throw ErrorTags.Tag(
                            new IOException("The backup copy does not hold what the folder holds: " + fullTargetPath),
                            InstallTransactionErrorKind.BackupIncomplete);
                    }
                    entry.BackupState = state;
                }

                index++;
            }

            string manifest = JsonSerializer.Serialize(transaction, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(transactionPath, ManifestFileName), manifest, Encoding.UTF8);
            return transactionPath;
        }
        catch
        {
            if (Directory.Exists(transactionPath))
            {
                try
                {
                    SafeDirectoryTree.Delete(transactionPath);
                }
                catch (Exception cleanupException)
                {
                    log?.Invoke("Install transaction cleanup", cleanupException);
                }
            }

            throw;
        }
    }

    public static ModInstallTransaction ReadManifest(string transactionPath)
    {
        string manifestPath = Path.Combine(transactionPath, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            throw ErrorTags.Tag(
                new FileNotFoundException("The install backup manifest was not found.", manifestPath),
                InstallTransactionErrorKind.ManifestMissing);
        }

        return JsonSerializer.Deserialize<ModInstallTransaction>(File.ReadAllText(manifestPath))
            ?? throw InvalidManifest();
    }

    /// <summary>
    /// Restores every entry of <paramref name="transaction"/>. Nothing in the target folder
    /// changes unless the whole manifest validates; a failed swap restores what was moved.
    /// </summary>
    /// <summary>
    /// The folders in the target folder now that rolling back <paramref name="transaction"/> would replace or remove,
    /// when the backup comes from an earlier version that did not record where its target folder led. Such a backup
    /// cannot tell a folder it made from one that only has the same name, as after a junction on the way was replaced
    /// by an ordinary folder (PR #193 re-check). Empty for current backups, which are checked by location instead.
    /// </summary>
    public static IReadOnlyList<string> FoldersAnEarlierBackupWouldReplace(
        string transactionPath,
        ModInstallTransaction transaction,
        string targetRoot,
        string sourceRoot)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (!string.IsNullOrWhiteSpace(transaction.ResolvedTargetRoot)) return [];
        return PlanRestore(transactionPath, transaction, targetRoot, sourceRoot)
            .Where(item => Directory.Exists(item.TargetPath))
            .Select(item => item.TargetPath)
            .ToList();
    }

    /// <summary>
    /// The target folders whose backup copy cannot be checked before it is put back: made by an earlier version, which
    /// did not note what the copy held (<see cref="ModInstallBackupEntry.BackupState"/>). An undo the user asks for says
    /// so first instead of restoring them silently (external review P2-08).
    /// </summary>
    public static IReadOnlyList<string> UnverifiedBackupCopies(ModInstallTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return transaction.Entries
            .Where(entry => entry.ExistedBefore && string.IsNullOrWhiteSpace(entry.LinkTarget) && entry.BackupState is null)
            .Select(entry => Path.GetFullPath(entry.TargetPath))
            .ToList();
    }

    /// <summary>
    /// Puts the target folder back as the backup recorded it. A backup from an earlier version that would replace or
    /// remove folders there now (<see cref="FoldersAnEarlierBackupWouldReplace"/>) is refused unless
    /// <paramref name="keepReplacedFolders"/> is set; then those folders are not deleted but renamed beside it to
    /// "DISABLED name (undo time)", which 3DMigoto skips. Returns the folders kept that way.
    /// </summary>
    public static IReadOnlyList<string> Rollback(
        string transactionPath,
        ModInstallTransaction transaction,
        string targetRoot,
        string sourceRoot,
        Action<string, Exception>? log = null,
        bool keepReplacedFolders = false,
        IReadOnlyCollection<string>? keepFolders = null,
        IReadOnlyCollection<string>? onlyTargets = null,
        bool keepUnlessAsCommitted = false,
        IReadOnlyDictionary<string, string>? expectedStates = null)
        => Rollback(transactionPath, transaction, targetRoot, sourceRoot, log, SafeDirectoryTree.Delete, FolderMove.Move, keepReplacedFolders, keepFolders,
            onlyTargets, keepUnlessAsCommitted, expectedStates);

    // deleteRestored removes a restored folder when the restore is undone, and move renames a folder; tests make them fail.
    internal static IReadOnlyList<string> Rollback(
        string transactionPath,
        ModInstallTransaction transaction,
        string targetRoot,
        string sourceRoot,
        Action<string, Exception>? log,
        Action<string> deleteRestored,
        Action<string, string> move,
        bool keepReplacedFolders = false,
        IReadOnlyCollection<string>? keepFolders = null,
        IReadOnlyCollection<string>? onlyTargets = null,
        bool keepUnlessAsCommitted = false,
        IReadOnlyDictionary<string, string>? expectedStates = null)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        // A change stopped partway puts back only the folders it touched: the others are as the user has them, and the
        // backup of a folder that changed after it was taken would replace that change. Only those are checked too, so
        // an untouched folder cannot stop the touched ones being put back (PR #200 re-checks).
        List<RestoreItem> restoreItems = PlanRestore(transactionPath, transaction, targetRoot, sourceRoot, keepFolders, onlyTargets);
        // An undo the user asks for checks each folder again right before it is moved aside: one that cannot be shown
        // to be what the change left, by content, is kept rather than removed (PR #200 re-check).
        //
        // What each folder should be now, so that only what the change itself put there is removed: for an undo the
        // user asks for, what the change left (RecordCommitted); for a rollback right after a failed change, what that
        // change made of each folder it touched (<paramref name="expectedStates"/>: absent where it removed the old
        // one, the new copy or link where it placed one). A folder there that is not that, or a folder with no such
        // state, is kept under a name the loader skips, never deleted (PR #200 re-checks).
        bool checkStates = keepUnlessAsCommitted || expectedStates is not null;
        IReadOnlyDictionary<string, string>? expected = expectedStates is not null
            ? new Dictionary<string, string>(expectedStates.ToDictionary(pair => Path.GetFullPath(pair.Key), pair => pair.Value, StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase)
            : keepUnlessAsCommitted ? ReadCommitted(transactionPath) : null;
        bool earlierBackup = string.IsNullOrWhiteSpace(transaction.ResolvedTargetRoot);
        string[] replaced = earlierBackup
            ? restoreItems.Where(item => Directory.Exists(item.TargetPath)).Select(item => item.TargetPath).ToArray()
            : [];
        if (replaced.Length > 0 && !keepReplacedFolders)
        {
            throw ErrorTags.Tag(
                new InvalidOperationException("This backup was made by an earlier version and would replace folders that are in the target folder now."),
                InstallTransactionErrorKind.UnverifiedEarlierBackup,
                string.Join(Environment.NewLine, replaced));
        }
        var kept = new List<string>();

        // Only now that every check passed: planning writes nothing, so a refused rollback leaves the disk as it was.
        foreach (string parent in restoreItems.Select(item => Path.GetDirectoryName(item.TargetPath)!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(parent);
        }

        var switchedItems = new List<RestoreItem>();
        try
        {
            // Staged inside the try: a copy that fails partway (a locked file) leaves no staging folder in the loader
            // folder (core review of c11cd84, finding 08).
            foreach (RestoreItem item in restoreItems.Where(item => item.ExistedBefore))
            {
                if (!string.IsNullOrWhiteSpace(item.LinkTarget))
                {
                    DirectoryLinkDeployment.CreateJunction(item.StagingPath, item.LinkTarget);
                }
                else
                {
                    SafeDirectoryTree.Copy(item.BackupPath!, item.StagingPath);
                }
            }

            // The folder being swapped when something fails: its current content was moved aside, the backup is not
            // in place yet. It is put back on its own, before the finished ones (PR #192 re-check).
            RestoreItem? halfSwitched = null;
            try
            {
                for (int index = 0; index < restoreItems.Count; index++)
                {
                    RestoreItem item = restoreItems[index];
                    if (checkStates && !earlierBackup && !item.Keep && Directory.Exists(item.TargetPath)
                        && (expected is null || !expected.TryGetValue(item.TargetPath, out string? left) || left != StateOf(item.TargetPath)))
                    {
                        item = restoreItems[index] = item with { Keep = true, DisplacedPath = KeptFolderPath(item.TargetPath) };
                    }
                    if (Directory.Exists(item.TargetPath))
                    {
                        move(item.TargetPath, item.DisplacedPath);
                        halfSwitched = item;
                    }

                    if (item.ExistedBefore)
                    {
                        move(item.StagingPath, item.TargetPath);
                    }
                    switchedItems.Add(item);
                    halfSwitched = null;
                }
            }
            catch (Exception failure)
            {
                var unrestored = new List<string>();
                var unrestoredTargets = new List<string>();
                if (halfSwitched is not null)
                {
                    IReadOnlyList<string> reports = PutBackDisplaced(halfSwitched, move);
                    unrestored.AddRange(reports);
                    if (reports.Count > 0) unrestoredTargets.Add(halfSwitched.TargetPath);
                }
                unrestored.AddRange(PutBack(switchedItems, deleteRestored, move, unrestoredTargets));
                if (unrestored.Count == 0) throw;
                var incomplete = new IOException("The restore failed, and these folders could not be put back:" + Environment.NewLine
                    + string.Join(Environment.NewLine, unrestored), failure);
                incomplete.Data[UnrestoredTargetsKey] = unrestoredTargets.ToArray();
                throw ErrorTags.Tag(incomplete, InstallTransactionErrorKind.RollbackIncomplete, string.Join(Environment.NewLine, unrestored));
            }

            foreach (RestoreItem item in switchedItems)
            {
                if (!Directory.Exists(item.DisplacedPath))
                {
                    continue;
                }

                // An earlier backup moved the folder straight to its kept name during the swap, so keeping it cannot
                // fail after the restore has been reported done (PR #193 re-check). So does a folder that changed since
                // the install (PR #200 re-check).
                if (earlierBackup || item.Keep)
                {
                    kept.Add(item.DisplacedPath);
                    continue;
                }

                // Checked once more now that it is aside, where nothing writes to it by name: a file added or written
                // while it was read before the move is found here, and a folder that cannot be shown to be what the
                // change left is kept rather than removed (PR #200 re-check).
                if (checkStates
                    && (expected is null || !expected.TryGetValue(item.TargetPath, out string? leftThen) || leftThen != StateOf(item.DisplacedPath)))
                {
                    string keptPath = KeptFolderPath(item.TargetPath);
                    try
                    {
                        move(item.DisplacedPath, keptPath);
                        kept.Add(keptPath);
                    }
                    catch (Exception ex)
                    {
                        log?.Invoke("Keep a changed folder after an undo", ex);
                        kept.Add(item.DisplacedPath);
                    }
                    continue;
                }

                try
                {
                    SafeDirectoryTree.Delete(item.DisplacedPath);
                }
                catch (Exception ex)
                {
                    log?.Invoke("Restore cleanup", ex);
                }
            }
        }
        finally
        {
            foreach (RestoreItem item in restoreItems)
            {
                try
                {
                    SafeDirectoryTree.Delete(item.StagingPath);
                }
                catch (Exception ex)
                {
                    // A cleanup failure must not hide the restore's own result.
                    log?.Invoke("Restore cleanup", ex);
                }
            }
        }

        return kept;
    }

    private const string UnrestoredTargetsKey = "IntegratedModManager.UnrestoredTargets";

    /// <summary>
    /// The target folders a failed undo left in neither state (<see cref="InstallTransactionErrorKind.RollbackIncomplete"/>),
    /// found in <paramref name="error"/> or the errors it wraps; empty for any other error, including an undo that was
    /// refused before it started or put every folder back.
    /// </summary>
    public static IReadOnlyList<string> UnrestoredTargets(Exception? error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current.Data[UnrestoredTargetsKey] is string[] targets) return targets;
        return [];
    }

    // Undoes the swaps newest first. Each folder is put back on its own, so one that cannot be (a locked file) does not
    // leave the others in their restored state; returns the ones left behind (core review of c11cd84, finding 07).
    // Moves the content set aside back. Whatever is at the target now was not put there by this restore, so it is
    // never deleted: the content stays where it was set aside and the message says where.
    private static IReadOnlyList<string> PutBackDisplaced(RestoreItem item, Action<string, string> move)
    {
        if (!Directory.Exists(item.DisplacedPath)) return [];
        if (Directory.Exists(item.TargetPath) || File.Exists(item.TargetPath))
            return [$"{item.TargetPath} <- {item.DisplacedPath} (another folder is at the target now)"];
        try
        {
            move(item.DisplacedPath, item.TargetPath);
            return [];
        }
        catch (Exception ex)
        {
            return [$"{item.TargetPath} <- {item.DisplacedPath} ({ex.Message})"];
        }
    }

    private static IReadOnlyList<string> PutBack(List<RestoreItem> switchedItems, Action<string> deleteRestored, Action<string, string> move,
        List<string> unrestoredTargets)
    {
        var unrestored = new List<string>();
        for (int index = switchedItems.Count - 1; index >= 0; index--)
        {
            RestoreItem item = switchedItems[index];
            try
            {
                // Only what this restore put at the target is removed: a folder that should be empty, or that is not the
                // backup it restored, came from elsewhere meanwhile and stays, with the set-aside content where it is
                // and the message saying where (PR #200 re-check). What is checked is what was moved: the target goes
                // aside under a name the loader skips first, so a folder put there after a check is never the one
                // deleted (pre-release review); one that differs goes back, or stays aside when it cannot.
                if (Directory.Exists(item.TargetPath) || File.Exists(item.TargetPath))
                {
                    if (!item.ExistedBefore || File.Exists(item.TargetPath))
                    {
                        unrestoredTargets.Add(item.TargetPath);
                        unrestored.Add(OtherFolderAtTarget(item, item.TargetPath));
                        continue;
                    }
                    string aside = SkippedPath(item.TargetPath, $"DISABLED .{Path.GetFileName(item.TargetPath)}.reverted-{Guid.NewGuid().ToString("N")[..8]}");
                    move(item.TargetPath, aside);
                    bool restoredIsLink = item.LinkTarget is not null;
                    if (StateOf(aside) != RestoredState(item) || restoredIsLink != DirectoryLinkDeployment.IsDirectoryLink(aside))
                    {
                        string location = aside;
                        if (!Directory.Exists(item.TargetPath) && !File.Exists(item.TargetPath))
                        {
                            try
                            {
                                move(aside, item.TargetPath);
                                location = item.TargetPath;
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                            }
                        }
                        unrestoredTargets.Add(item.TargetPath);
                        unrestored.Add(OtherFolderAtTarget(item, location));
                        continue;
                    }
                    // What this restore put there, now aside under a skipped name: the target is free for the content set
                    // aside before. A copy that cannot be deleted stays under its skipped name, and the message says so.
                    try
                    {
                        if (restoredIsLink) DirectoryLinkDeployment.RemoveLink(aside);
                        else deleteRestored(aside);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        unrestored.Add($"{aside} (a copy of the backup the restore put at {item.TargetPath}; not deleted: {ex.Message})");
                    }
                }
                if (Directory.Exists(item.DisplacedPath))
                {
                    move(item.DisplacedPath, item.TargetPath);
                }
            }
            catch (Exception ex)
            {
                unrestoredTargets.Add(item.TargetPath);
                unrestored.Add(Directory.Exists(item.DisplacedPath)
                    ? $"{item.TargetPath} <- {item.DisplacedPath} ({ex.Message})"
                    : $"{item.TargetPath} ({ex.Message})");
            }
        }
        return unrestored;
    }

    // The message for a target where another folder was found: where that folder is now (normally the target again) and
    // where the content set aside by the restore is.
    private static string OtherFolderAtTarget(RestoreItem item, string location)
    {
        string found = string.Equals(location, item.TargetPath, StringComparison.OrdinalIgnoreCase)
            ? "another folder is at the target now"
            : $"another folder was found at the target and is now at {location}";
        return Directory.Exists(item.DisplacedPath)
            ? $"{item.TargetPath} <- {item.DisplacedPath} ({found})"
            : $"{item.TargetPath} ({found})";
    }

    // What the restore put at the target for an item: the link to its folder, or a copy of the backup.
    private static string RestoredState(RestoreItem item) => item.LinkTarget is { } link ? LinkState(link) : StateOf(item.BackupPath!);

    private static List<RestoreItem> PlanRestore(
        string transactionPath,
        ModInstallTransaction transaction,
        string targetRoot,
        string sourceRoot,
        IReadOnlyCollection<string>? keepFolders = null,
        IReadOnlyCollection<string>? onlyTargets = null)
    {
        // Checks and plans only; nothing is written, so a refused rollback changes nothing (PR #193 re-check).
        var keep = new HashSet<string>((keepFolders ?? []).Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        HashSet<string>? only = onlyTargets is null ? null : new(onlyTargets.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        var restoreItems = new List<RestoreItem>();
        var uniqueTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string restoreToken = Guid.NewGuid().ToString("N");
        bool earlierBackup = string.IsNullOrWhiteSpace(transaction.ResolvedTargetRoot);

        foreach (ModInstallBackupEntry entry in transaction.Entries)
        {
            string targetPath = Path.GetFullPath(entry.TargetPath);
            if (only is not null && !only.Contains(targetPath)) continue;
            // The target root may have moved since the backup: an entry that is now the root itself or a folder
            // deeper inside it is not a deployed Mod of this root, and restoring it would remove unrelated files.
            if (!PathSafety.IsDirectChild(targetPath, targetRoot))
            {
                throw ErrorTags.Tag(
                    new InvalidOperationException("The backup contains a path that is not a folder directly in the target folder. Rollback was stopped."),
                    InstallTransactionErrorKind.RestoreTargetOutsideTargetRoot);
            }

            if (!uniqueTargets.Add(targetPath))
            {
                throw ErrorTags.Tag(
                    new InvalidDataException("The backup manifest contains duplicate targets."),
                    InstallTransactionErrorKind.DuplicateTargets);
            }

            if (File.Exists(targetPath))
            {
                throw ErrorTags.Tag(new IOException("A backup target is occupied by a file."), InstallTransactionErrorKind.TargetOccupiedByFile);
            }

            string? backupPath = null;
            string? linkTarget = null;
            if (entry.ExistedBefore)
            {
                if (!string.IsNullOrWhiteSpace(entry.LinkTarget))
                {
                    linkTarget = Path.GetFullPath(entry.LinkTarget);
                    if (!DirectoryLinkDeployment.IsInsideRepository(linkTarget, sourceRoot) || !Directory.Exists(linkTarget))
                    {
                        throw ErrorTags.Tag(
                            new InvalidDataException("The directory-junction target in the install backup is invalid."),
                            InstallTransactionErrorKind.InvalidLinkTarget);
                    }
                }
                else if (string.IsNullOrWhiteSpace(entry.BackupRelativePath))
                {
                    throw InvalidManifest();
                }
                else
                {
                    backupPath = PathSafety.ResolveInsideDirectory(transactionPath, entry.BackupRelativePath);
                    if (!Directory.Exists(backupPath))
                    {
                        throw ErrorTags.Tag(
                            new DirectoryNotFoundException("The install backup is incomplete."),
                            InstallTransactionErrorKind.BackupIncomplete);
                    }
                    // A copy that lost or changed files since it was made would replace the folder with less than it
                    // held: the restore stops before anything moves (external review P2-08).
                    if (entry.BackupState is { } made && StateOf(backupPath) != made)
                    {
                        throw ErrorTags.Tag(
                            new IOException("The install backup no longer holds what it held when it was made, or cannot be read."),
                            InstallTransactionErrorKind.BackupIncomplete);
                    }
                }
            }

            string parentPath = Path.GetDirectoryName(targetPath)
                ?? throw ErrorTags.Tag(new InvalidDataException("The backup target path is invalid."), InstallTransactionErrorKind.InvalidTargetPath);
            string targetName = Path.GetFileName(targetPath);
            string stagingPath = Path.Combine(parentPath, $".{targetName}.restore-{restoreToken}");
            // A backup from an earlier version keeps what it replaces (see Rollback), so that goes to its kept name
            // right away and is put back from there if the restore fails.
            bool kept = keep.Contains(targetPath);
            // What is set aside goes under a name 3DMigoto skips from the start: when it cannot be removed or renamed
            // afterwards, what is left is still not loaded, as the messages say (PR #200 re-check).
            string displacedPath = earlierBackup || kept
                ? KeptFolderPath(targetPath)
                : SkippedPath(targetPath, $"DISABLED .{targetName}.previous-{restoreToken}");
            if (Directory.Exists(stagingPath) || Directory.Exists(displacedPath) || File.Exists(stagingPath) || File.Exists(displacedPath))
            {
                throw ErrorTags.Tag(
                    new IOException("Unable to create safe restore staging directories."),
                    InstallTransactionErrorKind.StagingUnavailable);
            }

            restoreItems.Add(new RestoreItem(targetPath, backupPath, stagingPath, displacedPath, entry.ExistedBefore, linkTarget, kept));
        }

        // After the checks of single entries, so a bad entry is reported as such; still before anything is moved.
        EnsureSameTargetRoot(transaction, targetRoot);
        return restoreItems;
    }

    // Beside the target, under a name its loader does not look into: 3DMigoto skips "DISABLED", EFF only names with a dot first.
    private static string SkippedPath(string targetPath, string name)
        => Path.Combine(Path.GetDirectoryName(targetPath)!, (EffModManifest.FindRoots(targetPath).Count > 0 ? "." : string.Empty) + name);

    // Beside the target, under a name its loader skips and that says where it came from.
    private static string KeptFolderPath(string targetPath)
    {
        string first = SkippedPath(targetPath, $"DISABLED {Path.GetFileName(targetPath)} (undo {DateTime.Now:yyyyMMdd-HHmmss})");
        string candidate = first;
        for (int index = 2; Directory.Exists(candidate) || File.Exists(candidate); index++) candidate = $"{first} {index}";
        return candidate;
    }

    // The target path is compared as text below; a junction on its way that now points elsewhere makes the same text
    // name another folder, and restoring would remove what is there (PR #190 review, R1). A backup that did not record
    // where its root led can only be trusted when the root goes through no link now.
    private static void EnsureSameTargetRoot(ModInstallTransaction transaction, string targetRoot)
    {
        string written = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetRoot));
        string resolved = DeploymentPathSeparation.ResolveLinks(targetRoot);
        string expected = string.IsNullOrWhiteSpace(transaction.ResolvedTargetRoot)
            ? written
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(transaction.ResolvedTargetRoot));
        if (!string.Equals(resolved, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw ErrorTags.Tag(
                new InvalidOperationException("The target folder now leads to a different place than when the backup was made. Rollback was stopped."),
                InstallTransactionErrorKind.TargetRootChanged);
        }
    }

    private static InvalidDataException InvalidManifest() =>
        ErrorTags.Tag(new InvalidDataException("The install backup manifest is invalid."), InstallTransactionErrorKind.ManifestInvalid);

    private sealed record RestoreItem(
        string TargetPath,
        string? BackupPath,
        string StagingPath,
        string DisplacedPath,
        bool ExistedBefore,
        string? LinkTarget,
        bool Keep = false);

    /// <summary>The file in a backup that holds what each target folder was when the change finished.</summary>
    public const string CommittedFileName = "committed.json";

    /// <summary>
    /// Notes what the change left in every target folder, so a later undo can tell whether something else was put
    /// there since (PR #200 re-check). Without the file, an undo treats every folder there as changed.
    /// </summary>
    /// <param name="left">
    /// What the change itself made of the folders it touched, from what it did, not read back from the folder: absent
    /// where it removed one, <see cref="LinkState"/> for a link it made, the state of the staged copy it moved in. A
    /// folder another program put where the change removed one is then not taken for the change's own (PR #200
    /// re-check). A target the change did not touch is noted as its backup holds it. Without <paramref name="left"/>
    /// (a change that does not track this) the folders are read as they are now.
    /// </param>
    public static void RecordCommitted(string transactionPath, ModInstallTransaction transaction, IReadOnlyDictionary<string, string>? left = null)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var done = left is null ? null : new Dictionary<string, string>(
            left.ToDictionary(pair => Path.GetFullPath(pair.Key), pair => pair.Value, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        var states = transaction.Entries.ToDictionary(entry => Path.GetFullPath(entry.TargetPath), entry =>
            {
                string target = Path.GetFullPath(entry.TargetPath);
                if (done is null) return StateOf(target);
                return done.TryGetValue(target, out string? state) ? state : BackupState(transactionPath, entry);
            },
            StringComparer.OrdinalIgnoreCase);
        string path = Path.Combine(transactionPath, CommittedFileName);
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(states), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>
    /// The target folders there now that are not what the change left (<see cref="RecordCommitted"/>): put there or
    /// changed since, or unknown because the backup has no such note or it cannot be read. An undo the user asks for
    /// keeps them under a name the loader skips instead of removing them (PR #200 re-check).
    /// </summary>
    public static IReadOnlyList<string> FoldersChangedSinceCommit(string transactionPath, ModInstallTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        IReadOnlyDictionary<string, string>? recorded = ReadCommitted(transactionPath);
        var changed = new List<string>();
        foreach (ModInstallBackupEntry entry in transaction.Entries)
        {
            string target = Path.GetFullPath(entry.TargetPath);
            string now = StateOf(target);
            if (now == AbsentState) continue;
            if (recorded is null || !recorded.TryGetValue(target, out string? then) || then != now) changed.Add(target);
        }
        return changed;
    }

    // The note RecordCommitted wrote, or null when there is none or it cannot be read.
    private static IReadOnlyDictionary<string, string>? ReadCommitted(string transactionPath)
    {
        try
        {
            string path = Path.Combine(transactionPath, CommittedFileName);
            if (!File.Exists(path)) return null;
            Dictionary<string, string>? recorded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path, Encoding.UTF8));
            return recorded is null ? null : new Dictionary<string, string>(recorded, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>What <see cref="StateOf"/> gives for a path with nothing there.</summary>
    public const string AbsentState = "absent";

    /// <summary>
    /// Removes a target of the change, but only what its backup holds (PR #200 ninth review). The folder may have been
    /// changed between the backup and now, and what is new would be in no backup: it is moved aside under a name the
    /// loader skips first, and what was moved is compared with the backup. Only then is it removed, the way the backup's
    /// kind allows: a link as a link only, never followed; a folder that is still a folder (PR #200 tenth and eleventh
    /// reviews). Whatever differs from the backup is not removed and is reported so (<see cref="TargetRemoval.NotAsBackedUp"/>),
    /// whether it could be moved back to the target or not: no record from before describes it.
    /// </summary>
    public static TargetRemoval RemoveAsBackedUp(string transactionPath, string targetPath,
        Action<string>? deleteDirectory = null, Action<string, string>? moveDirectory = null)
    {
        deleteDirectory ??= SafeDirectoryTree.Delete;
        moveDirectory ??= FolderMove.Move;
        string target = Path.GetFullPath(targetPath);
        ModInstallBackupEntry entry = ReadManifest(transactionPath).Entries
            .FirstOrDefault(item => string.Equals(Path.GetFullPath(item.TargetPath), target, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Refused to remove a folder the change did not back up: " + target);
        if (File.Exists(target)) return TargetRemoval.Differs(null);
        if (!Directory.Exists(target)) return TargetRemoval.Done(null);

        // A link moves as the link itself; a folder with its content. Either way what is checked is what was moved,
        // so nothing put at the target after the check is removed (PR #200 tenth review: a link is no exception).
        string aside = SkippedPath(target, $"DISABLED .{Path.GetFileName(target)}.removed-{Guid.NewGuid().ToString("N")[..8]}");
        moveDirectory(target, aside);
        if (StateOf(aside) == BackupState(transactionPath, entry))
        {
            // What was moved is what the backup holds: removing it loses nothing. How it is removed follows the
            // backup: a link only through the link removal, which refuses anything but a link; a folder only while it
            // is not a link. Anything that changed kind meanwhile stays where it is, under its skipped name.
            bool backupIsLink = !string.IsNullOrWhiteSpace(entry.LinkTarget);
            if (backupIsLink != DirectoryLinkDeployment.IsDirectoryLink(aside)) return TargetRemoval.Differs(aside);
            try
            {
                if (backupIsLink) DirectoryLinkDeployment.RemoveLink(aside);
                else deleteDirectory(aside);
            }
            catch (InvalidOperationException)
            {
                return TargetRemoval.Differs(aside);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return TargetRemoval.Done(aside);
            }
            return TargetRemoval.Done(null);
        }

        if (!Directory.Exists(target) && !File.Exists(target))
        {
            try
            {
                moveDirectory(aside, target);
                return TargetRemoval.Differs(null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return TargetRemoval.Differs(aside);
    }

    /// <summary>What <see cref="StateOf"/> gives for a directory link to <paramref name="linkTarget"/>.</summary>
    public static string LinkState(string linkTarget) => "link:" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(linkTarget));

    // What a target is when the change left it as the backup holds it: absent, the link, or the backed-up folder.
    private static string BackupState(string transactionPath, ModInstallBackupEntry entry)
    {
        if (!entry.ExistedBefore) return AbsentState;
        if (!string.IsNullOrWhiteSpace(entry.LinkTarget)) return LinkState(entry.LinkTarget);
        try { return StateOf(PathSafety.ResolveInsideDirectory(transactionPath, entry.BackupRelativePath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return UnreadablePrefix + Guid.NewGuid().ToString("N");
        }
    }

    // What StateOf gives for a path it cannot read: never equal to anything, not even itself read again.
    private const string UnreadablePrefix = "unreadable:";

    /// <summary>
    /// What a target folder is, to compare later: absent, a link and where it leads, or a folder by the names and
    /// contents of what it holds (names, sizes and times alone can be kept by a copy, PR #200 re-check). One that
    /// cannot be read never equals anything.
    /// </summary>
    public static string StateOf(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            if (File.Exists(full)) return "file";
            if (!Directory.Exists(full)) return AbsentState;
            if (DirectoryLinkDeployment.IsDirectoryLink(full))
                return LinkState(DirectoryLinkDeployment.TryGetStoredTarget(full) ?? "?");
            (List<string> directories, List<string> files) = SafeDirectoryTree.Inspect(full);
            // EFF writes its state.ini while the game runs. What a player set there is not another folder; the app keeps
            // it on its own (EffStateStore).
            files.RemoveAll(EffStateEngine.IsStateOfAMod);
            IEnumerable<string> lines = directories.Select(directory => "d|" + Path.GetRelativePath(full, directory).ToUpperInvariant())
                .Concat(files.Select(file =>
                {
                    using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                    return $"f|{Path.GetRelativePath(full, file).ToUpperInvariant()}|{stream.Length}|{Convert.ToHexString(SHA256.HashData(stream))}";
                }))
                .Order(StringComparer.Ordinal);
            return "folder:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines))));
        }
        // InvalidDataException: a link inside the folder, which is not followed (PR #200 re-check). Such a folder
        // cannot be shown to be anything, so it is kept, and the other folders go on.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or InvalidOperationException or InvalidDataException)
        {
            return UnreadablePrefix + Guid.NewGuid().ToString("N");
        }
    }
}

/// <summary>
/// What <see cref="ModInstallTransactions.RemoveAsBackedUp"/> did. Removed: the target is gone, and what was there was
/// what the backup holds; <see cref="LeftAt"/> is then a copy of it that could not be deleted, under a skipped name.
/// Not removed: what was there is not what the backup holds (<see cref="NotAsBackedUp"/>); it is at the target again,
/// or, when it could not be moved back, at <see cref="LeftAt"/>.
/// </summary>
public sealed record TargetRemoval(bool Removed, string? LeftAt, bool NotAsBackedUp = false)
{
    internal static TargetRemoval Done(string? leftAt) => new(true, leftAt);

    internal static TargetRemoval Differs(string? leftAt) => new(false, leftAt, NotAsBackedUp: true);

    /// <summary>
    /// Not as backed up and not at the target either: the target is empty, what was there is at <see cref="LeftAt"/>.
    /// Either way a caller keeps the backup and marks the target for review; this only says where the folder is and
    /// that nothing is at the target (PR #200 tenth and eleventh reviews).
    /// </summary>
    public bool LeftAside => NotAsBackedUp && LeftAt is not null;
}
