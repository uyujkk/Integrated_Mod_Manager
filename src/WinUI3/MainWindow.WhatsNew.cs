using System.Diagnostics;
using IntegratedModManager.Core.Configuration;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// Once per feature set, after startup, a short dialog lists the new features and where to find them.
// The marker is the feature set the text describes, not the build version, so development builds and
// later patch versions show it once. Update WhatsNewFeatureSet and the texts for the next set.
public sealed partial class MainWindow
{
    private const string WhatsNewFeatureSet = "4.8.10";
    private const string WhatsNewReleaseNotes = "v4.8.10.md";

    private async Task ShowWhatsNewOnceAsync()
    {
        // A first install counts the current set as seen (WhatsNewPolicy), so it goes straight to the tips.
        if (!WhatsNewPolicy.ShouldShow(_shell.WhatsNewSeenVersion, WhatsNewFeatureSet))
        {
            return;
        }

        // WinUI allows one ContentDialog at a time: wait for startup dialogs (for example the
        // Endfield launch settings) to close first.
        await Task.Delay(1500);
        for (int attempt = 0; attempt < 300 && IsContentDialogOpen(); attempt++)
        {
            await Task.Delay(1000);
        }
        if (_services.IsClosing || IsContentDialogOpen())
        {
            return;
        }

        var dialog = WhatsNewDialog.Create(_services, WhatsNewFeatureSet, RootGrid.ActualHeight,
            () => DispatcherQueue.TryEnqueue(OpenCommandPalette));
        _shell.WhatsNewSeenVersion = WhatsNewFeatureSet;
        SaveShellConfig();
        switch (await _services.Dialogs.ShowAsync(dialog))
        {
            case ContentDialogResult.Primary: OpenWhatsNewDetails(); break;
            case ContentDialogResult.Secondary: OpenFeedbackDiscord(); break;
        }
    }

    private bool IsContentDialogOpen() => _services.Dialogs.IsDialogOpen;

    // The detailed feature introduction: the release notes the package ships in docs\releases beside
    // the launcher (a source checkout has them at the root), or the copy on GitHub.
    private void OpenWhatsNewDetails()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "..", "docs", "releases", WhatsNewReleaseNotes),
            Path.Combine(AppContext.BaseDirectory, "docs", "releases", WhatsNewReleaseNotes)
        ];
        string? notes = candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
        string target = notes ?? $"{AppUpdateService.GitHubRepositoryUrl}/blob/main/docs/releases/{WhatsNewReleaseNotes}";
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception exception)
        {
            LogApplicationIssue("Open release notes", exception);
            _services.Workspace.Status = target;
        }
    }
}
