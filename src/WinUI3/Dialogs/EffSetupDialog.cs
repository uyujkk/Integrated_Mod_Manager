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
/// where its Mods are kept. The game folder is only looked at, except for the plugin\mods folder, on the user's click.
/// </summary>
internal static class EffSetupDialog
{
    public const string ManagerReleasesUrl = "https://github.com/ssice-a/EFF-Mod-Manager/releases";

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
        var openManager = new Button { Content = T("Eff.OpenManagerPage"), Style = (Style)Application.Current.Resources["PrimaryButtonStyle"] };
        var openReleases = new Button { Content = T("Eff.OpenEffPage") };
        var makeFolder = new Button { Content = T("Eff.MakeModsFolder") };
        var again = new Button { Content = T("Eff.LookAgain") };
        var actions = new FlowPanel();
        foreach (Button button in new[] { openManager, openReleases, makeFolder, again }) actions.Children.Add(button);

        var sourceBox = new TextBox { Text = existing?.SourcePath ?? SuggestSource(services), PlaceholderText = T("Dialogs.FirstLevelModStoragePath") };
        AutomationProperties.SetAutomationId(sourceBox, "EffSourceBox");
        AutomationProperties.SetName(sourceBox, T("Eff.SourceFolder"));
        TextBlock sourceError = DialogLayout.FieldError();

        var game = new StackPanel { Spacing = 10 };
        game.Children.Add(PathRow(gameBox, T("Common.Browse"), () => services.Dialogs.PickFolderAsync(gameBox.Text)));
        game.Children.Add(state);
        game.Children.Add(actions);
        var source = new StackPanel { Spacing = 6 };
        source.Children.Add(PathRow(sourceBox, T("Common.Browse"), () => services.Dialogs.PickFolderAsync(sourceBox.Text)));
        source.Children.Add(sourceError);

        var panel = new StackPanel { Spacing = 12, MaxWidth = 620 };
        panel.Children.Add(new TextBlock { Text = T("Eff.SetupIntro"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(DialogLayout.Section(T("Eff.StepGame"), game, T("Eff.StepGameHint")));
        panel.Children.Add(DialogLayout.Section(T("Eff.StepSource"), source, T("Eff.StepSourceHint")));
        panel.Children.Add(DialogLayout.Section(T("Eff.StepUse"), new TextBlock { Text = T("Eff.StepUseText"), TextWrapping = TextWrapping.Wrap }));
        panel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = T("Eff.RiskTitle"), Message = T("Eff.Risk") });

        var dialog = new ContentDialog
        {
            Title = T(existing is null ? "Eff.SetupTitle" : "Eff.SetupTitleExisting"),
            Content = new ScrollViewer { Content = panel, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = T(existing is null ? "Eff.CreateRepository" : "Common.Save"),
            CloseButtonText = T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = services.Dialogs.Root
        };

        void Refresh()
        {
            (state.Severity, state.Title, state.Message) = found.State switch
            {
                EffInstallState.NoGame => (InfoBarSeverity.Warning, T("Eff.StateNoGame"), T("Eff.StateNoGameText")),
                EffInstallState.NotInstalled => (InfoBarSeverity.Warning, T("Eff.StateNotInstalled"),
                    T("Eff.StateNotInstalledText", found.GameFolder, string.Join(T("Common.ListSeparator"), found.Missing))),
                EffInstallState.ModsLinkBroken => (InfoBarSeverity.Error, T("Eff.StateLinkBroken"), T("Eff.StateLinkBrokenText", found.BrokenLinkTarget ?? "?")),
                EffInstallState.NoModsFolder => (InfoBarSeverity.Informational, T("Eff.StateNoMods"), T("Eff.StateNoModsText")),
                _ => (InfoBarSeverity.Success, T("Eff.StateReady"), T("Eff.StateReadyText", found.ModsFolder)
                    + (found.MissesDirect3D11 ? "\n" + T("Eff.NoDirect3D11") : string.Empty))
            };
            bool install = found.State == EffInstallState.NotInstalled || found.MissesDirect3D11;
            openManager.Visibility = openReleases.Visibility = install ? Visibility.Visible : Visibility.Collapsed;
            makeFolder.Visibility = found.State is EffInstallState.NoModsFolder or EffInstallState.ModsLinkBroken ? Visibility.Visible : Visibility.Collapsed;
            string? problem = SourceProblem(services, existing, sourceBox.Text, found);
            sourceError.Text = sourceBox.Text.Trim().Length == 0 ? string.Empty : problem ?? string.Empty;
            // The repository may be made before EFF is there: its Mods can be downloaded meanwhile.
            dialog.IsPrimaryButtonEnabled = found.State != EffInstallState.NoGame && problem is null;
        }
        void Look()
        {
            found = EffInstallation.Inspect(gameBox.Text);
            Refresh();
        }
        gameBox.TextChanged += (_, _) => Look();
        sourceBox.TextChanged += (_, _) => Refresh();
        again.Click += (_, _) => Look();
        openManager.Click += async (_, _) => await services.Dialogs.OpenExternalUrlAsync(ManagerReleasesUrl, T("Eff.SetupTitle"));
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
        return await services.Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary ? new(found, Path.GetFullPath(sourceBox.Text.Trim())) : null;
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
