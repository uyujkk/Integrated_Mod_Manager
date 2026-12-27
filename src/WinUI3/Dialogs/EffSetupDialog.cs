using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <param name="Found">EFF as it was in the game folder when the dialog closed.</param>
internal sealed record EffSetupResult(EffInstallation Found, string SourcePath);

/// <summary>
/// Setting EFF up, from "not installed" on: where the game is, what of EFF is there and what to do about the rest, and
/// where its Mods are kept. The game folder is only looked at until the user clicks: then EFF's own release is put there,
/// or the plugin\mods folder is made.
/// </summary>
internal static class EffSetupDialog
{
    /// <param name="existing">An EFF repository to look at again; null for a new one.</param>
    public static async Task<EffSetupResult?> ShowAsync(AppServices services, WorkspaceRepository? existing)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        EffInstallation found = EffInstallation.Inspect(existing is null ? services.Eff.FindGameFolder() : EffService.Inspect(existing).GameFolder);

        var gameBox = new TextBox { Text = found.GameFolder, PlaceholderText = T("Eff.GameFolderHint") };
        AutomationProperties.SetAutomationId(gameBox, "EffGameFolderBox");
        AutomationProperties.SetName(gameBox, T("Eff.GameFolder"));
        var state = new InfoBar { IsOpen = true, IsClosable = false };
        AutomationProperties.SetAutomationId(state, "EffStateInfoBar");
        var install = new Button { Style = (Style)Application.Current.Resources["PrimaryButtonStyle"] };
        AutomationProperties.SetAutomationId(install, "EffInstallButton");
        var openReleases = new Button { Content = T("Eff.OpenEffPage") };
        var makeFolder = new Button { Content = T("Eff.MakeModsFolder") };
        var again = new Button { Content = T("Eff.LookAgain") };
        var actions = new FlowPanel();
        foreach (Button button in new[] { install, openReleases, makeFolder, again }) actions.Children.Add(button);

        var sourceBox = new TextBox { Text = existing?.SourcePath ?? SuggestSource(services), PlaceholderText = T("Dialogs.FirstLevelModStoragePath") };
        AutomationProperties.SetAutomationId(sourceBox, "EffSourceBox");
        AutomationProperties.SetName(sourceBox, T("Eff.SourceFolder"));
        TextBlock sourceError = DialogLayout.FieldError();

        var game = new StackPanel { Spacing = 10 };
        game.Children.Add(PathRow(gameBox, T("Common.Browse"), () => services.Dialogs.PickFolderAsync(gameBox.Text)));
        game.Children.Add(state);
        var progress = new ProgressBar { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(progress, T("Eff.Installing"));
        game.Children.Add(progress);
        game.Children.Add(actions);
        var source = new StackPanel { Spacing = 6 };
        source.Children.Add(PathRow(sourceBox, T("Common.Browse"), () => services.Dialogs.PickFolderAsync(sourceBox.Text)));
        source.Children.Add(sourceError);

        var panel = new StackPanel { Spacing = 12, MaxWidth = 620 };
        panel.Children.Add(new TextBlock { Text = T("Eff.SetupIntro"), TextWrapping = TextWrapping.Wrap });
        // Before the button that installs it.
        panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = T("Eff.RiskTitle"), Message = T("Eff.Risk") });
        panel.Children.Add(DialogLayout.Section(T("Eff.StepGame"), game, T("Eff.StepGameHint")));
        panel.Children.Add(DialogLayout.Section(T("Eff.StepSource"), source, T("Eff.StepSourceHint")));
        panel.Children.Add(DialogLayout.Section(T("Eff.StepUse"), new TextBlock { Text = T("Eff.StepUseText"), TextWrapping = TextWrapping.Wrap }));

        var dialog = new ContentDialog
        {
            Title = T(existing is null ? "Eff.SetupTitle" : "Eff.SetupTitleExisting"),
            Content = new ScrollViewer { Content = panel, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = T(existing is null ? "Eff.CreateRepository" : "Common.Save"),
            CloseButtonText = T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = services.Dialogs.Root
        };

        using var closed = new CancellationTokenSource();
        EffRelease? latest = null;
        bool asked = false, busy = false;
        // What the last click did, shown with the state it led to.
        string note = string.Empty;

        void Refresh()
        {
            Version? installed = EffInstaller.InstalledVersion(found.GameFolder);
            bool missing = found.State == EffInstallState.NotInstalled || found.MissesDirect3D11;
            bool older = !missing && found.State != EffInstallState.NoGame && installed is not null && latest is not null && installed < latest.Version;
            (state.Severity, state.Title, state.Message) = found.State switch
            {
                EffInstallState.NoGame => (InfoBarSeverity.Warning, T("Eff.StateNoGame"), T("Eff.StateNoGameText")),
                EffInstallState.NotInstalled => (InfoBarSeverity.Warning, T("Eff.StateNotInstalled"),
                    T("Eff.StateNotInstalledText", found.GameFolder, string.Join(T("Common.ListSeparator"), found.Missing))
                        // Before EFF is there, a file of this name is another program's; the game brings none.
                        + (File.Exists(Path.Combine(found.GameFolder, "vulkan-1.dll")) && !File.Exists(Path.Combine(found.PluginFolder, "eff.dll")) ? "\n" + T("Eff.OtherLoaderThere") : string.Empty)),
                EffInstallState.ModsLinkBroken => (InfoBarSeverity.Error, T("Eff.StateLinkBroken"), T("Eff.StateLinkBrokenText", found.BrokenLinkTarget ?? "?")),
                EffInstallState.NoModsFolder => (InfoBarSeverity.Informational, T("Eff.StateNoMods"), T("Eff.StateNoModsText")),
                _ => (InfoBarSeverity.Success, T("Eff.StateReady"), T("Eff.StateReadyText", found.ModsFolder)
                    + (found.MissesDirect3D11 ? "\n" + T("Eff.NoDirect3D11") : string.Empty)
                    + (installed is null ? string.Empty : "\n" + (older ? T("Eff.VersionOlder", installed, latest!.Version)
                        : latest is null ? T("Eff.Version", installed) : T("Eff.VersionLatest", installed))))
            };
            if (note.Length > 0) state.Message += "\n" + note;
            install.Visibility = (missing || older) && latest is not null ? Visibility.Visible : Visibility.Collapsed;
            if (latest is not null) install.Content = T(older ? "Eff.UpdateButton" : "Eff.InstallButton", latest.Version, OnlineDownloadService.FormatFileSize(latest.Loader.Size));
            // The way by hand, also when the release could not be asked for.
            openReleases.Visibility = missing ? Visibility.Visible : Visibility.Collapsed;
            install.IsEnabled = makeFolder.IsEnabled = again.IsEnabled = gameBox.IsEnabled = !busy;
            progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            makeFolder.Visibility = found.State is EffInstallState.NoModsFolder or EffInstallState.ModsLinkBroken ? Visibility.Visible : Visibility.Collapsed;
            string? problem = SourceProblem(services, existing, sourceBox.Text, found);
            sourceError.Text = sourceBox.Text.Trim().Length == 0 ? string.Empty : problem ?? string.Empty;
            // The repository may be made before EFF is there: its Mods can be downloaded meanwhile.
            dialog.IsPrimaryButtonEnabled = !busy && found.State != EffInstallState.NoGame && problem is null;
            if (found.State != EffInstallState.NoGame && !asked) AskForLatest();
        }
        async void AskForLatest()
        {
            asked = true;
            try { latest = await services.Eff.LatestAsync(closed.Token); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException or IOException)
            {
                if (closed.IsCancellationRequested) return;
                AppLog.LogApplicationIssue("Look for EFF's latest release", ex);
                if (note.Length == 0) note = T("Eff.LatestUnknown");
            }
            if (!closed.IsCancellationRequested) Refresh();
        }
        async Task InstallAsync()
        {
            if (busy || latest is not { } release) return;
            (busy, note) = (true, string.Empty);
            (progress.IsIndeterminate, progress.Value) = (false, 0);
            Refresh();
            (state.Severity, state.Title, state.Message) = (InfoBarSeverity.Informational, T("Eff.Installing"), T("Eff.InstallingText", release.Loader.Name));
            try
            {
                EffInstallResult result = await services.Eff.InstallAsync(release, found.GameFolder,
                    (done, total) => dialog.DispatcherQueue.TryEnqueue(() => progress.Value = total is > 0 ? 100.0 * done / total.Value : 0), closed.Token);
                note = result.Backup is null ? T("Eff.Installed", release.Version) : T("Eff.InstalledOver", release.Version, string.Join(T("Common.ListSeparator"), result.Replaced), result.Backup);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (closed.IsCancellationRequested) return;
                AppLog.LogApplicationIssue("Install EFF", ex);
                note = services.Eff.Explain(ex);
            }
            busy = false;
            if (closed.IsCancellationRequested) return;
            found = EffInstallation.Inspect(gameBox.Text);
            Refresh();
        }
        void Look()
        {
            (found, note) = (EffInstallation.Inspect(gameBox.Text), string.Empty);
            Refresh();
        }
        gameBox.TextChanged += (_, _) => Look();
        sourceBox.TextChanged += (_, _) => Refresh();
        again.Click += (_, _) => Look();
        install.Click += async (_, _) => await InstallAsync();
        openReleases.Click += async (_, _) => await services.Dialogs.OpenExternalUrlAsync(EffInstallation.ReleasesUrl, T("Eff.SetupTitle"));
        makeFolder.Click += (_, _) =>
        {
            try
            {
                EffInstallation.MakeModsFolder(EffInstallation.Inspect(gameBox.Text));
                Look();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                AppLog.LogApplicationIssue("Make EFF's mods folder", ex);
                (state.Severity, state.Message) = (InfoBarSeverity.Error, ex.Message);
            }
        };
        Refresh();
        try { return await services.Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary ? new(found, Path.GetFullPath(sourceBox.Text.Trim())) : null; }
        finally { closed.Cancel(); }
    }

    // EFF's Mods beside EFMI's library, never in it: a Mod belongs to one repository.
    private static string SuggestSource(AppServices services)
    {
        string? efmi = services.Repositories.Items.FirstOrDefault(item => !item.IsEff && EffService.IsEndfield(item) && item.SourcePath.Length > 0)?.SourcePath;
        return efmi is null ? string.Empty : Path.TrimEndingDirectorySeparator(efmi) is var folder && Path.GetDirectoryName(folder) is null ? Path.Combine(folder, "EFF Mods") : folder + "-EFF";
    }

    private static string? SourceProblem(AppServices services, WorkspaceRepository? existing, string text, EffInstallation found)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        if (string.IsNullOrWhiteSpace(text)) return T("Eff.SourceMissing");
        try
        {
            string path = Path.GetFullPath(text.Trim());
            if (!Path.IsPathFullyQualified(text.Trim())) return T("Eff.SourceMissing");
            if (found.ModsFolder.Length > 0 && DeploymentPathSeparation.Compare(path, found.ModsFolder) != PathOverlap.None) return T("Eff.SourceIsLoader");
            return services.Repositories.Items.FirstOrDefault(item => item.Id != existing?.Id && !string.IsNullOrWhiteSpace(item.SourcePath)
                && DeploymentPathSeparation.Compare(path, item.SourcePath) != PathOverlap.None) is { } other ? T("Eff.SourceTaken", other.Name) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    private static Grid PathRow(TextBox box, string browse, Func<Task<string?>> pick)
    {
        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        var button = new Button { Content = browse };
        button.Click += async (_, _) => { if (await pick() is { Length: > 0 } path) box.Text = path; };
        Grid.SetColumn(button, 1);
        row.Children.Add(box);
        row.Children.Add(button);
        return row;
    }
}
