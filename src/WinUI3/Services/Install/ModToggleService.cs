using IntegratedModManager.Core.Deployment;

namespace ModFolderCopier.WinUI;

/// <summary>What a page shows while a Mod is enabled or disabled; null where nothing shows it (the overlay).</summary>
internal interface IModToggleView
{
    /// <summary>Locks or unlocks the page; every true is followed by exactly one false.</summary>
    void SetBusy(bool busy);

    /// <summary>The progress of the copy, link or removal.</summary>
    void ShowProgress(int percent, string message);
}

/// <summary>What a toggle did, for the page to refresh.</summary>
/// <param name="Ran">It changed or tried to change the loader folder: the lists are read again.</param>
/// <param name="Result">The change itself, when it got that far.</param>
/// <param name="BusyWith">Another change to the same loader folder was running, so this one did not start (OV-13).</param>
/// <param name="Message">What to tell the user: the status after a change, why it stopped, or why it did not start.</param>
/// <param name="Undone">The last change was undone (OV-19), which has no <paramref name="Result"/>.</param>
internal sealed record ModToggleOutcome(bool Ran, ModToggleResult? Result = null, DeploymentContext? BusyWith = null, string? Message = null, bool Undone = false)
{
    /// <summary>The change was made; <see cref="Message"/> says what it did. Otherwise it says why not.</summary>
    public bool Succeeded => Undone || Result is { Succeeded: true };
}

/// <summary>
/// What enabling or disabling one Mod would do, read without asking anything or writing anything (OV-14): what is at
/// the Mod's folder in the loader now, the character's deployed Mods it would replace (links, and with OV-16 the
/// manager's copies too) and those it leaves, and the files and INI sections it shares with Mods already enabled. The
/// change itself checks again that the folders are still as seen here.
/// </summary>
internal sealed record ModTogglePlan(
    string ModPath, string ModName, string TargetDir, string TargetPath, string RepositoryId, string RepositorySource,
    bool TargetExists, string SeenTarget, bool ExternalFolder, bool ForeignLink, string? ForeignLinkTo, bool ForeignLinkOutside,
    IReadOnlyList<string> SiblingLinks, IReadOnlyDictionary<string, string> SeenSiblings,
    IReadOnlyList<string> FileConflicts, IReadOnlyList<ModIniConflictSummary> IniConflicts, string? Problem,
    IReadOnlyList<string>? UnclearSiblings = null)
{
    /// <summary>
    /// Folders with the name of another Mod of the character that the manager did not put there (OV-16): a replace
    /// leaves them, and they may still change how the character looks.
    /// </summary>
    public IReadOnlyList<string> KeptSiblings => UnclearSiblings ?? [];

    /// <summary>Removing the deployed folder, or putting the Mod there.</summary>
    public ModToggleKind Kind => TargetExists ? ModToggleKind.Remove : ModToggleKind.Install;

    /// <summary>
    /// A folder the manager did not make, or a link to somewhere else, has the Mod's name: only the main window may
    /// remove it, after its own question. The overlay never takes it over by default.
    /// </summary>
    public bool NeedsMainWindow => ExternalFolder || ForeignLink;

    /// <summary>The Mod shares files or INI sections with Mods already enabled.</summary>
    public bool HasConflicts => FileConflicts.Count > 0 || IniConflicts.Count > 0;
}

/// <summary>A plan, or why there is none (no loader folder, another repository, overlapping folders).</summary>
internal sealed record ModToggleCheck(ModTogglePlan? Plan, string? Refused);

/// <summary>
/// Enables or disables one Mod of the selected repository (OV-12): moved from the workspace page so the main window,
/// the overlay and global shortcuts deploy through the same checks, backup and rollback. It needs no page: progress
/// goes to an optional <see cref="IModToggleView"/>, questions to the app's dialogs. The order of the change and what
/// a failure undoes are in Core (<see cref="ModToggleRun"/>); this service plans the change, asks the user, and gives
/// Core the steps that touch the app's records.
/// </summary>
internal sealed partial class ModToggleService(AppServices services)
{
    internal AppServices Services => services;

    private string T(string key, params object?[] values) => services.Language.T(key, values);

    private Task ShowMessageAsync(string content, string title) => services.Dialogs.MessageAsync(title, content);

    private Task<bool> ShowDangerConfirmAsync(string content, string title, string primaryText)
        => services.Dialogs.DangerConfirmAsync(title, content, primaryText);

    private void ShowAppNotification(string message) => services.Status.Notify(message);

    /// <summary>
    /// A Mod was enabled or disabled from somewhere other than the repository page (the overlay, a shortcut): the page
    /// reads its lists again. The argument is the Mod's folder.
    /// </summary>
    public event EventHandler<string>? DeployedElsewhere;

    /// <summary>Several Mods changed at once, by an outfit applied in the overlay (OV-30).</summary>
    public void NotifyDeployedElsewhere(string targetRoot) => DeployedElsewhere?.Invoke(this, targetRoot);

    /// <summary>
    /// Enables <paramref name="modPath"/> in <paramref name="targetRoot"/> when it is not deployed there, or disables it
    /// when it is. One change per loader folder at a time, from the window, the overlay or a shortcut alike: the
    /// folder is taken before the first await and freed when the change ends, also after an error, so a second
    /// request meanwhile (a repeated key, a double click, the other window) does nothing (external review P2-10, OV-13).
    /// The Mod, its character and the folder are fixed here; a result always belongs to them, never to what is
    /// selected when it arrives.
    /// </summary>
    public async Task<ModToggleOutcome> ToggleAsync(string modPath, string modName, string targetRoot, IModToggleView? view = null)
    {
        WorkspaceRepository? selected = services.Repositories.Selected;
        string? character = selected is null ? null : ModDeploymentLayout.CharacterFolder(selected.SourcePath, modPath) is { } folder ? Path.GetFileName(folder) : null;
        var context = new DeploymentContext("toggle", selected?.Id ?? string.Empty, targetRoot, modPath, character);
        if (services.DeploymentGate.TryEnter(context) is not { } lease) return new(false, BusyWith: services.DeploymentGate.Holder(targetRoot));
        using (lease)
        {
            return await ToggleOnceAsync(modPath, modName, targetRoot, view);
        }
    }

    private async Task<ModToggleOutcome> ToggleOnceAsync(string modPath, string modName, string targetRoot, IModToggleView? view)
    {
        if (Validate(modPath, targetRoot, out Refusal? refusal) is not var (repository, targetDir, targetPath))
        {
            await ShowMessageAsync(refusal!.Message, refusal.Title);
            return new(false);
        }

        if (!await services.Install.OfferBrokenLinkCleanupAsync(targetDir))
        {
            return new(false);
        }

        ModTogglePlan plan = await InspectAsync(repository, modPath, modName, targetDir, targetPath);
        // Issue #107: a copied folder with this Mod's name that the manager did not make is the user's; say so first.
        if (plan.ExternalFolder
            && !await ShowDangerConfirmAsync(T("LocalLibrary.RemoveExternalFolder", targetPath), T("LocalLibrary.ExternalFolder"), T("Dialogs.Remove")))
            return new(false);
        // Issue #154: a link with this Mod's name that points somewhere else is not ours; removing it only removes the
        // link, but say so first.
        if (plan.ForeignLink)
        {
            // A backup refuses a link out of the repository, so such a link is removed on its own, without one, and
            // the message says it cannot be undone (review finding 20). The folder it points to is never touched.
            string question = T("LocalLibrary.RemoveForeignLink", targetPath, plan.ForeignLinkTo ?? "?")
                + (plan.ForeignLinkOutside ? "\n" + T("LocalLibrary.ForeignLinkRemovedWithoutBackup") : string.Empty);
            if (!await ShowDangerConfirmAsync(question, T("LocalLibrary.ForeignLink"), T("Dialogs.Remove"))) return new(false);
            if (plan.ForeignLinkOutside)
            {
                await RemoveForeignLinkAsync(modName, targetPath, plan.ForeignLinkTo, view);
                return new(true);
            }
        }
        if (plan.Problem is { } problem)
        {
            await ShowMessageAsync(problem, T("LocalLibrary.CannotContinue"));
            return new(false);
        }
        if (plan.HasConflicts && !await services.Install.ConfirmInstallConflictsAsync(plan.FileConflicts,
                plan.IniConflicts.Select(summary => ((string?)null, summary)).ToArray()))
        {
            return new(false);
        }
        // Endfield's other loader makes way first, when the user agrees; nothing of this Mod has changed until then.
        if (plan.Kind == ModToggleKind.Install && !await services.Eff.MakeWayAsync(repository, CharacterOf(repository, modPath))) return new(false);

        ModToggleOutcome outcome = await RunPlanAsync(plan, repository, view);
        if (outcome.Result?.Error is not null) await ShowMessageAsync(outcome.Message!, T("LocalLibrary.Error"));
        return outcome;
    }

    /// <summary>
    /// What enabling or disabling <paramref name="modPath"/> in the selected repository's loader folder would do, for
    /// the overlay (OV-14): nothing is asked and nothing is written, broken links are left alone. Run it with
    /// <see cref="RunCheckedAsync"/>.
    /// </summary>
    public async Task<ModToggleCheck> CheckAsync(string modPath, string modName, bool replaceSameCharacter = false)
    {
        string targetRoot = services.Repositories.Selected?.TargetPath ?? string.Empty;
        if (Validate(modPath, targetRoot, out Refusal? refusal) is not var (repository, targetDir, targetPath)) return new(null, refusal!.Message);
        ModTogglePlan plan = await InspectAsync(repository, modPath, modName, targetDir, targetPath, replaceSameCharacter);
        string? refused = plan.Problem ?? (plan.Kind == ModToggleKind.Install ? await services.Eff.BlockedByOtherLoaderAsync(repository) : null);
        return new(plan, refused);
    }

    /// <summary>
    /// Runs a plan the user agreed to in the overlay (OV-14, OV-15). It takes the loader folder like any toggle (OV-13);
    /// the change checks again that the repository, the Mod and every folder it changes are still as planned, and
    /// stops before any write when one is not. Nothing is asked: the result is the message to show.
    /// </summary>
    public async Task<ModToggleOutcome> RunCheckedAsync(ModTogglePlan plan)
    {
        if (plan.NeedsMainWindow || plan.Problem is not null) throw new InvalidOperationException("The plan needs the main window.");
        var context = new DeploymentContext("toggle", plan.RepositoryId, plan.TargetDir, plan.ModPath,
            ModDeploymentLayout.CharacterFolder(plan.RepositorySource, plan.ModPath) is { } folder ? Path.GetFileName(folder) : null);
        if (services.DeploymentGate.TryEnter(context) is not { } lease)
            return new(false, BusyWith: services.DeploymentGate.Holder(plan.TargetDir), Message: T("Overlay.ToggleBusy"));
        using (lease)
        {
            // The plan's own repository, never the one selected now: a switch meanwhile stops the change at its check.
            WorkspaceRepository? repository = services.Repositories.Items.FirstOrDefault(item => string.Equals(item.Id, plan.RepositoryId, StringComparison.Ordinal));
            if (repository is null || services.OnlineDownloads.HasDownloadInto(plan.ModPath))
                return new(false, Message: T("Overlay.ToggleContextChanged"));
            ModToggleOutcome outcome = await RunPlanAsync(plan, repository, view: null);
            DeployedElsewhere?.Invoke(this, plan.ModPath);
            return outcome;
        }
    }

    private static string? CharacterOf(WorkspaceRepository repository, string modPath)
        => ModDeploymentLayout.CharacterFolder(repository.SourcePath, modPath) is { } folder ? Path.GetFileName(folder) : null;

    // Why a toggle cannot start, before anything is asked or read from the loader folder.
    private sealed record Refusal(string Message, string Title);

    // The checks that need no question: no download into the Mod, a loader folder, the selected repository holding the
    // Mod, and no overlap between them. The repository's loader folder becomes the one given.
    private (WorkspaceRepository Repository, string TargetDir, string TargetPath)? Validate(string modPath, string targetRoot, out Refusal? refusal)
    {
        refusal = null;
        if (services.OnlineDownloads.HasDownloadInto(modPath))
        {
            refusal = new(T("LocalLibrary.DownloadStillRunning", Path.GetFileName(Path.TrimEndingDirectorySeparator(modPath))), T("LocalLibrary.CannotContinue"));
            return null;
        }
        string targetDir = targetRoot.Trim();
        if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
        {
            refusal = new(T("LocalLibrary.ChooseAValidTargetFolderFirst"), T("LocalLibrary.TargetFolderNotSet"));
            return null;
        }

        string targetPath = ModDeploymentLayout.DeployedPath(targetDir, modPath);
        WorkspaceRepository? repository = services.Repositories.Selected;
        if (repository is null)
        {
            refusal = new(T("Common.SelectARepositoryFirst"), T("LocalLibrary.CannotContinue"));
            return null;
        }
        // A Mod of the repository switched away from is never deployed into this one (PR #200 re-check).
        if (!IsInRepository(modPath, repository))
        {
            refusal = new(T("LocalLibrary.ModNotInSelectedRepository", modPath), T("LocalLibrary.CannotContinue"));
            return null;
        }
        repository.TargetPath = targetDir;

        // Issue #105: a loader folder inside the repository (or the other way round, or the same folder through a
        // link) would make this Mod's deployed folder its own source; stop before any backup, copy or delete.
        if (FindDeploymentOverlap(repository.SourcePath, targetDir, modPath, targetPath) is (string source, string target))
        {
            refusal = new(T("LocalLibrary.PathsOverlap", source, target), T("LocalLibrary.CannotContinue"));
            return null;
        }
        return (repository, targetDir, targetPath);
    }

    // Reads what the change would meet; asks nothing and writes nothing but the copy records' own bookkeeping.
    // replaceSameCharacter (OV-16, the overlay): in a single-choice character the manager's copies of the character's
    // other Mods are replaced too, not only its links; the main window keeps copies, as its guide says.
    private async Task<ModTogglePlan> InspectAsync(WorkspaceRepository repository, string modPath, string modName, string targetDir, string targetPath,
        bool replaceSameCharacter = false)
    {
        // Two EFF Mods of one character are two owners of the same parts, so there copies replace each other as links do.
        replaceSameCharacter |= repository.IsEff;
        bool targetExists = Directory.Exists(targetPath);
        // What the user is asked about; it must still be there when the change starts (PR #200 re-check).
        string seenTarget = await Task.Run(() => ModInstallTransactions.StateOf(targetPath));
        bool external = false, foreign = false, outside = false;
        string? pointsTo = null;
        if (targetExists && !DirectoryLinkDeployment.IsDirectoryLink(targetPath))
        {
            bool owned = await Task.Run(() => services.Install.OwnsCopy(repository)(modPath, targetPath));
            services.Install.SaveCopyRecordsIfChanged();
            external = !owned;
        }
        else if (targetExists && !DirectoryLinkDeployment.PointsTo(targetPath, modPath))
        {
            foreign = true;
            pointsTo = DirectoryLinkDeployment.TryGetStoredTarget(targetPath);
            outside = pointsTo is null || !DirectoryLinkDeployment.IsInsideRepository(pointsTo, repository.SourcePath);
        }

        IReadOnlyList<string> siblingLinksToReplace = Array.Empty<string>();
        // What each sibling link was when the user was asked: it must still be that when the change starts, and each is
        // removed only as its backup holds it (external review P2-11).
        IReadOnlyDictionary<string, string> seenSiblings = new Dictionary<string, string>();
        IReadOnlyList<string> keptSiblings = [];
        IReadOnlyList<string> conflicts = [];
        IReadOnlyList<ModIniConflictSummary> iniConflicts = [];
        string? problem = null;
        try
        {
            if (!targetExists) problem = await Task.Run(() => services.Eff.DoesNotFit(repository, modPath));
            if (!targetExists && replaceSameCharacter && ModDeploymentLayout.CharacterFolder(repository.SourcePath, modPath) is not null
                && !AllowsMultipleMods(repository, modPath))
            {
                Func<string, string, bool> owns = services.Install.OwnsCopy(repository);
                SameCharacterReplacement replacement = await Task.Run(() =>
                    SameCharacterReplacement.Find(modPath, repository.SourcePath, targetDir, owns));
                services.Install.SaveCopyRecordsIfChanged();
                (siblingLinksToReplace, keptSiblings) = (replacement.Replace, replacement.Unclear);
                seenSiblings = await Task.Run(() => (IReadOnlyDictionary<string, string>)replacement.Replace.ToDictionary(
                    folder => folder, ModInstallTransactions.StateOf, StringComparer.OrdinalIgnoreCase));
            }
            else if (!targetExists && repository.UseDirectoryLinks && !AllowsMultipleMods(repository, modPath))
            {
                (siblingLinksToReplace, seenSiblings) = await Task.Run(() =>
                {
                    IReadOnlyList<string> links = DirectoryLinkDeployment.FindSiblingLinksToReplace(modPath, repository.SourcePath, targetDir);
                    return (links, (IReadOnlyDictionary<string, string>)links.ToDictionary(link => link, ModInstallTransactions.StateOf,
                        StringComparer.OrdinalIgnoreCase));
                });
            }

            if (!targetExists && services.ShellSettings.EnableConflictDetection)
            {
                string[] ignoredTargets = [targetPath, .. siblingLinksToReplace];
                conflicts = await Task.Run(() => services.Install.DetectModFileConflicts(modPath, targetDir, ignoredTargets));
                iniConflicts = await Task.Run(() => services.Install.DetectModIniConflictsSafely(modPath, targetDir, ignoredTargets));
            }
        }
        catch (Exception ex)
        {
            AppLog.LogApplicationIssue("Mod deployment planning", ex);
            problem = T("LocalLibrary.CouldNotInspectTheSelectedMod") + ex.Message;
        }

        return new(modPath, modName, targetDir, targetPath, repository.Id, repository.SourcePath, targetExists, seenTarget,
            external, foreign, pointsTo, outside, siblingLinksToReplace, seenSiblings, conflicts, iniConflicts, problem, keptSiblings);
    }

    private async Task<ModToggleOutcome> RunPlanAsync(ModTogglePlan plan, WorkspaceRepository repository, IModToggleView? view)
    {
        var request = new ModToggleRequest(plan.Kind, plan.TargetPath, plan.SiblingLinks);
        var steps = new AppSteps(this, repository, plan, request, view);
        view?.SetBusy(true);
        try
        {
            ModToggleResult result = await ModToggleRun.RunAsync(request, steps);
            string message = result.Error is { } error ? FailureText(result, error, repository) : services.Workspace.Status;
            return new(true, result, Message: message);
        }
        finally
        {
            view?.SetBusy(false);
        }
    }

    /// <summary>
    /// Puts a Mod that was updated in the library at the loader again when a copy of it is enabled there, with what the
    /// user had changed in it. Null when there is no copy of it; false when the old copy is still the one in use.
    /// </summary>
    public async Task<bool?> RenewCopyAsync(WorkspaceRepository repository, string modPath)
    {
        string target = ModDeploymentLayout.DeployedPath(repository.TargetPath, modPath);
        if (repository.UseDirectoryLinks || !Directory.Exists(target) || DirectoryLinkDeployment.IsDirectoryLink(target)
            || !await Task.Run(() => services.Install.CopyLedger(repository).OwnsByRecord(modPath, target))) return null;
        if (!IsStillSelected(repository.Id, repository.SourcePath, repository.TargetPath)
            || services.DeploymentGate.TryEnter(new DeploymentContext("renew copy", repository.Id, repository.TargetPath, modPath)) is not { } lease) return false;
        using (lease)
        {
            // The old copy goes as a replaced one does, and the new one takes its name: one backup, one change to undo.
            string seen = await Task.Run(() => ModInstallTransactions.StateOf(target));
            var plan = new ModTogglePlan(modPath, Path.GetFileName(modPath), repository.TargetPath, target, repository.Id, repository.SourcePath, true, seen,
                false, false, null, false, [target], new Dictionary<string, string> { [target] = seen }, [], [], null);
            var request = new ModToggleRequest(ModToggleKind.Install, target, [target]);
            ModToggleResult result = await ModToggleRun.RunAsync(request, new AppSteps(this, repository, plan, request, view: null));
            if (result.Error is { } error) AppLog.LogApplicationIssue("Renew the copy of an updated Mod", error);
            return result.Succeeded;
        }
    }

    private string FailureText(ModToggleResult result, Exception error, WorkspaceRepository repository)
    {
        Exception ex = error;
        if (result.ChangedFolder is { } changed)
        {
            // What was there is not what the backup holds, whether it is back at the target or, when it could not be
            // moved back, set aside with the target empty (PR #200 tenth and eleventh reviews). Only the backup holds
            // what was there before, so it stays; nothing is put at the target; and the old record, which would pass
            // to what is there now or put there next, becomes a review mark saved strictly.
            ReviewMarksSaved saved = services.Install.RestoreCopyRecordsExcept(services.Install.CopyRecordsSnapshot(), repository, [changed]);
            ex = new IOException(ex.Message + "\n\n"
                + T(result.SetAside ? "InstallTransactions.BackupKeptForFolderSetAside" : "InstallTransactions.FolderNotAsBackedUpMarkedForReview")
                + (services.Install.RecordsNotSavedNote(saved, [changed]) is { Length: > 0 } note ? "\n" + note : string.Empty), ex);
        }

        return T(result.Committed ? "LocalLibrary.DoneButAfterwardsFailed"
                : result.SetAside ? "LocalLibrary.StoppedWithTheFolderSetAside"
                : result.Touched.Count == 0 ? "LocalLibrary.StoppedBeforeAnyChange"
                : "LocalLibrary.OperationFailedTheAppAttemptedTo") + ex.Message;
    }

    // Only the link goes, and only the one the user agreed to remove: right before, it must still be a link to the same
    // place, so neither a folder nor another link that took its place meanwhile is removed (PR #200 re-check). What it
    // pointed to is logged.
    private async Task RemoveForeignLinkAsync(string modName, string linkPath, string? pointsTo, IModToggleView? view)
    {
        view?.SetBusy(true);
        try
        {
            await Task.Run(() =>
            {
                if (!DirectoryLinkDeployment.IsDirectoryLink(linkPath) || pointsTo is null
                    || !string.Equals(DirectoryLinkDeployment.TryGetStoredTarget(linkPath), pointsTo, StringComparison.OrdinalIgnoreCase))
                    throw new IOException(T("LocalLibrary.ForeignLinkChanged", linkPath));
                DirectoryLinkDeployment.RemoveLink(linkPath);
            });
            AppLog.LogApplicationIssue("Remove a link out of the repository",
                new InvalidOperationException($"Removed {linkPath}, which pointed to {pointsTo ?? "?"}."));
            services.Workspace.Status = modName + T("LocalLibrary.WasRemovedFromTheTargetFolder");
            ShowAppNotification(T("LocalLibrary.RemovedFromTarget", modName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await ShowMessageAsync(T("LocalLibrary.OperationFailedTheAppAttemptedTo") + ex.Message, T("LocalLibrary.Error"));
        }
        finally
        {
            view?.SetBusy(false);
        }
    }

    /// <summary>
    /// Copies or links <paramref name="sourcePath"/> to <paramref name="targetPath"/>. <paramref name="placed"/> runs
    /// once the copy or link is at the target, before anything is recorded for it, with what the change put there,
    /// from the change itself (the staged copy, the link's target), never read back from the target: a caller that
    /// puts back or later undoes what it changed removes only that, and keeps anything else found there.
    /// </summary>
    public async Task DeployAsync(string sourcePath, string targetPath, WorkspaceRepository repository, IProgress<ProgressInfo> progress,
        Action<string>? placed = null)
    {
        if (!repository.UseDirectoryLinks)
        {
            (string staged, CopiedSettingsResult settings) = await CopyDirectoryWithProgressAsync(repository, sourcePath, targetPath, progress);
            placed?.Invoke(staged);
            // Issue #107: the manager's own copy, recorded in its settings.
            services.Install.CopyLedger(repository).Record(sourcePath, targetPath);
            services.Configuration.SaveShell();
            services.Install.ReportCopiedSettings(repository, sourcePath, settings);
            return;
        }

        progress.Report(new ProgressInfo(15, T("LocalLibrary.ValidatingRepositoryPath")));
        string fullSourcePath = Path.GetFullPath(sourcePath);
        if (!OnlineDownloadService.IsPathInsideDirectory(fullSourcePath, repository.SourcePath))
        {
            throw new InvalidOperationException(T("LocalLibrary.RefusedToLinkADirectoryOutside"));
        }

        await Task.Run(() => DirectoryLinkDeployment.CreateJunction(targetPath, fullSourcePath));
        placed?.Invoke(ModInstallTransactions.LinkState(fullSourcePath));
        progress.Report(new ProgressInfo(100, T("LocalLibrary.DirectoryJunctionCreated")));
    }

    private async Task<(string Staged, CopiedSettingsResult Settings)> CopyDirectoryWithProgressAsync(WorkspaceRepository repository, string sourcePath,
        string finalTargetPath, IProgress<ProgressInfo> progress)
    {
        return await Task.Run(() =>
        {
            if (Directory.Exists(finalTargetPath) || File.Exists(finalTargetPath))
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", finalTargetPath));
            string fullTarget = Path.GetFullPath(finalTargetPath);
            string targetPath = Path.Combine(Path.GetDirectoryName(fullTarget)!, $".{Path.GetFileName(fullTarget)}.install-{Guid.NewGuid():N}");
            string staged;
            CopiedSettingsResult settings;
            try
            {
                CopyInto(targetPath);
                // What the user changed in the last copy goes into this one before it is at the loader.
                settings = services.Install.PutCopiedSettings(repository, sourcePath, targetPath);
                staged = ModInstallTransactions.StateOf(targetPath);
                Directory.Move(targetPath, fullTarget);
            }
            catch
            {
                try { if (Directory.Exists(targetPath)) services.Install.DeleteDirectoryTreeSafely(targetPath); }
                catch (Exception cleanup) { AppLog.LogApplicationIssue("Remove the unfinished copy", cleanup); }
                throw;
            }
            progress.Report(new ProgressInfo(100, T("LocalLibrary.CopyComplete")));
            return (staged, settings);
        });

        void CopyInto(string targetPath)
        {
            (List<string> directories, List<string> files) = services.Install.InspectDirectoryTreeSafely(sourcePath);
            int totalSteps = directories.Count + files.Count + 1;
            int currentStep = 0;

            Directory.CreateDirectory(targetPath);
            currentStep++;
            progress.Report(new ProgressInfo(currentStep * 100 / totalSteps, T("LocalLibrary.CreatingFolder")));

            foreach (string directory in directories)
            {
                string relativePath = Path.GetRelativePath(sourcePath, directory);
                Directory.CreateDirectory(services.Install.GetSafePathInsideDirectory(targetPath, relativePath));
                currentStep++;
                progress.Report(new ProgressInfo(currentStep * 100 / totalSteps, T("LocalLibrary.CreatingSubfolders")));
            }

            foreach (string file in files)
            {
                string relativePath = Path.GetRelativePath(sourcePath, file);
                string destinationFile = services.Install.GetSafePathInsideDirectory(targetPath, relativePath);
                string? destinationDir = Path.GetDirectoryName(destinationFile);
                if (!string.IsNullOrEmpty(destinationDir))
                {
                    Directory.CreateDirectory(destinationDir);
                }

                File.Copy(file, destinationFile, overwrite: false);
                currentStep++;
                progress.Report(new ProgressInfo(currentStep * 100 / totalSteps, T("LocalLibrary.CopyingFiles")));
            }
        }
    }

    /// <summary>The Mod lies inside the repository's folder.</summary>
    public static bool IsInRepository(string modPath, WorkspaceRepository repository)
        => !string.IsNullOrWhiteSpace(repository.SourcePath)
            && OnlineDownloadService.IsPathInsideDirectory(Path.GetFullPath(modPath), repository.SourcePath);

    /// <summary>The character's folder lets more than one of its Mods be enabled at once.</summary>
    public static bool AllowsMultipleMods(WorkspaceRepository repository, string modPath)
    {
        string? characterFolder = ModDeploymentLayout.CharacterFolder(repository.SourcePath, modPath);
        return characterFolder is not null && CharacterSelectionPolicy.AllowsMultiple(
            Path.GetFileName(characterFolder), repository.AllowMultipleModsPerCharacter, repository.CharacterSelectionOverrides);
    }

    /// <summary>The first overlapping pair: the repository and loader folders, then the Mod and its deployed folder.</summary>
    public static (string Source, string Target)? FindDeploymentOverlap(string? sourceRoot, string targetRoot, string modPath, string deployedPath)
    {
        if (!string.IsNullOrWhiteSpace(sourceRoot) && DeploymentPathSeparation.Compare(sourceRoot, targetRoot) != PathOverlap.None)
            return (sourceRoot, targetRoot);
        // Issue #154: the deployed folder itself is not followed, since with junction deployment it is our own link.
        return DeploymentPathSeparation.CompareDeployed(modPath, deployedPath) != PathOverlap.None ? (modPath, deployedPath) : null;
    }

    /// <summary>The repository selected now is the one a confirmation was given for, with the same folders.</summary>
    public bool IsStillSelected(string repositoryId, string sourcePath, string targetPath)
        => services.Repositories.Selected is { } selected
            && string.Equals(selected.Id, repositoryId, StringComparison.Ordinal)
            && SameFolder(selected.SourcePath, sourcePath)
            && SameFolder(selected.TargetPath, targetPath);

    private static bool SameFolder(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(second);
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first.Trim())),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(second.Trim())), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // The app's side of each step: its backups, records, messages and progress.
    private sealed class AppSteps(
        ModToggleService owner, WorkspaceRepository repository, ModTogglePlan plan, ModToggleRequest request, IModToggleView? view) : IModToggleSteps
    {
        private readonly AppServices _services = owner.Services;
        private readonly HashSet<string> _recordsBefore = owner.Services.Install.CopyRecordsFingerprint();

        private string T(string key, params object?[] values) => owner.T(key, values);

        private void Progress(int percent, string message) => view?.ShowProgress(percent, message);

        public Task<string> BackUpAsync() => _services.Install.CreateInstallTransactionAsync(
            request.Kind == ModToggleKind.Remove
                ? T("LocalLibrary.RemoveMod", plan.ModName)
                : request.SiblingLinks.Count > 0
                    ? T("LocalLibrary.SwitchSameCharacterMod", plan.ModName)
                    : T("LocalLibrary.InstallMod", plan.ModName),
            repository,
            [.. new[] { plan.TargetPath }.Concat(request.SiblingLinks).Distinct(StringComparer.OrdinalIgnoreCase)]);

        // The dialogs and the backup took time: the repository, the Mod and what is at the target must still be what
        // the user agreed to, or the backup is undone and nothing else changes (PR #200 re-check).
        public async Task CheckStillAgreedAsync()
        {
            if (!owner.IsStillSelected(plan.RepositoryId, plan.RepositorySource, plan.TargetDir)
                || !await Task.Run(() => Directory.Exists(plan.ModPath) && ModInstallTransactions.StateOf(plan.TargetPath) == plan.SeenTarget))
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", plan.TargetPath));
            if (await Task.Run(() => plan.SeenSiblings.FirstOrDefault(pair => ModInstallTransactions.StateOf(pair.Key) != pair.Value).Key) is { } changedSibling)
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", changedSibling));
        }

        public Task<TargetRemoval> RemoveAsBackedUpAsync(string backup, string target)
        {
            Progress(request.Kind == ModToggleKind.Remove ? 15 : 10,
                T(request.Kind == ModToggleKind.Remove ? "LocalLibrary.RemovingFolder" : "LocalLibrary.DisconnectingThePreviousLinkForThis"));
            return Task.Run(() =>
            {
                _services.Install.KeepCopiedSettings(repository, target);
                return ModInstallTransactions.RemoveAsBackedUp(backup, target);
            });
        }

        public Exception NotRemoved(string target, TargetRemoval removal)
            => new IOException(T("CombinationPresets.FolderChangedAfterBackup", target, removal.LeftAt ?? target));

        public void LeftBehind(string target, string leftAt)
            => AppLog.LogApplicationIssue(request.Kind == ModToggleKind.Remove ? "Remove a Mod" : "Replace a sibling link",
                new IOException("Could not delete " + leftAt));

        public void Removed(string target)
        {
            _services.Install.CopyLedger(repository).Forget(target);
            _services.Configuration.SaveShell();
            Progress(100, T("LocalLibrary.RemovalComplete"));
            _services.Workspace.Status = plan.ModName + T("LocalLibrary.WasRemovedFromTheTargetFolder");
            owner.ShowAppNotification(T("LocalLibrary.RemovedFromTarget", plan.ModName));
        }

        public async Task DeployAsync(Action<string> placed)
        {
            var progress = new Progress<ProgressInfo>(info => Progress(info.Percent, info.Message));
            IReadOnlyList<string> siblings = request.SiblingLinks;
            // A replaced copy (OV-16) is gone: its record goes too. A failure from here on puts the folder and the
            // records from before back (the rollback restores both).
            if (siblings.Count > 0)
            {
                CopyDeploymentLedger ledger = _services.Install.CopyLedger(repository);
                foreach (string sibling in siblings) ledger.Forget(sibling);
            }
            await owner.DeployAsync(plan.ModPath, plan.TargetPath, repository, progress, placed);
            string replacedNames = string.Join(T("Common.ListSeparator"), siblings.Select(Path.GetFileName));
            _services.Workspace.Status = repository.UseDirectoryLinks
                ? siblings.Count > 0
                    ? T("LocalLibrary.DisconnectedAndLinked", replacedNames, plan.ModName)
                    : plan.ModName + T("LocalLibrary.WasLinkedIntoTheTargetFolder")
                : siblings.Count > 0
                    ? T("LocalLibrary.RemovedAndCopied", replacedNames, plan.ModName)
                    : plan.ModName + T("LocalLibrary.WasCopiedToTheTargetFolder");
            owner.ShowAppNotification(
                siblings.Count > 0
                    ? T(repository.UseDirectoryLinks ? "LocalLibrary.SwitchedSameCharacterLink" : "LocalLibrary.SwitchedSameCharacterCopy",
                        replacedNames, plan.ModName)
                    : repository.UseDirectoryLinks
                        ? T("LocalLibrary.LinkedIntoTarget", plan.ModName)
                        : T("LocalLibrary.CopiedToTarget", plan.ModName));
        }

        public Task CommitAsync(string backup, IReadOnlyDictionary<string, string> left)
            => _services.Install.CommitInstallTransactionAsync(backup, left);

        // A copy recorded or forgotten here must reach the disk, or a restart reads the old record for this folder
        // (PR #200 re-check): it is then marked for review beside the settings, and the user told. Whatever the mode:
        // removing a copy, or replacing it with a link, ends its records too.
        public async Task AfterCommitAsync()
        {
            string[] recordFolders = [plan.TargetPath, .. request.SiblingLinks];
            if (_services.Install.CopyRecordsChangedSince(_recordsBefore)
                && _services.Install.RecordsNotSavedNote(_services.Install.SaveRecordsOrMarkForReview(repository, recordFolders), recordFolders) is { Length: > 0 } recordsNote)
                await owner.ShowMessageAsync(recordsNote, T("CopyReview.RestoredButRecordsNotSaved"));
            // Only a committed change is a use (OV-06), from the window, the overlay or a shortcut alike.
            if (request.Kind == ModToggleKind.Install) _services.ShortcutPanel.RecordModUse(repository, plan.ModPath);
            await _services.ShortcutPanel.RefreshDeployedModsAsync(request.Kind == ModToggleKind.Remove ? null : plan.ModPath);
        }

        public void Discard(string backup) => _services.Install.DiscardInstallTransaction(backup);

        public async Task RollbackAsync(string backup, IReadOnlyCollection<string> touched, IReadOnlyDictionary<string, string> left)
            => await _services.Install.RollbackInstallTransactionAsync(backup, clearLastTransaction: true, afterFailure: true,
                onlyTargets: touched, expectedStates: left);
    }
}
