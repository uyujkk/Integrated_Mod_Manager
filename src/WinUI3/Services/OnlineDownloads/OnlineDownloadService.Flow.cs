using IntegratedModManager.Core.Archives;
using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Infrastructure;
using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml.Controls;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace ModFolderCopier.WinUI;

// Downloading and extracting an online Mod: the download-and-extract flow, previews, folders (moved from OnlinePage).
internal sealed partial class OnlineDownloadService
{
    internal async Task<OnlineModCard> RefreshOnlineModDownloadInfoAsync(OnlineModCard mod, bool? useEndfieldMetadata = null,
        CancellationToken cancellationToken = default, bool requireDownloadInfo = false)
    {
        try
        {
            OnlineModCard? latestMod = await FetchGameBananaModCardAsyncV2(
                mod.ItemId,
                useEndfieldMetadata: useEndfieldMetadata ?? _services.OnlineSource.IsEndfield(_services.Repositories.Selected),
                cancellationToken: cancellationToken);
            if (latestMod is null)
            {
                if (requireDownloadInfo) throw new InvalidDataException("Download file metadata is unavailable.");
                return mod;
            }

            latestMod.Title = string.IsNullOrWhiteSpace(latestMod.Title) ? mod.Title : latestMod.Title;
            if (IsGenericOnlineCharacterName(latestMod.CharacterName)
                && !IsGenericOnlineCharacterName(mod.CharacterName))
            {
                latestMod.CharacterName = mod.CharacterName;
                latestMod.IsCharacterNameInferred = mod.IsCharacterNameInferred;
            }
            else if (string.IsNullOrWhiteSpace(latestMod.CharacterName))
            {
                latestMod.CharacterName = mod.CharacterName;
            }
            latestMod.RootCategoryName = string.IsNullOrWhiteSpace(latestMod.RootCategoryName) ? mod.RootCategoryName : latestMod.RootCategoryName;
            latestMod.Author = string.IsNullOrWhiteSpace(latestMod.Author) ? mod.Author : latestMod.Author;
            if (latestMod.AuthorId <= 0) latestMod.AuthorId = mod.AuthorId;
            latestMod.ProfileUrl = string.IsNullOrWhiteSpace(latestMod.ProfileUrl) ? mod.ProfileUrl : latestMod.ProfileUrl;
            latestMod.PreviewUrl = string.IsNullOrWhiteSpace(latestMod.PreviewUrl) ? mod.PreviewUrl : latestMod.PreviewUrl;
            latestMod.CategoryId = string.IsNullOrWhiteSpace(latestMod.CategoryId) ? mod.CategoryId : latestMod.CategoryId;
            return latestMod;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch when (!requireDownloadInfo)
        {
            return mod;
        }
    }

    internal static OnlineModCard WithSelectedDownloadFile(OnlineModCard mod, OnlineDownloadCandidate selectedFile)
    {
        return new OnlineModCard
        {
            ItemId = mod.ItemId,
            Title = mod.Title,
            CharacterName = mod.CharacterName,
            CategoryId = mod.CategoryId,
            IsCharacterNameInferred = mod.IsCharacterNameInferred,
            RootCategoryName = mod.RootCategoryName,
            Author = mod.Author,
            AuthorId = mod.AuthorId,
            Likes = mod.Likes,
            Views = mod.Views,
            Downloads = mod.Downloads,
            HotnessScore = mod.HotnessScore,
            FileSizeBytes = selectedFile.FileSizeBytes,
            PreviewUrl = mod.PreviewUrl,
            ProfileUrl = mod.ProfileUrl,
            DownloadUrl = selectedFile.DownloadUrl,
            DownloadFileName = selectedFile.FileName,
            DownloadFileId = selectedFile.FileId,
            DownloadMd5 = selectedFile.Md5,
            DownloadFiles = mod.DownloadFiles,
            HasUpdates = mod.HasUpdates,
            UpdatedAt = mod.UpdatedAt
        };
    }

    internal async Task DownloadAndExtractOnlineModAsync(
        OnlineModCard mod,
        OnlineDownloadCandidate? selectedFile = null,
        bool refreshDownloadInfo = true,
        OnlineDownloadContext? capturedContext = null,
        bool? capturedEndfieldMetadata = null,
        IReadOnlyCollection<string>? capturedCharacterAliases = null,
        string? confirmedDestination = null, bool batchConfirmed = false, bool convert = false)
    {
        WorkspaceRepository? initialRepository = _services.Repositories.Selected;
        OnlineDownloadContext context = capturedContext ?? CaptureOnlineDownloadContext(initialRepository);
        bool useEndfieldMetadata = capturedEndfieldMetadata ?? _services.OnlineSource.IsEndfield(initialRepository);
        IReadOnlyCollection<string> characterAliases = capturedCharacterAliases ?? GetCharacterFolderAliases(mod);
        using OnlineDownloadActionAdapter.Lease? action = DownloadActions.TryBegin(context, GetOnlineDownloadIdentity(mod));
        if (action is null) return;
        try
        {
            RefreshOnlineDetailActionState();
            await DownloadAndExtractOnlineModCoreAsync(mod, selectedFile, refreshDownloadInfo,
                context, useEndfieldMetadata, characterAliases, action, confirmedDestination, batchConfirmed, convert);
        }
        catch (OperationCanceledException) when (action.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Prepare online download", ex);
            await ReportOnlineActionErrorAsync(T("OnlineDownloadFlow.FailedToPrepareDownload") + ex.Message,
                T("Common.OnlineDownloadFailed"), ex);
        }
        finally
        {
            action.Dispose();
            RefreshOnlineDetailActionState();
            if (!_services.IsClosing) RefreshOnlinePaneV2();
        }
    }

    internal async Task DownloadAndExtractOnlineModCoreAsync(
        OnlineModCard mod, OnlineDownloadCandidate? selectedFile, bool refreshDownloadInfo,
        OnlineDownloadContext context, bool useEndfieldMetadata,
        IReadOnlyCollection<string> characterAliases, OnlineDownloadActionAdapter.Lease action,
        string? confirmedDestination = null, bool batchConfirmed = false, bool convert = false)
    {
        action.Token.ThrowIfCancellationRequested();
        // Without the plugin, removed since a download that is repeated, only the download is left.
        if (convert && _services.Plugins.Converter is null) convert = false;
        if (convert && confirmedDestination is null)
        {
            if (await PrepareConversionAsync(context) is not { } source) return;
            context = source;
        }
        OnlineModCard effectiveMod = refreshDownloadInfo
            ? await RefreshOnlineModDownloadInfoAsync(mod, useEndfieldMetadata, action.Token)
            : mod;
        action.Token.ThrowIfCancellationRequested();

        if (confirmedDestination is not null && selectedFile is { FileId.Length: > 0 }
            && !effectiveMod.DownloadFiles.Any(file => file.FileId == selectedFile.FileId))
            throw new InvalidOperationException(T("OnlineDownloadFlow.TheOriginalFileIsNoLonger"));

        OnlineDownloadCandidate? effectiveFile = selectedFile is null
            ? DefaultFileFor(context, effectiveMod.DownloadFiles)
            : effectiveMod.DownloadFiles.FirstOrDefault(file =>
                !string.IsNullOrWhiteSpace(selectedFile.FileId)
                && string.Equals(file.FileId, selectedFile.FileId, StringComparison.Ordinal))
                ?? selectedFile;
        if (effectiveFile is not null)
        {
            effectiveMod = WithSelectedDownloadFile(effectiveMod, effectiveFile);
        }

        if (!IsGenericOnlineCharacterName(effectiveMod.CharacterName))
            characterAliases = characterAliases.Append(effectiveMod.CharacterName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        if (string.IsNullOrWhiteSpace(effectiveMod.DownloadUrl))
        {
            await ShowMessageAsync(
                T("OnlineDownloadFlow.ThisEntryDoesNotHaveA"),
                T("OnlineDownloadFlow.CannotDownload"));
            return;
        }

        // A retry and a batch have their folder already.
        if (confirmedDestination is null && !batchConfirmed)
        {
            if (await RouteByLoaderAsync(effectiveMod, effectiveFile, context, convert, action.Token) is not { } routed) return;
            (context, convert) = routed;
            if (convert && FindDownloaded(effectiveMod, effectiveFile, context) is { } there)
            {
                await ConvertAsync(there, context, PluginRepeat.Skip);
                return;
            }
        }
        if (!batchConfirmed && !await ConfirmOnlineDuplicateAsync(effectiveMod, effectiveFile, context)) return;
        action.Token.ThrowIfCancellationRequested();
        string? selectedFolder = await ResolveOnlineDownloadFolderAsync(effectiveMod, context, characterAliases, confirmedDestination, askWhenKnown: !convert);
        action.Token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(selectedFolder))
        {
            return;
        }

        DownloadTaskItem downloadTask = _services.Downloads.CreateTask(effectiveMod, selectedFolder);
        downloadTask.RetryRequest = new OnlineDownloadRetryRequest(effectiveMod, effectiveFile, context,
            useEndfieldMetadata, characterAliases.ToArray(), selectedFolder, convert);
        action.MarkTaskStarted();
        var session = new OnlineDownloadSession(context, selectedFolder);
        downloadTask.Session = session;
        string? activeExtractFolder = null;
        string? activeTargetFolder = null;
        string? installedFolder = null;
        try
        {
            // Until this task ends, its folder is not renamed: the extraction would create the old path again.
            BeginDownloadInto(selectedFolder);
            activeTargetFolder = selectedFolder;
            _services.Downloads.Persist(required: true);
            RefreshOnlineDetailActionState();
            using IDisposable execution = await _services.Downloads.Scheduler.AcquireAsync(downloadTask.Cancellation.Token);
            ForegroundDownloadTaskId = downloadTask.Id;
            // The picker is finished; a different visible Mod can now start its own task.
            RefreshOnlineDetailActionState();
            _services.Downloads.UpdateTask(downloadTask, DownloadTaskState.Preparing, 0, M("OnlineDownload.ReadingInformation"), forceRefresh: true);
            downloadTask.Cancellation.Token.ThrowIfCancellationRequested();
            OnlineModDetails details = await GetOnlineModDetailsAsync(effectiveMod, downloadTask.Cancellation.Token);

            SetOnlineDownloadProgress(true, 0, T("OnlineDownload.Preparing"), isIndeterminate: true);
            SetOnlineStatus(string.IsNullOrWhiteSpace(details.AccessRequirementSummary)
                ? M("OnlineDownload.Downloading", effectiveMod.Title)
                : M("OnlineDownload.DownloadingWithRequirements", effectiveMod.Title, details.AccessRequirementSummary));

            string archivePath = await DownloadOnlineModArchiveAsync(effectiveMod, selectedFolder, downloadTask, downloadTask.Cancellation.Token, keepUnfinished: true);
            session.RegisterArchive(archivePath);
            string resolvedArchivePath = EnsureDownloadArchiveExtension(archivePath);
            session.RegisterArchive(resolvedArchivePath);
            downloadTask.ArchivePath = resolvedArchivePath;
            if (!_services.Install.IsSupportedArchiveFile(resolvedArchivePath))
            {
                throw new InvalidOperationException(T("OnlineDownloadFlow.TheFileWasDownloadedButIt", Path.GetFileName(resolvedArchivePath)));
            }

            string extractFolder = CreateUniqueExtractionFolder(selectedFolder, effectiveMod.Title, effectiveMod.ItemId);
            // Do not acquire or later delete a pre-existing extraction folder.
            if (File.Exists(extractFolder) || Directory.Exists(extractFolder))
                throw new IOException(T("OnlineDownloadFlow.TheExtractionDestinationAlreadyExistsRetry"));
            BeginExtraction(extractFolder);
            activeExtractFolder = extractFolder;
            Directory.CreateDirectory(extractFolder);
            session.RegisterExtraction(extractFolder);

            downloadTask.DestinationPath = extractFolder;
            _services.Downloads.UpdateTask(downloadTask, DownloadTaskState.Extracting, 92, M("OnlineDownload.Extracting"), forceRefresh: true);
            downloadTask.Cancellation.Token.ThrowIfCancellationRequested();
            await Task.Run(() =>
            {
                _services.Install.ExtractArchiveToDirectory(resolvedArchivePath, extractFolder);
                // The extraction folder is already this Mod's own folder; an archive that
                // brings its own top-level folder would otherwise be nested twice.
                ArchiveImportLayout.HoistSingleTopFolder(extractFolder);
            });
            downloadTask.Cancellation.Token.ThrowIfCancellationRequested();
            PreparedOnlineInstallMetadata prepared = await session.PrepareAndCommitAsync(
                token => PrepareOnlineInstallMetadataAsync(extractFolder, effectiveMod, details, token),
                metadata => CommitOnlineInstallMetadata(extractFolder, metadata),
                downloadTask.Cancellation.Token);
            EndExtraction(activeExtractFolder);
            activeExtractFolder = null;
            installedFolder = extractFolder;
            // A batch does not ask about the loader: one that is for EFF is finished as it is.
            if (convert && await Task.Run(() => ModLoaderDetection.OfFolder(extractFolder)) is ModLoaderKind.Eff or ModLoaderKind.Both) convert = false;
            _services.Downloads.UpdateTask(downloadTask, DownloadTaskState.Completed, 100,
                M(prepared.PersistenceWarning is null ? "OnlineDownload.CompletedAt" : "OnlineDownload.InstalledConfigNotSaved", extractFolder),
                forceRefresh: true);

            // A failed refresh/notification must never turn a committed installation into a
            // failed task or delete it. A changed repository must not receive the old selection.
            try
            {
                WorkspaceRepository? repository = _services.Repositories.Selected;
                if (repository?.Id == context.RepositoryId
                    && string.Equals(repository.SourcePath, context.RepositoryPath, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(context.RepositoryPath)
                    && IsPathInsideDirectory(extractFolder, context.RepositoryPath))
                {
                    bool hadSelectedCharacter = _services.Workspace.Characters.Selected is not null;
                    await _host.RefreshListsAsync();
                    repository = _services.Repositories.Selected;
                    if (repository?.Id == context.RepositoryId
                        && string.Equals(repository.SourcePath, context.RepositoryPath, StringComparison.OrdinalIgnoreCase)
                        && RepositoryWorkspacePolicy.ShouldSelectDownloadedMod(
                            _host.IsRepositoryPageShown,
                            hadSelectedCharacter))
                        _host.SelectSecondLevelByPath(extractFolder);
                }
                SetOnlineStatus(M("OnlineDownload.ExtractedTo", extractFolder));
                _host.RefreshUpdatesPane();
                ShowAppNotification(T(convert ? "OnlineDownload.CompletedConverting" : "OnlineDownload.Completed", effectiveMod.Title));
                if (prepared.PersistenceWarning is not null)
                    await ShowMessageAsync(T("OnlineDownloadFlow.TheModIsInstalledButIts"),
                        T("OnlineDownloadFlow.TrackingRecordNotSaved"));
            }
            catch (Exception refreshException)
            {
                _host.LogApplicationIssue("Refresh after online installation", refreshException);
            }
        }
        catch (OperationCanceledException)
        {
            CleanupOnlineDownload(session, canceled: true);
            // Whoever cancels does not want it. When the app closes, what is there waits for the next start.
            if (!_services.IsClosing) UnfinishedDownload.Discard(selectedFolder, effectiveMod.DownloadUrl);
            _services.Downloads.UpdateTask(downloadTask, DownloadTaskState.Canceled, downloadTask.Progress, M("OnlineDownload.TaskCanceled"), forceRefresh: true);
            SetOnlineStatus(M("OnlineDownload.Canceled"));
        }
        catch (Exception ex)
        {
            CleanupOnlineDownload(session, canceled: false);
            _services.Downloads.UpdateTask(downloadTask, DownloadTaskState.Failed, downloadTask.Progress, M("OnlineDownload.TaskFailed", ex.Message), forceRefresh: true);
            SetOnlineStatus(M("OnlineDownload.DownloadOrExtractFailed"));
            string message = ex.Message;
            if (ex is InvalidDataException or IOException)
            {
                if (message.Contains("End of Central Directory", StringComparison.OrdinalIgnoreCase))
                {
                    message = T("OnlineDownloadFlow.TheDownloadedFileIsNotA");
                }
            }

            string failedArchiveName = Path.GetFileName(downloadTask.ArchivePath);
            _services.Downloads.UpdateTask(downloadTask, DownloadTaskState.Failed, downloadTask.Progress,
                M("OnlineDownload.FailedWithReason", failedArchiveName, message), forceRefresh: true);
            ShowAppNotification(T("OnlineDownload.Failed", effectiveMod.Title), InfoBarSeverity.Error);
        }
        finally
        {
            EndExtraction(activeExtractFolder);
            EndDownloadInto(activeTargetFolder);
            if (!_services.IsClosing && string.Equals(ForegroundDownloadTaskId, downloadTask.Id, StringComparison.Ordinal))
            {
                ForegroundDownloadTaskId = null;
                SetOnlineDownloadProgress(false, 0, string.Empty);
            }
            if (!_services.IsClosing && !_services.Downloads.Tasks.Any(task => DownloadProgressPolicy.IsActive(task.State)))
            {
                ForegroundDownloadTaskId = null;
                SetOnlineDownloadProgress(false, 0, string.Empty);
            }
            try { if (!_services.IsClosing) RefreshOnlinePaneV2(); }
            catch (Exception refreshException) { _host.LogApplicationIssue("Refresh online task UI", refreshException); }
        }
        // Only now: what it may have to ask must not hold up the other downloads.
        if (convert && installedFolder is not null) await ConvertAsync(installedFolder, context, PluginRepeat.Another);
    }

    internal async Task<string> DownloadOnlineModArchiveAsync(
        OnlineModCard mod,
        string destinationFolder,
        DownloadTaskItem downloadTask,
        CancellationToken cancellationToken,
        bool keepUnfinished = false)
    {
        var service = new OnlineArchiveDownloadService(_host.Http);
        try
        {
            OnlineArchiveDownloadResult result = await service.DownloadAsync(
                new(mod.DownloadUrl!, mod.ProfileUrl, mod.DownloadFileName, mod.Title, mod.ItemId, mod.FileSizeBytes, mod.DownloadMd5, keepUnfinished),
                destinationFolder,
                progress => DispatcherQueue.TryEnqueue(() =>
                {
                    if (downloadTask.State is not (DownloadTaskState.Preparing or DownloadTaskState.Downloading)) return;
                    downloadTask.HasKnownTotalLength = progress.TotalBytes > 0;
                    string currentSize = FormatFileSize(progress.BytesRead);
                    string totalSize = progress.TotalBytes > 0 ? FormatFileSize(progress.TotalBytes) : "?";
                    UiMessage downloadStatus = M("OnlineDownload.Progress", currentSize, totalSize);
                    if (string.Equals(ForegroundDownloadTaskId, downloadTask.Id, StringComparison.Ordinal))
                        SetOnlineDownloadProgress(true, progress.Percent, T(downloadStatus),
                            isIndeterminate: progress.TotalBytes <= 0);
                    _services.Downloads.UpdateTask(downloadTask, DownloadTaskState.Downloading,
                        Math.Min(90, progress.Percent * 0.9), downloadStatus, forceRefresh: true);
                }),
                cancellationToken);
            downloadTask.ArchivePath = result.ArchivePath;
            return result.ArchivePath;
        }
        catch (OnlineArchiveSizeException ex)
        {
            throw new InvalidOperationException(T("OnlineDownloadFlow.DownloadedFileSizeIsIncorrectExpected", FormatFileSize(ex.ExpectedBytes), FormatFileSize(ex.ActualBytes)), ex);
        }
        catch (Exception ex) when (ex is TimeoutException or HttpIOException or HttpRequestException { StatusCode: null } || ex is IOException { InnerException: System.Net.Sockets.SocketException })
        {
            _host.LogApplicationIssue("Online download", ex);
            throw new IOException(T(keepUnfinished && UnfinishedDownload.Exists(destinationFolder, mod.DownloadUrl!)
                ? "OnlineDownload.InterruptedGoesOn" : "OnlineDownload.Interrupted"), ex);
        }
    }

    internal string EnsureDownloadArchiveExtension(string archivePath)
    {
        if (_services.Install.IsSupportedArchiveFile(archivePath))
        {
            return archivePath;
        }

        string detectedExtension = OnlineDownloadFilePolicy.DetectArchiveExtension(archivePath);
        if (string.IsNullOrWhiteSpace(detectedExtension))
        {
            return archivePath;
        }

        return OnlineDownloadFilePolicy.MoveWithoutOverwrite(archivePath, archivePath + detectedExtension);
    }

    internal static string FormatFileSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return $"{size:0.##} {units[unitIndex]}";
    }

    internal static string CreateUniqueExtractionFolder(string parentFolder, string title, int itemId)
    {
        string baseName = SanitizeFileName(title);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = $"mod-{itemId}";
        }

        string candidate = Path.Combine(parentFolder, baseName);
        if (!Directory.Exists(candidate))
        {
            return candidate;
        }

        int suffix = 2;
        while (true)
        {
            string next = Path.Combine(parentFolder, $"{baseName}-{suffix}");
            if (!Directory.Exists(next))
            {
                return next;
            }

            suffix++;
        }
    }

    internal static string GetTrackedModIdentity(int itemId, string? profileUrl)
    {
        return OnlineInstallationDetectionPolicy.BuildIdentity(itemId, profileUrl);
    }

    internal TrackedModOrigin? FindInstalledOnlineMod(OnlineModCard mod)
    {
        WorkspaceRepository? repository = _services.Repositories.Selected;
        string repositoryPath = repository?.SourcePath ?? string.Empty;

        foreach (TrackedModOrigin origin in _services.Tracking.Origins.Values)
        {
            try
            {
                // The Mod comparison first: it is cheap, and the disk is only asked about the record that matches
                // (each card asks this whenever the page refreshes, once per tracked download).
                if (!OnlineInstallationDetectionPolicy.Matches(
                    mod.ItemId,
                    mod.ProfileUrl,
                    origin.ItemId,
                    origin.ProfileUrl))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(repositoryPath)
                    && !IsPathInsideDirectory(origin.Path, repositoryPath))
                {
                    continue;
                }

                if (Directory.Exists(origin.Path))
                {
                    return origin;
                }
            }
            catch (Exception)
            {
                // Ignore stale or inaccessible records while rendering the online browser.
            }
        }

        return null;
    }

    internal async Task<string?> FetchAndSaveLocalModPreviewAsync(
        string modFolder,
        int itemId,
        string? fallbackPreviewUrl = null,
        CancellationToken cancellationToken = default)
    {
        if (itemId <= 0 || string.IsNullOrWhiteSpace(modFolder) || !Directory.Exists(modFolder))
        {
            return null;
        }

        var mod = new OnlineModCard
        {
            ItemId = itemId,
            PreviewUrl = fallbackPreviewUrl,
            ProfileUrl = $"https://gamebanana.com/mods/{itemId}"
        };
        OnlineModDetails? details = null;
        try
        {
            details = await GetOnlineModDetailsAsync(mod, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (string.IsNullOrWhiteSpace(fallbackPreviewUrl))
            {
                throw;
            }

            _host.LogApplicationIssue("Fetch local Mod preview details", ex);
        }

        string? savedUrl = await SaveOnlinePreviewImageAsync(modFolder, mod, details, cancellationToken);
        if (!string.IsNullOrWhiteSpace(savedUrl)
            && _services.Tracking.Origins.TryGetValue(modFolder, out TrackedModOrigin? origin)
            && !string.Equals(origin.PreviewUrl, savedUrl, StringComparison.Ordinal))
        {
            origin.PreviewUrl = savedUrl;
            _host.SaveShellConfig();
        }

        return savedUrl;
    }

    private const int MaxSavedOnlinePreviews = 8;
    private const int PreviewDownloadConcurrency = 3;

    internal async Task<string?> SaveOnlinePreviewImageAsync(
        string modFolder,
        OnlineModCard mod,
        OnlineModDetails? details,
        CancellationToken cancellationToken = default)
    {
        string? temporaryPath = null;
        string? firstSavedUrl = null;
        try
        {
            string? existingPreview = await Task.Run(
                () => ModPreviewImagePolicy.FindExistingPreview(modFolder, _host.ImageExtensions),
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(existingPreview))
            {
                return null;
            }

            // Group detail screenshots by canonical asset key while keeping alternate URLs (preferring full-res
            // over resized variants) so a stale/broken URL falls back to another variant of the same screenshot.
            // Keep detail screenshots gallery-eligible even when only 530px variants exist; reserve the single-image
            // fallback strictly for the listing thumbnail.
            var assetOrder = new List<string>();
            var assetVariants = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string url in details?.ImageUrls ?? [])
            {
                if (string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                string trimmedUrl = url.Trim();
                string canonicalKey = OnlinePreviewSelectionPolicy.GetCanonicalGameBananaAssetKey(trimmedUrl);
                if (!assetVariants.TryGetValue(canonicalKey, out List<string>? variants))
                {
                    if (assetOrder.Count >= MaxSavedOnlinePreviews)
                    {
                        continue;
                    }

                    variants = [];
                    assetVariants[canonicalKey] = variants;
                    assetOrder.Add(canonicalKey);
                }

                if (!variants.Contains(trimmedUrl, StringComparer.OrdinalIgnoreCase))
                {
                    variants.Add(trimmedUrl);
                }
            }

            string? listingThumbnailUrl = !string.IsNullOrWhiteSpace(mod.PreviewUrl) ? mod.PreviewUrl.Trim() : null;
            if (assetOrder.Count == 0 && string.IsNullOrWhiteSpace(listingThumbnailUrl))
            {
                return null;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            using var gate = new SemaphoreSlim(PreviewDownloadConcurrency, PreviewDownloadConcurrency);
            Task<(OnlinePreviewCandidate Candidate, byte[] Bytes)?>[] downloadTasks = assetOrder
                .Select((key, index) => DownloadPreviewAssetGroupAsync(
                    assetVariants[key],
                    isFallbackThumbnail: false,
                    index,
                    gate,
                    timeout.Token))
                .ToArray();
            (OnlinePreviewCandidate Candidate, byte[] Bytes)?[] downloadResults = await Task.WhenAll(downloadTasks);
            cancellationToken.ThrowIfCancellationRequested();
            List<(OnlinePreviewCandidate Candidate, byte[] Bytes)> downloadedImages = downloadResults
                .Where(item => item is not null)
                .Select(item => item!.Value)
                .ToList();

            IReadOnlyList<OnlinePreviewCandidate> selectedCandidates = OnlinePreviewSelectionPolicy.SelectOrderedForSave(
                downloadedImages.Select(item => item.Candidate),
                MaxSavedOnlinePreviews);

            // Fall back to the listing thumbnail only when no detail screenshot could be downloaded or decoded.
            if (selectedCandidates.Count == 0 && !string.IsNullOrWhiteSpace(listingThumbnailUrl) && !timeout.IsCancellationRequested)
            {
                (OnlinePreviewCandidate Candidate, byte[] Bytes)? fallbackItem = await DownloadPreviewCandidateAsync(
                    listingThumbnailUrl,
                    isFallbackThumbnail: true,
                    assetOrder.Count,
                    gate,
                    timeout.Token);
                cancellationToken.ThrowIfCancellationRequested();
                if (fallbackItem is not null)
                {
                    downloadedImages.Add(fallbackItem.Value);
                    selectedCandidates = OnlinePreviewSelectionPolicy.SelectOrderedForSave(
                        downloadedImages.Select(item => item.Candidate),
                        MaxSavedOnlinePreviews);
                }
            }

            if (selectedCandidates.Count == 0)
            {
                return null;
            }

            string? concurrentPreview = await Task.Run(
                () => ModPreviewImagePolicy.FindExistingPreview(modFolder, _host.ImageExtensions),
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(concurrentPreview))
            {
                return null;
            }

            var savedHashes = new HashSet<string>(StringComparer.Ordinal);
            int slotIndex = 1;
            foreach (OnlinePreviewCandidate selected in selectedCandidates)
            {
                byte[] selectedBytes = downloadedImages.First(item => ReferenceEquals(item.Candidate, selected)).Bytes;
                string payloadHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(selectedBytes));
                if (!savedHashes.Add(payloadHash))
                {
                    continue;
                }

                Uri selectedUri = new(selected.Url);
                string extension = GetOnlinePreviewImageExtension(selectedUri, selectedBytes);
                string previewPath = ModPreviewImagePolicy.ChoosePreviewFilePath(modFolder, extension, slotIndex);
                temporaryPath = Path.Combine(modFolder, $".imm-preview-{Guid.NewGuid():N}.tmp");
                await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    // Use the caller's token (not the download deadline) so already-downloaded previews still save cleanly.
                    await stream.WriteAsync(selectedBytes, cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporaryPath, previewPath, false);
                temporaryPath = null;
                firstSavedUrl ??= selected.Url;
                slotIndex++;
            }

            return firstSavedUrl;
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Preview image download", ex);
            if (!string.IsNullOrWhiteSpace(temporaryPath) && File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception cleanupException)
                {
                    _host.LogApplicationIssue("Preview image cleanup", cleanupException);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return firstSavedUrl;
        }
    }

    private async Task<(OnlinePreviewCandidate Candidate, byte[] Bytes)?> DownloadPreviewAssetGroupAsync(
        List<string> variantUrls,
        bool isFallbackThumbnail,
        int sourceOrder,
        SemaphoreSlim gate,
        CancellationToken downloadToken)
    {
        // Try full-resolution variants before small resized thumbnails; keep trying alternate URLs on failure.
        foreach (string candidateUrl in variantUrls.OrderBy(OnlinePreviewSelectionPolicy.IsSmallThumbnailUrl))
        {
            if (downloadToken.IsCancellationRequested)
            {
                return null;
            }

            (OnlinePreviewCandidate Candidate, byte[] Bytes)? downloaded = await DownloadPreviewCandidateAsync(
                candidateUrl,
                isFallbackThumbnail,
                sourceOrder,
                gate,
                downloadToken);
            if (downloaded is not null)
            {
                return downloaded;
            }
        }

        return null;
    }

    private async Task<(OnlinePreviewCandidate Candidate, byte[] Bytes)?> DownloadPreviewCandidateAsync(
        string imageUrl,
        bool isFallbackThumbnail,
        int sourceOrder,
        SemaphoreSlim gate,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? imageUri)
            || (imageUri.Scheme != Uri.UriSchemeHttps && imageUri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        bool acquired = false;
        try
        {
            await gate.WaitAsync(cancellationToken);
            acquired = true;
            byte[]? imageBytes = await GetOnlinePreviewCandidateBytesAsync(
                imageUrl,
                imageUri,
                cancellationToken);
            if (imageBytes is null || imageBytes.Length == 0 || imageBytes.Length > ImageService.MaxImageBytes)
            {
                return null;
            }

            (int width, int height) = await TryReadOnlineImageDimensionsAsync(imageBytes);
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            return (new OnlinePreviewCandidate
            {
                Url = imageUrl,
                PixelWidth = width,
                PixelHeight = height,
                FileSizeBytes = imageBytes.LongLength,
                IsFallbackThumbnail = isFallbackThumbnail,
                SourceOrder = sourceOrder
            }, imageBytes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Preview candidate download", ex);
            return null;
        }
        finally
        {
            if (acquired)
            {
                gate.Release();
            }
        }
    }

    internal async Task<byte[]?> GetOnlinePreviewCandidateBytesAsync(
        string imageUrl,
        Uri imageUri,
        CancellationToken cancellationToken)
    {
        Uri? cachedUri = _services.Images.TryGetExistingCachedUri(imageUrl);
        if (cachedUri is { IsFile: true } && File.Exists(cachedUri.LocalPath))
        {
            FileInfo cachedFile = new(cachedUri.LocalPath);
            if (cachedFile.Length > 0 && cachedFile.Length <= ImageService.MaxImageBytes)
            {
                return await File.ReadAllBytesAsync(cachedUri.LocalPath, cancellationToken);
            }
        }

        return await _services.Images.DownloadImageBytesWithRetryAsync(imageUri, cancellationToken, highPriority: true);
    }

    internal static async Task<(int Width, int Height)> TryReadOnlineImageDimensionsAsync(byte[] imageBytes)
    {
        try
        {
            using var randomAccessStream = new InMemoryRandomAccessStream();
            using (IOutputStream outputStream = randomAccessStream.GetOutputStreamAt(0))
            using (var writer = new DataWriter(outputStream))
            {
                writer.WriteBytes(imageBytes);
                await writer.StoreAsync();
                writer.DetachStream();
            }

            randomAccessStream.Seek(0);
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(randomAccessStream);
            if (decoder.PixelWidth > int.MaxValue || decoder.PixelHeight > int.MaxValue)
            {
                return (0, 0);
            }

            return ((int)decoder.PixelWidth, (int)decoder.PixelHeight);
        }
        catch
        {
            return (0, 0);
        }
    }

    internal string GetOnlinePreviewImageExtension(Uri imageUri, byte[] imageBytes)
    {
        string extension = Path.GetExtension(imageUri.AbsolutePath).ToLowerInvariant();
        if (_host.ImageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return extension;
        }

        if (imageBytes.Length >= 8
            && imageBytes[0] == 0x89
            && imageBytes[1] == 0x50
            && imageBytes[2] == 0x4E
            && imageBytes[3] == 0x47)
        {
            return ".png";
        }

        if (imageBytes.Length >= 6
            && imageBytes[0] == (byte)'G'
            && imageBytes[1] == (byte)'I'
            && imageBytes[2] == (byte)'F')
        {
            return ".gif";
        }

        if (imageBytes.Length >= 12
            && imageBytes[0] == (byte)'R'
            && imageBytes[1] == (byte)'I'
            && imageBytes[2] == (byte)'F'
            && imageBytes[3] == (byte)'F'
            && imageBytes[8] == (byte)'W'
            && imageBytes[9] == (byte)'E'
            && imageBytes[10] == (byte)'B'
            && imageBytes[11] == (byte)'P')
        {
            return ".webp";
        }

        if (imageBytes.Length >= 2 && imageBytes[0] == (byte)'B' && imageBytes[1] == (byte)'M')
        {
            return ".bmp";
        }

        return ".jpg";
    }

    internal static bool IsPathInsideDirectory(string candidatePath, string parentPath)
    {
        return PathSafety.IsSameOrInside(candidatePath, parentPath);
    }

    internal static string SanitizeFileName(string value)
    {
        char[] invalidChars = Path.GetInvalidFileNameChars();
        StringBuilder builder = new(value.Length);
        foreach (char ch in value)
        {
            builder.Append(invalidChars.Contains(ch) ? '_' : ch);
        }

        return builder.ToString().Trim().Trim('.');
    }

    internal async Task<string?> PickDownloadFolderAsync(OnlineModCard mod, OnlineDownloadContext context,
        IReadOnlyCollection<string> characterAliases)
    {
        var repository = new WorkspaceRepository { Id = context.RepositoryId, SourcePath = context.RepositoryPath };
        if (Directory.Exists(repository.SourcePath))
        {
            string[] childFolders = Directory.GetDirectories(repository.SourcePath)
                .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            CharacterFolderPlan plan = PlanCharacterFolder(mod, repository.SourcePath, characterAliases);
            string? suggestedFolder = plan.Action == CharacterFolderAction.UseExisting ? plan.Path : null;

            var options = new List<(string Label, object Tag)> { (T("OnlineDownloadFlow.UseTheRepositoryRootFolder"), repository.SourcePath) };
            int suggestedIndex = 0;
            string? category = GetOnlineCategoryFolderName(mod);
            if (plan.Action == CharacterFolderAction.Create)
            {
                options.Add((category is null
                    ? T("OnlineDownloadFlow.NewCharacterFolderRecommended", Path.GetFileName(plan.Path))
                    : T("OnlineCategories.NewFolderRecommended", Path.GetFileName(plan.Path)), new NewCharacterFolderChoice(plan.Path!)));
                suggestedIndex = 1;
            }

            foreach (string childFolder in childFolders)
            {
                bool isSuggested = !string.IsNullOrWhiteSpace(suggestedFolder)
                    && string.Equals(childFolder, suggestedFolder, StringComparison.OrdinalIgnoreCase);
                options.Add((isSuggested
                    ? T("OnlineDownloadFlow.Recommended", Path.GetFileName(childFolder))
                    : Path.GetFileName(childFolder), childFolder));
                if (isSuggested)
                {
                    suggestedIndex = options.Count - 1;
                }
            }

            string characterDisplayName = GetOnlineCharacterDisplayName(mod.CharacterName);
            string destinationHint = category is not null ? CategoryFolderHint(plan, category) : plan.Action switch
            {
                CharacterFolderAction.UseExisting => T("OnlineDownloadFlow.RecognizedAndPreselected", characterDisplayName, Path.GetFileName(suggestedFolder)),
                CharacterFolderAction.Create => T("OnlineDownloadFlow.ThisRepositoryHasNoFolderFor", characterDisplayName, plan.Path),
                _ => CharacterFolderReasonText(plan, characterDisplayName)
            };

            (ContentDialogResult result, object? tag) = await DownloadLocationDialog.ShowAsync(_services, repository.SourcePath, destinationHint, options, suggestedIndex);
            if (result == ContentDialogResult.Primary)
            {
                if (tag is NewCharacterFolderChoice choice)
                {
                    try
                    {
                        return CharacterFolderPlanner.CreatePlannedFolder(repository.SourcePath, choice.Path);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        await ShowMessageAsync(T("OnlineDownloadFlow.CouldNotCreateTheCharacterFolder") + ex.Message,
                            T("OnlineDownloadFlow.DownloadLocation"));
                        return null;
                    }
                }
                return tag as string ?? repository.SourcePath;
            }

            if (result == ContentDialogResult.None)
            {
                return null;
            }
        }

        return await _services.Dialogs.PickFolderAsync();
    }
}
