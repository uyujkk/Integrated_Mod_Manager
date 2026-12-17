using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

public sealed partial class WorkspacePage
{
    internal CancellationTokenSource? _existingModImportCancellation;
    private bool _existingModImportBusy;

    private void InitializeExistingModImportCommands(StackPanel host)
    {
        var menu = new MenuFlyout();
        var import = new MenuFlyoutItem();
        var undo = new MenuFlyoutItem();
        var recover = new MenuFlyoutItem();
        import.Click += async (_, _) => await _host.RunUiActionAsync("ShowExistingModImportAsync", () => ShowExistingModImportAsync());
        undo.Click += async (_, _) => await _host.RunUiActionAsync("UndoExistingModImportAsync", () => UndoExistingModImportAsync());
        recover.Click += async (_, _) => await _host.RunUiActionAsync("RecoverExistingModImportAsync", () => RecoverExistingModImportAsync());
        menu.Items.Add(import); menu.Items.Add(recover); menu.Items.Add(undo);
        var button = new Button { Content = new FontIcon { Glyph = "\uE8B5", FontSize = 16 }, MinHeight = 34, Flyout = menu };
        ToolTipService.SetToolTip(button, T("ExistingModImport.OrganizeExistingMods"));
        AutomationProperties.SetName(button, T("ExistingModImport.OrganizeExistingMods"));
        AutomationProperties.SetAutomationId(button, "ExistingModImportButton");
        menu.Opening += (_, _) =>
        {
            import.Text = T("ExistingModImport.PreviewAndCopyExistingMods");
            undo.Text = T("ExistingModImport.UndoLastOrganizedImport");
            recover.Text = T("ExistingModImport.CheckInterruptedImport");
            import.IsEnabled = !_existingModImportBusy && !_repositoryWorkspaceBusy;
            undo.IsEnabled = import.IsEnabled && !string.IsNullOrWhiteSpace(_services.Online.Preferences.LastImportManifest)
                && File.Exists(_services.Online.Preferences.LastImportManifest);
            recover.IsEnabled = import.IsEnabled && HasExistingImportRecords();
        };
        host.Children.Add(button);
    }

    private async Task ShowExistingModImportAsync()
    {
        if (_existingModImportBusy) return;
        WorkspaceRepository? repository = _services.Repositories.Selected;
        if (repository is null || !Directory.Exists(repository.SourcePath)) return;
        OnlineDownloadContext context = OnlineDownloadService.CaptureOnlineDownloadContext(repository);
        string[] characters = Directory.GetDirectories(context.RepositoryPath).OrderBy(Path.GetFileName).ToArray();
        if (characters.Length == 0)
        {
            await ShowMessageAsync(T("ExistingModImport.CreateACharacterFolderInThis"), T("ExistingModImport.ChooseATargetCharacter"));
            return;
        }
        if (await ExistingModImportDialogs.ChooseAsync(_services, characters, _services.Workspace.Characters.Selected?.Path, () => _services.Dialogs.PickFolderAsync()) is not { } chosen) return;
        (string source, string destination) = chosen;
        _existingModImportBusy = true;
        using var cancellation = new CancellationTokenSource();
        _existingModImportCancellation = cancellation;
        try
        {
            ExistingModImportPlan plan = await Task.Run(() => ExistingModImportService.Preview(source, destination, cancellation.Token));
            if (plan.Items.Length == 0)
            {
                await ShowMessageAsync(T("ExistingModImport.NoImmediateSubfoldersContainingINIFiles"), T("ExistingModImport.NoImportCandidates"));
                return;
            }
            long bytes = plan.Items.Sum(item => item.Snapshot.Files.Sum(file => file.Length));
            if (!await ExistingModImportDialogs.PreviewAsync(_services, plan, destination, OnlineDownloadService.FormatFileSize(bytes), _host.Root.ActualHeight)) return;
            string manifest = Path.Combine(_services.Workspace.ExistingImportRecordsRoot, Guid.NewGuid().ToString("N") + ".json");
            // The undo entry moves to this import only once it has a copy to undo: one that stops before its first
            // copy no longer replaces the previous import's undo (external review P2-26).
            void UseForUndo()
            {
                if (string.Equals(_services.Online.Preferences.LastImportManifest, manifest, StringComparison.OrdinalIgnoreCase)) return;
                _services.Online.Preferences.LastImportManifest = manifest;
                _host.SaveShellConfig();
            }
            (ContentDialog operation, TextBlock status) = ExistingModImportDialogs.Progress(_services, cancellation);
            Task<ContentDialogResult> shown = _services.Dialogs.ShowAsync(operation);
            try
            {
                await Task.Run(() => ExistingModImportService.ExecuteAsync(plan, manifest,
                    (done, total) => DispatcherQueue.TryEnqueue(() =>
                    {
                        status.Text = T("ExistingModImport.CopiedMods", done, total);
                        if (done == 1) UseForUndo();
                    }), cancellation.Token));
            }
            finally
            {
                _services.Dialogs.Close(operation);
                await shown;
                if (await Task.Run(() => HasImportOutputs(manifest))) UseForUndo();
            }
            if (_services.Repositories.Selected?.Id == context.RepositoryId) await RefreshListsAsync();
            ShowAppNotification(T("ExistingModImport.Imported"));
        }
        catch (OperationCanceledException)
        {
            if (!_services.IsClosing) await ShowMessageAsync(T("ExistingModImport.ImportCanceledCompletedCopiesRemainAnd"), T("ExistingModImport.ImportCanceled"));
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Organize existing Mods", ex);
            if (!_services.IsClosing) await ShowMessageAsync(T("ExistingModImport.ImportDidNotFinish") + ex.Message
                + T("ExistingModImport.UseUndoForCompletedCopiesSource"), T("ExistingModImport.OrganizedImport"));
        }
        finally { _existingModImportCancellation = null; _existingModImportBusy = false; }
    }

    private async Task UndoExistingModImportAsync()
    {
        string? manifest = _services.Online.Preferences.LastImportManifest;
        WorkspaceRepository? repository = _services.Repositories.Selected;
        if (_existingModImportBusy || manifest is null || repository is null) return;
        try
        {
            if (!PathSafety.IsStrictlyInside(manifest, _services.Workspace.ExistingImportRecordsRoot))
                throw new InvalidDataException("Import record is outside the application records folder.");
            var record = RecoveryJsonFile.Read<ExistingModImportManifest>(manifest);
            if (!OnlineDownloadService.IsPathInsideDirectory(record.DestinationRoot, repository.SourcePath))
                throw new InvalidDataException(T("ExistingModImport.SwitchToTheOriginalRepositoryBefore"));
            if (!await ExistingModImportDialogs.ConfirmUndoAsync(_services)) return;
            _existingModImportBusy = true;
            // A copy the loader folder links to is kept: removing it would leave the link broken (external review P2-25).
            string loaderRoot = (repository.TargetPath ?? string.Empty).Trim();
            Func<string, bool> isDeployed = path => loaderRoot.Length > 0 && Directory.Exists(loaderRoot)
                && DirectoryLinkDeployment.FindLinksTargeting(path, loaderRoot).Count > 0;
            ExistingModImportUndoResult result = await Task.Run(() => ExistingModImportService.Undo(manifest, record.DestinationRoot, isDeployed));
            await RefreshListsAsync();
            string details = T("ExistingModImport.RemovedUnchangedCopiesPreservedModifiedOr", result.Removed.Length, result.Preserved.Length)
                + "\n" + string.Join("\n", result.Preserved);
            if (result.Deployed is { Length: > 0 } deployedCopies)
                details += "\n\n" + T("ExistingModImport.KeptBecauseDeployed", string.Join("\n", deployedCopies));
            if (result.LeftAside is { Length: > 0 } leftAside)
                details += "\n\n" + T("ExistingModImport.PartlyRemoved", string.Join("\n", leftAside));
            await ShowMessageAsync(details, T("ExistingModImport.UndoResult"));
        }
        catch (Exception ex) { await _services.OnlineDownloads.ReportOnlineActionErrorAsync(ex.Message, T("ExistingModImport.CannotUndoImport"), ex); }
        finally { _existingModImportBusy = false; }
    }

    // Whether an import record holds a copy an undo could remove.
    private static bool HasImportOutputs(string manifest)
    {
        try { return File.Exists(manifest) && RecoveryJsonFile.Read<ExistingModImportManifest>(manifest).Outputs is { Count: > 0 }; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { return false; }
    }

    private async Task RecoverExistingModImportAsync()
    {
        WorkspaceRepository? repository = _services.Repositories.Selected;
        if (_existingModImportBusy || repository is null) return;
        _existingModImportBusy = true;
        try
        {
            var candidates = await Task.Run(() => _services.Workspace.FindInterruptedImports(repository.SourcePath));
            if (candidates.Length == 0)
            {
                await ShowMessageAsync(T("ExistingModImport.NoInterruptedImportsNeedReviewIn"), T("ExistingModImport.ImportRecoveryCheck"));
                return;
            }
            if (await ExistingModImportDialogs.ChooseInterruptedAsync(_services, candidates) is not { } manifest) return;
            if (!OnlineDownloadService.IsPathInsideDirectory(manifest, _services.Workspace.ExistingImportRecordsRoot)) throw new InvalidDataException("Import record is outside the application records folder.");
            var record = RecoveryJsonFile.Read<ExistingModImportManifest>(manifest);
            if (!OnlineDownloadService.IsPathInsideDirectory(record.DestinationRoot, repository.SourcePath))
                throw new InvalidDataException(T("ExistingModImport.SwitchToTheOriginalRepositoryTo"));
            ExistingModImportRecoveryResult result = await Task.Run(() => ExistingModImportService.Recover(manifest, record.DestinationRoot));
            if (result.Recovered.Length > 0) { _services.Online.Preferences.LastImportManifest = manifest; _host.SaveShellConfig(); }
            await RefreshListsAsync();
            await ShowMessageAsync(T("ExistingModImport.RegisteredCompleteCopiesPreservedAmbiguousOr", result.Recovered.Length, result.Preserved.Length, result.StagingFolders.Length)
                + "\n" + string.Join("\n", result.Preserved.Concat(result.StagingFolders)), T("ExistingModImport.ImportRecoveryCheck"));
        }
        catch (Exception ex) { _host.LogApplicationIssue("Recover organized import", ex); await _services.OnlineDownloads.ReportOnlineActionErrorAsync(ex.Message, T("ExistingModImport.CannotInspectImportRecord"), ex); }
        finally { _existingModImportBusy = false; }
    }

    private bool HasExistingImportRecords()
    {
        try { return Directory.Exists(_services.Workspace.ExistingImportRecordsRoot) && Directory.EnumerateFiles(_services.Workspace.ExistingImportRecordsRoot, "*.json").Any(); }
        catch (Exception ex) { _host.LogApplicationIssue("Find import recovery records", ex); return false; }
    }
}
