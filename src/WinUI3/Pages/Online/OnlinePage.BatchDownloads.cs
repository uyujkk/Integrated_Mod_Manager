using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

public sealed partial class OnlinePage
{
    private sealed record PreparedSavedDownload(OnlineModCard Mod, IReadOnlyCollection<string> Aliases, string? Error);

    private async Task PrepareSavedBatchAsync(OnlineSavedMod[] saved, WorkspaceRepository repository)
    {
        if (_services.OnlineDownloads.DownloadActions.IsPreparing || saved.Length == 0) return;
        if (!_services.Downloads.JournalAvailable)
        { await ShowMessageAsync(T("BatchDownloads.TheDownloadRecordIsUnreadableAnd"), T("BatchDownloads.CannotDownloadBatch")); return; }
        var context = OnlineDownloadService.CaptureOnlineDownloadContext(repository);
        string contextKey = GetOnlineDetailContextKey();
        bool endfield = _services.OnlineSource.IsEndfield(repository);
        if (!Directory.Exists(context.RepositoryPath))
        { await ShowMessageAsync(T("BatchDownloads.TheRepositoryFolderIsUnavailableCorrect"), T("BatchDownloads.CannotDownloadBatch")); return; }
        using var cancellation = new CancellationTokenSource();
        (ContentDialog progressDialog, TextBlock progress) = BatchDownloadDialogs.Preparing(_services);
        bool prepared = false;
        progressDialog.Closing += (_, _) => { if (!prepared) cancellation.Cancel(); };
        var showing = _services.Dialogs.ShowAsync(progressDialog);
        var rows = new List<PreparedSavedDownload>();
        try
        {
            foreach (var item in saved.DistinctBy(item => OnlineDownloadService.GetOnlineDownloadIdentity(item.Mod)))
            {
                cancellation.Token.ThrowIfCancellationRequested();
                progress.Text = T("BatchDownloads.Reading", rows.Count + 1, saved.Length, item.Mod.Title);
                try
                {
                    if (item.RepositoryId != context.RepositoryId || !string.Equals(item.RepositoryPath.TrimEnd('\\', '/'), context.RepositoryPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(T("BatchDownloads.TheSavedRepositoryPathHasChanged"));
                    if (item.Mod.ItemId <= 0)
                        throw new InvalidDataException(T("BatchDownloads.TheSiteEntryIDIsMissing"));
                    var mod = await _services.OnlineDownloads.RefreshOnlineModDownloadInfoAsync(item.Mod, endfield, cancellation.Token, requireDownloadInfo: true);
                    // A batch has one destination; what is for the other loader is downloaded on its own, where it can be asked.
                    // In the EFF repository what is for EFMI is converted for it.
                    bool fits = !endfield || _services.OnlineDownloads.ConvertsByItself
                        || ModLoaderDetection.Fits(_services.OnlineDownloads.Loaders.KindOf(mod.ItemId) ?? ModLoaderKind.Unknown, repository.IsEff);
                    rows.Add(new(mod, _services.OnlineDownloads.GetCharacterFolderAliases(mod).ToArray(),
                        fits ? null : T(repository.IsEff ? "Eff.BatchIsEfmi" : "Eff.BatchIsEff")));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { rows.Add(new(item.Mod, [], ex.Message)); }
            }
            prepared = true;
        }
        catch (OperationCanceledException) { }
        finally { _services.Dialogs.Close(progressDialog); await showing; }
        if (!prepared || cancellation.IsCancellationRequested || _services.IsClosing || contextKey != GetOnlineDetailContextKey()) return;

        string[] folders = Directory.GetDirectories(context.RepositoryPath).Order(StringComparer.CurrentCultureIgnoreCase).Prepend(context.RepositoryPath).ToArray();
        var reviewRows = new List<BatchDownloadDialogs.Row>();
        foreach (var data in rows)
        {
            var candidates = OnlineDownloadSelectionPolicy.OrderForManualSelection(data.Mod.DownloadFiles).Where(candidate => candidate.IsSupportedArchive).ToArray();
            if (candidates.Length == 0 && data.Mod.DownloadFiles.Count == 0 && _services.Install.IsSupportedArchiveFile(data.Mod.DownloadFileName) && !string.IsNullOrWhiteSpace(data.Mod.DownloadUrl))
                candidates = [new OnlineDownloadCandidate { FileId = data.Mod.DownloadFileId, FileName = data.Mod.DownloadFileName, DownloadUrl = data.Mod.DownloadUrl, IsSupportedArchive = true }];
            var files = candidates.Select(candidate => (candidate.FileName + (candidate.IsArchived ? T("BatchDownloads.Archived") : ""), candidate)).ToArray();
            bool active = _services.OnlineDownloads.DownloadActions.IsActive(context, OnlineDownloadService.GetOnlineDownloadIdentity(data.Mod));
            bool enabled = data.Error is null && candidates.Length > 0 && !active;
            bool isChecked = data.Error is null && candidates.Length > 0 && !active;
            var options = folders.Select(path => (path == context.RepositoryPath ? T("BatchDownloads.RepositoryRoot") : Path.GetFileName(path), (object)path)).ToList();
            // Issue #6: reuse a matching character folder, or offer to create one; nothing is created until approval.
            CharacterFolderPlan? folderPlan = data.Error is null ? _services.OnlineDownloads.PlanCharacterFolder(data.Mod, context.RepositoryPath, data.Aliases) : null;
            string? preferred = folderPlan?.Action == CharacterFolderAction.UseExisting ? folderPlan.Path : null;
            int createIndex = -1;
            if (folderPlan?.Action == CharacterFolderAction.Create)
            {
                options.Insert(1, (T("BatchDownloads.New", Path.GetFileName(folderPlan.Path)), new OnlineDownloadService.NewCharacterFolderChoice(folderPlan.Path!)));
                createIndex = 1;
            }
            string folderKey = OnlineDownloadService.DownloadFolderKey(context, data.Mod);
            bool usesRemembered = false;
            if (_services.Online.Preferences.RememberDownloadFolders && _services.Online.Preferences.DownloadFolders.TryGetValue(folderKey, out var remembered) && _services.OnlineDownloads.IsUsableRememberedFolder(remembered, context))
            {
                preferred = remembered;
                usesRemembered = true;
                if (!folders.Contains(remembered, StringComparer.OrdinalIgnoreCase)) options.Add((remembered, remembered));
            }
            int folderIndex = options.FindIndex(option => string.Equals(option.Item2 as string, preferred, StringComparison.OrdinalIgnoreCase));
            if (folderIndex < 0) folderIndex = usesRemembered || createIndex < 0 ? 0 : createIndex;
            string? note = null;
            if (folderPlan is { Action: not CharacterFolderAction.UseExisting })
            {
                string character = _services.OnlineDownloads.GetOnlineCharacterDisplayName(data.Mod.CharacterName);
                note = folderPlan.Action == CharacterFolderAction.Create
                    ? T("BatchDownloads.CreatedAfterApproval", folderPlan.Path)
                    : _services.OnlineDownloads.CharacterFolderReasonText(folderPlan, character);
            }
            reviewRows.Add(new BatchDownloadDialogs.Row(data, data.Mod.Title, data.Mod.Title + (active ? T("BatchDownloads.TaskActive") : ""), data.Error,
                enabled, isChecked, files, options, folderIndex, note));
        }
        if (await BatchDownloadDialogs.ReviewAsync(_services, context.RepositoryName, context.RepositoryPath, reviewRows,
                (key, file) => _services.OnlineDownloads.GetOnlineDuplicateKind(((PreparedSavedDownload)key).Mod, file, context), GetAppThemeBrush("AppNavSelectedBorderBrush"),
                _host.Root.ActualWidth, _host.Root.ActualHeight, !repository.IsEff && _services.Plugins.CanConvertIn(repository), _services.OnlineDownloads.ConvertsByItself) is not { } review
            || _services.IsClosing || contextKey != GetOnlineDetailContextKey()) return;
        var chosen = review.Rows.Select(plan => (Data: (PreparedSavedDownload)plan.Key, plan.File, Choice: plan.Folder)).ToArray();
        if (chosen.Any(plan => plan.Choice is string folder && !_services.OnlineDownloads.IsUsableRememberedFolder(folder, context)))
        { await ShowMessageAsync(T("BatchDownloads.ADestinationIsNoLongerAvailable"), T("BatchDownloads.DestinationChanged")); return; }
        if (!review.AllowDuplicates && chosen.Any(plan => _services.OnlineDownloads.GetOnlineDuplicateKind(plan.Data.Mod, plan.File, context) != OnlineDuplicateKind.None)) return;
        // What the conversions need is asked for once, before the downloads.
        if (review.Convert && await _services.OnlineDownloads.PrepareConversionAsync(context) is null) return;
        var forEfmi = new HashSet<PreparedSavedDownload>();
        if (_services.OnlineDownloads.ConvertsByItself)
            foreach (var plan in chosen)
                if (await _services.OnlineDownloads.LoaderOfAsync(plan.Data.Mod, plan.File, CancellationToken.None) == ModLoaderKind.Efmi) forEfmi.Add(plan.Data);
        OnlineDownloadContext? source = forEfmi.Count > 0 ? await _services.OnlineDownloads.PrepareConversionAsync(context) : null;
        if (_services.IsClosing || contextKey != GetOnlineDetailContextKey() || forEfmi.Count > 0 && source is null) return;
        // Only approved rows create folders; Mods of the same character share one creation.
        var created = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var choice in chosen.Select(plan => plan.Choice).OfType<OnlineDownloadService.NewCharacterFolderChoice>().DistinctBy(choice => choice.Path, StringComparer.OrdinalIgnoreCase))
                created[choice.Path] = CharacterFolderPlanner.CreatePlannedFolder(context.RepositoryPath, choice.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowMessageAsync(T("BatchDownloads.CouldNotCreateACharacterFolder") + ex.Message, T("BatchDownloads.DestinationChanged"));
            return;
        }
        var approved = chosen.Select(plan => (plan.Data, plan.File,
            Folder: plan.Choice is OnlineDownloadService.NewCharacterFolderChoice choice ? created[choice.Path] : (string)plan.Choice)).ToArray();
        UiCrashDiagnostics.RecordAction("Batch download confirmed");
        var tasks = new List<Task>();
        foreach (var plan in approved)
        {
            if (_services.IsClosing || contextKey != GetOnlineDetailContextKey()) break;
            if (source is not null && forEfmi.Contains(plan.Data))
            {
                string character = Path.GetRelativePath(context.RepositoryPath, plan.Folder);
                if (character == ".") character = string.Empty;
                else if (character.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(character)) character = Path.GetFileName(plan.Folder);
                tasks.Add(_services.OnlineDownloads.DownloadToConvertAsync(plan.Data.Mod, plan.File, source, character, endfield, plan.Data.Aliases));
                continue;
            }
            tasks.Add(_services.OnlineDownloads.DownloadAndExtractOnlineModAsync(plan.Data.Mod, plan.File, refreshDownloadInfo: false,
                capturedContext: context, capturedEndfieldMetadata: endfield, capturedCharacterAliases: plan.Data.Aliases,
                confirmedDestination: plan.Folder, batchConfirmed: true, convert: review.Convert));
        }
        await Task.WhenAll(tasks);
    }
}
