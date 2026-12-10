using IntegratedModManager.Core.Online;
using IntegratedModManager.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

// The window's side of the Online page (stage J6): what the page asks of the window, forwarded to it.
public sealed partial class MainWindow : IOnlineHost
{
    // Normally the plain client as before, with the proxy Settings › Network chooses (issue #169; the system proxy until
    // the settings are read). IMM_ONLINE_FIXTURES (screenshots and UI tests only) answers every request from synthetic
    // samples instead and sends nothing to the network.
    private static HttpClient CreateHttpClient()
    {
        string? fixtures = Environment.GetEnvironmentVariable(OnlineHttpClientFactory.FixturesVariable);
        if (!string.IsNullOrWhiteSpace(fixtures))
            LogApplicationIssue("Online", new InvalidOperationException($"{OnlineFixtureHandler.ModeName} is on: {fixtures}"));
        return OnlineHttpClientFactory.Create($"IntegratedModManager/{AppVersion.TrimStart('v', 'V')}", fixtures,
            message => LogApplicationIssue("Online", new InvalidOperationException(message)), NetworkProxy);
    }

    bool IOnlineHost.IsOnlinePageShown => _shell.CurrentSection == PrimarySection.Online;
    bool IOnlineHost.IsRepositoryPageShown => _shell.CurrentSection == PrimarySection.Repository;
    FrameworkElement IOnlineHost.Root => RootGrid;
    Windows.Foundation.Rect IOnlineHost.Bounds => Bounds;
    string IOnlineHost.Density => _shell.InterfaceDensity.ToString();
    bool IOnlineHost.ReduceMotion => _shell.ReduceMotion;
    void IOnlineHost.AnimateImageReveal(UIElement image) => WorkspacePage.AnimateImageReveal(_services, image);
    Task IOnlineHost.ShowImageViewerAsync(ImageSource? source, string title, IReadOnlyList<string>? imageUrls, int selectedIndex)
        => ShowImageViewerAsync(source, title, imageUrls, selectedIndex);

    void IOnlineHost.LogApplicationIssue(string operation, Exception exception) => LogApplicationIssue(operation, exception);
    void IOnlineHost.ReportUiActionFailure(string operation, Exception exception) => ReportUiActionFailure(operation, exception);
    Task IOnlineHost.RunUiActionAsync(string operation, Func<Task> action) => RunUiActionAsync(operation, action);

    void IOnlineHost.SaveShellConfig(bool throwOnError) => SaveShellConfig(throwOnError);
    void IOnlineHost.SaveShellConfigDeferred() => _services.Configuration.SaveShellDeferred();
    bool IOnlineHost.SaveConfig() => SaveConfig();

    Task IOnlineHost.RefreshListsAsync() => RefreshListsAsync();
    void IOnlineHost.SelectSecondLevelByPath(string? path) => _workspaceView?.SelectSecondLevelByPath(path);
    bool IOnlineHost.IsFavoriteCharacter(string characterKey) => IsFavoriteCharacter(characterKey);
    void IOnlineHost.ToggleFavoriteCharacter(string characterKey) => ToggleFavoriteCharacter(characterKey);


    void IOnlineHost.RefreshDownloadTaskCard(DownloadTaskItem task) => RefreshDownloadTaskCard(task);
    void IOnlineHost.RefreshUpdatesPane() => RefreshUpdatesPane();
    void IOnlineHost.SetModUpdateStatus(UiMessage status) => SetModUpdateStatus(status);

    HttpClient IOnlineHost.Http => _httpClient;
    AppDataStore IOnlineHost.DataStore => _appDataStore;
    GameBananaMetadataService IOnlineHost.Metadata => _gameBananaMetadataService;

    IReadOnlyList<string> IOnlineHost.ImageExtensions => ImageExtensions;
    string? IOnlineHost.FindPreviewImage(List<string> files) => WorkspacePage.FindPreviewImage(files, ImageExtensions);
}
