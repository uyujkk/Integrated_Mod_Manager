using IntegratedModManager.Core.Eff;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>Downloads the author's tools for the full check: says what they are and how large, and waits for the click.</summary>
internal static class EffToolsDialog
{
    /// <returns>The checking library, or null when the user did not want the download.</returns>
    public static async Task<string?> GetAsync(AppServices services)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        if (EffService.CheckLibrary() is { } there) return there;
        var text = new TextBlock { Text = T("Eff.ToolsLooking"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(text, "EffToolsText");
        var progress = new ProgressBar { IsIndeterminate = true };
        AutomationProperties.SetName(progress, T("Eff.ToolsTitle"));
        var dialog = new ContentDialog
        {
            Title = T("Eff.ToolsTitle"),
            Content = new StackPanel { Spacing = 12, MaxWidth = 520, Children = { text, progress } },
            PrimaryButtonText = T("Eff.ToolsDownload"),
            IsPrimaryButtonEnabled = false,
            CloseButtonText = T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = services.Dialogs.Root
        };
        using var closed = new CancellationTokenSource();
        EffRelease? latest = null;

        async Task TryAsync(Func<Task> work, Action after)
        {
            (dialog.IsPrimaryButtonEnabled, progress.Visibility) = (false, Visibility.Visible);
            try
            {
                await work();
                after();
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                if (closed.IsCancellationRequested) return;
                AppLog.LogApplicationIssue("Get EFF's tools", ex);
                text.Text = services.Eff.Explain(ex);
                (dialog.IsPrimaryButtonEnabled, progress.Visibility) = (latest?.Tools is not null, Visibility.Collapsed);
            }
        }
        dialog.Opened += async (_, _) => await TryAsync(async () => latest = await services.Eff.LatestAsync(closed.Token), () =>
        {
            (progress.Visibility, progress.IsIndeterminate) = (Visibility.Collapsed, false);
            dialog.IsPrimaryButtonEnabled = latest!.Tools is not null;
            text.Text = latest.Tools is { } tools ? T("Eff.ToolsText", OnlineDownloadService.FormatFileSize(tools.Size), latest.Version) : T("Eff.ToolsNone");
        });
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            // The dialog stays open for the download.
            args.Cancel = true;
            await TryAsync(() => services.Eff.DownloadToolsAsync(latest!, (done, total) => dialog.DispatcherQueue.TryEnqueue(() =>
            {
                progress.Value = total is > 0 ? 100.0 * done / total.Value : 0;
                progress.IsIndeterminate = done == total;
            }), closed.Token), dialog.Hide);
        };
        try { await services.Dialogs.ShowAsync(dialog); }
        finally { closed.Cancel(); }
        return EffService.CheckLibrary();
    }
}
