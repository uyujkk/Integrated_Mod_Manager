using IntegratedModManager.Core.Infrastructure;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// The storage section of the settings: what the backups and caches take, and cleaning them up.
public sealed partial class MainWindow
{
    private int _storageRound;

    private async Task ShowStorageAsync()
    {
        int round = ++_storageRound;
        StorageKind[] kinds = [.. _services.Storage.Kinds];
        // What was there stays until the new sizes are known, so that the bar does not flicker.
        if (SettingsView.Storage.Count == 0)
        {
            SettingsView.StorageTotal = T("Storage.Measuring");
            SettingsView.Storage = [.. kinds.Select(kind => StorageRowOf(kind, null))];
        }
        try
        {
            long[] sizes = await Task.WhenAll(kinds.Select(_services.Storage.MeasureAsync));
            // The language may have changed, or something was cleaned up meanwhile: the newest one shows.
            if (round != _storageRound) return;
            SettingsView.StorageTotal = T("Storage.Total", StorageSizeText.Format(sizes.Sum()));
            SettingsView.Storage = [.. kinds.Zip(sizes, (kind, bytes) => StorageRowOf(kind, bytes))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LogApplicationIssue("Measure the storage", ex); }
    }

    private (string Name, string Hint) StorageTextOf(StorageKind kind) => kind switch
    {
        StorageKind.OldMods => (T("Storage.OldMods"), T("Storage.OldModsHint", _shell.InstallBackupLimitGb)),
        StorageKind.Installs => (T("Storage.Installs"), T("Storage.InstallsHint", _shell.InstallBackupLimitGb)),
        StorageKind.AppUpdates => (T("Storage.AppUpdates"), T("Storage.AppUpdatesHint")),
        StorageKind.Online => (T("Storage.Online"), T("Storage.OnlineHint")),
        _ => (T("Storage.Conversion"), T("Storage.ConversionHint"))
    };

    private StorageRow StorageRowOf(StorageKind kind, long? bytes)
        => new(kind, StorageTextOf(kind).Name, StorageTextOf(kind).Hint, bytes ?? 0, bytes is { } size ? StorageSizeText.Format(size) : T("Storage.Measuring"), T("Storage.Clear"));

    private async Task ClearStorageAsync(StorageKind kind)
    {
        try
        {
            string name = StorageTextOf(kind).Name;
            if (_services.Storage.IsBusy(kind))
            {
                await _services.Dialogs.MessageAsync(name, T("Storage.Busy"));
                return;
            }
            long before = await _services.Storage.MeasureAsync(kind);
            string text = T(kind is StorageKind.Online or StorageKind.Conversion ? "Storage.ConfirmCache" : "Storage.ConfirmBackups", StorageSizeText.Format(before));
            if (!await _services.Dialogs.DangerConfirmAsync(T("Storage.ConfirmTitle", name), text, T("Storage.Clear"))) return;
            // Something may have begun while the question was open.
            if (_services.Storage.IsBusy(kind))
            {
                await _services.Dialogs.MessageAsync(name, T("Storage.Busy"));
                return;
            }
            await _services.Storage.ClearAsync(kind);
            long after = await _services.Storage.MeasureAsync(kind);
            ShowAppNotification(T("Storage.Cleared", StorageSizeText.Format(Math.Max(0, before - after))), InfoBarSeverity.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            LogApplicationIssue("Clean up the storage", ex);
            ShowAppNotification(T("Storage.NotCleared"), InfoBarSeverity.Error, ex);
        }
        await ShowStorageAsync();
    }
}
