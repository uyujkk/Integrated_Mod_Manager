using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// A download goes to the repository of the loader it is for. Whoever has no EFF yet is told what it is and helped to set
// it up at that moment.
internal sealed partial class OnlineDownloadService
{
    public GameBananaModFiles Loaders { get; } = new(Path.Combine(AppContext.BaseDirectory, "cache", "online", "mod-loaders.json"));

    // A Mod with a file for each loader: the usual choice among those this repository can use, when they are known.
    private OnlineDownloadCandidate? DefaultFileFor(OnlineDownloadContext context, IReadOnlyList<OnlineDownloadCandidate> files)
    {
        OnlineDownloadCandidate? usual = OnlineDownloadSelectionPolicy.SelectDefault(files);
        WorkspaceRepository? repository = _services.Repositories.Items.FirstOrDefault(item => item.Id == context.RepositoryId);
        if (repository is null || !EffService.IsEndfield(repository) || Fits(usual)) return usual;
        return OnlineDownloadSelectionPolicy.SelectDefault([.. files.Where(file => !file.IsArchived && Loaders.KindOfFile(file.FileId) is not null && Fits(file))]) ?? usual;

        bool Fits(OnlineDownloadCandidate? file) => Loaders.KindOfFile(file?.FileId) is not { } kind || ModLoaderDetection.Fits(kind, repository.IsEff);
    }

    /// <summary>Which loader the file is for; unknown when the site does not tell in time.</summary>
    private async Task<ModLoaderKind> LoaderOfAsync(OnlineModCard mod, OnlineDownloadCandidate? file, CancellationToken cancellationToken)
    {
        string words = mod.Title + "\n" + file?.FileName + "\n" + file?.Description;
        string id = file?.FileId is { Length: > 0 } chosen ? chosen : mod.DownloadFileId;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            ModLoaderKind kind = id.Length == 0 ? ModLoaderKind.Unknown : await Loaders.LookAtFileAsync(_host.Http, id, timeout.Token);
            return ModLoaderDetection.Combine(kind, words);
        }
        catch (Exception ex) when (ex is HttpRequestException or OnlineRateLimitException or ArgumentException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return ModLoaderDetection.Combine(ModLoaderKind.Unknown, words);
        }
    }

    /// <summary>
    /// Where the download goes: <paramref name="context"/> when the file fits its repository or nothing tells, the other
    /// loader's repository when the user agrees, null when they do not go on. And whether it is converted after that.
    /// </summary>
    private async Task<(OnlineDownloadContext Context, bool Convert)?> RouteByLoaderAsync(OnlineModCard mod, OnlineDownloadCandidate? file, OnlineDownloadContext context, bool convert, CancellationToken cancellationToken)
    {
        WorkspaceRepository? repository = _services.Repositories.Items.FirstOrDefault(item => item.Id == context.RepositoryId);
        if (repository is null || !EffService.IsEndfield(repository)) return (context, convert);
        ModLoaderKind kind = await LoaderOfAsync(mod, file, cancellationToken);
        bool toEff = !repository.IsEff && (kind is ModLoaderKind.Eff or ModLoaderKind.MaybeEff);
        if (repository.IsEff ? kind != ModLoaderKind.Efmi : !toEff) return (context, convert);

        WorkspaceRepository? other = toEff ? _services.Eff.Repository
            : _services.Repositories.Items.FirstOrDefault(item => !item.IsEff && EffService.IsEndfield(item));
        string text = T(kind == ModLoaderKind.MaybeEff ? "Eff.DownloadMaybe" : toEff ? "Eff.DownloadIsEff" : "Eff.DownloadIsEfmi", mod.Title);
        if (toEff && other is null) text += "\n\n" + T("Eff.DownloadNoRepository");
        else if (other is null) text += "\n\n" + T("Eff.DownloadNoEfmiRepository");
        else if (toEff && EffService.Inspect(other!).State != EffInstallState.Ready) text += "\n\n" + T("Eff.DownloadNotInstalled");
        // In the EFF repository a Mod for EFMI is of use once it is converted.
        bool offersConversion = !toEff && other is not null && _services.Plugins.CanConvertIn(repository);
        if (offersConversion) text += "\n\n" + T("Eff.DownloadCanConvert");
        var dialog = new ContentDialog
        {
            Title = T(toEff ? "Eff.DownloadTitleEff" : "Eff.DownloadTitleEfmi"),
            Content = new TextBlock { Text = text, TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap },
            PrimaryButtonText = offersConversion ? T("Eff.DownloadAndConvert") : other is not null ? T("Eff.DownloadTo", other.Name) : toEff ? T("Eff.NoticeSetUp") : string.Empty,
            // Only a guess: the user may know better.
            SecondaryButtonText = offersConversion ? T("Eff.DownloadTo", other!.Name) : kind == ModLoaderKind.MaybeEff ? T("Eff.DownloadTo", repository.Name) : string.Empty,
            CloseButtonText = T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = _services.Dialogs.Root
        };
        ContentDialogResult answer = await _services.Dialogs.ShowAsync(dialog);
        cancellationToken.ThrowIfCancellationRequested();
        if (answer == ContentDialogResult.Secondary && !offersConversion) return (context, convert);
        if (answer == ContentDialogResult.None) return null;
        if (offersConversion && answer == ContentDialogResult.Primary) return await PrepareConversionAsync(CaptureOnlineDownloadContext(other)) is { } source ? (source, true) : null;
        other ??= await _services.Eff.CreateRepositoryAsync();
        if (other is null) return null;
        Directory.CreateDirectory(other.SourcePath);
        return (CaptureOnlineDownloadContext(other), false);
    }
}
