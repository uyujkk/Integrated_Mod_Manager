using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// Users said guidance was unclear and many features were hard to find in second-level or right-click menus, and a
// step-by-step popup at first start was not wanted. So the window helps without interrupting:
// - the search (Ctrl+K) lists every feature and where it is, and "takes you there" (FeatureCatalog, Spotlight);
// - the dashboard's "First steps" card ticks off a few first tasks as they are done anywhere in the app;
// - after a first install each page shows one short hint, over with its X or once the user goes to another page;
// - the title bar's help button opens the user guide for the page on screen.
public sealed partial class MainWindow
{
    private Spotlight? _spotlight;

    // Features whose place changes data, restarts the app or flips a switch: picking them again only focuses the place,
    // so nothing happens without the user pressing it.
    private static readonly HashSet<string> FocusOnlyFeatures = new(StringComparer.Ordinal)
    {
        "Deploy", "DeleteMod", "SeveralMods", "SaveSlot", "RestoreLoader", "ApplyPreset", "ModKeys", "Rollback", "Elevate",
        "ClearSignIn", "Feedback", "Convert"
    };

    // Picked in the search: go to the page, make it ready, and point at the place. The first time a feature is picked it
    // shows where the place is; after that it is used directly, like a start screen tile. Places that need a selection
    // first (a character, an open Mod) say where they are instead.
    private async void RunFeature(string id, bool show = false)
    {
        try
        {
            FeatureEntry? feature = FeatureCatalog.Build(T).FirstOrDefault(entry => entry.Id == id);
            if (feature is null) return;
            if (feature.Prepare == "getstarted") ShowGettingStarted();
            // The overlay's tour runs in the overlay: open it and start the tour once it is laid out.
            if (feature.Prepare == "overlay:guide")
            {
                _services.Overlay.Open();
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, _services.Overlay.StartGuide);
                return;
            }
            // So does a part of the overlay.
            if (feature.Prepare is { } prepare && prepare.StartsWith("overlay:", StringComparison.Ordinal))
            {
                _services.Overlay.Open();
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (!_services.Overlay.ShowPart(prepare["overlay:".Length..])) ShowAppNotification(T("Features.WhereNotice", feature.Title, feature.Where), InfoBarSeverity.Informational);
                });
                return;
            }
            if (feature.Section is PrimarySection section && _shell.CurrentSection != section) NavigateToPrimarySection(section);
            switch (feature.Prepare)
            {
                case "updates:mods": _services.Updates.View = UpdatesPageView.Mods; break;
                case "updates:downloads": _services.Updates.View = UpdatesPageView.Downloads; break;
                case "updates:recovery": _services.Updates.View = UpdatesPageView.Recovery; break;
                case "workspace:presets": EnsureWorkspacePage().SetRepositoryWorkspaceViewV4(RepositoryWorkspaceView.Presets); break;
            }
            _spotlight ??= new Spotlight(RootGrid);
            bool firstTime = _shell.GuidedFeatures.Add(feature.Id);
            if (firstTime) SaveShellConfig();
            SpotlightMode mode = firstTime || show ? SpotlightMode.Show : FocusOnlyFeatures.Contains(feature.Id) ? SpotlightMode.Focus : SpotlightMode.Use;
            // The workspace's view buttons are toggle buttons, which the spotlight never presses; using them is choosing the view.
            if (mode == SpotlightMode.Use && feature.Id is "Presets" or "Covers")
                EnsureWorkspacePage().SetRepositoryWorkspaceViewV4(feature.Id == "Presets" ? RepositoryWorkspaceView.Presets : RepositoryWorkspaceView.Covers);
            bool shown = feature.Target is { } target && await _spotlight.ShowAsync(target, feature.Container, feature.Title, mode);
            if (!shown) ShowAppNotification(T("Features.WhereNotice", feature.Title, feature.Where), InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            ReportUiActionFailure("RunFeature", ex);
        }
    }

    private void OnCommandPaletteOpened()
    {
        if (_shell.SearchUsed) return;
        _shell.SearchUsed = true;
        SaveShellConfig();
        RefreshGettingStarted();
    }

    // --- The dashboard's "First steps" card ---

    private GettingStartedProgress CurrentGettingStartedProgress()
    {
        WorkspaceRepository? repository = GetSelectedRepository();
        RepositoryContentSummary? summary = repository is null ? null : GetKnownRepositorySummary(repository);
        var characters = _services.Workspace.Characters.All;
        bool hasMods = summary is { ModCount: > 0 } || characters.Any(character => character.Children.Count > 0);
        bool deployed = _services.Install.CopyRecordsSnapshot().Count > 0
            || characters.Any(character => character.Children.Any(mod => mod.IsDeployed));
        return new GettingStartedProgress(repository is not null && IsRepositoryReady(repository), hasMods, deployed,
            _shell.SearchUsed, _shell.ShortcutsVisited);
    }

    private void RefreshGettingStarted()
    {
        _services.Dashboard.GettingStartedProgress = CurrentGettingStartedProgress();
        _services.Dashboard.GettingStarted = _shell.GettingStarted.IsPending ? _shell.GettingStarted : null;
    }

    private void ShowGettingStarted()
    {
        _shell.GettingStarted.Show();
        SaveShellConfig();
        RefreshGettingStarted();
    }

    private void OnGettingStartedClosed()
    {
        _shell.GettingStarted.Close();
        RefreshGettingStarted();
        SaveShellConfig();
    }

    private void MarkShortcutsVisited()
    {
        if (_shell.ShortcutsVisited) return;
        _shell.ShortcutsVisited = true;
        RefreshGettingStarted();
    }

    // --- One hint per page, after a first install (PageHints) ---

    private static string? PageHintId(PrimarySection section) => section switch
    {
        PrimarySection.Repository => "repository",
        PrimarySection.Online => "online",
        PrimarySection.Updates => "updates",
        PrimarySection.Shortcuts => "shortcuts",
        _ => null
    };

    private void RefreshPageHint()
    {
        if (PageHintInfoBar is null) return;
        string? id = PageHintId(_shell.CurrentSection);
        // The page that showed its hint was left.
        if (PageHintInfoBar.IsOpen && PageHintInfoBar.Tag is string shown && shown != id) FinishPageHint(shown);
        if (id is null || !_shell.PageHints.Pending.Contains(id))
        {
            PageHintInfoBar.IsOpen = false;
            PageHintInfoBar.Visibility = Visibility.Collapsed;
            return;
        }
        PageHintInfoBar.Tag = id;
        PageHintInfoBar.Title = T("PageHints.Title");
        PageHintInfoBar.Message = id switch
        {
            "repository" => T("PageHints.Repository"),
            "online" => T("PageHints.Online"),
            "updates" => T("PageHints.Updates"),
            _ => T("PageHints.Shortcuts")
        };
        if (PageHintInfoBar.ActionButton is not Button all)
        {
            all = new Button();
            AutomationProperties.SetAutomationId(all, "PageHintAllFeaturesButton");
            all.Click += (_, _) => OpenCommandPalette();
            PageHintInfoBar.ActionButton = all;
        }
        all.Content = T("PageHints.AllFeatures");
        PageHintInfoBar.Visibility = Visibility.Visible;
        PageHintInfoBar.IsOpen = true;
    }

    private void FinishPageHint(string page)
    {
        if (_shell.PageHints.Finish(page)) SaveShellConfig();
    }

    private void OnPageHintClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        // Closed takes no room, also in the margin under it.
        sender.Visibility = Visibility.Collapsed;
        if (args.Reason == InfoBarCloseReason.CloseButton && sender.Tag is string id) FinishPageHint(id);
    }

    // --- Help for the page on screen ---

    private const string GuidesUrl = AppUpdateService.GitHubRepositoryUrl + "/blob/main/docs/guides/";

    private string HelpUrl(PrimarySection section)
    {
        bool chinese = _services.Language.IsChinese;
        string page = section switch
        {
            PrimarySection.Dashboard => chinese ? "快速上手" : "Quick-Start",
            PrimarySection.Online or PrimarySection.Updates => chinese ? "浏览与下载" : "Browse-and-Download",
            PrimarySection.Shortcuts => chinese ? "快捷键与浮窗" : "Shortcut-Panel",
            _ => chinese ? "用户手册" : "User-Guide"
        };
        return GuidesUrl + (chinese ? "zh-CN/" : "en/") + Uri.EscapeDataString(page) + ".md";
    }

    private async void OnTitleBarHelpClicked(object sender, RoutedEventArgs e)
        => await RunUiActionAsync("Open help", () => OpenExternalUrlAsync(HelpUrl(_shell.CurrentSection), T("Common.OpenPageFailed")));

    private void ApplyHelpLanguage()
    {
        string name = T("Help.ThisPage");
        ToolTipService.SetToolTip(TitleBarHelpButton, name);
        AutomationProperties.SetName(TitleBarHelpButton, name);
        RefreshPageHint();
    }
}
