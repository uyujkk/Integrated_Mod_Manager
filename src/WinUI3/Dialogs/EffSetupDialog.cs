using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <param name="Found">EFF as it was in the game folder when the dialog closed.</param>
internal sealed record EffSetupResult(EffInstallation Found, string SourcePath);

/// <summary>
/// Setting EFF up with one button: the game is found, and the click installs or updates EFF, makes what it still needs and
/// uses a folder of its own for its Mods. Where things are is under "More options". The game folder is only looked at until
/// that click.
/// </summary>
internal static class EffSetupDialog
{
    private enum Need { Nothing, Install, Repair, Update }

    /// <param name="existing">An EFF repository to look at again; null for a new one.</param>
    public static async Task<EffSetupResult?> ShowAsync(AppServices services, WorkspaceRepository? existing)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        EffInstallation found = EffInstallation.Inspect(existing is null ? services.Eff.FindGameFolder() : EffService.Inspect(existing).GameFolder);

        var state = new InfoBar { IsOpen = true, IsClosable = false };
        AutomationProperties.SetAutomationId(state, "EffStateInfoBar");
        var progress = new ProgressBar { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(progress, T("Eff.Installing"));
        var pickGame = new Button { Content = T("Eff.PickGame") };
        AutomationProperties.SetAutomationId(pickGame, "EffPickGameButton");

        var gameBox = new TextBox { Text = found.GameFolder, PlaceholderText = T("Eff.GameFolderHint") };
        AutomationProperties.SetAutomationId(gameBox, "EffGameFolderBox");
        AutomationProperties.SetName(gameBox, T("Eff.GameFolder"));
        var sourceBox = new TextBox { Text = existing?.SourcePath ?? SuggestSource(services, found), PlaceholderText = T("Dialogs.FirstLevelModStoragePath") };
        AutomationProperties.SetAutomationId(sourceBox, "EffSourceBox");
        AutomationProperties.SetName(sourceBox, T("Eff.SourceFolder"));
        TextBlock sourceError = DialogLayout.FieldError();
        var openReleases = new HyperlinkButton { Content = T("Eff.OpenEffPage"), Padding = new Thickness(0, 4, 0, 4) };
        var places = new StackPanel { Spacing = 8 };
        places.Children.Add(new TextBlock { Text = T("Eff.GameFolder") });
        places.Children.Add(PathRow(gameBox, T("Common.Browse"), () => services.Dialogs.PickFolderAsync(gameBox.Text)));
        places.Children.Add(new TextBlock { Text = T("Eff.SourceFolder") });
        places.Children.Add(PathRow(sourceBox, T("Common.Browse"), () => services.Dialogs.PickFolderAsync(sourceBox.Text)));
        places.Children.Add(sourceError);
        places.Children.Add(openReleases);
        var more = new Expander { Header = T("Eff.MoreOptions"), Content = places, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(more, "EffMoreOptions");

        var panel = new StackPanel { Spacing = 12, MaxWidth = 560 };
        if (existing is null) panel.Children.Add(new TextBlock { Text = T("Eff.SetupIntro"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(state);
        panel.Children.Add(progress);
        panel.Children.Add(pickGame);
        // Before the button that installs it.
        panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = T("Eff.RiskTitle"), Message = T("Eff.Risk") });
        panel.Children.Add(more);

        var dialog = new ContentDialog
        {
            Title = T(existing is null ? "Eff.SetupTitle" : "Eff.SetupTitleExisting"),
            Content = new ScrollViewer { Content = panel, Padding = new Thickness(0, 0, 12, 0) },
            CloseButtonText = T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = services.Dialogs.Root
        };

        using var closed = new CancellationTokenSource();
        EffRelease? latest = null;
        bool asked = false, busy = false, done = false, unknown = false;
        // Why the last click did not get further.
        string problem = string.Empty;

        Need Needs()
        {
            if (found.State == EffInstallState.NotInstalled) return Need.Install;
            if (found.MissesDirect3D11) return Need.Repair;
            return latest is not null && EffInstaller.InstalledVersion(found.GameFolder) is { } here && here < latest.Version ? Need.Update : Need.Nothing;
        }
        void Refresh()
        {
            bool game = found.State != EffInstallState.NoGame;
            Need need = game ? Needs() : Need.Nothing;
            Version? installed = game ? EffInstaller.InstalledVersion(found.GameFolder) : null;
            var lines = new List<string>();
            (state.Severity, state.Title) = !game ? (InfoBarSeverity.Warning, T("Eff.StateNoGame")) : need switch
            {
                Need.Install => (InfoBarSeverity.Informational, T("Eff.StateNotInstalled")),
                Need.Repair => (InfoBarSeverity.Warning, T("Eff.StateIncomplete")),
                Need.Update => (InfoBarSeverity.Informational, T("Eff.NewVersion", latest!.Version)),
                _ => (InfoBarSeverity.Success, T("Eff.StateReady"))
            };
            if (!game) lines.Add(T("Eff.StateNoGameText"));
            else
            {
                lines.Add(T("Eff.GameAt", found.GameFolder));
                if (need == Need.Repair) lines.Add(T("Eff.NoDirect3D11"));
                if (need != Need.Nothing) lines.Add(latest is not null ? T("Eff.InstallNote", OnlineDownloadService.FormatFileSize(latest.Loader.Size)) : unknown ? T("Eff.LatestUnknown") : T("Eff.ToolsLooking"));
                else if (installed is not null) lines.Add(T("Eff.Version", installed));
                // Before EFF is there, a file of this name is another program's; the game brings none.
                if (need == Need.Install && File.Exists(Path.Combine(found.GameFolder, "vulkan-1.dll")) && !File.Exists(Path.Combine(found.PluginFolder, "eff.dll"))) lines.Add(T("Eff.OtherLoaderThere"));
                if (found.DeadLink is { } dead) lines.Add(T("Eff.ReplaceDeadLink", dead));
            }
            if (problem.Length > 0) lines.Add(problem);
            state.Message = string.Join("\n", lines);
            if (busy) (state.Severity, state.Title, state.Message) = (InfoBarSeverity.Informational, T("Eff.Installing"), T("Eff.InstallingText"));

            string? place = SourceProblem(services, existing, sourceBox.Text, found);
            sourceError.Text = game ? place ?? string.Empty : string.Empty;
            if (sourceError.Text.Length > 0) more.IsExpanded = true;
            pickGame.Visibility = game ? Visibility.Collapsed : Visibility.Visible;
            progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            more.IsEnabled = !busy;
            string use = T(existing is null ? "Eff.Use" : "Common.Save");
            dialog.PrimaryButtonText = need switch
            {
                Need.Install => T(existing is null ? "Eff.InstallAndUse" : "Eff.InstallOnly"),
                Need.Repair => T("Eff.Reinstall"),
                Need.Update => T("Eff.UpdateTo", latest!.Version),
                _ => use
            };
            // The repository may be made before EFF is there: its Mods can be downloaded meanwhile.
            dialog.SecondaryButtonText = need == Need.Nothing || busy ? string.Empty : T(need == Need.Install ? "Eff.SkipInstall" : "Eff.SkipUpdate");
            bool ready = !busy && game && place is null;
            (dialog.IsPrimaryButtonEnabled, dialog.IsSecondaryButtonEnabled) = (ready && (need == Need.Nothing || latest is not null), ready);
            if (game && !asked) AskForLatest();
        }
        async void AskForLatest()
        {
            asked = true;
            try { latest = await services.Eff.LatestAsync(closed.Token); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException or IOException)
            {
                if (closed.IsCancellationRequested) return;
                AppLog.LogApplicationIssue("Look for EFF's latest release", ex);
                unknown = true;
            }
            if (!closed.IsCancellationRequested) Refresh();
        }
        // Everything between the click and a game folder EFF can use. False when it could not be done, which is said.
        async Task<bool> PrepareAsync(bool install)
        {
            (busy, problem) = (true, string.Empty);
            (progress.IsIndeterminate, progress.Value) = (false, 0);
            Refresh();
            try
            {
                if (install && latest is { } release)
                {
                    await services.Eff.InstallAsync(release, found.GameFolder,
                        (got, total) => dialog.DispatcherQueue.TryEnqueue(() => progress.Value = total is > 0 ? 100.0 * got / total.Value : 0), closed.Token);
                }
                found = EffInstallation.Inspect(found.GameFolder);
                if (found.State is EffInstallState.NoModsFolder or EffInstallState.ModsLinkBroken)
                {
                    EffInstallation.MakeModsFolder(found);
                    found = EffInstallation.Inspect(found.GameFolder);
                }
                return true;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                if (closed.IsCancellationRequested) return false;
                AppLog.LogApplicationIssue("Install EFF", ex);
                problem = services.Eff.Explain(ex);
                found = EffInstallation.Inspect(found.GameFolder);
                return false;
            }
            finally
            {
                busy = false;
                if (!closed.IsCancellationRequested) Refresh();
            }
        }
        async void Finish(ContentDialogButtonClickEventArgs args, bool install)
        {
            // The dialog stays open while EFF is put in place.
            args.Cancel = true;
            if (busy || !await PrepareAsync(install)) return;
            done = true;
            dialog.Hide();
        }
        dialog.PrimaryButtonClick += (_, args) => Finish(args, Needs() != Need.Nothing);
        dialog.SecondaryButtonClick += (_, args) => Finish(args, false);
        gameBox.TextChanged += (_, _) =>
        {
            string suggested = SuggestSource(services, found);
            (found, problem) = (EffInstallation.Inspect(gameBox.Text), string.Empty);
            // The suggestion follows the game; a folder the user chose stays.
            if (existing is null && sourceBox.Text == suggested) sourceBox.Text = SuggestSource(services, found);
            Refresh();
        };
        sourceBox.TextChanged += (_, _) => Refresh();
        pickGame.Click += async (_, _) => { if (await services.Dialogs.PickFolderAsync(gameBox.Text) is { Length: > 0 } path) gameBox.Text = path; };
        openReleases.Click += async (_, _) => await services.Dialogs.OpenExternalUrlAsync(EffInstallation.ReleasesUrl, T("Eff.SetupTitle"));
        Refresh();
        try
        {
            await services.Dialogs.ShowAsync(dialog);
            return done ? new(found, Path.GetFullPath(sourceBox.Text.Trim())) : null;
        }
        finally { closed.Cancel(); }
    }

    // EFF's Mods beside EFMI's library, never in it: a Mod belongs to one repository. Without one, on the game's drive, but
    // not in the root of the system's.
    private static string SuggestSource(AppServices services, EffInstallation found)
    {
        string? efmi = services.Repositories.Items.FirstOrDefault(item => !item.IsEff && EffService.IsEndfield(item) && item.SourcePath.Length > 0)?.SourcePath;
        if (efmi is not null) return Path.TrimEndingDirectorySeparator(efmi) is var folder && Path.GetDirectoryName(folder) is null ? Path.Combine(folder, "EFF Mods") : folder + "-EFF";
        if (found.State == EffInstallState.NoGame) return string.Empty;
        string drive = Path.GetPathRoot(found.GameFolder)!;
        return Path.Combine(string.Equals(drive, Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : drive, "EFF Mods");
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
