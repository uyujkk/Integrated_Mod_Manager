using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;

namespace ModFolderCopier.WinUI;

// Downloading an EFMI Mod and turning it into an EFF one with one click: the download goes to the EFMI repository as
// always, and the installed plugin then works on it.
internal sealed partial class OnlineDownloadService
{
    /// <summary>Whether the Mod is offered to be converted: with a plugin for it, and unless it is known to be for EFF.</summary>
    public bool CanConvert(OnlineModCard mod)
        => mod.ItemId > 0 && Loaders.KindOf(mod.ItemId) is null or ModLoaderKind.Unknown or ModLoaderKind.Efmi && _services.Plugins.CanConvertIn(_services.Repositories.Selected);

    /// <summary>In the EFF repository a Mod for EFMI is of use only once it is converted: its download does that by itself.</summary>
    public bool ConvertsByItself => _services.Repositories.Selected is { IsEff: true } repository && _services.Plugins.CanConvertIn(repository);

    /// <summary>Whether converting is a choice of its own beside the download.</summary>
    public bool OffersConversion(OnlineModCard mod) => !ConvertsByItself && CanConvert(mod);

    /// <summary>
    /// One of several approved downloads in the EFF repository that is for EFMI: into the character's folder in the EFMI
    /// repository, and converted from there.
    /// </summary>
    public async Task DownloadToConvertAsync(OnlineModCard mod, OnlineDownloadCandidate file, OnlineDownloadContext source, string character, bool endfieldMetadata, IReadOnlyCollection<string> characterAliases)
    {
        if (FindDownloaded(mod, file, source) is { } there)
        {
            await ConvertAsync(there, source, PluginRepeat.Skip);
            return;
        }
        string folder = character.Length == 0 ? source.RepositoryPath : Path.Combine(source.RepositoryPath, character);
        Directory.CreateDirectory(folder);
        await DownloadAndExtractOnlineModAsync(mod, file, refreshDownloadInfo: false, capturedContext: source, capturedEndfieldMetadata: endfieldMetadata,
            capturedCharacterAliases: characterAliases, confirmedDestination: folder, batchConfirmed: true, convert: true);
    }

    /// <summary>
    /// The EFMI repository the download goes to. Asks for what the conversion needs before anything is downloaded; null when
    /// it is not there.
    /// </summary>
    public async Task<OnlineDownloadContext?> PrepareConversionAsync(OnlineDownloadContext context)
    {
        if (_services.Plugins.Converter is not var (_, action) || await _services.Plugins.FindTargetAsync(action) is null) return null;
        bool IsSource(WorkspaceRepository repository) => !repository.IsEff && EffService.IsEndfield(repository) && Directory.Exists(repository.SourcePath);
        if ((_services.Repositories.Items.FirstOrDefault(item => item.Id == context.RepositoryId && IsSource(item))
            ?? _services.Repositories.Items.FirstOrDefault(IsSource)) is { } source) return CaptureOnlineDownloadContext(source);
        await _services.Dialogs.MessageAsync(T("Eff.DownloadAndConvert"), T("Eff.DownloadNoEfmiRepository"));
        return null;
    }

    // The same file, downloaded before: it needs no second copy to be converted.
    private string? FindDownloaded(OnlineModCard mod, OnlineDownloadCandidate? file, OnlineDownloadContext context)
        => (file?.FileId is { Length: > 0 } id ? id : mod.DownloadFileId) is { Length: > 0 } wanted
            ? _services.Tracking.Origins.Values.FirstOrDefault(origin => origin.DownloadFileId == wanted
                && OnlineInstallationDetectionPolicy.Matches(mod.ItemId, mod.ProfileUrl, origin.ItemId, origin.ProfileUrl)
                && IsPathInsideDirectory(origin.Path, context.RepositoryPath) && Directory.Exists(origin.Path))?.Path : null;

    private async Task ConvertAsync(string modFolder, OnlineDownloadContext context, PluginRepeat repeat)
    {
        if (_services.IsClosing || _services.Plugins.Converter is not var (plugin, action)) return;
        string folder = Path.GetDirectoryName(modFolder)!, character = Path.GetRelativePath(context.RepositoryPath, folder);
        // Right in the repository's folder, or in one the user picked elsewhere.
        if (character == ".") character = string.Empty;
        else if (!IsPathInsideDirectory(folder, context.RepositoryPath)) character = Path.GetFileName(folder);
        await _services.Plugins.QueueAsync(plugin, action, [(modFolder, character)], repeat);
    }
}
