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
internal sealed record ModToggleOutcome(bool Ran, ModToggleResult? Result = null, DeploymentContext? BusyWith = null);

/// <summary>
/// Enables or disables one Mod of the selected repository (OV-12): moved from the workspace page so the main window,
/// the overlay and global shortcuts deploy through the same checks, backup and rollback. It needs no page: progress
/// goes to an optional <see cref="IModToggleView"/>, questions to the app's dialogs. The order of the change and what
/// a failure undoes are in Core (<see cref="ModToggleRun"/>); this service plans the change, asks the user, and gives
/// Core the steps that touch the app's records.
/// </summary>
internal sealed class ModToggleService(AppServices services)
{
    internal AppServices Services => services;

    private string T(string key, params object?[] values) => services.Language.T(key, values);

    private Task ShowMessageAsync(string content, string title) => services.Dialogs.MessageAsync(title, content);

    private Task<bool> ShowDangerConfirmAsync(string content, string title, string primaryText)
        => services.Dialogs.DangerConfirmAsync(title, content, primaryText);

    private void ShowAppNotification(string message) => services.Status.Notify(message);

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
        if (services.OnlineDownloads.HasDownloadInto(modPath))
        {
            await ShowMessageAsync(T("LocalLibrary.DownloadStillRunning", Path.GetFileName(Path.TrimEndingDirectorySeparator(modPath))),
                T("LocalLibrary.CannotContinue"));
            return new(false);
        }
        string targetDir = targetRoot.Trim();
        if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
        {
            await ShowMessageAsync(T("LocalLibrary.ChooseAValidTargetFolderFirst"), T("LocalLibrary.TargetFolderNotSet"));
            return new(false);
        }

        string targetPath = ModDeploymentLayout.DeployedPath(targetDir, modPath);
        WorkspaceRepository? repository = services.Repositories.Selected;
        if (repository is null)
        {
            await ShowMessageAsync(T("Common.SelectARepositoryFirst"), T("LocalLibrary.CannotContinue"));
            return new(false);
        }
        // A Mod of the repository switched away from is never deployed into this one (PR #200 re-check).
        if (!IsInRepository(modPath, repository))
        {
            await ShowMessageAsync(T("LocalLibrary.ModNotInSelectedRepository", modPath), T("LocalLibrary.CannotContinue"));
            return new(false);
        }
        repository.TargetPath = targetDir;
        string repositoryId = repository.Id, repositorySource = repository.SourcePath;

        // Issue #105: a loader folder inside the repository (or the other way round, or the same folder through a
        // link) would make this Mod's deployed folder its own source; stop before any backup, copy or delete.
        if (FindDeploymentOverlap(repository.SourcePath, targetDir, modPath, targetPath) is (string source, string target))
        {
            await ShowMessageAsync(T("LocalLibrary.PathsOverlap", source, target), T("LocalLibrary.CannotContinue"));
            return new(false);
        }

        if (!await services.Install.OfferBrokenLinkCleanupAsync(targetDir))
        {
            return new(false);
        }

        bool targetExists = Directory.Exists(targetPath);
        // What the user is asked about below; it must still be there when the change starts (PR #200 re-check).
        string seenTarget = await Task.Run(() => ModInstallTransactions.StateOf(targetPath));
        // Issue #107: a copied folder with this Mod's name that the manager did not make is the user's; say so first.
        if (targetExists && !DirectoryLinkDeployment.IsDirectoryLink(targetPath))
        {
            bool owned = await Task.Run(() => services.Install.OwnsCopy(repository)(modPath, targetPath));
            services.Install.SaveCopyRecordsIfChanged();
            if (!owned && !await ShowDangerConfirmAsync(T("LocalLibrary.RemoveExternalFolder", targetPath), T("LocalLibrary.ExternalFolder"), T("Dialogs.Remove")))
                return new(false);
        }
        // Issue #154: a link with this Mod's name that points somewhere else is not ours; removing it only removes the
        // link, but say so first.
        else if (targetExists && !DirectoryLinkDeployment.PointsTo(targetPath, modPath))
        {
            string? pointsTo = DirectoryLinkDeployment.TryGetStoredTarget(targetPath);
            // A backup refuses a link out of the repository, so such a link is removed on its own, without one, and
            // the message says it cannot be undone (review finding 20). The folder it points to is never touched.
            bool outside = pointsTo is null || !DirectoryLinkDeployment.IsInsideRepository(pointsTo, repository.SourcePath);
            string question = T("LocalLibrary.RemoveForeignLink", targetPath, pointsTo ?? "?")
                + (outside ? "\n" + T("LocalLibrary.ForeignLinkRemovedWithoutBackup") : string.Empty);
            if (!await ShowDangerConfirmAsync(question, T("LocalLibrary.ForeignLink"), T("Dialogs.Remove"))) return new(false);
            if (outside)
            {
                await RemoveForeignLinkAsync(modName, targetPath, pointsTo, view);
                return new(true);
            }
        }
        IReadOnlyList<string> siblingLinksToReplace = Array.Empty<string>();
        // What each sibling link was when the user was asked: it must still be that when the change starts, and each is
        // removed only as its backup holds it (external review P2-11).
        IReadOnlyDictionary<string, string> seenSiblings = new Dictionary<string, string>();
        try
        {
            if (!targetExists && repository.UseDirectoryLinks && !AllowsMultipleMods(repository, modPath))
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
                List<string> conflicts = await Task.Run(() => services.Install.DetectModFileConflicts(modPath, targetDir, ignoredTargets));
                (string? Candidate, ModIniConflictSummary Summary)[] iniConflicts = (await Task.Run(() =>
                        services.Install.DetectModIniConflictsSafely(modPath, targetDir, ignoredTargets)))
                    .Select(summary => ((string?)null, summary)).ToArray();
                if ((conflicts.Count > 0 || iniConflicts.Length > 0) && !await services.Install.ConfirmInstallConflictsAsync(conflicts, iniConflicts))
                {
                    return new(false);
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.LogApplicationIssue("Mod deployment planning", ex);
            await ShowMessageAsync(T("LocalLibrary.CouldNotInspectTheSelectedMod") + ex.Message, T("LocalLibrary.CannotContinue"));
            return new(false);
        }

        var request = new ModToggleRequest(targetExists ? ModToggleKind.Remove : ModToggleKind.Install, targetPath, siblingLinksToReplace);
        var steps = new AppSteps(this, repository, modPath, modName, targetDir, targetPath, seenTarget, seenSiblings,
            repositoryId, repositorySource, request, view);
        view?.SetBusy(true);
        try
        {
            ModToggleResult result = await ModToggleRun.RunAsync(request, steps);
            if (result.Error is { } error) await ReportFailureAsync(result, error, repository, targetPath);
            return new(true, result);
        }
        finally
        {
            view?.SetBusy(false);
        }
    }

    private async Task ReportFailureAsync(ModToggleResult result, Exception error, WorkspaceRepository repository, string targetPath)
    {
        Exception ex = error;
        if (result.BackupKept)
        {
            // What was there is not what the backup holds, whether it is back at the target or, when it could not be
            // moved back, set aside with the target empty (PR #200 tenth and eleventh reviews). Only the backup holds
            // what was there before, so it stays; nothing is put at the target; and the old record, which would pass
            // to what is there now or put there next, becomes a review mark saved strictly.
            ReviewMarksSaved saved = services.Install.RestoreCopyRecordsExcept(services.Install.CopyRecordsSnapshot(), repository, [targetPath]);
            ex = new IOException(ex.Message + "\n\n"
                + T(result.SetAside ? "InstallTransactions.BackupKeptForFolderSetAside" : "InstallTransactions.FolderNotAsBackedUpMarkedForReview")
                + (services.Install.RecordsNotSavedNote(saved, [targetPath]) is { Length: > 0 } note ? "\n" + note : string.Empty), ex);
        }

        await ShowMessageAsync(
            T(result.Committed ? "LocalLibrary.DoneButAfterwardsFailed"
                : result.SetAside ? "LocalLibrary.StoppedWithTheFolderSetAside"
                : result.Touched.Count == 0 ? "LocalLibrary.StoppedBeforeAnyChange"
                : "LocalLibrary.OperationFailedTheAppAttemptedTo") + ex.Message,
            T("LocalLibrary.Error"));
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
            string staged = await CopyDirectoryWithProgressAsync(sourcePath, targetPath, progress);
            placed?.Invoke(staged);
            // Issue #107: the manager's own copy, recorded in its settings.
            services.Install.CopyLedger(repository).Record(sourcePath, targetPath);
            services.Configuration.SaveShell();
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

    private async Task<string> CopyDirectoryWithProgressAsync(string sourcePath, string finalTargetPath, IProgress<ProgressInfo> progress)
    {
        return await Task.Run(() =>
        {
            if (Directory.Exists(finalTargetPath) || File.Exists(finalTargetPath))
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", finalTargetPath));
            string fullTarget = Path.GetFullPath(finalTargetPath);
            string targetPath = Path.Combine(Path.GetDirectoryName(fullTarget)!, $".{Path.GetFileName(fullTarget)}.install-{Guid.NewGuid():N}");
            string staged;
            try
            {
                CopyInto(targetPath);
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
            return staged;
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
        ModToggleService owner, WorkspaceRepository repository, string modPath, string modName, string targetDir, string targetPath,
        string seenTarget, IReadOnlyDictionary<string, string> seenSiblings, string repositoryId, string repositorySource,
        ModToggleRequest request, IModToggleView? view) : IModToggleSteps
    {
        private readonly AppServices _services = owner.Services;
        private readonly HashSet<string> _recordsBefore = owner.Services.Install.CopyRecordsFingerprint();

        private string T(string key, params object?[] values) => owner.T(key, values);

        private void Progress(int percent, string message) => view?.ShowProgress(percent, message);

        public Task<string> BackUpAsync() => _services.Install.CreateInstallTransactionAsync(
            request.Kind == ModToggleKind.Remove
                ? T("LocalLibrary.RemoveMod", modName)
                : request.SiblingLinks.Count > 0
                    ? T("LocalLibrary.SwitchSameCharacterMod", modName)
                    : T("LocalLibrary.InstallMod", modName),
            repository,
            [targetPath, .. request.SiblingLinks]);

        // The dialogs and the backup took time: the repository, the Mod and what is at the target must still be what
        // the user agreed to, or the backup is undone and nothing else changes (PR #200 re-check).
        public async Task CheckStillAgreedAsync()
        {
            if (!owner.IsStillSelected(repositoryId, repositorySource, targetDir)
                || !await Task.Run(() => Directory.Exists(modPath) && ModInstallTransactions.StateOf(targetPath) == seenTarget))
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", targetPath));
            if (await Task.Run(() => seenSiblings.FirstOrDefault(pair => ModInstallTransactions.StateOf(pair.Key) != pair.Value).Key) is { } changedSibling)
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", changedSibling));
        }

        public Task<TargetRemoval> RemoveAsBackedUpAsync(string backup, string target)
        {
            Progress(request.Kind == ModToggleKind.Remove ? 15 : 10,
                T(request.Kind == ModToggleKind.Remove ? "LocalLibrary.RemovingFolder" : "LocalLibrary.DisconnectingThePreviousLinkForThis"));
            return Task.Run(() => ModInstallTransactions.RemoveAsBackedUp(backup, target));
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
            _services.Workspace.Status = modName + T("LocalLibrary.WasRemovedFromTheTargetFolder");
            owner.ShowAppNotification(T("LocalLibrary.RemovedFromTarget", modName));
        }

        public async Task DeployAsync(Action<string> placed)
        {
            var progress = new Progress<ProgressInfo>(info => Progress(info.Percent, info.Message));
            await owner.DeployAsync(modPath, targetPath, repository, progress, placed);
            IReadOnlyList<string> siblings = request.SiblingLinks;
            string replacedNames = string.Join(T("Common.ListSeparator"), siblings.Select(Path.GetFileName));
            _services.Workspace.Status = repository.UseDirectoryLinks
                ? siblings.Count > 0
                    ? T("LocalLibrary.DisconnectedAndLinked", replacedNames, modName)
                    : modName + T("LocalLibrary.WasLinkedIntoTheTargetFolder")
                : modName + T("LocalLibrary.WasCopiedToTheTargetFolder");
            owner.ShowAppNotification(
                repository.UseDirectoryLinks
                    ? siblings.Count > 0
                        ? T("LocalLibrary.SwitchedSameCharacterLink", replacedNames, modName)
                        : T("LocalLibrary.LinkedIntoTarget", modName)
                    : T("LocalLibrary.CopiedToTarget", modName));
        }

        public Task CommitAsync(string backup, IReadOnlyDictionary<string, string> left)
            => _services.Install.CommitInstallTransactionAsync(backup, left);

        // A copy recorded or forgotten here must reach the disk, or a restart reads the old record for this folder
        // (PR #200 re-check): it is then marked for review beside the settings, and the user told. Whatever the mode:
        // removing a copy, or replacing it with a link, ends its records too.
        public async Task AfterCommitAsync()
        {
            string[] recordFolders = [targetPath, .. request.SiblingLinks];
            if (_services.Install.CopyRecordsChangedSince(_recordsBefore)
                && _services.Install.RecordsNotSavedNote(_services.Install.SaveRecordsOrMarkForReview(repository, recordFolders), recordFolders) is { Length: > 0 } recordsNote)
                await owner.ShowMessageAsync(recordsNote, T("CopyReview.RestoredButRecordsNotSaved"));
            await _services.ShortcutPanel.RefreshDeployedModsAsync(request.Kind == ModToggleKind.Remove ? null : modPath);
        }

        public void Discard(string backup) => _services.Install.DiscardInstallTransaction(backup);

        public async Task RollbackAsync(string backup, IReadOnlyCollection<string> touched, IReadOnlyDictionary<string, string> left)
            => await _services.Install.RollbackInstallTransactionAsync(backup, clearLastTransaction: true, afterFailure: true,
                onlyTargets: touched, expectedStates: left);
    }
}
