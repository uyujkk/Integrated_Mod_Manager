using System.Text.Json;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;

namespace ModFolderCopier.WinUI;

// The install backups the Updates page lists and restores (stage J finish, step 8a: moved from the window unchanged).
internal sealed partial class InstallService
{
    private Action<bool> _setWorkspaceBusy = _ => { };
    private Action<string, Exception> _reportBackupFailure = (_, _) => { };

    /// <summary>Called once by the window: the workspace's busy state while a backup is restored, and reporting a failed action.</summary>
    public void AttachBackups(Action<bool> setWorkspaceBusy, Action<string, Exception> reportFailure)
    {
        _setWorkspaceBusy = setWorkspaceBusy;
        _reportBackupFailure = reportFailure;
    }

    /// <summary>The Updates page's list of install backups and their total size.</summary>
    public async Task RefreshBackupListAsync()
    {
        Directory.CreateDirectory(services.Deployment.InstallBackupPath);
        List<InstallBackupDisplayItem> backups = await Task.Run(ReadInstallBackups);
        long totalBytes = backups.Sum(item => item.SizeBytes);
        services.Updates.SetBackups(
            T("ProductivityFeatures.BackupsGB", backups.Count, StorageSizeText.Format(totalBytes), services.ShellSettings.InstallBackupLimitGb),
            [.. backups.Take(30).Select(backup => new InstallBackupRow(backup.Path, backup.Description,
                T("ProductivityFeatures.Text", backup.CreatedAt.ToLocalTime(), backup.ModNames, StorageSizeText.Format(backup.SizeBytes))))]);
    }

    private List<InstallBackupDisplayItem> ReadInstallBackups()
    {
        if (!Directory.Exists(services.Deployment.InstallBackupPath))
        {
            return [];
        }

        List<InstallBackupDisplayItem> result = [];
        foreach (string directory in Directory.EnumerateDirectories(services.Deployment.InstallBackupPath))
        {
            try
            {
                string manifestPath = Path.Combine(directory, "transaction.json");
                if (!File.Exists(manifestPath))
                {
                    continue;
                }

                ModInstallTransaction? transaction = JsonSerializer.Deserialize<ModInstallTransaction>(File.ReadAllText(manifestPath));
                if (transaction is null)
                {
                    continue;
                }

                long size = GetDirectorySize(directory);
                string mods = string.Join(", ", transaction.Entries.Select(entry => Path.GetFileName(entry.TargetPath)).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase).Take(5));
                if (transaction.Entries.Count > 5)
                {
                    mods += T("ProductivityFeatures.AndMore");
                }
                result.Add(new InstallBackupDisplayItem(directory, transaction.Description, transaction.CreatedAtUtc, string.IsNullOrWhiteSpace(mods) ? T("ProductivityFeatures.NoModRecorded") : mods, size));
            }
            catch (Exception ex)
            {
                _log("Read install backup", ex);
            }
        }

        return result.OrderByDescending(item => item.CreatedAt).ToList();
    }

    /// <summary>Restores a backup after a confirmation; the lists are scanned again.</summary>
    public async Task RestoreBackupAsync(string backupPath)
    {
        try
        {
            if (!Directory.Exists(backupPath))
            {
                return;
            }

            if (!await services.Dialogs.DangerConfirmAsync(T("ProductivityFeatures.RestoreInstallBackup"), T("ProductivityFeatures.RestoringThisBackupReplacesTheCurrent"), T("Dialogs.Restore")))
            {
                return;
            }

            bool restored = false;
            _setWorkspaceBusy(true);
            try
            {
                restored = await RollbackConfirmedAsync(backupPath, onlyWhileLast: false);
            }
            catch (Exception ex)
            {
                await services.Dialogs.MessageAsync(T("ProductivityFeatures.RestoreFailed"), T("ProductivityFeatures.FailedToRestoreBackup") + ex.Message);
            }
            finally
            {
                _setWorkspaceBusy(false);
            }

            // Unlocked first, like the other actions since #175: lists rebuilt while they are disabled can leave the
            // character rows unclickable.
            if (restored)
            {
                await services.Workspace.RefreshListsAsync();
                await RefreshBackupListAsync();
                services.Status.Notify(T("ProductivityFeatures.BackupRestored"));
            }
        }
        catch (Exception ex)
        {
            _reportBackupFailure("OnRestoreInstallBackupClicked", ex);
        }
    }

    /// <summary>
    /// An undo or a restore the user confirmed, with its loader folder taken like for any change (OV-13): a random Mod may
    /// be coming by itself. False, and the user told, when something else changes that folder.
    /// </summary>
    /// <param name="onlyWhileLast">An undo of the last change: refused when another change was made since the user was asked.</param>
    internal async Task<bool> RollbackConfirmedAsync(string transactionPath, bool onlyWhileLast)
    {
        ModInstallTransaction transaction = await Task.Run(() => WithLocalizedInstallErrors(() => ModInstallTransactions.ReadManifest(transactionPath)));
        string target = services.Repositories.Items.FirstOrDefault(item => item.Id == transaction.RepositoryId)?.TargetPath ?? string.Empty;
        string refusal = T("Overlay.ToggleBusy");
        using (DeploymentLease? lease = services.DeploymentGate.TryEnter(new DeploymentContext("undo", transaction.RepositoryId, target)))
        {
            if (lease is not null)
            {
                if (!onlyWhileLast || string.Equals(LastTransactionPath, transactionPath, StringComparison.OrdinalIgnoreCase))
                    return await RollbackInstallTransactionAsync(transactionPath, clearLastTransaction: true);
                refusal = T("InstallTransactions.ChangedWhileAsked");
            }
        }
        // With the folder free again: the message stays until it is read, and the game's hotkeys go on meanwhile.
        await services.Dialogs.MessageAsync(T("InstallTransactions.CannotRollBack"), refusal);
        return false;
    }

    private sealed record InstallBackupDisplayItem(
        string Path,
        string Description,
        DateTimeOffset CreatedAt,
        string ModNames,
        long SizeBytes);
}
