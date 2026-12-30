using System.ComponentModel;
using IntegratedModManager.Core.Updates;
using Microsoft.UI.Xaml;

namespace ModFolderCopier.WinUI;

// The window's side of the Updates page (Pages/UpdatesPage.xaml): it writes the tracked Mods, statuses,
// rollback and backups into UpdatesViewModel, applies the settings changed there and answers the
// page's requests. The navigation badge follows the view model's update count.
public sealed partial class MainWindow
{
    private UpdatesViewModel UpdatesView => _services.Updates;

    private void InitializeUpdatesHost()
    {
        UpdatesView.ActionRequested += OnUpdatesActionRequested;
        UpdatesView.PropertyChanged += OnUpdatesViewChanged;
        _services.Downloads.IsRetryBlocked = () => _services.OnlineDownloads.DownloadActions.IsPreparing;
        // The navigation shows the running downloads; the Updates page lists the finished ones itself.
        _services.Downloads.Changed += (_, _) =>
        {
            RefreshNavTasks();
            if (NavTasksFlyout.IsOpen) FillNavTasksPanel();
        };
    }

    // Writes the window's state into the page's view model; the page shows it again.
    private void RefreshUpdatesPane()
    {
        _isApplyingConflictDetection = true;
        UpdatesView.ConflictDetection = _shell.EnableConflictDetection;
        UpdatesView.AllowBothLoaders = _shell.AllowBothEndfieldLoaders;
        _isApplyingConflictDetection = false;
        RefreshBackupManagerText();
        _ = _services.Install.RefreshBackupListAsync();
        RefreshConfigurationProfiles();
        RefreshDownloadTaskCenter();
        UpdatesView.IsCheckingModUpdates = _services.Tracking.IsChecking;
        UpdatesView.SetReplacing(_services.Tracking.InProgress);

        if (_modUpdateStatus is null)
        {
            SetModUpdateStatus(M("Updates.TrackedModsNotCheckedYet"));
        }
        else
        {
            UpdatesView.ModUpdateStatus = T(_modUpdateStatus);
        }

        string lastCheckedText = _services.Tracking.LastCheckUtc.HasValue
            ? _services.Tracking.LastCheckUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : T("Updates.NotCheckedYet");
        int trackedCount = _services.Tracking.Origins.Count;
        int updateCount = _services.Tracking.Results.Count(item => item.HasUpdate && IsTracked(item));
        UpdatesView.TrackedSummary = T("Updates.TrackedModsLastCheckedUpdatesAvailable", trackedCount, lastCheckedText, updateCount);

        PopulateModUpdateIntervalOptions();
        UpdatesView.SetTrackedMods(BuildTrackedModRows());
        UpdatesView.NotifyRefreshed();
    }

    // One row per tracked Mod as tracked now (review finding 16): its check result when the last check covered this
    // record (same folder and item), otherwise the bare record as not checked. A result whose Mod is no longer tracked
    // is not shown, and a Mod tracked after the check shows as not checked.
    private List<TrackedModRow> BuildTrackedModRows()
    {
        var results = new Dictionary<string, TrackedModUpdateResult>(StringComparer.OrdinalIgnoreCase);
        foreach (TrackedModUpdateResult result in _services.Tracking.Results) results.TryAdd(result.Path, result);
        return [.. _services.Tracking.Origins.Values.Select(origin =>
            results.TryGetValue(origin.Path, out TrackedModUpdateResult? result) && ModTrackingService.Covers(result, origin)
                ? Row(result, UpdatesListPolicy.Status(true, result.CheckFailed, result.HasUpdate))
                : NotChecked(origin))];

        TrackedModRow NotChecked(IntegratedModManager.Core.Configuration.TrackedModOrigin origin) => Row(new TrackedModUpdateResult
        {
            Path = origin.Path,
            Title = origin.Title,
            ProfileUrl = origin.ProfileUrl,
            PreviewUrl = origin.PreviewUrl,
            ItemId = origin.ItemId,
            LastKnownUpdatedAt = origin.LastKnownUpdatedAt,
            LatestUpdatedAt = origin.LastKnownUpdatedAt
        }, TrackedModStatus.NotChecked);

        TrackedModRow Row(TrackedModUpdateResult result, TrackedModStatus status) => new(
            result.Title, result.Path, result.ProfileUrl, result.PreviewUrl, result.BackupPath,
            result.LastKnownUpdatedAt, result.LatestUpdatedAt, result.HasUpdate, status,
            result.Status is null ? null : T(result.Status), result);
    }

    private bool IsTracked(TrackedModUpdateResult result)
        => _services.Tracking.Origins.TryGetValue(result.Path, out IntegratedModManager.Core.Configuration.TrackedModOrigin? origin)
            && ModTrackingService.Covers(result, origin);

    private bool _isApplyingConflictDetection;

    private async void OnUpdatesViewChanged(object? sender, PropertyChangedEventArgs e)
    {
        try
        {
            switch (e.PropertyName)
            {
                case nameof(UpdatesViewModel.AvailableUpdateCount):
                    RefreshUpdatesNavBadge();
                    break;
                case nameof(UpdatesViewModel.View):
                    if (!_shell.RestoringUpdatesView) SaveShellConfig();
                    break;
                case nameof(UpdatesViewModel.ModUpdateIntervalIndex):
                    if (_isApplyingModUpdateIntervalSelection) return;
                    _shell.ModUpdateCheckInterval = (UpdateCheckInterval)UpdatesView.ModUpdateIntervalIndex;
                    SaveShellConfig();
                    break;
                case nameof(UpdatesViewModel.ConflictDetection):
                    if (_isApplyingConflictDetection) return;
                    _shell.EnableConflictDetection = UpdatesView.ConflictDetection;
                    SaveShellConfig();
                    break;
                case nameof(UpdatesViewModel.AllowBothLoaders):
                    if (_isApplyingConflictDetection) return;
                    _shell.AllowBothEndfieldLoaders = UpdatesView.AllowBothLoaders;
                    SaveShellConfig();
                    break;
                case nameof(UpdatesViewModel.BackupLimitGb):
                    if (_isApplyingBackupLimitSetting) return;
                    _shell.InstallBackupLimitGb = UpdatesView.BackupLimitGb;
                    SaveShellConfig();
                    await Task.Run(() => _services.Install.PruneInstallTransactionsByStorageLimit(null));
                    await Task.Run(_services.Storage.PruneOldMods);
                    await _services.Install.RefreshBackupListAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            ReportUiActionFailure("OnUpdatesViewChanged " + e.PropertyName, ex);
        }
    }

    private async void OnUpdatesActionRequested(object? sender, UpdatesActionRequest request)
    {
        var args = new RoutedEventArgs();
        switch (request.Action)
        {
            case UpdatesAction.CheckModUpdates: OnCheckModUpdatesClicked(this, args); break;
            case UpdatesAction.DownloadAndReplace when request.Item is TrackedModUpdateResult result:
                await RunUiActionAsync("Download and replace Mod", () => _services.Tracking.DownloadAndReplaceTrackedModAsync(result));
                break;
            case UpdatesAction.OpenModPage:
                await RunUiActionAsync("OpenExternalUrlAsync", () => OpenExternalUrlAsync(request.Item as string ?? string.Empty, T("Common.OpenPageFailed")));
                break;
            case UpdatesAction.OpenOldBackup: OpenDirectory(request.Item as string, T("Updates.OldBackup")); break;
            case UpdatesAction.RemoveTracking when request.Item is TrackedModUpdateResult result:
                await RunUiActionAsync("_onlineView.RemoveTrackedModRecordAsync", () => RemoveTrackedModRecordAsync(result));
                break;
            case UpdatesAction.BrowseOnline: OnOnlineNavClicked(this, args); break;
            case UpdatesAction.ClearFinishedDownloads: OnClearDownloadTasksClicked(this, args); break;
            case UpdatesAction.DownloadTaskAction when request.Item is DownloadTaskItem task: await RunDownloadTaskActionAsync(task); break;
            case UpdatesAction.RollbackLastInstall: OnRollbackLastInstallClicked(this, args); break;
            case UpdatesAction.OpenCombinationPresets: OnOpenCombinationPresetsClicked(this, args); break;
            case UpdatesAction.RefreshBackups: OnRefreshBackupsClicked(this, args); break;
            case UpdatesAction.RestoreBackup when request.Item is string path: await _services.Install.RestoreBackupAsync(path); break;
        }
    }

    private async void OnRollbackLastInstallClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            // The change the user is asked about; another one may be made meanwhile.
            string? asked = _services.Install.LastTransactionPath;
            if (string.IsNullOrWhiteSpace(asked) || !Directory.Exists(asked))
            {
                RefreshConfigurationProfiles();
                return;
            }

            if (!await ShowDangerConfirmAsync(
                T("InstallTransactions.UndoTheMostRecentModCopy"),
                T("InstallTransactions.UndoModChange"), T("Dialogs.Undo")))
            {
                return;
            }

            bool rolledBack = false;
            _workspaceView?.SetBusyState(true);
            try
            {
                rolledBack = await _services.Install.RollbackConfirmedAsync(asked, onlyWhileLast: true);
            }
            catch (Exception ex)
            {
                await ShowMessageAsync(T("InstallTransactions.RollbackFailed") + ex.Message, T("InstallTransactions.CannotRollBack"));
            }
            finally
            {
                _workspaceView?.SetBusyState(false);
                RefreshConfigurationProfiles();
            }

            if (rolledBack)
            {
                await RefreshListsAsync();
                ShowAppNotification(T("InstallTransactions.Restored"));
            }
        }
        catch (Exception ex)
        {
            ReportUiActionFailure("OnRollbackLastInstallClicked", ex);
        }
    }

    // Moved from the Online page (stage J finish, step 5): an Updates page action.
    private async Task RemoveTrackedModRecordAsync(TrackedModUpdateResult result)
    {
        bool confirmed = await ShowDangerConfirmAsync(
            T("OnlineDownloadFlow.RemoveTheUpdateTrackingRecordFor", result.Title),
            T("OnlineDownloadFlow.RemoveTracking"), T("Dialogs.Remove"));
        if (!confirmed)
        {
            return;
        }

        _services.Tracking.Remove(result.Path);
        SaveConfig();
        SaveShellConfig();
        SetModUpdateStatus(M("Updates.TrackingRemoved", result.Title));
        RefreshUpdatesPane();
    }
}
