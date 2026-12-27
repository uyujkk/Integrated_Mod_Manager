using System.ComponentModel;
using CommunityToolkit.WinUI.Controls;
using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The dashboard (stages J4, docs/development/UI-Structure-Plan.md and UI-Fluent-Design-Plan.md): the
/// current repository with its main actions, the quick actions, the paths in one expander, the
/// characters and every repository. It labels and lays itself out, shows <see cref="DashboardViewModel"/>
/// and <see cref="RepositoryPathsViewModel"/>, and sends clicks out as requests.
/// </summary>
public sealed partial class DashboardPage : UserControl
{
    private readonly AppServices _services;
    private readonly (TextBox Box, FontIcon Icon, bool ExpectFile)[] _pathStatusIcons;
    private int _layoutMode = -1;
    private string? _autoExpandedFor;

    internal DashboardPage(AppServices services)
    {
        _services = services;
        ViewModel = services.Dashboard;
        Paths = services.Paths;
        InitializeComponent();
        EdgeFade.Attach(DashboardScrollViewer);

        _pathStatusIcons =
        [
            (SourceTextBox, SourceStatusIcon, false),
            (TargetTextBox, TargetStatusIcon, false),
            (LauncherTextBox, LauncherStatusIcon, true)
        ];
        // The page lays itself out from its own size; a hidden page reports zero and lays out again when shown.
        DashboardScrollViewer.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width > 0) UpdateDashboardLayout();
        };
        Paths.PropertyChanged += (_, _) => RefreshPathsState();
        ViewModel.Refreshed += (_, _) => OnRefreshed();
        ViewModel.PropertyChanged += OnViewModelChanged;
        services.Language.LanguageChanged += (_, _) => ApplyLanguage();
        services.Appearance.ThemeChanged += (_, _) => RefreshPathsState();
        // The language is read from the settings after the page is made, so label again when it is shown.
        Loaded += (_, _) => ApplyLanguage();
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (Visibility == Visibility.Visible) RefreshPathsState();
        });
        ApplyLanguage();
    }

    public DashboardViewModel ViewModel { get; }

    // On screen: loaded, and not hidden while another section is shown (the window keeps a shown page).
    private bool IsShown => IsLoaded && Visibility == Visibility.Visible;

    public RepositoryPathsViewModel Paths { get; }

    /// <summary>The source, target and launcher boxes, for the window's focus tracking.</summary>
    internal IEnumerable<TextBox> PathTextBoxes => [SourceTextBox, TargetTextBox, LauncherTextBox];

    private string T(string key) => _services.Language.T(key);

    private string T(string key, params object?[] values) => _services.Language.T(key, values);

    private Brush ThemeBrush(string token) => ThemeTokens.Get(token, _services.Appearance.ThemeKey);

    private void ApplyLanguage()
    {
        RefreshGettingStartedCard();
        ToolTipService.SetToolTip(AddRepositoryButton, T("Localization.CreateRepository"));
        AutomationProperties.SetName(AddRepositoryButton, T("Localization.CreateRepository"));
        ToolTipService.SetToolTip(RenameRepositoryButton, T("Localization.EditCurrentRepository"));
        AutomationProperties.SetName(RenameRepositoryButton, T("Localization.EditCurrentRepository"));
        DashboardPageHeader.Title = T("Localization.RepositoryDashboard");
        DashboardPageHeader.Description = T("Localization.SwitchRepositoriesCreatePresetsReviewPath");
        DashboardAddRepositoryTextBlock.Text = T("Localization.NewRepository");
        DashboardEditRepositoryTextBlock.Text = T("Localization.EditCurrent");
        DashboardCurrentRepositoryLabelTextBlock.Text = T("Localization.ActiveRepository");
        DashboardOpenRepositoryButton.Content = T("Localization.OpenModManagement");
        ToolTipService.SetToolTip(DashboardOpenRepositoryButton, T("Localization.OpenModManagementForTheActive"));
        ToolTipService.SetToolTip(DashboardRepositorySwitcher, T("Localization.SwitchTheActiveRepository"));
        AutomationProperties.SetName(DashboardRepositorySwitcher, T("Localization.SwitchTheActiveRepository"));
        DashboardRepositoriesTitleTextBlock.Text = T("Common.AllRepositories");
        DashboardRepositoriesHintTextBlock.Text = T("Localization.CardsMarkTheActiveRepositoryAnd");
        DashboardCharactersTitleTextBlock.Text = T("Dashboard.Characters");
        DashboardCharactersHintTextBlock.Text = T("Dashboard.ClickACharacterToManage");

        // Quick actions: the card's title and one line of what it does; it is its own Narrator name.
        DashboardQuickActionsTitleTextBlock.Text = T("Dashboard.QuickActions");
        SetCard(DashboardBrowseOnlineButton, T("Dashboard.BrowseOnline"), T("Dashboard.BrowseOnlineHint"));
        SetCard(DashboardCheckUpdatesButton, T("Dashboard.CheckModUpdates"), T("Dashboard.CheckModUpdatesHint"));
        SetCard(DashboardRunLauncherButton, T("Dashboard.RunLauncher"), T("Dashboard.RunLauncherHint"));

        // Paths.
        DashboardPathsExpander.Header = T("RefinedWorkspace.CurrentRepositoryPaths");
        SetCard(SourcePathCard, T("Localization.ModStorage"), null);
        SetCard(TargetPathCard, T("Localization.TargetFolder"), null);
        SetCard(LauncherPathCard, T("Common.Launcher"), null);
        AutomationProperties.SetName(SourceTextBox, T("Localization.ModStorage"));
        AutomationProperties.SetName(TargetTextBox, T("Localization.TargetFolder"));
        AutomationProperties.SetName(LauncherTextBox, T("Common.Launcher"));
        PickSourceButton.Content = T("Localization.Browse");
        PickTargetButton.Content = T("Localization.Browse");
        PickLauncherButton.Content = T("Localization.BrowseEXE");
        OpenSourceButton.Content = T("Localization.OpenModStorage");
        OpenTargetButton.Content = T("Localization.OpenTargetFolder");
        OpenLauncherButton.Content = T("Localization.OpenLauncherFolder");
        SetCard(LinkDeploymentSettingsCard, T("Localization.DeployModsWithDirectoryJunctions"), T("Localization.LinkModeSharesRepositoryFilesLinking"));
        LinkDeploymentToggleSwitch.OnContent = T("Localization.Link");
        LinkDeploymentToggleSwitch.OffContent = T("Localization.Copy");
        AutomationProperties.SetName(LinkDeploymentToggleSwitch, T("Localization.DeployModsWithDirectoryJunctions"));
        DashboardPathsInfoBar.Title = T("Dashboard.ModFolderNotSet");
        DashboardSetPathsButton.Content = T("Dashboard.SetPaths");
        RefreshPathsHeader();
        RefreshBridgeButton();
        RefreshPathsState();
        OnRefreshed();
        UpdateDashboardLayout();
    }

    // The header is also the card's Narrator name.
    private static void SetCard(SettingsCard card, string header, string? description)
    {
        card.Header = header;
        // No description (null) hides the line under the header.
        card.Description = description!;
        AutomationProperties.SetName(card, header);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DashboardViewModel.CurrentRepositoryName):
                RefreshPathsHeader();
                RefreshPathsState();
                break;
            case nameof(DashboardViewModel.BridgeLabel):
                RefreshBridgeButton();
                break;
            case nameof(DashboardViewModel.GettingStarted):
            case nameof(DashboardViewModel.GettingStartedProgress):
                RefreshGettingStartedCard();
                break;
        }
    }

    // The window refreshed the cards: the repository switcher and the "New repository" menu follow them.
    private void OnRefreshed()
    {
        RefreshRepositorySwitcher();
        RefreshNewRepositoryMenu();
    }

    // The current repository's name opens a menu of every repository, the current one checked.
    private void RefreshRepositorySwitcher()
    {
        RepositoryCardViewModel? current = ViewModel.Repositories.FirstOrDefault(card => card.IsCurrent);
        DashboardCurrentRepositoryNameTextBlock.Text = current?.Name ?? T("Common.NoRepositorySelected");
        ToolTipService.SetToolTip(DashboardCurrentRepositoryNameTextBlock, current?.Name);
        DashboardRepositoryMenu.Items.Clear();
        foreach (RepositoryCardViewModel repository in ViewModel.Repositories)
        {
            var item = new ToggleMenuFlyoutItem { Text = repository.Name, IsChecked = repository.IsCurrent };
            string id = repository.Id;
            item.Click += (_, _) => ViewModel.Request(DashboardAction.SwitchRepository, id);
            DashboardRepositoryMenu.Items.Add(item);
        }
    }

    // A blank repository, then the built-in game presets.
    private void RefreshNewRepositoryMenu()
    {
        NewRepositoryMenu.Items.Clear();
        foreach (NewRepositoryChoice choice in ViewModel.NewRepositoryChoices)
        {
            var item = new MenuFlyoutItem { Text = choice.Label, Tag = choice.PresetId, Icon = new FontIcon { Glyph = choice.Glyph } };
            if (choice.ToolTip is not null) ToolTipService.SetToolTip(item, choice.ToolTip);
            item.Click += (_, _) => ViewModel.Request(DashboardAction.NewRepository, choice.PresetId);
            NewRepositoryMenu.Items.Add(item);
            if (choice.PresetId is null) NewRepositoryMenu.Items.Add(new MenuFlyoutSeparator());
        }
    }

    private void RefreshPathsHeader()
    {
        string repositoryName = string.IsNullOrEmpty(ViewModel.CurrentRepositoryName)
            ? T("Common.NoRepositorySelected")
            : ViewModel.CurrentRepositoryName;
        DashboardPathsExpander.Description = T("RefinedWorkspace.ThesePathsBelongOnlyToSwitching", repositoryName);
        LauncherTextBox.PlaceholderText = T(_services.Repositories.Selected?.IsEff == true ? "Eff.LauncherExe" : "Localization.SelectXXMILauncherExeOrAnother");
    }

    private void RefreshBridgeButton()
    {
        SetCard(BridgeOptionsButton, ViewModel.BridgeLabel, null);
        ToolTipService.SetToolTip(BridgeOptionsButton, T("EndfieldBridge.AppliesOnlyToThisEndfieldRepository"));
    }

    // Each path's icon says whether the folder (or the launcher file) exists; the expander's header says how many
    // are set. A missing Mod folder or game folder opens the paths once per repository, and a missing Mod folder
    // also shows the warning at the top.
    private void RefreshPathsState()
    {
        foreach ((TextBox box, FontIcon icon, bool expectFile) in _pathStatusIcons)
        {
            PathFieldStatus status = PathFieldStatuses.Evaluate(box.Text, expectFile);
            bool ready = status == PathFieldStatus.Ready;
            icon.Glyph = status == PathFieldStatus.Empty && expectFile ? "" : ready ? "" : "";
            icon.Foreground = status == PathFieldStatus.Empty && expectFile
                ? ThemeBrush("AppSecondaryDefaultForegroundBrush")
                : ThemeBrush(ready ? "AppSuccessBrush" : "AppDangerBrush");
            string tip = status switch
            {
                PathFieldStatus.Ready => T("Dashboard.PathFound"),
                PathFieldStatus.Missing => T("Dashboard.PathNotFound"),
                _ => T("Dashboard.PathNotSet")
            };
            ToolTipService.SetToolTip(icon, tip);
            AutomationProperties.SetName(icon, tip);
        }

        int missing = Paths.MissingRequiredCount;
        DashboardPathsSummaryTextBlock.Text = missing > 0 ? T("Dashboard.PathsMissing", missing) : T("Dashboard.PathsReady", Paths.ReadyCount);
        DashboardPathsSummaryTextBlock.Foreground = ThemeBrush(missing > 0 ? "AppDangerBrush" : "AppSecondaryDefaultForegroundBrush");
        bool hasRepository = !string.IsNullOrEmpty(ViewModel.CurrentRepositoryName);
        DashboardPathsInfoBar.IsOpen = hasRepository && Paths.SourceStatus != PathFieldStatus.Ready;
        // Opened only once the page is on screen: opening the expander before it is loaded leaves the window blank.
        if (hasRepository && missing > 0 && IsShown && _autoExpandedFor != ViewModel.CurrentRepositoryName)
        {
            _autoExpandedFor = ViewModel.CurrentRepositoryName;
            DashboardPathsExpander.IsExpanded = true;
        }
    }

    private void OnSetPathsClicked(object sender, RoutedEventArgs e)
    {
        DashboardPathsExpander.IsExpanded = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            DashboardPathsExpander.StartBringIntoView();
            SourceTextBox.Focus(FocusState.Programmatic);
        });
    }

    // Clicks the window answers.
    private void OnEditRepositoryDetailsClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.EditRepository);

    private void OnDashboardOpenRepositoryClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.OpenRepository);

    private void OnPickSourceClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.PickSource);

    private void OnPickTargetClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.PickTarget);

    private void OnPickLauncherClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.PickLauncher);

    private void OnOpenSourceClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.OpenSource);

    private void OnOpenTargetClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.OpenTarget);

    private void OnOpenLauncherClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.OpenLauncher);

    private void OnBridgeOptionsClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.BridgeOptions);

    private void OnDashboardBrowseOnlineClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.BrowseOnline);

    private void OnDashboardCheckUpdatesClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.CheckModUpdates);

    private void OnRunLauncherClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.RunLauncher);

    private void OnDashboardCharacterClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CharacterChipViewModel character)
        {
            character.OpenCommand.Execute(null);
        }
    }

    // Layout: quick actions in a row and characters beside the repositories on wide pages, stacked on narrow ones.
    private double PageWidth()
        => DashboardScrollViewer.ActualWidth > 0 ? DashboardScrollViewer.ActualWidth : Math.Max(420, (XamlRoot?.Size.Width ?? 0) - 240);

    private void UpdateDashboardLayout()
    {
        double available = PageWidth();
        bool twoColumns = DashboardLayoutPolicy.UsesTwoColumns(available);
        bool oneRowStrip = DashboardLayoutPolicy.StripFitsOneRow(available);
        int mode = (twoColumns ? 2 : 0) + (oneRowStrip ? 1 : 0);
        if (_layoutMode == mode)
        {
            return;
        }
        _layoutMode = mode;

        Arrange(DashboardQuickActionsGrid, twoColumns ? 3 : 1);
        DashboardMainGrid.ColumnDefinitions.Clear();
        DashboardMainGrid.RowDefinitions.Clear();
        if (twoColumns)
        {
            DashboardMainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
            DashboardMainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        else
        {
            DashboardMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            DashboardMainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        Place(DashboardCharactersCard, 0, 0);
        Place(DashboardRepositoriesCard, twoColumns ? 0 : 1, twoColumns ? 1 : 0);

        // On narrow pages the actions move under the repository's name.
        Grid.SetRow(DashboardStripActions, oneRowStrip ? 0 : 1);
        Grid.SetColumn(DashboardStripActions, oneRowStrip ? 2 : 1);
        DashboardStripGrid.RowSpacing = oneRowStrip ? 0 : 12;
        DashboardStripActions.HorizontalAlignment = oneRowStrip ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    private static void Place(FrameworkElement child, int row, int column)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
    }

    // Equal columns, filled row by row.
    private static void Arrange(Grid grid, int columns)
    {
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (int column = 0; column < columns; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        int count = grid.Children.Count;
        for (int row = 0; row < (count + columns - 1) / columns; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (int slot = 0; slot < count; slot++)
        {
            var child = (FrameworkElement)grid.Children[slot];
            Grid.SetRow(child, slot / columns);
            Grid.SetColumn(child, slot % columns);
            // Cards in one row take the height of the tallest.
            child.VerticalAlignment = VerticalAlignment.Stretch;
        }
    }

    // --- "First steps" ---

    // Each task: what to do, a line on how, and the button that takes the user there (a feature of the search's
    // directory, or the search itself).
    private (string Title, string Detail, string Action, string? Feature) GettingStartedText(GettingStartedTask task) => task switch
    {
        GettingStartedTask.Paths => (T("GettingStarted.Paths"), T("GettingStarted.PathsDetail"), T("GettingStarted.PathsAction"), "Paths"),
        GettingStartedTask.FirstMod => (T("GettingStarted.FirstMod"), T("GettingStarted.FirstModDetail"), T("GettingStarted.FirstModAction"), "Import"),
        GettingStartedTask.Deploy => (T("GettingStarted.Deploy"), T("GettingStarted.DeployDetail"), T("GettingStarted.DeployAction"), "Deploy"),
        GettingStartedTask.Search => (T("GettingStarted.Search"), T("GettingStarted.SearchDetail"), T("GettingStarted.SearchAction"), null),
        _ => (T("GettingStarted.Shortcuts"), T("GettingStarted.ShortcutsDetail"), T("GettingStarted.ShortcutsAction"), "Overlay")
    };

    private void RefreshGettingStartedCard()
    {
        if (ViewModel.GettingStarted is not { IsPending: true })
        {
            GettingStartedCard.Visibility = Visibility.Collapsed;
            return;
        }
        GettingStartedProgress progress = ViewModel.GettingStartedProgress;
        int done = GettingStartedChecklist.DoneCount(progress), total = GettingStartedChecklist.Tasks.Count;
        bool allDone = done == total;
        GettingStartedTitleTextBlock.Text = T("GettingStarted.Title");
        GettingStartedProgressTextBlock.Text = allDone ? T("GettingStarted.AllDone") : T("GettingStarted.Progress", done, total);
        GettingStartedProgressBar.Maximum = total;
        GettingStartedProgressBar.Value = done;
        AutomationProperties.SetName(GettingStartedProgressBar, GettingStartedProgressTextBlock.Text);
        GettingStartedCloseButton.Content = allDone ? T("GettingStarted.Close") : T("GettingStarted.Hide");
        ToolTipService.SetToolTip(GettingStartedCloseButton, T("GettingStarted.HideHint"));
        AutomationProperties.SetHelpText(GettingStartedCloseButton, T("GettingStarted.HideHint"));

        GettingStartedTaskPanel.Children.Clear();
        GettingStartedTask? next = GettingStartedChecklist.Next(progress);
        foreach (GettingStartedTask task in GettingStartedChecklist.Tasks)
            GettingStartedTaskPanel.Children.Add(CreateGettingStartedRow(task, GettingStartedChecklist.IsDone(task, progress), task == next));
        GettingStartedCard.Visibility = Visibility.Visible;
    }

    private FrameworkElement CreateGettingStartedRow(GettingStartedTask task, bool done, bool next)
    {
        (string title, string detail, string action, string? feature) = GettingStartedText(task);
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // A filled check once done, an empty ring while open.
        var mark = new FontIcon
        {
            Glyph = ((char)(done ? 0xEC61 : 0xEA3A)).ToString(), FontSize = 18, VerticalAlignment = VerticalAlignment.Center,
            Opacity = done ? 1 : 0.6
        };
        if (done) mark.Foreground = ThemeBrush("AppSuccessBrush");
        row.Children.Add(mark);
        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title, TextWrapping = TextWrapping.Wrap,
            FontWeight = next ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            Opacity = done ? 0.7 : 1
        });
        if (!done) text.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CaptionTextStyle"] });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (!done)
        {
            var button = new Button
            {
                Content = action, MinHeight = 30, Padding = new Thickness(12, 3, 12, 4), VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)Application.Current.Resources[next ? "AccentButtonStyle" : "SecondaryButtonStyle"]
            };
            AutomationProperties.SetAutomationId(button, "GettingStarted" + task + "Button");
            AutomationProperties.SetName(button, action + ": " + title);
            button.Click += (_, _) =>
            {
                if (feature is null) ViewModel.Request(DashboardAction.OpenSearch);
                else ViewModel.Request(DashboardAction.RunFeature, feature);
            };
            Grid.SetColumn(button, 2);
            row.Children.Add(button);
        }
        AutomationProperties.SetName(row, (done ? T("GettingStarted.DoneTask") : T("GettingStarted.OpenTask")) + ": " + title);
        return row;
    }

    private void OnGettingStartedCloseClicked(object sender, RoutedEventArgs e) => ViewModel.Request(DashboardAction.GettingStartedClosed);
}
