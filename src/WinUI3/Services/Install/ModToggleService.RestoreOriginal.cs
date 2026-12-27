using IntegratedModManager.Core.Deployment;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Restoring a character's original look (OV-18): every Mod of the character the manager deployed, read without
/// asking or writing anything, and what stays: folders of its Mod names the manager did not put there, which may still
/// change how it looks, and the other enabled Mods it shares game resources with.
/// </summary>
internal sealed record RestoreOriginalPlan(
    string Character, string CharacterFolder, string TargetDir, string RepositoryId, string RepositorySource,
    IReadOnlyList<string> Remove, IReadOnlyDictionary<string, string> Seen, IReadOnlyList<string> Kept, IReadOnlyList<string> SharedWith);

/// <summary>A restore plan, or why there is none.</summary>
internal sealed record RestoreOriginalCheck(RestoreOriginalPlan? Plan, string? Refused);

internal sealed partial class ModToggleService
{
    /// <summary>
    /// What restoring <paramref name="characterFolder"/>'s original look in the selected repository's loader folder would
    /// disable (OV-18). Nothing is asked and nothing is written but the copy records' own bookkeeping.
    /// </summary>
    public async Task<RestoreOriginalCheck> CheckRestoreOriginalAsync(string characterFolder)
    {
        WorkspaceRepository? repository = services.Repositories.Selected;
        if (repository is null) return new(null, T("Common.SelectARepositoryFirst"));
        string targetDir = (repository.TargetPath ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir)) return new(null, T("LocalLibrary.ChooseAValidTargetFolderFirst"));
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(characterFolder));
        string character = Path.GetFileName(folder);
        // Only a character folder of this repository, and never with the loader folder inside it or around it.
        if (string.IsNullOrWhiteSpace(repository.SourcePath)
            || !string.Equals(Path.GetDirectoryName(folder), Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository.SourcePath)), StringComparison.OrdinalIgnoreCase))
            return new(null, T("LocalLibrary.ModNotInSelectedRepository", folder));
        if (FindDeploymentOverlap(repository.SourcePath, targetDir, folder, targetDir) is (string source, string target))
            return new(null, T("LocalLibrary.PathsOverlap", source, target));

        try
        {
            Func<string, string, bool> owns = services.Install.OwnsCopy(repository);
            SameCharacterReplacement found = await Task.Run(() => SameCharacterReplacement.FindAll(folder, repository.SourcePath, targetDir, owns));
            services.Install.SaveCopyRecordsIfChanged();
            IReadOnlyDictionary<string, string> seen = await Task.Run(() => (IReadOnlyDictionary<string, string>)found.Replace.ToDictionary(
                path => path, ModInstallTransactions.StateOf, StringComparer.OrdinalIgnoreCase));
            // The other enabled Mods that use the same game resources: they stay, and may still show on the character.
            string[] group = [.. found.Replace, .. found.Unclear];
            IReadOnlyList<string> shared = await Task.Run(() => found.Replace
                .SelectMany(path => services.Install.DetectModIniConflictsSafely(path, targetDir, group))
                .Where(summary => summary.Kind == ModIniConflictKind.ResourceHash)
                .Select(summary => summary.InstalledModName)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
            return new(new(character, folder, targetDir, repository.Id, repository.SourcePath, found.Replace, seen, found.Unclear, shared), null);
        }
        catch (Exception ex)
        {
            AppLog.LogApplicationIssue("Original look planning", ex);
            return new(null, T("LocalLibrary.CouldNotInspectTheSelectedMod") + ex.Message);
        }
    }

    /// <summary>
    /// Disables what <paramref name="plan"/> lists in one change (OV-18): one backup for all, each folder removed only as
    /// the backup holds it, and a failure on any of them puts back those already removed. It takes the loader folder
    /// like any toggle (OV-13) and checks first that the repository and every folder are still as planned.
    /// </summary>
    public async Task<ModToggleOutcome> RunRestoreOriginalAsync(RestoreOriginalPlan plan)
    {
        if (plan.Remove.Count == 0) return new(false, Message: T("Overlay.RestoreNothing", plan.Character));
        var context = new DeploymentContext("original look", plan.RepositoryId, plan.TargetDir, null, plan.Character);
        if (services.DeploymentGate.TryEnter(context) is not { } lease)
            return new(false, BusyWith: services.DeploymentGate.Holder(plan.TargetDir), Message: T("Overlay.ToggleBusy"));
        using (lease)
        {
            WorkspaceRepository? repository = services.Repositories.Items.FirstOrDefault(item => string.Equals(item.Id, plan.RepositoryId, StringComparison.Ordinal));
            if (repository is null) return new(false, Message: T("Overlay.ToggleContextChanged"));
            var request = new ModToggleRequest(ModToggleKind.Remove, plan.Remove[0], plan.Remove.Skip(1).ToArray());
            ModToggleResult result = await ModToggleRun.RunAsync(request, new RestoreSteps(this, repository, plan));
            string message = result.Error is { } error ? FailureText(result, error, repository) : services.Workspace.Status;
            DeployedElsewhere?.Invoke(this, plan.CharacterFolder);
            return new(true, result, Message: message);
        }
    }

    // The app's side of the restore: one backup, the records of removed copies, the message.
    private sealed class RestoreSteps(ModToggleService owner, WorkspaceRepository repository, RestoreOriginalPlan plan) : IModToggleSteps
    {
        private readonly AppServices _services = owner.Services;
        private readonly HashSet<string> _recordsBefore = owner.Services.Install.CopyRecordsFingerprint();

        private string T(string key, params object?[] values) => owner.T(key, values);

        public Task<string> BackUpAsync()
            => _services.Install.CreateInstallTransactionAsync(T("Overlay.RestoreBackupLabel", plan.Character), repository, [.. plan.Remove]);

        // The repository, the loader folder and every folder must still be what the user saw.
        public async Task CheckStillAgreedAsync()
        {
            if (!owner.IsStillSelected(plan.RepositoryId, plan.RepositorySource, plan.TargetDir))
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", plan.TargetDir));
            if (await Task.Run(() => plan.Seen.FirstOrDefault(pair => ModInstallTransactions.StateOf(pair.Key) != pair.Value).Key) is { } changed)
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", changed));
        }

        public Task<TargetRemoval> RemoveAsBackedUpAsync(string backup, string target)
            => Task.Run(() =>
            {
                _services.Install.KeepCopiedSettings(repository, target);
                return ModInstallTransactions.RemoveAsBackedUp(backup, target);
            });

        public Exception NotRemoved(string target, TargetRemoval removal)
            => new IOException(T("CombinationPresets.FolderChangedAfterBackup", target, removal.LeftAt ?? target));

        public void LeftBehind(string target, string leftAt) => AppLog.LogApplicationIssue("Restore the original look", new IOException("Could not delete " + leftAt));

        // A removed copy's record goes with it; the rollback restores both.
        public void Removed(string target) => _services.Install.CopyLedger(repository).Forget(target);

        public Task DeployAsync(Action<string> placed) => throw new InvalidOperationException("A restore deploys nothing.");

        public async Task CommitAsync(string backup, IReadOnlyDictionary<string, string> left)
        {
            await _services.Install.CommitInstallTransactionAsync(backup, left);
            string names = string.Join(T("Common.ListSeparator"), plan.Remove.Select(Path.GetFileName));
            _services.Workspace.Status = T("Overlay.RestoreDone", plan.Character, names);
            owner.ShowAppNotification(T("Overlay.RestoreDone", plan.Character, names));
        }

        public async Task AfterCommitAsync()
        {
            string[] folders = [.. plan.Remove];
            if (_services.Install.CopyRecordsChangedSince(_recordsBefore)
                && _services.Install.RecordsNotSavedNote(_services.Install.SaveRecordsOrMarkForReview(repository, folders), folders) is { Length: > 0 } note)
                await owner.ShowMessageAsync(note, T("CopyReview.RestoredButRecordsNotSaved"));
            await _services.ShortcutPanel.RefreshDeployedModsAsync(null);
        }

        public void Discard(string backup) => _services.Install.DiscardInstallTransaction(backup);

        public async Task RollbackAsync(string backup, IReadOnlyCollection<string> touched, IReadOnlyDictionary<string, string> left)
            => await _services.Install.RollbackInstallTransactionAsync(backup, clearLastTransaction: true, afterFailure: true,
                onlyTargets: touched, expectedStates: left);
    }
}
