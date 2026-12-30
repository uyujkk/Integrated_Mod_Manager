using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Infrastructure;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The Mod install pipeline (stage J finish, step 4, moved unchanged from the window): install transactions with their
/// backups, commit and rollback; file and INI conflict checks before an install; broken link cleanup; archives
/// (InstallService.Archives.cs); and the copy ownership records of issue #107 (InstallService.CopyOwnership.cs).
/// The rules themselves are in Core (ModInstallTransactions, ModFileConflictDetector, ModIniConflictDetector,
/// ArchiveImportLayout, CopyDeploymentLedger); this service holds their state, localizes their errors and asks the user.
/// </summary>
internal sealed partial class InstallService(AppServices services)
{
    private const int ConflictLinesPerGroup = 8;

    private Action<string, Exception> _log = (_, _) => { };
    private Action _saveShellConfig = () => { };
    private Func<double> _backupLimitGb = () => 0;
    private Action<int, string> _extractionProgress = (_, _) => { };
    private Action<string> _showStatus = _ => { };

    /// <summary>
    /// Called once by the window: the error log, saving beta-shell.json, the backup storage limit, extraction progress
    /// (already on the UI thread's queue) and the workspace status line.
    /// </summary>
    public void Attach(
        Action<string, Exception> log,
        Action saveShellConfig,
        Func<double> backupLimitGb,
        Action<int, string> extractionProgress,
        Action<string> showStatus)
    {
        _log = log;
        _saveShellConfig = saveShellConfig;
        _backupLimitGb = backupLimitGb;
        _extractionProgress = extractionProgress;
        _showStatus = showStatus;
    }

    private string T(string key, params object?[] values) => services.Language.T(key, values);

    /// <summary>The most recent install transaction the Updates page can undo; saved in beta-shell.json.</summary>
    public string? LastTransactionPath { get; set; }

    public bool CanUndoLastTransaction => !string.IsNullOrWhiteSpace(LastTransactionPath) && Directory.Exists(LastTransactionPath);

    /// <summary>The Updates page's undo button and its line (the workspace's preset card used to set them).</summary>
    public void ShowUndoState()
    {
        bool canUndo = CanUndoLastTransaction;
        services.Updates.SetRollback(canUndo, canUndo
            ? T("ConfigurationProfiles.UndoCoversModDeploymentCombinationParameters")
            : T("ConfigurationProfiles.ThereIsNoModOperationTo"));
    }

    /// <summary>
    /// Lists links in the loader folder whose source is gone (deleted, renamed or moved
    /// outside the manager) and offers to remove just those links. Returns false only
    /// when the user cancels the operation.
    /// </summary>
    public async Task<bool> OfferBrokenLinkCleanupAsync(string loaderRoot)
    {
        IReadOnlyList<BrokenDirectoryLink> broken;
        try
        {
            broken = await Task.Run(() => DirectoryLinkDeployment.FindBrokenLinks(loaderRoot));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log("Find broken deployment links", ex);
            return true;
        }

        if (broken.Count == 0)
        {
            return true;
        }

        string list = string.Join("\n", broken.Take(20).Select(link =>
            $"{Path.GetFileName(link.LinkPath)}  →  {link.Target ?? T("InstallTransactions.TargetUnreadable")}"));
        if (broken.Count > 20)
        {
            list += T("InstallTransactions.AndMore", broken.Count - 20);
        }

        ContentDialogResult result = await BrokenLinksDialog.ShowAsync(services, broken.Count, list);
        if (result == ContentDialogResult.None)
        {
            return false;
        }

        if (result == ContentDialogResult.Secondary)
        {
            return true;
        }

        var failures = new List<string>();
        int removed = 0;
        foreach (BrokenDirectoryLink link in broken)
        {
            try
            {
                // Re-checked: a source restored meanwhile keeps its link.
                if (DirectoryLinkDeployment.RemoveBrokenLink(link.LinkPath))
                {
                    removed++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failures.Add($"{Path.GetFileName(link.LinkPath)}: {ex.Message}");
                _log("Remove broken deployment link", ex);
            }
        }

        _showStatus(T("InstallTransactions.RemovedBrokenLinkS", removed));
        if (failures.Count > 0)
        {
            await services.Dialogs.MessageAsync(
                T("InstallTransactions.SomeLinksWereKept"),
                T("InstallTransactions.TheseBrokenLinksCouldNotBe") + string.Join("\n", failures));
        }

        return true;
    }

    public List<string> DetectModFileConflicts(string sourcePath, string targetRoot, string targetPathToIgnore)
    {
        return DetectModFileConflicts(sourcePath, targetRoot, [targetPathToIgnore]);
    }

    public List<string> DetectModFileConflicts(
        string sourcePath,
        string targetRoot,
        IEnumerable<string> targetPathsToIgnore)
    {
        // Every EFF Mod has files of the same names, each for itself; what they replace is compared by name (their INIs).
        if (EffStateEngine.IsEffMod(sourcePath)) return [];
        return WithLocalizedInstallErrors(() => ModFileConflictDetector.Detect(sourcePath, targetRoot, targetPathsToIgnore));
    }

    /// <summary>The file conflicts between Mods one change installs together (external review P2-13).</summary>
    public List<string> DetectModFileConflictsAmong(IReadOnlyList<string> sourcePaths)
        => WithLocalizedInstallErrors(() => ModFileConflictDetector.DetectAmong([.. sourcePaths.Where(path => !EffStateEngine.IsEffMod(path))]));

    // INI comparison is advisory: a failure is logged and never blocks deployment.
    public IReadOnlyList<(string Candidate, ModIniConflictSummary Summary)> DetectModIniConflictsAmongSafely(IReadOnlyList<string> sourcePaths)
    {
        try
        {
            return ModIniConflictDetector.FindConflictsAmong(sourcePaths);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log("INI conflict detection", ex);
            return [];
        }
    }

    public async Task<bool> ConfirmInstallConflictsAsync(
        IReadOnlyList<string> fileConflicts,
        IReadOnlyList<(string? Candidate, ModIniConflictSummary Summary)> iniConflicts)
    {
        string text = BuildInstallConflictText(fileConflicts, iniConflicts);
        return await InstallConflictsDialog.ConfirmAsync(services, text);
    }

    // INI comparison is advisory: a failure is logged and never blocks deployment.
    public IReadOnlyList<ModIniConflictSummary> DetectModIniConflictsSafely(
        string candidateDirectory,
        string targetRoot,
        IEnumerable<string> ignoredTargets)
    {
        try
        {
            return ModIniConflictDetector.FindConflictsInTarget(candidateDirectory, targetRoot, ignoredTargets);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _log("INI conflict detection", ex);
            return [];
        }
    }

    private string BuildInstallConflictText(
        IReadOnlyList<string> fileConflicts,
        IReadOnlyList<(string? Candidate, ModIniConflictSummary Summary)> iniConflicts)
    {
        var sections = new List<string>();
        foreach ((string title, IReadOnlyList<string> lines) in ConflictSections(fileConflicts, iniConflicts))
        {
            string body = string.Join(Environment.NewLine, lines.Take(ConflictLinesPerGroup).Select(line => "• " + line));
            if (lines.Count > ConflictLinesPerGroup)
            {
                int more = lines.Count - ConflictLinesPerGroup;
                body += Environment.NewLine + T("IniConflicts.AndMore", more);
            }

            sections.Add(title + Environment.NewLine + body);
        }

        return T("IniConflicts.ThePreInstallCheckFoundThese")
            + Environment.NewLine + Environment.NewLine
            + string.Join(Environment.NewLine + Environment.NewLine, sections);
    }

    /// <summary>
    /// The pre-install check's findings by kind, each with its heading: shared game resources, shared shortcut keys,
    /// shared file paths. Empty kinds are left out. The install dialog and the overlay (OV-14) show the same lines.
    /// </summary>
    public IReadOnlyList<(string Title, IReadOnlyList<string> Lines)> ConflictSections(
        IReadOnlyList<string> fileConflicts,
        IReadOnlyList<(string? Candidate, ModIniConflictSummary Summary)> iniConflicts)
    {
        var sections = new List<(string, IReadOnlyList<string>)>();
        Add(T("IniConflicts.OverrideTheSameGameResourcesWhen"),
            iniConflicts.Where(item => item.Summary.Kind == ModIniConflictKind.ResourceHash).Select(item => DescribeIniConflict(item.Candidate, item.Summary)).ToList());
        Add(T("IniConflicts.UseTheSameShortcutOnePress"),
            iniConflicts.Where(item => item.Summary.Kind == ModIniConflictKind.Shortcut).Select(item => DescribeIniConflict(item.Candidate, item.Summary)).ToList());
        Add(T("IniConflicts.ContainMatchingRelativeFilePathsMay"), fileConflicts);
        return sections;

        void Add(string title, IReadOnlyList<string> lines)
        {
            if (lines.Count > 0) sections.Add((title, lines));
        }
    }

    private string DescribeIniConflict(string? candidate, ModIniConflictSummary summary)
    {
        string pair = candidate is null ? summary.InstalledModName : $"{candidate} ↔ {summary.InstalledModName}";
        return summary.Kind == ModIniConflictKind.ResourceHash
            ? T(summary.Example.Contains('#') ? "Eff.SharedTargets" : "IniConflicts.SharedHashEsEG", pair, summary.Count, summary.InstalledSection, summary.Example)
            : T("IniConflicts.Text", pair, summary.Example, summary.CandidateSection, summary.InstalledSection);
    }

    public async Task<string> CreateInstallTransactionAsync(string description, WorkspaceRepository repository, IEnumerable<string> affectedTargets)
    {
        List<string> targets = affectedTargets.ToList();
        string transactionPath = await Task.Run(() => WithLocalizedInstallErrors(() => ModInstallTransactions.Create(
            services.Deployment.InstallBackupPath, description, repository.Id, repository.TargetPath, repository.SourcePath, targets, _log)));
        // Undoing the backup puts these records back with the folders (review finding 06). Without the file the undo
        // drops them instead, so writing it may fail without stopping the install.
        try { TransactionCopyRecords.Save(transactionPath, CopyRecordsSnapshot(), targets); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log("Save copy records with the backup", ex); }
        // Not pruned here: the change has not started, and when it stops or is cancelled this backup goes while the
        // older one the user could still undo would already be gone. Pruning waits for the commit (external review P2-07).
        lock (_openTransactions) _openTransactions.Add(Path.GetFullPath(transactionPath));
        return transactionPath;
    }

    // Backups of changes still running: pruning keeps them, whichever change commits first (external review P2-07).
    private readonly HashSet<string> _openTransactions = new(StringComparer.OrdinalIgnoreCase);

    private void CloseTransaction(string transactionPath)
    {
        lock (_openTransactions) _openTransactions.Remove(Path.GetFullPath(transactionPath));
    }

    public void CopyDirectoryTree(string sourcePath, string targetPath)
        => SafeDirectoryTree.Copy(sourcePath, targetPath);

    public (List<string> Directories, List<string> Files) InspectDirectoryTreeSafely(string rootPath)
        => SafeDirectoryTree.Inspect(rootPath);

    public string GetSafePathInsideDirectory(string rootPath, string relativePath)
    {
        return PathSafety.ResolveInsideDirectory(rootPath, relativePath);
    }

    public void DeleteDirectoryTreeSafely(string path)
        => SafeDirectoryTree.Delete(path);

    /// <param name="left">What the change made of each folder it touched (see ModInstallTransactions.RecordCommitted).</param>
    public async Task CommitInstallTransactionAsync(string transactionPath, IReadOnlyDictionary<string, string>? left = null)
    {
        // What the change left, so an undo later can tell a folder put there since (PR #200 re-check). Without this
        // note an undo keeps every folder there, so a failure here is only logged. It reads the folders' contents,
        // so off the window's thread.
        try { await Task.Run(() => ModInstallTransactions.RecordCommitted(transactionPath, ModInstallTransactions.ReadManifest(transactionPath), left)); }
        catch (Exception ex) { _log("Note the finished change in its backup", ex); }
        LastTransactionPath = transactionPath;
        CloseTransaction(transactionPath);
        // The settings name the backup to undo after a restart. Until they name this one, the one they still name stays:
        // no pruning when the save fails (#203 review). The next commit that saves prunes as usual.
        try
        {
            services.Configuration.SaveShell(throwOnError: true);
        }
        catch (Exception ex)
        {
            _log("Save the change to undo", ex);
            services.Workspace.Status = T("Configuration.FailedToSaveRepositoryConfig");
            return;
        }
        // Now that this change is the one to undo, older backups may go to keep under the limit (external review P2-07).
        await Task.Run(() => PruneInstallTransactionsByStorageLimit(transactionPath));
    }

    /// <summary>
    /// Puts back what the backup recorded. A backup from an earlier version that would replace folders there now is
    /// undone only after the user agrees, and those folders are kept under a name the loader skips (PR #193 re-check).
    /// Returns false when the user declined. An undo the user asks for (not <paramref name="afterFailure"/>) also keeps,
    /// after the user agrees, a folder that is not what the change left (PR #200 re-check); a rollback right after a
    /// failed change puts back what that change itself did.
    /// </summary>
    /// <summary>
    /// Removes the backup of a change that stopped before it wrote anything: there is nothing to put back, and putting
    /// back what the backup holds would replace what the user has there now (PR #200 re-check).
    /// </summary>
    public void DiscardInstallTransaction(string transactionPath)
    {
        CloseTransaction(transactionPath);
        try
        {
            if (PathSafety.IsDirectChild(Path.GetFullPath(transactionPath), services.Deployment.InstallBackupPath))
                SafeDirectoryTree.Delete(transactionPath);
        }
        catch (Exception ex) { _log("Discard an unused install backup", ex); }
    }

    /// <param name="expectedStates">
    /// For a rollback right after a failed change: what that change made of each folder in
    /// <paramref name="onlyTargets"/> (<see cref="ModInstallTransactions.AbsentState"/> where it removed the old one, the
    /// state of the new copy or link where it placed one). Anything else there is kept, not removed.
    /// </param>
    public async Task<bool> RollbackInstallTransactionAsync(string transactionPath, bool clearLastTransaction, bool afterFailure = false,
        IReadOnlyCollection<string>? onlyTargets = null, IReadOnlyDictionary<string, string>? expectedStates = null)
    {
        // Review marks kept aside before this moment are settled by this undo once its records are saved (P2-03).
        DateTimeOffset undoStarted = DateTimeOffset.UtcNow;
        ModInstallTransaction transaction = await Task.Run(() => WithLocalizedInstallErrors(() => ModInstallTransactions.ReadManifest(transactionPath)));
        WorkspaceRepository repository = services.Repositories.Items.FirstOrDefault(item => item.Id == transaction.RepositoryId)
            ?? throw new InvalidOperationException(T("InstallTransactions.TheRepositoryForThisBackupNo"));
        // A rollback right after a failed change ends that change: its backup no longer needs keeping for it (P2-07).
        if (afterFailure) CloseTransaction(transactionPath);

        // A backup copy from an earlier version did not note what it held, so it cannot be checked for lost files
        // before it replaces a folder: an undo the user asks for says so first (external review P2-08).
        IReadOnlyList<string> unverified = afterFailure ? [] : ModInstallTransactions.UnverifiedBackupCopies(transaction);
        if (unverified.Count > 0 && !await services.Dialogs.ConfirmAsync(
                T("InstallTransactions.UnverifiedBackupTitle"),
                T("InstallTransactions.UnverifiedBackupBody", string.Join(Environment.NewLine, unverified)),
                T("InstallTransactions.UndoAnyway")))
        {
            return false;
        }

        IReadOnlyList<string> replaced = await Task.Run(() => WithLocalizedInstallErrors(() =>
            ModInstallTransactions.FoldersAnEarlierBackupWouldReplace(transactionPath, transaction, repository.TargetPath, repository.SourcePath)));
        if (replaced.Count > 0 && !await services.Dialogs.ConfirmAsync(
                T("InstallTransactions.UndoAnEarlierBackup"),
                T("InstallTransactions.EarlierBackupWouldReplaceFolders", string.Join(Environment.NewLine, replaced)),
                T("InstallTransactions.UndoAndKeepFolders")))
        {
            return false;
        }

        IReadOnlyList<string> changed = afterFailure || replaced.Count > 0
            ? []
            : await Task.Run(() => ModInstallTransactions.FoldersChangedSinceCommit(transactionPath, transaction));
        if (changed.Count > 0 && !await services.Dialogs.ConfirmAsync(
                T("InstallTransactions.FoldersChangedSinceInstall"),
                T("InstallTransactions.UndoKeepsChangedFolders", string.Join(Environment.NewLine, changed)),
                T("InstallTransactions.UndoAndKeepFolders")))
        {
            return false;
        }

        // An undo the user asks for takes copies away like a removal does; what they changed in them is kept first.
        if (!afterFailure)
            await Task.Run(() => { foreach (ModInstallBackupEntry entry in transaction.Entries) KeepCopiedSettings(repository, entry.TargetPath); });
        IReadOnlyList<string> kept;
        try
        {
            kept = await Task.Run(() => WithLocalizedInstallErrors(() =>
                ModInstallTransactions.Rollback(transactionPath, transaction, repository.TargetPath, repository.SourcePath, _log,
                    keepReplacedFolders: replaced.Count > 0, keepFolders: changed, onlyTargets: onlyTargets,
                    keepUnlessAsCommitted: !afterFailure && replaced.Count == 0, expectedStates: afterFailure ? expectedStates : null)));
        }
        catch (Exception ex) when (ModInstallTransactions.UnrestoredTargets(ex) is { Count: > 0 } unrestored)
        {
            // Left in neither state: no record describes these folders now, so they are marked for review (saved like
            // any review mark) and the backup stays for another try (PR #200 re-check). A refused undo, or one that put
            // every folder back, changed nothing and keeps the records as they are.
            CopyDeploymentLedger ledger = CopyLedger(repository);
            foreach (string folder in unrestored) ledger.MarkForReview(folder);
            ReviewMarksSaved saved = SaveRecordsOrMarkForReview(repository, [.. unrestored]);
            string note = T("InstallTransactions.UndoIncompleteFoldersNeedReview", string.Join(Environment.NewLine, unrestored))
                + saved switch
                {
                    ReviewMarksSaved.InJournal => Environment.NewLine + T("CombinationPresets.ReviewMarksKeptAside", CopyReviewJournal.FileName),
                    ReviewMarksSaved.NotSaved => Environment.NewLine + T("CombinationPresets.ReviewMarksNotSaved"),
                    _ => string.Empty
                };
            throw new IOException(ex.Message + Environment.NewLine + note, ex);
        }
        // The folders are as they were before the install, and so are their copy records (review finding 06). The
        // records must reach the disk: otherwise the old ones would name the wrong Mod after a restart, so the folders
        // are then marked for review beside the settings, and the user is told (PR #200 re-check).
        string[] restoredFolders = transaction.Entries.Select(entry => entry.TargetPath)
            .Where(target => onlyTargets is null || onlyTargets.Contains(target, StringComparer.OrdinalIgnoreCase)).ToArray();
        bool recordsChanged;
        lock (_copyDeployments)
        {
            recordsChanged = TransactionCopyRecords.ApplyAfterUndo(_copyDeployments, transactionPath, restoredFolders);
        }
        ReviewMarksSaved recordsSaved = recordsChanged ? SaveRecordsOrMarkForReview(repository, restoredFolders) : ReviewMarksSaved.InSettings;
        // The records put back keep their old times: a mark an earlier failed save kept aside for these folders would
        // win over them at the next start. Once they are saved, this undo settles those marks (external review P2-03).
        if (recordsChanged && recordsSaved == ReviewMarksSaved.InSettings) SettleReviewMarksAfterUndo(restoredFolders, undoStarted);

        if (clearLastTransaction && string.Equals(LastTransactionPath, transactionPath, StringComparison.OrdinalIgnoreCase))
        {
            LastTransactionPath = null;
            _saveShellConfig();
        }

        if (kept.Count > 0)
        {
            await services.Dialogs.MessageAsync(T(replaced.Count > 0 ? "InstallTransactions.UndoAnEarlierBackup" : "InstallTransactions.FoldersChangedSinceInstall"),
                T("InstallTransactions.ReplacedFoldersWereKept", string.Join(Environment.NewLine, kept)));
        }
        if (recordsSaved != ReviewMarksSaved.InSettings)
        {
            string folders = string.Join(Environment.NewLine, restoredFolders);
            await services.Dialogs.MessageAsync(T("InstallTransactions.UndoRecordsNotSaved"),
                recordsSaved == ReviewMarksSaved.InJournal
                    ? T("InstallTransactions.UndoRecordsKeptAside", CopyReviewJournal.FileName, folders)
                    : T("InstallTransactions.UndoRecordsLost", folders));
        }
        return true;
    }

    // Only marks for the folders the undo put back, made before it began; a file that cannot be read is kept.
    private void SettleReviewMarksAfterUndo(IEnumerable<string> folders, DateTimeOffset undoStarted)
    {
        try { CopyReviewJournal.SettleAfterUndo(services.ShellConfig.CopyReviewJournalPath, folders, undoStarted); }
        catch (Exception ex)
        {
            _log("Settle pending review marks after an undo", ex);
            if (ex is InvalidDataException or System.Text.Json.JsonException)
            {
                UnreadableReviewJournal = services.ShellConfig.CopyReviewJournalPath;
                services.Workspace.Status = T("CopyReview.JournalUnreadable", UnreadableReviewJournal);
            }
        }
    }

    /// <summary>
    /// After a character rename: the backups of the repository name the character's new folder too, so an undo puts
    /// back links and copy records to it (external review P2-09). Backups that could not be rewritten are logged.
    /// </summary>
    public void RenameCharacterInBackups(WorkspaceRepository repository, CharacterRenamePlan plan)
    {
        try
        {
            IReadOnlyList<string> failed = InstallBackupRename.Apply(services.Deployment.InstallBackupPath, repository.Id, plan);
            if (failed.Count > 0)
                _log("Rename a character in install backups", new IOException(string.Join(Environment.NewLine, failed)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log("Rename a character in install backups", ex);
        }
    }

    public void PruneInstallTransactionsByStorageLimit(string? preservePath) => PruneInstallTransactions(preservePath, InstallBackupPruning.LimitBytes(_backupLimitGb()));

    /// <summary>Removes all of them but the last one, which the user can still undo, and those of changes still running.</summary>
    public void ClearInstallBackups() => PruneInstallTransactions(null, 0);

    private void PruneInstallTransactions(string? preservePath, long limitBytes)
    {
        try
        {
            if (!Directory.Exists(services.Deployment.InstallBackupPath))
            {
                return;
            }

            List<InstallBackupFolder> backups = new DirectoryInfo(services.Deployment.InstallBackupPath).EnumerateDirectories()
                .Select(directory => new InstallBackupFolder(directory.FullName, directory.CreationTimeUtc, GetDirectorySize(directory.FullName)))
                .ToList();
            string[] open;
            lock (_openTransactions) open = [.. _openTransactions];
            // The last change the user can undo, and the backups of changes still running, are never pruned (P2-07).
            InstallBackupPruning.PruneKeeping(backups, limitBytes, services.Deployment.InstallBackupPath,
                [preservePath, LastTransactionPath, .. open], path =>
            {
                try
                {
                    DeleteDirectoryTreeSafely(path);
                    return true;
                }
                catch (Exception ex)
                {
                    _log("Backup pruning", ex);
                    return false;
                }
            });
        }
        catch (Exception ex)
        {
            _log("Backup pruning inventory", ex);
        }
    }

    public long GetDirectorySize(string path)
    {
        try
        {
            return InspectDirectoryTreeSafely(path).Files.Sum(file => new FileInfo(file).Length);
        }
        catch (Exception ex)
        {
            _log("Directory size calculation", ex);
            return 0;
        }
    }

    private T WithLocalizedInstallErrors<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (LocalizeInstallError(ex) is Exception localized)
        {
            throw localized;
        }
    }

    /// <summary>Maps a tagged Core install failure to the user's language; null keeps the original.</summary>
    private Exception? LocalizeInstallError(Exception ex)
    {
        return ErrorTags.KindOf<InstallTransactionErrorKind>(ex) switch
        {
            InstallTransactionErrorKind.TargetOutsideTargetRoot => new InvalidOperationException(
                T("InstallTransactions.RefusedToBackUpAPath"), ex),
            InstallTransactionErrorKind.LinkOutsideRepository => new InvalidOperationException(T("InstallTransactions.RefusedToBackUpADirectory"), ex),
            InstallTransactionErrorKind.ManifestMissing => new FileNotFoundException(
                T("InstallTransactions.TheInstallBackupManifestWasNot"), (ex as FileNotFoundException)?.FileName, ex),
            InstallTransactionErrorKind.ManifestInvalid => new InvalidDataException(
                T("InstallTransactions.TheInstallBackupManifestIsInvalid"), ex),
            InstallTransactionErrorKind.RestoreTargetOutsideTargetRoot => new InvalidOperationException(
                T("InstallTransactions.TheBackupContainsAPathOutside"), ex),
            InstallTransactionErrorKind.TargetRootChanged => new InvalidOperationException(
                T("InstallTransactions.BackupTargetFolderChanged"), ex),
            InstallTransactionErrorKind.UnverifiedEarlierBackup => new InvalidOperationException(
                T("InstallTransactions.EarlierBackupNotUndone"), ex),
            InstallTransactionErrorKind.DuplicateTargets => new InvalidDataException(
                T("InstallTransactions.TheBackupManifestContainsDuplicateTargets"), ex),
            InstallTransactionErrorKind.TargetOccupiedByFile => new IOException(
                T("InstallTransactions.ABackupTargetIsOccupiedBy"), ex),
            InstallTransactionErrorKind.InvalidLinkTarget => new InvalidDataException(T("InstallTransactions.TheDirectoryJunctionTargetInThe"), ex),
            InstallTransactionErrorKind.BackupIncomplete => new DirectoryNotFoundException(
                T("InstallTransactions.TheInstallBackupIsIncomplete"), ex),
            InstallTransactionErrorKind.InvalidTargetPath => new InvalidDataException(
                T("InstallTransactions.TheBackupTargetPathIsInvalid"), ex),
            InstallTransactionErrorKind.StagingUnavailable => new IOException(
                T("InstallTransactions.UnableToCreateSafeRestoreStaging"), ex),
            InstallTransactionErrorKind.UnresolvedInstalledLink => new IOException(
                T("InstallTransactions.UnableToResolveAnInstalledDirectory"), ex),
            InstallTransactionErrorKind.RollbackIncomplete => new IOException(
                T("InstallTransactions.RollbackIncomplete", ErrorTags.DetailOf(ex) ?? string.Empty, ex.InnerException?.Message ?? string.Empty), ex),
            _ => null
        };
    }
}
