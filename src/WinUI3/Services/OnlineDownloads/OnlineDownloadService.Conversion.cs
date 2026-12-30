using IntegratedModManager.Core.Configuration;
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

    /// <param name="skipThere">Says so instead when the EFF repository has the Mod already.</param>
    private async Task ConvertAsync(string modFolder, OnlineDownloadContext context, bool skipThere)
    {
        if (_services.IsClosing || _services.Plugins.Converter is not var (plugin, action)) return;
        string folder = Path.GetDirectoryName(modFolder)!, character = Path.GetRelativePath(context.RepositoryPath, folder);
        // Right in the repository's folder, or in one the user picked elsewhere.
        if (character == ".") character = string.Empty;
        else if (!IsPathInsideDirectory(folder, context.RepositoryPath)) character = Path.GetFileName(folder);
        await _services.Plugins.QueueAsync(plugin, action, [(modFolder, character)], skipThere);
    }
}
