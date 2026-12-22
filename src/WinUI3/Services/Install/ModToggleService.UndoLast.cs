using IntegratedModManager.Core.Deployment;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The last committed change, to undo from the overlay (OV-19): its backup, what it was, when, and the folders it put
/// back. It belongs to the repository and loader folder it was made in.
/// </summary>
internal sealed record UndoLastPlan(string TransactionPath, string Description, DateTimeOffset When, string RepositoryId, string TargetDir,
    IReadOnlyList<string> Folders);

/// <summary>An undo plan, or why there is none.</summary>
internal sealed record UndoLastCheck(UndoLastPlan? Plan, string? Refused);

internal sealed partial class ModToggleService
{
    /// <summary>
    /// What undoing the last change would put back (OV-19), or why it cannot be undone without asking: nothing to undo,
    /// another repository or loader folder, folders changed since, or a backup that cannot be checked first. The main
    /// window's undo asks about those; this one refuses and says why. Nothing is written.
    /// </summary>
    public async Task<UndoLastCheck> CheckUndoLastAsync()
    {
        string? path = services.Install.LastTransactionPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return new(null, T("Overlay.UndoNothing"));
        try
        {
            ModInstallTransaction transaction = await Task.Run(() => ModInstallTransactions.ReadManifest(path));
            WorkspaceRepository? repository = services.Repositories.Selected;
            string targetDir = (repository?.TargetPath ?? string.Empty).Trim();
            if (repository is null || !string.Equals(repository.Id, transaction.RepositoryId, StringComparison.Ordinal)
                || !LastChangeUndo.BelongsTo(transaction, targetDir))
                return new(null, T("Overlay.UndoOtherPlace", transaction.Description));
            if (await Task.Run(() => Blocked(path, transaction, repository, targetDir)) is { } refused) return new(null, refused);
            string[] folders = transaction.Entries.Select(entry => Path.GetFullPath(entry.TargetPath)).ToArray();
            return new(new(path, transaction.Description, transaction.CreatedAtUtc, repository.Id, targetDir, folders), null);
        }
        catch (Exception ex)
        {
            AppLog.LogApplicationIssue("Undo planning", ex);
            return new(null, T("InstallTransactions.RollbackFailed") + ex.Message);
        }
    }

    // Why it cannot be undone without asking, or null.
    private string? Blocked(string path, ModInstallTransaction transaction, WorkspaceRepository repository, string targetDir)
    {
        UndoBlockers blockers = LastChangeUndo.Check(path, transaction, targetDir, repository.SourcePath);
        if (blockers.ChangedSince.Count > 0)
            return T("Overlay.UndoChangedSince", string.Join(T("Common.ListSeparator"), blockers.ChangedSince.Select(Path.GetFileName)));
        return blockers.None ? null : T("Overlay.UndoOldBackup");
    }

    /// <summary>
    /// Undoes the last change as <paramref name="plan"/> found it (OV-19). It takes the loader folder like any toggle
    /// (OV-13) and checks again that it is still the last change and nothing changed since; then nothing is asked.
    /// </summary>
    public async Task<ModToggleOutcome> RunUndoLastAsync(UndoLastPlan plan)
    {
        var context = new DeploymentContext("undo", plan.RepositoryId, plan.TargetDir);
        if (services.DeploymentGate.TryEnter(context) is not { } lease)
            return new(false, BusyWith: services.DeploymentGate.Holder(plan.TargetDir), Message: T("Overlay.ToggleBusy"));
        using (lease)
        {
            WorkspaceRepository? repository = services.Repositories.Items.FirstOrDefault(item => string.Equals(item.Id, plan.RepositoryId, StringComparison.Ordinal));
            if (repository is null || !string.Equals(services.Install.LastTransactionPath, plan.TransactionPath, StringComparison.OrdinalIgnoreCase)
                || !IsStillSelected(plan.RepositoryId, repository.SourcePath, plan.TargetDir) || !Directory.Exists(plan.TransactionPath))
                return new(false, Message: T("Overlay.ToggleContextChanged"));
            try
            {
                ModInstallTransaction transaction = await Task.Run(() => ModInstallTransactions.ReadManifest(plan.TransactionPath));
                if (await Task.Run(() => Blocked(plan.TransactionPath, transaction, repository, plan.TargetDir)) is { } refused)
                    return new(false, Message: refused);
                bool undone = await services.Install.RollbackInstallTransactionAsync(plan.TransactionPath, clearLastTransaction: true);
                if (!undone) return new(true, Message: T("Overlay.UndoNotDone"));
                string message = T("Overlay.UndoDone", plan.Description);
                services.Workspace.Status = message;
                ShowAppNotification(message);
                await services.ShortcutPanel.RefreshDeployedModsAsync(null);
                return new(true, Message: message, Undone: true);
            }
            catch (Exception ex)
            {
                AppLog.LogApplicationIssue("Undo the last change", ex);
                return new(true, Message: T("InstallTransactions.RollbackFailed") + ex.Message);
            }
            finally
            {
                DeployedElsewhere?.Invoke(this, plan.TargetDir);
            }
        }
    }
}
