using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;

namespace ModFolderCopier.WinUI;

/// <summary>
/// A combination preset's restore as the preview showed it (OV-25): the preset frozen into a request, the preview, and
/// what each external folder was when the preview was made, so a take-over or the restore itself can tell when a
/// folder changed after the user saw it.
/// </summary>
internal sealed record CombinationRestorePlan(
    string ProfileId, string ProfileName, WorkspaceRepository Repository, CombinationRestoreRequest Request, CombinationRestorePreview Preview,
    IReadOnlyDictionary<string, string> PreviewedExternal, string? Character = null, bool IsSaved = true);

/// <summary>Files and INI sections the preset's Mods share with what stays or with each other.</summary>
internal sealed record CombinationConflicts(IReadOnlyList<string> Files, IReadOnlyList<(string? Candidate, ModIniConflictSummary Summary)> Ini)
{
    public bool Any => Files.Count > 0 || Ini.Count > 0;
}

/// <summary>
/// What a restore did: whether it started changing folders and was committed, what it restored, and when it failed,
/// what it put back and what to tell the user (each line of the message).
/// </summary>
/// <param name="WrittenState">What the loader's file holds after its values were written; null when none were.</param>
internal sealed record CombinationRestoreOutcome(bool Started, bool Committed, int Mods, int Values, string? StateBackup, string RecordsNote,
    IReadOnlyList<string> Errors, LoaderStateWritten? WrittenState = null);

/// <summary>
/// Restoring a combination preset, out of the Mod workspace page so the overlay can run the same flow (OV-25): the
/// preview, the take-over of external folders, the conflict check, then the run (checked again after every question,
/// backed up, deployed, verified, its values restored, committed or put back). It asks nothing: the caller shows the
/// preview, the questions and the result, and holds the loader folder (OV-13) from the preview to the end.
/// </summary>
internal sealed class CombinationRestoreService(AppServices services)
{
    private readonly AppServices _services = services;

    private string T(string key, params object?[] values) => _services.Language.T(key, values);

    /// <summary>
    /// The preview of restoring <paramref name="profile"/> into <paramref name="repository"/>'s loader folder. Nothing is
    /// written but the copy records' own bookkeeping; problems the preview met are logged. <paramref name="mode"/> restores
    /// the Mods and values, only the Mods (OV-28) or only the values of the preset's deployed Mods (OV-27).
    /// </summary>
    public async Task<CombinationRestorePlan> PrepareAsync(ModConfigurationProfile profile, WorkspaceRepository repository, string userIni,
        CombinationRestoreMode mode = CombinationRestoreMode.Full)
    {
        // Freeze the selected preset: asynchronous dialogs must not read a mutable profile.
        var request = new CombinationRestoreRequest(repository.SourcePath, repository.TargetPath,
            profile.ModRelativePaths.ToArray(), repository.UseDirectoryLinks, profile.IncludesPersistentState,
            profile.PersistentStates.Select(state => new CombinationPresetState(state.ModRelativePath, state.Values.ToArray())).ToArray(), userIni,
            _services.Install.OwnsCopy(repository), mode);
        CombinationRestorePreview preview = await Task.Run(() => CombinationRestorePreviewService.Prepare(request));
        // What the external folders were when the preview was made: a take-over is for those folders only.
        IReadOnlyDictionary<string, string> previewedExternal = await Task.Run(() => (IReadOnlyDictionary<string, string>)
            (preview.Deployment?.Unowned ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(path => path, ModInstallTransactions.StateOf, StringComparer.OrdinalIgnoreCase));
        _services.Install.SaveCopyRecordsIfChanged();
        foreach (var issue in preview.Issues.Where(issue => issue.Error is not null))
            AppLog.LogApplicationIssue("Combination preview: " + issue.Code, issue.Error!);
        return new(profile.Id, profile.Name, repository, request, preview, previewedExternal, profile.Character);
    }

    /// <summary>
    /// Records the preview's external folders as the manager's copies, after the user recognised them as old copies.
    /// The take-over checks every folder against the preview first: one gone, replaced or changed meanwhile stops it
    /// before any record changes (PR #200 re-checks). The caller prepares the preview again.
    /// </summary>
    public CopyTakeOverResult TakeOver(CombinationRestorePlan plan)
    {
        WorkspaceRepository repository = plan.Repository;
        IReadOnlyList<string> unowned = plan.Preview.Deployment!.Unowned;
        IReadOnlyDictionary<string, string> previewedExternal = plan.PreviewedExternal;
        // A folder is taken over for the preset's Mod of its name, even when other repository Mods share that name
        // (external review P2-22); the others still need a name only one Mod has.
        IReadOnlyDictionary<string, string> presetSources = plan.Preview.Deployment!.DesiredSources
            .GroupBy(source => ModDeploymentLayout.DeployedPath(repository.TargetPath, source), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);
        return _services.Install.AdoptCopies(repository, unowned, previewedExternal, presetSources);
    }

    /// <summary>
    /// What the Mods the restore installs share with what stays in the loader folder, and among themselves, which
    /// neither check against the folder can see (external review P2-13).
    /// </summary>
    public async Task<CombinationConflicts> FindConflictsAsync(CombinationRestorePlan plan)
    {
        WorkspaceRepository repository = plan.Repository;
        ModCombinationDeploymentPlan deployment = plan.Preview.Deployment!;
        string[] deploymentTargets = deployment.RemoveTargets
            .Concat(deployment.InstallSources.Select(item => ModDeploymentLayout.DeployedPath(repository.TargetPath, item))).ToArray();
        List<string> conflicts = await Task.Run(() => deployment.InstallSources.SelectMany(source => _services.Install.DetectModFileConflicts(
            source, repository.TargetPath, deploymentTargets))
            .Concat(_services.Install.DetectModFileConflictsAmong(deployment.InstallSources))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToList());
        List<(string? Candidate, ModIniConflictSummary Summary)> iniConflicts = await Task.Run(() => deployment.InstallSources
            .SelectMany(source => _services.Install.DetectModIniConflictsSafely(source, repository.TargetPath, deploymentTargets)
                .Select(summary => ((string?)Path.GetFileName(source), summary)))
            .Concat(_services.Install.DetectModIniConflictsAmongSafely(deployment.InstallSources)
                .Select(item => ((string?)item.Candidate, item.Summary)))
            .ToList());
        return new(conflicts, iniConflicts);
    }

    /// <summary>
    /// Runs the restore the user agreed to. No question is a lock, so the preview is made again first and the restore
    /// stops when it changed. Then: one backup for every folder it changes, each removed only as backed up, the Mods
    /// deployed, the result compared with the preset, the values written, and the backup committed. A failure puts
    /// back the values and the folders it changed, and the copy records with them; a folder not as backed up keeps
    /// its backup and is marked for review. Nothing is shown: the outcome holds the message.
    /// </summary>
    public async Task<CombinationRestoreOutcome> RunAsync(CombinationRestorePlan plan, IProgress<ProgressInfo>? progress = null)
    {
        WorkspaceRepository repository = plan.Repository;
        CombinationRestoreRequest request = plan.Request;
        CombinationRestorePreview preview = plan.Preview;
        string userIni = request.UserIniPath;
        string? transaction = null, stateBackup = null;
        ModPersistentRuntimeRestorePlan? runtimePlan = null;
        bool started = false, committed = false;
        // The folders this restore began to change: a failure puts back only these (PR #200 re-check).
        var touched = new List<string>();
        // What the restore made of each touched folder so far (see ModToggleService.DeployAsync): a rollback removes only that.
        var left = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Folders to remove that were not as backed up (TargetRemoval.NotAsBackedUp), moved back or not: no record from
        // before describes them. setAside: one of them could not be moved back and its target is empty.
        var notAsBackedUp = new List<string>();
        bool setAside = false;
        string[] affected = [];
        // The copy records go back with the folders when the restore is rolled back.
        List<CopyDeploymentRecord> copyRecords = _services.Install.CopyRecordsSnapshot();
        HashSet<string> recordsBefore = _services.Install.CopyRecordsFingerprint();
        try
        {
            // No confirmation dialog is a lock. Revalidate AFTER all confirmations.
            CombinationRestorePreview fresh = await Task.Run(() => CombinationRestorePreviewService.Prepare(request));
            if (!CombinationRestorePreviewService.IsStillApproved(preview, fresh))
                throw new IOException(T("CombinationPresets.DeploymentOrParametersChangedDuringConfirmation"));
            ModCombinationDeploymentPlan deployment = fresh.Deployment!;
            // The window has asked by now, and the other loader has made way; the overlay cannot ask and stops here.
            if (deployment.InstallSources.Count > 0 && await _services.Eff.BlockedByOtherLoaderAsync(repository) is { } blocked) throw new IOException(blocked);
            runtimePlan = fresh.Runtime;
            affected = deployment.RemoveTargets.Concat(deployment.InstallSources.Select(source =>
                ModDeploymentLayout.DeployedPath(repository.TargetPath, source))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (affected.Length > 0)
                transaction = await _services.Install.CreateInstallTransactionAsync(T("CombinationPresets.RestoreCombination", plan.ProfileName), repository, affected);
            started = true;
            CopyDeploymentLedger ledger = _services.Install.CopyLedger(repository);
            foreach (string target in deployment.RemoveTargets)
            {
                // Only what the backup holds is removed: a folder changed since the backup is left in place and the
                // restore stops before it, so it is put back as the rest (PR #200 ninth review).
                TargetRemoval removal = await Task.Run(() =>
                {
                    _services.Install.KeepCopiedSettings(repository, target);
                    return ModInstallTransactions.RemoveAsBackedUp(transaction!, target);
                });
                if (!removal.Removed)
                {
                    // Not as backed up, whether moved back or not: the rollback leaves the target alone (nothing is put
                    // over whatever is there now), the backup is kept, and the target is marked for review, so its old
                    // record never passes to what is there (PR #200 tenth and eleventh reviews).
                    notAsBackedUp.Add(target);
                    setAside |= removal.LeftAside;
                    throw new IOException(T("CombinationPresets.FolderChangedAfterBackup", target, removal.LeftAt ?? target));
                }
                touched.Add(target);
                left[target] = ModInstallTransactions.AbsentState;
                ledger.Forget(target);
                if (removal.LeftAt is { } leftover) AppLog.LogApplicationIssue("Combination restore", new IOException("Could not delete " + leftover));
            }
            foreach (string source in deployment.InstallSources)
            {
                string deployed = ModDeploymentLayout.DeployedPath(repository.TargetPath, source);
                await _services.ModToggle.DeployAsync(source, deployed, repository,
                    new Progress<ProgressInfo>(info => progress?.Report(new ProgressInfo(info.Percent, T("CombinationPresets.RestoringCombination") + Path.GetFileName(source)))),
                    placed: state =>
                    {
                        if (!touched.Contains(deployed, StringComparer.OrdinalIgnoreCase)) touched.Add(deployed);
                        left[deployed] = state;
                    });
            }
            _services.Configuration.SaveShell();
            var actual = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(repository.SourcePath, repository.TargetPath, _services.Install.OwnsCopy(repository)));
            if (!actual.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(deployment.DesiredSources.Select(source => Path.GetRelativePath(request.SourceRoot, source))))
                throw new IOException(T("CombinationPresets.DeploymentDoesNotMatchThePreset"));
            if (runtimePlan is not null)
            {
                if (!repository.UseDirectoryLinks)
                    await Task.Run(() => ModPersistentPresetEngine.PlanCombinationRuntimeRestore(runtimePlan.Sources.Select(source => source with
                    {
                        ModDirectory = Path.Combine(repository.TargetPath, source.DeployedRelativePath)
                    }).ToArray(), userIni));
                // EFF's values are in the copies themselves, and some of those were only just put there.
                if (repository.IsEff) runtimePlan = await Task.Run(() => ModPersistentPresetEngine.PlanCombinationRuntimeRestore(runtimePlan.Sources, userIni));
                stateBackup = await Task.Run(() => ModPersistentPresetEngine.ApplyRuntimeRestore(runtimePlan));
            }
            if (transaction is not null) await _services.Install.CommitInstallTransactionAsync(transaction, left);
            committed = true;
            // The copy records just made must reach the disk: with the old ones there, a restart would take the new
            // copy for the Mod the old record names. Otherwise the folders are marked for review beside the settings,
            // and the result says so instead of a plain success (PR #200 re-check).
            ReviewMarksSaved recordsSaved = affected.Length > 0 && _services.Install.CopyRecordsChangedSince(recordsBefore)
                ? _services.Install.SaveRecordsOrMarkForReview(repository, affected)
                : ReviewMarksSaved.InSettings;
            // One made only for this change cannot be used again from the list of recent ones.
            if (plan.IsSaved) _services.ShortcutPanel.RecordCombinationUse(repository, plan.ProfileId, plan.ProfileName, plan.Character);
            await _services.ShortcutPanel.RefreshDeployedModsAsync();
            return new(true, true, actual.Count, runtimePlan?.Values.Count ?? 0, stateBackup, _services.Install.RecordsNotSavedNote(recordsSaved, affected), [],
                runtimePlan?.Written);
        }
        catch (Exception ex)
        {
            AppLog.LogApplicationIssue("Combination restore", ex);
            var errors = new List<string> { ex.Message };
            if (started && !committed)
            {
                if (stateBackup is not null && runtimePlan is not null)
                {
                    try { await Task.Run(() => ModPersistentPresetEngine.RollbackRuntimeRestore(runtimePlan, stateBackup)); }
                    catch (Exception rollback) { errors.Add(T("CombinationPresets.StateRollbackFailedInspectBackup") + rollback.Message); }
                }
                bool rolledBack = transaction is null;
                if (transaction is not null && touched.Count == 0)
                {
                    // Stopped before any folder was changed: nothing to put back. The backup goes, unless a folder was
                    // left set aside: then only the backup holds what was there before.
                    if (notAsBackedUp.Count == 0) _services.Install.DiscardInstallTransaction(transaction);
                    rolledBack = true;
                }
                else if (transaction is not null)
                {
                    try { rolledBack = await _services.Install.RollbackInstallTransactionAsync(transaction, clearLastTransaction: true, afterFailure: true, onlyTargets: touched, expectedStates: left); }
                    catch (Exception rollback) { errors.Add(T("CombinationPresets.DeploymentRollbackFailedInspectBackup") + rollback.Message); }
                }
                // The records from before describe the folders only when every one was put back. Otherwise a folder
                // left in its restored state would be taken for the Mod an old record names (core review of e4b8fa2):
                // the touched folders get no record and count as external until the user takes them over.
                if (rolledBack && notAsBackedUp.Count == 0)
                {
                    _services.Install.RestoreCopyRecords(copyRecords);
                }
                else
                {
                    // A rollback that fails puts back what it had switched, to where the failed restore left it (the
                    // folders it names could not even be put back there): none of the folders the restore touched is
                    // then known to be as before it, so all of them are marked, and only they. A folder the restore
                    // never touched is as before it and keeps its record (PR #200 re-checks).
                    // A folder that was not as backed up is not what its record from before describes, whether it is
                    // back at the target or set aside with the target empty: it is marked too, and the backup is kept
                    // (PR #200 tenth and eleventh reviews).
                    IReadOnlyList<string> unverified = [.. rolledBack ? [] : touched, .. notAsBackedUp];
                    if (notAsBackedUp.Count > 0)
                        errors.Add(T(setAside ? "InstallTransactions.BackupKeptForFolderSetAside" : "InstallTransactions.FolderNotAsBackedUpMarkedForReview"));
                    ReviewMarksSaved saved = _services.Install.RestoreCopyRecordsExcept(copyRecords, repository, unverified);
                    if (unverified.Count > 0)
                    {
                        errors.Add(T("CombinationPresets.FoldersNeedReviewAfterRollback", string.Join("\n", unverified)));
                        if (saved == ReviewMarksSaved.InJournal)
                            errors.Add(T("CombinationPresets.ReviewMarksKeptAside", CopyReviewJournal.FileName));
                        else if (saved == ReviewMarksSaved.NotSaved)
                            errors.Add(T("CombinationPresets.ReviewMarksNotSaved"));
                    }
                }
            }
            return new(started, committed, 0, 0, stateBackup, string.Empty, errors);
        }
    }
}
