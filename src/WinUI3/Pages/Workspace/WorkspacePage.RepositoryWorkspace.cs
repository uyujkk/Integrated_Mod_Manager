using System.Collections.Specialized;
using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Repository;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ModFolderCopier.WinUI;

public sealed partial class WorkspacePage
{
    private bool _repositoryV4Ready;
    private bool _syncingRepositorySelection;
    private bool _repositoryRefreshQueued;
    private bool _repositoryCoverLayoutQueued;
    private bool _refreshingRepositoryPicker;
    private bool _refreshingCombinationWorkspace;
    private bool _repositoryDetailDialogOpen;
    internal bool _repositoryWorkspaceBusy;
    // The Mod list state is WorkspaceService's (stage J finish, step 7b): the window saves its view and widths.
    internal ModListViewModel _modList => _services.Workspace.ModList;
    private readonly ModDetailsViewModel _modDetails = new();
    private readonly HashSet<SecondLevelFolderItem> _repositoryCoversLoading = [];
    private ToggleButton[] _repositoryModeButtons = [];
    internal TextBox? _repositoryModSearch;
    private EmptyState? _repositoryEmptyState;
    private StackPanel? _repositoryEmptyButtons;
    private HyperlinkButton? _repositoryEmptyAdopt;
    private Border? _repositorySetupCard;
    private TextBlock? _repositorySetupTitle;
    private TextBlock? _repositorySetupProgress;
    private SetupStepRow[] _repositorySetupSteps = [];
    private ToggleButton[] _repositoryStateChips = [];
    private TextBlock[] _repositoryInfoLabels = [];
    private HyperlinkButton? _repositoryInfoSource;
    private TextBlock? _repositoryInfoSourceEmpty;
    private Button? _repositoryEditSource;
    private Button? _repositoryAddTags;
    private StackPanel? _repositoryInfoTags;
    private TextBlock? _repositoryInfoNoTags;
    private TextBlock? _repositoryInfoSize;
    private TextBlock? _repositoryLinkEditorTitle;
    private TextBlock? _repositoryPreviewCaption;
    private Border? _repositoryPreviewCaptionHost;
    private Button? _repositoryPreviousPreviewButton;
    private Button? _repositoryNextPreviewButton;
    private Button? _repositorySetCoverPreviewButton;
    private TextBlock? _repositorySetCoverPreviewLabel;
    private string? _repositoryShownPreviewPath;
    private Button? _repositoryFetchOnlinePreviewButton;
    private readonly HashSet<string> _fetchingOnlinePreviews = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _modIniReferencedImagesCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<SecondLevelFolderItem, Task<long?>> _modSizeTasks = [];
    private TextBlock? _repositoryTargetStatus;
    private int _repositorySizeRevision;

    // One step of the first-run checklist: done mark or step number, what to set, and the button that sets it.
    private sealed record SetupStepRow(FontIcon Done, Border Number, TextBlock Title, TextBlock Detail, Button Action);
    private Button? _repositoryEmptyImport;
    private Button? _repositoryEmptyOnline;
    private ScrollViewer? _repositoryCoverGrid;
    private ItemsRepeater? _repositoryCoverRepeater;
    private UniformGridLayout? _repositoryCoverWrap;
    private Button? _repositoryOpenDetails;
    private Button? _repositoryCopyModPath;
    private TextBlock? _repositorySelectedPath;
    private TextBlock? _repositoryTaskStatusText;
    private FontIcon? _repositoryTaskStatusIcon;
    internal Grid? _combinationWorkspace;
    private ListView? _combinationPresetList;
    private StackPanel? _combinationMemberPanel;
    private TextBlock? _combinationWorkspaceTitle;
    private TextBlock? _combinationMemberTitle;
    private TextBlock? _combinationRecoveryTitle;
    private TextBlock? _combinationRecoveryHint;
    private TextBlock? _combinationNoProfiles;

    // What a restore changes: Mods and values, only the Mods (OV-28) or only the values (OV-27).
    private ComboBox? _combinationRestoreMode;
    private Border? _combinationRecoveryCard;

    // Reuse the real controls and handlers. No parallel deployment or persistence implementation.
    internal void InitializeRepositoryWorkspaceV4()
    {
        _repositoryModSearch = new TextBox { Height = 36, MinWidth = 0 };
        // The search's feature directory points at these places by automation id.
        AutomationProperties.SetAutomationId(_repositoryModSearch, "RepositoryModSearchBox");
        _repositoryModSearch.TextChanged += (_, _) => RefreshRepositoryModView();
        AutomationProperties.SetName(_repositoryModSearch, T("RepositoryWorkspace.SearchMods"));
        RepositoryDecorateButton(CreateFirstLevelButton, "\uE710", true);
        UpdateCharacterHeaderActions();

        RepositoryDecorateButton(DeleteSecondLevelButton, "\uE74D", true);
        RepositoryDecorateButton(RenameFirstLevelButton, "\uE70F", true);
        InitializeLocalTagControls(ModCardGrid);
        _repositoryStateChips = Enum.GetValues<ModStateFilter>().Select(filter =>
        {
            var chip = new ToggleButton
            {
                MinHeight = 28, Padding = new Thickness(12, 2, 12, 2), CornerRadius = new CornerRadius(14),
                Tag = filter, IsChecked = filter == _modList.StateFilter
            };
            chip.Click += (_, _) => SetRepositoryStateFilter((ModStateFilter)chip.Tag);
            RepositoryStateChipsPanel.Children.Add(chip);
            return chip;
        }).ToArray();

        _repositoryCoverWrap = new UniformGridLayout
        {
            // Fill each row left-to-right; the enclosing viewer scrolls vertically.
            Orientation = Orientation.Horizontal, MinItemWidth = 236, MinItemHeight = 240,
            ItemsStretch = UniformGridLayoutItemsStretch.Fill,
            ItemsJustification = UniformGridLayoutItemsJustification.Start,
            MinRowSpacing = 8, MinColumnSpacing = 8
        };
        _repositoryCoverRepeater = new ItemsRepeater
        {
            ItemsSource = _modList.VisibleMods,
            ItemTemplate = (DataTemplate)Resources["RepositoryCoverTemplate"],
            Layout = _repositoryCoverWrap,
            // A finite positive width is required before the first measure pass.
            Width = 236,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _repositoryCoverRepeater.ElementPrepared += (repeater, args) =>
        {
            if (_modList.VisibleMods.ElementAtOrDefault(args.Index) is { } mod)
            {
                if (args.Element is FrameworkElement element) element.DataContext = mod;
                LoadRepositoryCoverV4(mod);
                _ = EnsureModSizeAsync(mod);
                _ = EnsureModShortcutCountAsync(mod);
            }
        };
        _repositoryCoverGrid = new ScrollViewer
        {
            Content = _repositoryCoverRepeater,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed
        };
        EdgeFade.Attach(_repositoryCoverGrid);
        _repositoryCoverGrid.Loaded += (_, _) =>
        {
            QueueRepositoryCoverLayoutV4();
        };
        _repositoryCoverGrid.SizeChanged += (_, _) =>
        {
            QueueRepositoryCoverLayoutV4();
        };
        SecondLevelListView.ItemsSource = _modList.VisibleMods;
        // List rows show the same cover thumbnail as the cover view, loaded as rows come into view.
        SecondLevelListView.ContainerContentChanging += (list, args) =>
        {
            if (args.InRecycleQueue || args.Item is not SecondLevelFolderItem mod) return;
            LoadRepositoryCoverV4(mod);
            _ = EnsureModSizeAsync(mod);
            _ = EnsureModShortcutCountAsync(mod);
        };
        RepositoryModViewsGrid.Children.Add(_repositoryCoverGrid);
        RepositoryModViewsGrid.Children.Add(CreateRepositoryEmptyState());

        InitializeRepositoryInspectorV4();
        InitializeCombinationWorkspaceV4();
        InitializeRepositoryToolbarV4();
        // The repository is initially hidden on a clean install. Its first real
        // viewport is measured only when the user opens it, not when _host.Root loads.
        WorkspaceScrollViewer.SizeChanged += (_, _) => UpdateRepositoryWorkspaceLayoutV4();
        _services.Workspace.SecondLevelItems.CollectionChanged += OnRepositoryCatalogChanged;
        _repositoryV4Ready = true;
        _host.Root.ActualThemeChanged += (_, _) => UpdateRepositoryWorkspaceLanguageV4();
        UpdateRepositoryWorkspaceLanguageV4();
        RefreshRepositoryModView();
        SetRepositoryWorkspaceViewV4(_modList.View, save: false);
    }

    private void OnCharacterMoreClicked(object sender, RoutedEventArgs e)
    {
        if (_services.Workspace.Characters.Selected is { } item)
            CreateFirstLevelMenu(item).ShowAt((FrameworkElement)sender,
                new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    private void OnRepositoryWorkspacePickerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingRepositoryPicker || _repositoryWorkspaceBusy) return;
        if (RepositoryWorkspacePicker.SelectedItem is ComboBoxItem { Tag: string id }
            && !string.Equals(id, _services.Repositories.SelectedId, StringComparison.Ordinal))
            _host.SwitchRepository(id, openManager: true);
    }

    private void OnRepositoryOpenModFolderClicked(object sender, RoutedEventArgs e)
    {
        if (GetSelectedSecondLevelItem() is { } mod) _services.Dialogs.OpenDirectory(mod.Path, T("Common.ModFolder"));
    }

    private void InitializeRepositoryToolbarV4()
    {
        // The command bar's buttons carry their own icons and labels (stage J7-b); the refresh label is only a tooltip.
        RefreshButton.LabelPosition = CommandBarLabelPosition.Collapsed;
        _repositoryModeButtons = Enumerable.Range(0, 3).Select(index =>
        {
            var button = new ToggleButton { MinHeight = 34, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(4), Tag = (RepositoryWorkspaceView)index };
            AutomationProperties.SetAutomationId(button, "RepositoryView" + (RepositoryWorkspaceView)index);
            button.Click += (_, _) => SetRepositoryWorkspaceViewV4((RepositoryWorkspaceView)button.Tag);
            RepositoryViewButtonsPanel.Children.Add(button);
            return button;
        }).ToArray();
        _repositoryOpenDetails = RepositoryButton("\uE8A5", async (_, _) => await ShowRepositoryDetailsV4Async());
        AutomationProperties.SetAutomationId(_repositoryOpenDetails, "RepositoryOpenDetailsButton");
        RepositoryViewButtonsPanel.Children.Add(_repositoryOpenDetails);
        InitializeExistingModImportCommands(RepositoryViewButtonsPanel);
        InitializeLoaderMenu(RepositoryViewButtonsPanel);

        InitializeRepositoryStatusV4();
        FirstCountTextBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => RefreshRepositoryCountsV4());
        SecondCountTextBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => RefreshRepositoryCountsV4());
    }

    private void InitializeRepositoryStatusV4()
    {
        foreach (var element in new FrameworkElement[] { CopyProgressBar, ProgressTextBlock, StatusTextBlock, AuthorTextBlock, RepositoryCountTextBlock })
            RepositoryDetach(element);

        var footer = RepositoryRows(GridLength.Auto, GridLength.Auto);
        footer.RowSpacing = 3;
        var line = RepositoryColumns(GridLength.Auto, GridLength.Auto,
            new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto);
        line.MinHeight = 22;
        line.ColumnSpacing = 12;
        var task = RepositoryColumns(GridLength.Auto, GridLength.Auto);
        task.ColumnSpacing = 7;
        _repositoryTaskStatusIcon = new FontIcon { Glyph = "\uE73E", FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        _repositoryTaskStatusText = RepositoryText(12, true);
        _repositoryTaskStatusText.TextTrimming = TextTrimming.CharacterEllipsis;
        _repositoryTaskStatusText.TextWrapping = TextWrapping.NoWrap;
        task.Children.Add(_repositoryTaskStatusIcon);
        Grid.SetColumn(_repositoryTaskStatusText, 1); task.Children.Add(_repositoryTaskStatusText);
        line.Children.Add(task);

        var separator = RepositoryText(13);
        separator.Text = "|";
        separator.Opacity = .3;
        Grid.SetColumn(separator, 1); line.Children.Add(separator);
        StatusTextBlock.FontSize = 13;
        StatusTextBlock.TextWrapping = TextWrapping.NoWrap;
        StatusTextBlock.TextTrimming = TextTrimming.CharacterEllipsis;
        StatusTextBlock.VerticalAlignment = VerticalAlignment.Center;
        StatusTextBlock.IsTextSelectionEnabled = true;
        Grid.SetRow(StatusTextBlock, 0); Grid.SetColumn(StatusTextBlock, 2); line.Children.Add(StatusTextBlock);
        AuthorTextBlock.FontSize = 12;
        AuthorTextBlock.Opacity = .7;
        _repositoryTargetStatus = RepositoryText(12);
        _repositoryTargetStatus.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(RepositoryCountTextBlock, 0); Grid.SetColumn(RepositoryCountTextBlock, 3); line.Children.Add(RepositoryCountTextBlock);
        Grid.SetColumn(_repositoryTargetStatus, 4); line.Children.Add(_repositoryTargetStatus);
        Paths.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RepositoryPathsViewModel.Target)) RefreshRepositoryStatusV4();
        };
        Grid.SetRow(AuthorTextBlock, 0); Grid.SetColumn(AuthorTextBlock, 5); line.Children.Add(AuthorTextBlock);
        footer.Children.Add(line);

        CopyProgressBar.Height = 2;
        CopyProgressBar.MinHeight = 0;
        Grid.SetRow(CopyProgressBar, 1); footer.Children.Add(CopyProgressBar);
        // Keep the existing progress source and handlers, but display a compact idle label.
        ProgressTextBlock.Visibility = Visibility.Collapsed;
        footer.Children.Add(ProgressTextBlock);
        WorkspaceStatusCard.Child = footer;
        WorkspaceStatusCard.Padding = new Thickness(12, 6, 12, 6);
        WorkspaceStatusCard.CornerRadius = new CornerRadius(4);
        ProgressTextBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => RefreshRepositoryStatusV4());
        StatusTextBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => RefreshRepositoryStatusV4());
        CopyProgressBar.RegisterPropertyChangedCallback(RangeBase.ValueProperty, (_, _) => RefreshRepositoryStatusV4());
        RefreshRepositoryStatusV4();
    }

    private void RefreshRepositoryStatusV4()
    {
        if (_repositoryTaskStatusText is null || _repositoryTaskStatusIcon is null) return;
        string message = ProgressTextBlock.Text ?? string.Empty;
        bool noTask = string.IsNullOrWhiteSpace(message)
            || UiText.Languages.Any(language => message == UiText.Get(language, "Common.NoActiveCopyTask"));
        _repositoryTaskStatusText.Text = noTask
            ? (_repositoryWorkspaceBusy ? T("RepositoryWorkspace.Working") : T("RepositoryWorkspace.Idle"))
            : message;
        _repositoryTaskStatusIcon.Glyph = _repositoryWorkspaceBusy ? "\uE895" : "\uE73E";
        ToolTipService.SetToolTip(_repositoryTaskStatusText, message);
        ToolTipService.SetToolTip(StatusTextBlock, StatusTextBlock.Text);
        CopyProgressBar.IsIndeterminate = _repositoryWorkspaceBusy && CopyProgressBar.Value <= 0;
        CopyProgressBar.Visibility = _repositoryWorkspaceBusy ? Visibility.Visible : Visibility.Collapsed;
        double width = WorkspaceScrollViewer.ActualWidth;
        _repositoryTaskStatusText.MaxWidth = width > 0 && width < 620 ? 140 : 300;
        AuthorTextBlock.Visibility = width > 0 && width < 620 ? Visibility.Collapsed : Visibility.Visible;
        if (_repositoryTargetStatus is not null)
        {
            string target = Paths.Target.Trim();
            bool connected = target.Length > 0 && Directory.Exists(target);
            _repositoryTargetStatus.Text = connected ? T("RepositoryWorkspace.TargetConnected") : T("RepositoryWorkspace.TargetMissing");
            _repositoryTargetStatus.Foreground = GetAppThemeBrush(connected ? "AppSuccessBrush" : "AppDangerBrush");
        }
    }

    private void InitializeRepositoryInspectorV4()
    {
        PreviewCard.Padding = new Thickness(12);
        PreviewSectionTitleTextBlock.Visibility = Visibility.Collapsed;
        PreviewSectionSubtitleTextBlock.Visibility = Visibility.Collapsed;
        ModLinkSectionSubtitleTextBlock.Visibility = Visibility.Collapsed;
        PreviewFooterTextBlock.Visibility = Visibility.Collapsed;
        PreviewDropBorder.Height = double.NaN;
        // A small minimum only: on a medium-height window the row was shorter than the old 130,
        // and the overflow clipped the centred hint. A short area drops the icon instead (below).
        PreviewDropBorder.MinHeight = 64;
        PreviewDropBorder.CornerRadius = new CornerRadius(4);
        if (PreviewCard.Child is Grid previewGrid) previewGrid.RowSpacing = 8;

        // An empty preview shows an image icon above the existing hint, and hides with it.
        // Parent is not reliable before load; go through the owning controls instead.
        if (PreviewDropBorder.Child is Grid previewHost && previewHost.Children.Contains(PreviewHintTextBlock))
        {
            var previewIcon = new FontIcon { Glyph = "\uEB9F", FontSize = 28, Opacity = 0.6, IsHitTestVisible = false };
            _repositoryFetchOnlinePreviewButton = new Button
            {
                Style = (Style)Application.Current.Resources["SecondaryButtonStyle"],
                Margin = new Thickness(0, 6, 0, 0),
                Padding = new Thickness(12, 6, 12, 6),
                HorizontalAlignment = HorizontalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _repositoryFetchOnlinePreviewButton.Click += OnFetchOnlinePreviewClicked;
            var previewEmpty = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            previewHost.Children.Remove(PreviewHintTextBlock);
            PreviewHintTextBlock.Margin = new Thickness(18, 0, 18, 0);
            PreviewHintTextBlock.IsHitTestVisible = false;
            previewEmpty.Children.Add(previewIcon);
            previewEmpty.Children.Add(PreviewHintTextBlock);
            previewEmpty.Children.Add(_repositoryFetchOnlinePreviewButton);
            previewHost.Children.Add(previewEmpty);
            void UpdatePreviewIcon()
            {
                previewIcon.Visibility =
                    PreviewHintTextBlock.Visibility == Visibility.Visible && PreviewDropBorder.ActualHeight >= 150
                        ? Visibility.Visible : Visibility.Collapsed;
                UpdateFetchOnlinePreviewButton();
            }
            UpdatePreviewIcon();
            PreviewHintTextBlock.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => UpdatePreviewIcon());
            PreviewDropBorder.SizeChanged += (_, _) => UpdatePreviewIcon();
        }

        // The preview keeps a fixed frame (16:9 of the column, within limits) instead of taking all
        // spare height; under it, a table says where the Mod came from, where it is, its tags and size.
        // The tab scrolls, so a short window never clips the table.
        if (PreviewCard.Child is Grid preview
            && preview.Children.OfType<Border>().FirstOrDefault(border => ReferenceEquals(border.Child, ModLinkTextBox)) is { } linkBorder)
        {
            preview.RowDefinitions[2].Height = GridLength.Auto;
            ModLinkSectionTitleTextBlock.Visibility = Visibility.Collapsed;
            // The link box and its open button move into the flyout of the source row's edit button.
            var linkRow = RepositoryColumns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
            linkRow.Width = 320;
            RepositoryMove(linkBorder, linkRow);
            RepositoryMove(OpenModLinkButton, linkRow, 0, 1);
            OpenModLinkButton.MinWidth = 38; OpenModLinkButton.Padding = new Thickness(8);
            _repositoryLinkEditorTitle = RepositoryText(12);
            _repositoryLinkEditorTitle.Opacity = 0.75;
            var editor = new StackPanel { Spacing = 8 };
            editor.Children.Add(_repositoryLinkEditorTitle);
            editor.Children.Add(linkRow);
            var info = CreateRepositoryInfoTable(new Flyout { Content = editor, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
            Grid.SetRow(info, 4); preview.Children.Add(info);
        }
        RepositoryDecorateButton(OpenModLinkButton, "\uE774", true);
        PreviewCard.SizeChanged += (_, _) => UpdatePreviewFrameHeight();
        WorkspaceDetailHost.SizeChanged += (_, _) => UpdatePreviewFrameHeight();
        PreviewDropBorder.Height = 198;
        if (PreviewDropBorder.Child is Grid previewFrame)
        {
            _repositoryPreviewCaption = new TextBlock
            {
                FontSize = 11,
                MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White)
            };
            _repositoryPreviewCaptionHost = new Border
            {
                Padding = new Thickness(6, 2, 6, 2), CornerRadius = new CornerRadius(4),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x73, 0, 0, 0)), Child = _repositoryPreviewCaption,
                Visibility = Visibility.Collapsed
            };
            _repositorySetCoverPreviewLabel = new TextBlock { FontSize = 11 };
            var setCoverContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            setCoverContent.Children.Add(new FontIcon { Glyph = "\uE734", FontSize = 11 });
            setCoverContent.Children.Add(_repositorySetCoverPreviewLabel);
            _repositorySetCoverPreviewButton = new Button
            {
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(8, 3, 8, 3),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x99, 0, 0, 0)),
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                Content = setCoverContent,
                Visibility = Visibility.Collapsed
            };
            _repositorySetCoverPreviewButton.Click += OnSetShownPreviewAsCoverClicked;

            var previewFooter = new Grid
            {
                Margin = new Thickness(10),
                ColumnSpacing = 8,
                VerticalAlignment = VerticalAlignment.Bottom
            };
            previewFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            previewFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(_repositoryPreviewCaptionHost, 0);
            Grid.SetColumn(_repositorySetCoverPreviewButton, 1);
            previewFooter.Children.Add(_repositoryPreviewCaptionHost);
            previewFooter.Children.Add(_repositorySetCoverPreviewButton);
            previewFrame.Children.Add(previewFooter);

            _repositoryPreviousPreviewButton = CreatePreviewNavigationButton("\uE76B", HorizontalAlignment.Left, -1);
            _repositoryNextPreviewButton = CreatePreviewNavigationButton("\uE76C", HorizontalAlignment.Right, 1);
            previewFrame.Children.Add(_repositoryPreviousPreviewButton);
            previewFrame.Children.Add(_repositoryNextPreviewButton);
        }
        if (PreviewTab.Content is UIElement previewContent)
        {
            PreviewTab.Content = null;
            PreviewTab.Content = new ScrollViewer
            {
                Content = previewContent, Padding = ScrollGutter.Right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            EdgeFade.Attach((ScrollViewer)PreviewTab.Content);
        }

        RepositoryDecorateButton(ToggleCopyButton, "\uE71B");
        ShortcutCard.Padding = new Thickness(12);
        ShortcutSectionSubtitleTextBlock.Visibility = Visibility.Collapsed;
        ShortcutHintTextBlock.Visibility = Visibility.Collapsed;
        PreviewTab.Header = T("RepositoryWorkspace.Preview");
        UpdatePreviewNavigationButtonLabels();
        UpdateFetchOnlinePreviewButton();
    }

    // A 16:9 frame at the column width, but never more than two fifths of the workspace height, so the
    // table under it stays in view on medium windows.
    private void UpdatePreviewFrameHeight()
    {
        double width = PreviewCard?.ActualWidth ?? 0;
        if (width <= 0) return;
        double byHeight = WorkspaceScrollViewer.ActualHeight > 0 ? WorkspaceScrollViewer.ActualHeight * 0.4 : 240;
        PreviewDropBorder.Height = Math.Clamp(Math.Round(Math.Min((width - 24) * 9 / 16, byHeight)), 120, 400);
    }

    // Source, location, tags and size, each with the action the design puts beside it.
    private Grid CreateRepositoryInfoTable(Flyout linkEditor)
    {
        var info = RepositoryColumns(GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        info.ColumnSpacing = 10;
        info.RowSpacing = 6;
        info.Margin = new Thickness(0, 4, 0, 0);
        _repositoryInfoLabels = new TextBlock[6];
        for (int row = 0; row < _repositoryInfoLabels.Length; row++)
        {
            info.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            var label = RepositoryText(12);
            label.Opacity = 0.7;
            label.MinWidth = 44;
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(label, row);
            info.Children.Add(label);
            _repositoryInfoLabels[row] = label;
        }

        Button RowButton(string glyph, int row, RoutedEventHandler click)
        {
            Button button = RepositoryButton(glyph, click);
            button.Width = 28; button.Height = 28; button.MinWidth = 28; button.MinHeight = 28; button.Padding = new Thickness(5);
            ((FontIcon)button.Content).FontSize = 13;
            Grid.SetRow(button, row); Grid.SetColumn(button, 2);
            info.Children.Add(button);
            return button;
        }

        void Value(FrameworkElement element, int row)
        {
            element.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(element, row); Grid.SetColumn(element, 1);
            info.Children.Add(element);
        }

        _repositoryInfoSource = new HyperlinkButton
        {
            Padding = new Thickness(0), MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Left,
            Content = new TextBlock { MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis }
        };
        _repositoryInfoSource.Click += (_, args) => OnOpenModLinkClicked(OpenModLinkButton, args);
        Value(_repositoryInfoSource, 0);
        _repositoryInfoSourceEmpty = RepositoryText(12);
        _repositoryInfoSourceEmpty.Opacity = 0.6;
        Value(_repositoryInfoSourceEmpty, 0);
        _repositoryEditSource = RowButton("\uE70F", 0, (sender, _) => linkEditor.ShowAt((FrameworkElement)sender));

        _repositorySelectedPath = RepositoryText(12);
        _repositorySelectedPath.MaxLines = 1;
        _repositorySelectedPath.Opacity = 0.85;
        _repositorySelectedPath.TextTrimming = TextTrimming.CharacterEllipsis;
        Value(_repositorySelectedPath, 1);
        _repositoryCopyModPath = RowButton("\uE8C8", 1, (_, _) => CopySelectedModPath());

        _repositoryInfoTags = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        Value(_repositoryInfoTags, 2);
        _repositoryInfoNoTags = RepositoryText(12);
        _repositoryInfoNoTags.Opacity = 0.6;
        Value(_repositoryInfoNoTags, 2);
        _repositoryAddTags = RowButton("\uE710", 2, async (_, _) =>
        {
            if (GetSelectedSecondLevelItem() is { } mod) await _host.RunUiActionAsync("EditLocalTagsAsync", () => EditLocalTagsAsync(mod));
        });

        _repositoryInfoSize = RepositoryText(12);
        _repositoryInfoSize.Opacity = 0.85;
        Value(_repositoryInfoSize, 3);

        // What the other two tabs hold, with the way there.
        TextBlock Holds(int row, TabViewItem tab, string automationId)
        {
            TextBlock text = RepositoryText(12);
            text.Opacity = 0.85;
            (text.MaxLines, text.TextTrimming) = (1, TextTrimming.CharacterEllipsis);
            Value(text, row);
            Button open = RowButton("\uE76C", row, (_, _) => WorkspaceDetailTabs.SelectedItem = tab);
            AutomationProperties.SetAutomationId(open, automationId);
            _repositoryInfoLinks.Add(open);
            return text;
        }
        _repositoryInfoKeys = Holds(4, ShortcutTab, "RepositoryInfoKeysButton");
        _repositoryInfoSlots = Holds(5, PersistentSlotsTab, "RepositoryInfoSlotsButton");

        ModLinkTextBox.TextChanged += (_, _) => UpdateRepositoryInfoSource();
        return info;
    }

    private void InitializeCombinationWorkspaceV4()
    {
        _combinationWorkspace = new Grid { ColumnSpacing = 12, RowSpacing = 12, Visibility = Visibility.Collapsed };
        _combinationPresetList = new ListView { SelectionMode = ListViewSelectionMode.Single, SingleSelectionFollowsFocus = false, MinHeight = 0 };
        AutomationProperties.SetAutomationId(_combinationPresetList, "CombinationPresetList");
        ScrollGutter.Attach(_combinationPresetList);
        _combinationPresetList.SelectionChanged += (_, _) =>
        {
            if (_refreshingCombinationWorkspace || _repositoryWorkspaceBusy) return;
            if (_combinationPresetList.SelectedItem is ListViewItem { Tag: string id })
                ConfigurationProfileComboBox.SelectedItem = ConfigurationProfileComboBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item => (string?)item.Tag == id);
        };
        var list = RepositoryRows(GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        _combinationWorkspaceTitle = RepositoryText(16, true); list.Children.Add(_combinationWorkspaceTitle);
        Grid.SetRow(_combinationPresetList, 1); list.Children.Add(_combinationPresetList);
        RepositoryMove(CreateConfigurationProfileButton, list, 2);
        CreateConfigurationProfileButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        RepositoryDecorateButton(CreateConfigurationProfileButton, "\uE710");
        InitializeCombinationBundleActions();
        var presetCard = RepositoryCard(list); Grid.SetRow(presetCard, 1);
        _combinationWorkspace.Children.Add(presetCard);

        var member = RepositoryRows(GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star));
        var heading = RepositoryColumns(new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto);
        _combinationMemberTitle = RepositoryText(17, true); heading.Children.Add(_combinationMemberTitle);
        RepositoryMove(UpdateConfigurationProfileButton, heading, 0, 1);
        RepositoryMove(DeleteConfigurationProfileButton, heading, 0, 2);
        RepositoryDecorateButton(UpdateConfigurationProfileButton, "\uE74E", true);
        RepositoryDecorateButton(DeleteConfigurationProfileButton, "\uE74D", true);
        member.Children.Add(heading);
        RepositoryMove(ConfigurationProfileSummaryTextBlock, member, 1);
        _combinationMemberPanel = new StackPanel { Spacing = 8 };
        var members = new ScrollViewer
        {
            Content = _combinationMemberPanel, Padding = ScrollGutter.Right, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetRow(members, 2); member.Children.Add(members);
        EdgeFade.Attach(members);
        var memberCard = RepositoryCard(member); Grid.SetColumn(memberCard, 1); Grid.SetRow(memberCard, 1); _combinationWorkspace.Children.Add(memberCard);

        var recovery = RepositoryRows(GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        _combinationRecoveryTitle = RepositoryText(16, true); recovery.Children.Add(_combinationRecoveryTitle);
        var recoveryBody = new StackPanel { Spacing = 10 };
        _combinationRecoveryHint = RepositoryText(12); _combinationRecoveryHint.TextWrapping = TextWrapping.Wrap;
        recoveryBody.Children.Add(_combinationRecoveryHint);
        RepositoryMove(CaptureCombinationStateCheckBox, recoveryBody);
        var path = RepositoryColumns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        RepositoryMove(CombinationUserIniTextBox, path);
        CombinationUserIniTextBox.PlaceholderText = "d3dx_user.ini";
        RepositoryMove(BrowseCombinationUserIniButton, path, 0, 1);
        RepositoryDecorateButton(BrowseCombinationUserIniButton, "\uE8B7", true);
        recoveryBody.Children.Add(path);
        _combinationRestoreMode = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
        AutomationProperties.SetAutomationId(_combinationRestoreMode, "CombinationRestoreModeComboBox");
        for (int index = 0; index < 3; index++) _combinationRestoreMode.Items.Add(new ComboBoxItem());
        _combinationRestoreMode.SelectedIndex = 0;
        recoveryBody.Children.Add(_combinationRestoreMode);
        _combinationNoProfiles = RepositoryText(12); _combinationNoProfiles.TextWrapping = TextWrapping.Wrap;
        recoveryBody.Children.Add(_combinationNoProfiles);
        var recoveryScroll = new ScrollViewer
        {
            Content = recoveryBody, Padding = ScrollGutter.Right, HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetRow(recoveryScroll, 1); recovery.Children.Add(recoveryScroll);
        EdgeFade.Attach(recoveryScroll);
        RepositoryMove(ApplyConfigurationProfileButton, recovery, 2);
        ApplyConfigurationProfileButton.MinHeight = 40; ApplyConfigurationProfileButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        RepositoryDecorateButton(ApplyConfigurationProfileButton, "\uE777");
        _combinationRecoveryCard = RepositoryCard(recovery);
        Grid.SetColumn(_combinationRecoveryCard, 2); Grid.SetRow(_combinationRecoveryCard, 1); _combinationWorkspace.Children.Add(_combinationRecoveryCard);

        // Keep the original selection control as the sole selected-profile authority.
        RepositoryDetach(ConfigurationProfileComboBox);
        ConfigurationProfileComboBox.Visibility = Visibility.Collapsed;
        list.Children.Add(ConfigurationProfileComboBox);
        WorkspaceContentGrid.Children.Add(_combinationWorkspace);
    }

    internal void SetRepositoryWorkspaceViewV4(RepositoryWorkspaceView view, bool save = true)
    {
        if (!_repositoryV4Ready || _repositoryWorkspaceBusy) return;
        CloseModDetailsDrawer();
        bool changed = _modList.View != view;
        _modList.View = view;
        WorkspaceWorkbench.Visibility = view == RepositoryWorkspaceView.Presets ? Visibility.Collapsed : Visibility.Visible;
        _combinationWorkspace!.Visibility = view == RepositoryWorkspaceView.Presets ? Visibility.Visible : Visibility.Collapsed;
        SecondLevelListView.Visibility = view == RepositoryWorkspaceView.Covers ? Visibility.Collapsed : Visibility.Visible;
        UpdateCoverSizeButton();
        _repositoryCoverGrid!.Visibility = view == RepositoryWorkspaceView.Covers ? Visibility.Visible : Visibility.Collapsed;
        for (int index = 0; index < _repositoryModeButtons.Length; index++) _repositoryModeButtons[index].IsChecked = index == (int)view;
        UpdateRepositoryWorkspaceLanguageV4();
        SyncRepositorySelectionV4(GetSelectedSecondLevelItem());
        UpdateRepositoryWorkspaceLayoutV4();
        // The chosen view comes in instead of being swapped in.
        if (changed)
            Motion.Enter(view switch { RepositoryWorkspaceView.Presets => _combinationWorkspace!, RepositoryWorkspaceView.Covers => _repositoryCoverGrid!, _ => SecondLevelListView },
                _services.Appearance.ReduceAnimations(), rise: 12);
        if (save) _host.SaveShellConfig();
    }

    private void UpdateRepositoryWorkspaceLanguageV4()
    {
        if (!_repositoryV4Ready) return;
        WorkspaceTitleTextBlock.Text = _modList.View == RepositoryWorkspaceView.Presets ? T("RepositoryWorkspace.CombinationPresets") : T("Common.ModWorkspace");
        RepositoryCategoryTitleTextBlock.Text = T("RepositoryWorkspace.Characters");
        RefreshAllCharactersButton();
        UpdateCoverSizeButton();
        RepositoryModTitleTextBlock.Text = ModListTitle();
        _repositoryModSearch!.PlaceholderText = ModSearchHint();
        if (_localTagsButton is not null) _localTagsButton.Content = T("Common.Tags");
        AutomationProperties.SetName(_repositoryModSearch, T("RepositoryWorkspace.SearchMods"));
        FirstLevelSearchTextBox.PlaceholderText = T("RepositoryWorkspace.SearchCharacters");
        string[] labels = [T("RepositoryWorkspace.Files"), T("RepositoryWorkspace.Covers"), T("RepositoryWorkspace.Presets")];
        string[] glyphs = ["\uEA37", "\uE80A", "\uE8F1"];
        for (int index = 0; index < _repositoryModeButtons.Length; index++)
        {
            _repositoryModeButtons[index].Content = RepositoryIconLabel(glyphs[index], labels[index]);
            AutomationProperties.SetName(_repositoryModeButtons[index], labels[index]);
            foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
            {
                _repositoryModeButtons[index].Resources["ToggleButtonBackground" + state] = GetAppThemeBrush("AppSecondarySelectedBrush");
                _repositoryModeButtons[index].Resources["ToggleButtonForeground" + state] = GetAppThemeBrush("AppSecondarySelectedForegroundBrush");
                _repositoryModeButtons[index].Resources["ToggleButtonBorderBrush" + state] = GetAppThemeBrush("AppNavSelectedBorderBrush");
            }
        }
        _repositoryOpenDetails!.Content = RepositoryIconLabel("\uE8A5", T("RepositoryWorkspace.Details"));
        AutomationProperties.SetName(_repositoryOpenDetails, T("RepositoryWorkspace.ModDetails"));
        ToolTipService.SetToolTip(RepositoryOpenModFolderButton, T("RepositoryWorkspace.OpenFolder"));
        AutomationProperties.SetName(RepositoryOpenModFolderButton, T("RepositoryWorkspace.OpenModFolder"));
        ToolTipService.SetToolTip(_repositoryCopyModPath!, T("RepositoryWorkspace.CopyPath"));
        AutomationProperties.SetName(_repositoryCopyModPath, T("RepositoryWorkspace.CopyPath"));
        PreviewTab.Header = T("RepositoryWorkspace.Preview");
        UpdatePreviewNavigationButtonLabels();
        UpdateFetchOnlinePreviewButton();
        SelectionEyebrowTextBlock.Text = T("RepositoryWorkspace.CURRENTMOD");
        CurrentFolderTextBlock.Foreground = GetAppThemeBrush("AppNavDefaultForegroundBrush");
        DeploymentStateLabelTextBlock.Visibility = Visibility.Collapsed;
        _combinationWorkspaceTitle!.Text = T("RepositoryWorkspace.MyPresets");
        AutomationProperties.SetName(DeleteConfigurationProfileButton, T("RepositoryWorkspace.DeletePreset"));
        ToolTipService.SetToolTip(DeleteConfigurationProfileButton, T("RepositoryWorkspace.DeletePreset"));
        AutomationProperties.SetName(RepositoryWorkspacePicker, T("RepositoryWorkspace.CurrentRepository"));
        _combinationRecoveryTitle!.Text = T("RepositoryWorkspace.SaveRestore");
        _combinationRecoveryHint!.Text = T("RepositoryWorkspace.N1CloseTheGameAndLoader");
        _combinationNoProfiles!.Text = T("RepositoryWorkspace.OnlyRecognizedDeploymentsInThisRepository");
        _combinationRestoreMode!.Header = T("CombinationPresets.RestoreMode");
        ToolTipService.SetToolTip(_combinationRestoreMode, T("CombinationPresets.RestoreModeHint"));
        string[] restoreModes = [T("CombinationPresets.RestoreModeFull"), T("CombinationPresets.RestoreModeModsOnly"), T("CombinationPresets.RestoreModeValuesOnly")];
        for (int index = 0; index < restoreModes.Length; index++)
        {
            var item = (ComboBoxItem)_combinationRestoreMode.Items[index];
            item.Content = restoreModes[index];
            AutomationProperties.SetName(item, restoreModes[index]);
        }
        foreach (var mod in _services.Workspace.SecondLevelItems) mod.CoverPlaceholder = T("RepositoryWorkspace.NoPreviewImage");
        string[] chipLabels = [T("RepositoryWorkspace.FilterAll"), T("RepositoryWorkspace.FilterDeployed"), T("RepositoryWorkspace.FilterNotDeployed")];
        for (int index = 0; index < _repositoryStateChips.Length; index++)
        {
            _repositoryStateChips[index].Content = chipLabels[index];
            foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
            {
                _repositoryStateChips[index].Resources["ToggleButtonBackground" + state] = GetAppThemeBrush("AppSecondarySelectedBrush");
                _repositoryStateChips[index].Resources["ToggleButtonForeground" + state] = GetAppThemeBrush("AppSecondarySelectedForegroundBrush");
                _repositoryStateChips[index].Resources["ToggleButtonBorderBrush" + state] = GetAppThemeBrush("AppNavSelectedBorderBrush");
            }
        }
        CharacterFolderHintTextBlock.Text = T("RepositoryWorkspace.CharacterFolderHint");
        string[] infoLabels = [T("RepositoryWorkspace.InfoSource"), T("RepositoryWorkspace.InfoLocation"), T("RepositoryWorkspace.InfoTags"), T("RepositoryWorkspace.InfoSize"),
            T("Common.Shortcuts"), T("RefinedWorkspace.StateSlots")];
        for (int index = 0; index < _repositoryInfoLinks.Count; index++) AutomationProperties.SetName(_repositoryInfoLinks[index], infoLabels[4 + index]);
        for (int index = 0; index < _repositoryInfoLabels.Length; index++) _repositoryInfoLabels[index].Text = infoLabels[index];
        _repositoryLinkEditorTitle?.SetValue(TextBlock.TextProperty, ModLinkSectionTitleTextBlock.Text);
        _repositoryInfoSourceEmpty!.Text = T("RepositoryWorkspace.NoSourceLink");
        _repositoryInfoNoTags!.Text = T("RepositoryWorkspace.NoTags");
        ToolTipService.SetToolTip(_repositoryEditSource!, T("RepositoryWorkspace.EditSourceLink"));
        AutomationProperties.SetName(_repositoryEditSource, T("RepositoryWorkspace.EditSourceLink"));
        ToolTipService.SetToolTip(_repositoryAddTags!, T("RepositoryWorkspace.EditTags"));
        AutomationProperties.SetName(_repositoryAddTags, T("RepositoryWorkspace.EditTags"));
        RefreshRepositoryHeader();
        RefreshRepositoryCountsV4();
        RefreshCombinationWorkspaceV4();
        UpdateRepositorySelectedMetadataV4();
        UpdateRepositoryEmptyState();
    }

    private PaneSplitter? _characterSplitter;
    private PaneSplitter? _detailSplitter;

    // The two column splitters (stage J7-b). Dragging one, or the arrow keys on a focused one, resizes the pane beside
    // it within RepositoryWorkspacePolicy's bounds; the width is kept in the settings when the drag ends and used
    // again on the next layout and start.
    private void EnsureWorkspaceSplitters()
    {
        if (_characterSplitter is not null) return;
        _characterSplitter = CreateWorkspaceSplitter("WorkspaceCharacterSplitter", T("RepositoryWorkspace.ResizeCharacters"));
        _characterSplitter.Moved += (_, delta) =>
        {
            _modList.CharacterPaneWidth = (_modList.CharacterPaneWidth ?? WorkspaceWorkbench.ColumnDefinitions[0].ActualWidth) + delta;
            ApplyWorkspacePaneWidths();
        };
        _detailSplitter = CreateWorkspaceSplitter("WorkspaceDetailSplitter", T("RepositoryWorkspace.ResizeDetails"));
        _detailSplitter.Moved += (_, delta) =>
        {
            _modList.DetailPaneWidth = (_modList.DetailPaneWidth ?? WorkspaceWorkbench.ColumnDefinitions[4].ActualWidth) - delta;
            ApplyWorkspacePaneWidths();
        };
        WorkspaceWorkbench.Children.Add(_characterSplitter);
        WorkspaceWorkbench.Children.Add(_detailSplitter);
    }

    private PaneSplitter CreateWorkspaceSplitter(string automationId, string name)
    {
        var splitter = new PaneSplitter { Width = RepositoryWorkspacePolicy.SplitterWidth, LineBrush = GetAppThemeBrush("AppAccentBrush") };
        AutomationProperties.SetAutomationId(splitter, automationId);
        AutomationProperties.SetName(splitter, name);
        ToolTipService.SetToolTip(splitter, name);
        splitter.Completed += (_, _) => _host.SaveShellConfig();
        return splitter;
    }

    // Keeps the dragged widths as the layout bounded them, so a drag past a bound does not build up.
    private void ApplyWorkspacePaneWidths()
    {
        UpdateRepositoryWorkspaceLayoutV4();
        ColumnDefinitionCollection columns = WorkspaceWorkbench.ColumnDefinitions;
        if (columns.Count < 5) return;
        if (_modList.CharacterPaneWidth is not null) _modList.CharacterPaneWidth = Math.Round(columns[0].Width.Value);
        if (_modList.DetailPaneWidth is not null && columns[4].Width.Value > 0) _modList.DetailPaneWidth = Math.Round(columns[4].Width.Value);
    }

    private void UpdateRepositoryWorkspaceLayoutV4()
    {
        if (!_repositoryV4Ready) return;
        double width = WorkspaceScrollViewer.ActualWidth;
        if (width <= 0) width = Math.Max(320, _host.Bounds.Width - 220);
        RefreshRepositoryStatusV4();
        var layout = RepositoryWorkspacePolicy.Layout(width, _modList.CharacterPaneWidth, _modList.DetailPaneWidth);
        // Characters | splitter | Mods | splitter | details (stage J7-b): the splitters take the old column gap.
        EnsureWorkspaceSplitters();
        WorkspaceWorkbench.ColumnSpacing = 0;
        // The column definitions stay the same objects; only their widths follow the layout.
        if (WorkspaceWorkbench.ColumnDefinitions.Count != 5)
        {
            WorkspaceWorkbench.ColumnDefinitions.Clear();
            for (int i = 0; i < 5; i++) WorkspaceWorkbench.ColumnDefinitions.Add(new ColumnDefinition());
        }
        if (WorkspaceWorkbench.RowDefinitions.Count != 1)
        {
            WorkspaceWorkbench.RowDefinitions.Clear();
            WorkspaceWorkbench.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }
        {
            ColumnDefinitionCollection columns = WorkspaceWorkbench.ColumnDefinitions;
            columns[0].Width = new GridLength(layout.CategoryWidth);
            columns[1].Width = new GridLength(RepositoryWorkspacePolicy.SplitterWidth);
            columns[2].Width = new GridLength(1, GridUnitType.Star);
            columns[3].Width = new GridLength(layout.InlineDetails ? RepositoryWorkspacePolicy.SplitterWidth : 0);
            columns[4].Width = new GridLength(layout.DetailWidth);
        }
        Place(CategoryCard, 0, 0); Place(_characterSplitter!, 0, 1); Place(ModCard, 0, 2); Place(_detailSplitter!, 0, 3); Place(WorkspaceDetailHost, 0, 4);
        _detailSplitter!.Visibility = layout.InlineDetails ? Visibility.Visible : Visibility.Collapsed;
        _workspaceDetailsInline = layout.InlineDetails;
        if (_repositoryDetailDialogOpen && (layout.InlineDetails || _modList.View == RepositoryWorkspaceView.Presets)) CloseModDetailsDrawer();
        if (!_repositoryDetailDialogOpen) WorkspaceDetailHost.Visibility = layout.InlineDetails ? Visibility.Visible : Visibility.Collapsed;
        EnsureModDetailsDrawer();
        {
            // The drawer lies over the Mod list and the empty details column, at most 420 px wide.
            Place(_detailDrawer!, 0, 2, 3);
            Place(_detailDrawerShadowReceiver!, 0, 0, 5);
            _detailDrawer!.Width = Math.Clamp(width * .6, 320, 420);
        }
        _repositoryOpenDetails!.Visibility = layout.InlineDetails || _modList.View == RepositoryWorkspaceView.Presets ? Visibility.Collapsed : Visibility.Visible;
        WorkspaceContentGrid.VerticalAlignment = VerticalAlignment.Stretch;
        double height = WorkspaceScrollViewer.ActualHeight;
        bool inlineRecovery = RepositoryWorkspacePolicy.InlineCombinationRecovery(width, height);
        // The Mods fill the view and scroll in their lists. The presets need a certain height, and scroll as a page below it.
        double contentHeight = _modList.View == RepositoryWorkspaceView.Presets ? RepositoryWorkspacePolicy.PresetsHeight(height, inlineRecovery) : height;
        bool scrolls = height > 0 && contentHeight > height;
        WorkspaceScrollViewer.VerticalScrollMode = scrolls ? ScrollMode.Enabled : ScrollMode.Disabled;
        WorkspaceScrollViewer.VerticalScrollBarVisibility = scrolls ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (height > 0) WorkspaceContentGrid.Height = contentHeight;
        WorkspaceWorkbench.Height = double.NaN;
        FirstLevelListView.Height = double.NaN; SecondLevelListView.Height = double.NaN;
        PreviewCard.MinHeight = 0; ShortcutCard.MinHeight = 0;
        UpdateRepositoryCoverLayoutV4();
        // Narrow windows keep the command bar beside the title as icons (with tooltips) instead of a row of its own,
        // and the view buttons drop their labels, so the toolbar takes two rows, not three.
        bool narrowToolbar = width < 720;
        RepositoryCommandBar.DefaultLabelPosition = narrowToolbar ? CommandBarDefaultLabelPosition.Collapsed : CommandBarDefaultLabelPosition.Right;
        foreach (ContentControl button in RepositoryViewButtonsPanel.Children.OfType<ContentControl>())
            if (button.Content is StackPanel iconLabel)
                foreach (TextBlock label in iconLabel.Children.OfType<TextBlock>()) label.Visibility = narrowToolbar ? Visibility.Collapsed : Visibility.Visible;
        RepositoryCountTextBlock.Visibility = width < 620 ? Visibility.Collapsed : Visibility.Visible;
        foreach (AppBarButton command in new[] { RefreshButton, ImportZipButton, RunLauncherButton })
        {
            if (ToolTipService.GetToolTip(command) is null || command == RefreshButton || command == RunLauncherButton) ToolTipService.SetToolTip(command, command.Label);
            // An icon alone needs less than the 68 a labelled button is wide.
            command.Width = narrowToolbar ? 48 : double.NaN;
        }
        ArrangeRepositoryToolbar(width);
        ArrangeModCard();
        // Its text leaves the state filters the room they need; the tooltip and the name have it.
        CharacterMultipleModsTextBlock.Visibility = narrowToolbar ? Visibility.Collapsed : Visibility.Visible;
        _combinationWorkspace!.ColumnDefinitions.Clear(); _combinationWorkspace.RowDefinitions.Clear();
        _combinationWorkspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width >= 1100 ? 220 : 160) });
        _combinationWorkspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _combinationWorkspace.ColumnDefinitions.Add(new ColumnDefinition { Width = inlineRecovery ? new GridLength(width >= 1100 ? 320 : 260) : new GridLength(0) });
        _combinationWorkspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _combinationWorkspace.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        if (!inlineRecovery)
        {
            double recoveryHeight = RepositoryWorkspacePolicy.StackedRecoveryHeight(contentHeight);
            _combinationWorkspace.RowDefinitions.Add(new RowDefinition { Height = new GridLength(recoveryHeight) });
            Place(_combinationRecoveryCard!, 2, 0, 2);
        }
        else Place(_combinationRecoveryCard!, 1, 2);
    }

    private void UpdateRepositoryCoverLayoutV4()
    {
        QueueRepositoryCoverLayoutV4();
    }

    private void QueueRepositoryCoverLayoutV4()
    {
        if (_repositoryCoverLayoutQueued) return;
        _repositoryCoverLayoutQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _repositoryCoverLayoutQueued = false;
            ApplyRepositoryCoverLayoutV4();
        });
    }

    private void ApplyRepositoryCoverLayoutV4()
    {
        if (_repositoryCoverWrap is null || _repositoryCoverGrid!.ActualWidth <= 0) return;
        using var timing = _host.MeasureRepositoryUi(RepositoryPerformanceOperation.CoverLayout, _modList.VisibleMods.Count);
        RepositoryCoverGrid grid = RepositoryWorkspacePolicy.CoverGrid(_repositoryCoverGrid.ActualWidth, _repositoryCoverGrid.ActualHeight, _modList.CoverSize);
        // Decoded in a few sizes only, so that dragging a column does not load every picture again.
        double pixels = grid.CardWidth * (XamlRoot?.RasterizationScale ?? 1);
        int decode = pixels <= 420 ? 420 : pixels <= 720 ? 720 : 1080;
        bool sharper = decode > _coverDecodeWidth;
        _coverDecodeWidth = decode;
        if (double.IsNaN(_repositoryCoverRepeater!.Width) || Math.Abs(_repositoryCoverRepeater.Width - grid.GalleryWidth) > .5)
            _repositoryCoverRepeater.Width = grid.GalleryWidth;
        // The layout owns card stretching. Keep a fixed minimum instead of deriving
        // it from a stretched slot (which loses a column after scrollbar rounding).
        if (Math.Abs(_repositoryCoverWrap.MinItemWidth - grid.MinItemWidth) > .5) _repositoryCoverWrap.MinItemWidth = grid.MinItemWidth;
        if (Math.Abs(_repositoryCoverWrap.MinItemHeight - grid.ItemHeight) > .5) _repositoryCoverWrap.MinItemHeight = grid.ItemHeight;
        var previewHeight = new GridLength(grid.PreviewHeight);
        foreach (var mod in _modList.VisibleMods)
        {
            mod.CoverPreviewHeight = previewHeight;
        }
        if (_repositoryCoverWrap.MaximumRowsOrColumns != grid.Columns) _repositoryCoverWrap.MaximumRowsOrColumns = grid.Columns;
        if (!sharper) return;
        for (int index = 0; index < _modList.VisibleMods.Count; index++)
            if (_repositoryCoverRepeater.TryGetElement(index) is not null) LoadRepositoryCoverV4(_modList.VisibleMods[index]);
    }

    private void OnRepositoryCatalogChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        _modList.MarkCatalogChanged();
        if (_repositoryRefreshQueued) return;
        _repositoryRefreshQueued = true;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _repositoryRefreshQueued = false;
            // Explicit population/search may already have applied this snapshot.
            if (!_modList.IsCurrent) RefreshRepositoryModView();
        })) _repositoryRefreshQueued = false;
    }

    // Gently after the shown folder was read again: the rows that stay are not drawn anew.
    internal void RefreshRepositoryModView(bool gently = false)
    {
        if (!_repositoryV4Ready) return;
        using var timing = _host.MeasureRepositoryUi(RepositoryPerformanceOperation.Filter, _services.Workspace.SecondLevelItems.Count);
        string? current = _modList.SelectedMod?.Path ?? _services.Workspace.CurrentModPath;
        SelectedLocalLibrary();
        foreach (var mod in _services.Workspace.SecondLevelItems) ApplyModRowState(mod);
        var visible = _services.Workspace.SecondLevelItems
            .Where(mod => MatchesLocalLibraryFilter(mod) && RepositoryWorkspacePolicy.MatchesStateFilter(mod.Tone, _modList.StateFilter))
            .ToArray();
        // The selection is kept or moved among the Mods the filters show, never to one they hide (external review P2-23).
        string? path = RepositoryWorkspacePolicy.PreserveSelection(visible.Select(mod => mod.Path), current);
        _modList.SelectedMod = visible.FirstOrDefault(mod => string.Equals(mod.Path, path, StringComparison.OrdinalIgnoreCase));
        _syncingRepositorySelection = true;
        try
        {
            foreach (var mod in visible) mod.CoverPlaceholder = T("RepositoryWorkspace.NoPreviewImage");
            _modList.ShowMods(visible, gently);
            SecondLevelListView.SelectedItem = visible.Contains(_modList.SelectedMod) ? _modList.SelectedMod : null;
            UpdateRepositoryCoverSelectionV4();
        }
        finally { _syncingRepositorySelection = false; }
        // A search or filter that hides the selected Mod moves the selection to the first match,
        // so the details never describe a Mod the list no longer shows.
        if (SecondLevelListView.SelectedItem is null && visible.Length > 0) SecondLevelListView.SelectedItem = visible[0];
        // Nothing matches: no Mod is selected, so the details and the actions on a Mod describe none, rather than one
        // the list no longer shows (external review P2-23).
        if (visible.Length == 0 && _services.Workspace.CurrentModPath is not null) ApplySecondLevelSelectionState(null, preserveStatus: true);
        RepositoryModTitleTextBlock.Text = ModListTitle();
        RepositoryModCountTextBlock.Text = T("RepositoryWorkspace.Mods", visible.Length, _services.Workspace.SecondLevelItems.Count);
        if (_localFiltersButton is not null)
        {
            _localFiltersButton.Content = string.IsNullOrEmpty(_localTagFilter) ? T("Common.Filters") : T("RepositoryWorkspace.TagActive");
            ToolTipService.SetToolTip(_localFiltersButton, T("RepositoryWorkspace.Tag") + _localTagFilter);
        }
        UpdateRepositoryEmptyState();
        QueueRepositoryCoverLayoutV4();
        UpdateRepositorySelectedMetadataV4();
        RefreshRepositoryCountsV4();
    }

    private void SetRepositoryStateFilter(ModStateFilter filter)
    {
        _modList.StateFilter = filter;
        foreach (var chip in _repositoryStateChips) chip.IsChecked = (ModStateFilter)chip.Tag == filter;
        RefreshRepositoryModView();
    }

    // List rows show the state as a coloured pill and the Mod's tags under its name.
    private void ApplyModRowState(SecondLevelFolderItem mod)
    {
        mod.Tone = ModTone(mod);
        mod.Tags = LocalModTags(mod.Path);
        mod.CharacterText = _services.Workspace.Characters.ShowsAll ? mod.Character : string.Empty;
        int shortcuts = ModShortcutCount(mod);
        mod.KeysText = shortcuts switch
        {
            0 => string.Empty,
            1 => T("RepositoryWorkspace.ShortcutCountOne"),
            _ => T("RepositoryWorkspace.ShortcutCount", shortcuts)
        };
    }

    // Saved bindings when the Mod has them (they may be edited), otherwise the INI scan of its key sections.
    private int ModShortcutCount(SecondLevelFolderItem mod)
        => _services.ShortcutBindings.Bindings.TryGetValue(mod.Path, out List<ShortcutBinding>? bindings)
            ? bindings.Count(binding => !string.IsNullOrWhiteSpace(binding.Shortcut))
            : _scannedShortcutCounts.TryGetValue(mod.Path, out int scanned) ? scanned : 0;

    private readonly List<Button> _repositoryInfoLinks = [];
    private TextBlock? _repositoryInfoKeys;
    private TextBlock? _repositoryInfoSlots;
    private int _coverDecodeWidth = 420;
    private readonly Dictionary<string, int> _scannedShortcutCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _shortcutCountScans = new(StringComparer.OrdinalIgnoreCase);

    // Rows of Mods without saved bindings count their INI key sections once, off the UI thread.
    private async Task EnsureModShortcutCountAsync(SecondLevelFolderItem mod)
    {
        if (_services.ShortcutBindings.Bindings.ContainsKey(mod.Path) || _scannedShortcutCounts.ContainsKey(mod.Path) || !_shortcutCountScans.Add(mod.Path)) return;
        try
        {
            int count = await Task.Run(() => ModShortcutScanner.ScanDirectory(mod.Path, activeOnly: true)
                .Take(ShortcutBindingService.ScanSafetyLimit).Count(shortcut => !string.IsNullOrWhiteSpace(shortcut.Shortcut)));
            _scannedShortcutCounts[mod.Path] = count;
            ApplyModRowState(mod);
            if (_modList.IsSelected(mod)) UpdateRepositoryInfoKeys(mod);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _host.LogApplicationIssue("Count Mod shortcuts", ex);
        }
        finally { _shortcutCountScans.Remove(mod.Path); }
    }

    // Summed once per scanned Mod, off the UI thread; rows and the details show the cached value.
    private async Task<long?> EnsureModSizeAsync(SecondLevelFolderItem mod)
    {
        if (mod.SizeBytes is long known) return known;
        if (_modSizeTasks.TryGetValue(mod, out Task<long?>? running)) return await running;
        Task<long?> task = SumModSizeAsync(mod);
        _modSizeTasks[mod] = task;
        try { return await task; }
        finally { _modSizeTasks.Remove(mod); }
    }

    private async Task<long?> SumModSizeAsync(SecondLevelFolderItem mod)
    {
        try
        {
            (int files, long bytes) = await Task.Run(() => ModFolderSize.Of(mod.Path));
            mod.FilesCount = files;
            mod.SizeBytes = bytes;
            mod.SizeText = OnlineDownloadService.FormatFileSize(bytes);
            return bytes;
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Mod size", ex);
            return null;
        }
    }

    private ModStateTone ModTone(SecondLevelFolderItem mod)
        => RepositoryWorkspacePolicy.StateTone(mod.State, StateMissingText, StateCopiedText, StateLinkedText);

    private string[] LocalModTags(string path)
        => LocalModRelativePath(path) is { } relativePath ? SelectedLocalLibrary()?.TagsFor(relativePath) ?? [] : [];

    // An empty Mod list says why it is empty and, for a character without Mods, offers the next step.
    // A repository that is not set up yet also lists the steps left before the first deployment.
    private EmptyState CreateRepositoryEmptyState()
    {
        _repositoryEmptyImport = new Button { Style = (Style)Application.Current.Resources["PrimaryButtonStyle"], MinHeight = 36 };
        _repositoryEmptyImport.Click += (_, args) => OnImportZipClicked(ImportZipButton, args);
        _repositoryEmptyOnline = RepositoryButton("\uE774", (_, args) => _host.OnOnlineNavClicked(_host.OnlineNavButton, args));
        _repositoryEmptyOnline.MinHeight = 36;
        _repositoryEmptyButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        _repositoryEmptyButtons.Children.Add(_repositoryEmptyImport);
        _repositoryEmptyButtons.Children.Add(_repositoryEmptyOnline);
        _repositoryEmptyAdopt = new HyperlinkButton { HorizontalAlignment = HorizontalAlignment.Center };
        _repositoryEmptyAdopt.Click += async (_, _) => await _host.RunUiActionAsync("ShowExistingModImportAsync", ShowExistingModImportAsync);
        var actions = new StackPanel { Spacing = 8 };
        actions.Children.Add(_repositoryEmptyButtons);
        actions.Children.Add(_repositoryEmptyAdopt);
        actions.Children.Add(CreateRepositorySetupCard());
        _repositoryEmptyState = new EmptyState { Actions = actions, Visibility = Visibility.Collapsed };
        return _repositoryEmptyState;
    }

    private Border CreateRepositorySetupCard()
    {
        var panel = new StackPanel { Spacing = 10 };
        _repositorySetupTitle = RepositoryText(14, true);
        _repositorySetupProgress = RepositoryText(12);
        _repositorySetupProgress.Opacity = 0.75;
        panel.Children.Add(_repositorySetupTitle);
        panel.Children.Add(_repositorySetupProgress);
        RoutedEventHandler[] handlers =
        [
            (_, args) => _host.OnEditRepositoryDetailsClicked(this, args),
            (_, args) => OnPickSourceClicked(this, args),
            (_, args) => OnPickTargetClicked(this, args)
        ];
        _repositorySetupSteps = handlers.Select((handler, index) =>
        {
            var row = RepositoryColumns(GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
            row.ColumnSpacing = 10;
            var done = new FontIcon { Glyph = "\uE73E", FontSize = 14, Foreground = GetAppThemeBrush("AppSuccessBrush"), VerticalAlignment = VerticalAlignment.Center };
            var number = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                BorderBrush = GetAppThemeBrush("AppStrongBorderBrush"), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var marks = new Grid { Width = 20, VerticalAlignment = VerticalAlignment.Center };
            marks.Children.Add(done);
            marks.Children.Add(number);
            var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            var title = RepositoryText(13, true);
            var detail = RepositoryText(12);
            detail.Opacity = 0.7;
            detail.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(title);
            text.Children.Add(detail);
            var action = new Button { MinHeight = 30, Padding = new Thickness(10, 2, 10, 2), VerticalAlignment = VerticalAlignment.Center };
            action.Click += handler;
            row.Children.Add(marks);
            Grid.SetColumn(text, 1); row.Children.Add(text);
            Grid.SetColumn(action, 2); row.Children.Add(action);
            panel.Children.Add(row);
            return new SetupStepRow(done, number, title, detail, action);
        }).ToArray();
        _repositorySetupCard = new Border
        {
            Style = (Style)Application.Current.Resources["InsetBorderStyle"],
            Padding = new Thickness(14), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch, Child = panel
        };
        return _repositorySetupCard;
    }

    private RepositorySetup CurrentRepositorySetup()
    {
        WorkspaceRepository? repository = _services.Repositories.Selected;
        string source = Paths.Source.Trim();
        string target = Paths.Target.Trim();
        // The game counts as chosen when the repository has one, its own or the default preset.
        return new RepositorySetup(
            repository is not null && !string.IsNullOrWhiteSpace(_services.OnlineSource.GameName(repository)),
            source.Length > 0 && Directory.Exists(source),
            target.Length > 0 && Directory.Exists(target));
    }

    private void UpdateRepositorySetupCard(RepositorySetup setup)
    {
        _repositorySetupTitle!.Text = T("RepositoryWorkspace.SetupTitle");
        _repositorySetupProgress!.Text = T("RepositoryWorkspace.SetupProgress", setup.Done, RepositorySetup.Total);
        WorkspaceRepository? repository = _services.Repositories.Selected;
        string source = Paths.Source.Trim();
        (bool Done, string Title, string Detail, string Action)[] steps =
        [
            (setup.HasGame, T("RepositoryWorkspace.SetupGame"),
                setup.HasGame ? _services.OnlineSource.GameName(repository) : T("RepositoryWorkspace.SetupGameHint"),
                T("RepositoryWorkspace.SetupEdit")),
            (setup.HasRepositoryFolder, T("RepositoryWorkspace.SetupRepository"),
                setup.HasRepositoryFolder ? source : T("RepositoryWorkspace.SetupRepositoryHint"), T("RepositoryWorkspace.SetupChoose")),
            (setup.HasDeployTarget, T("RepositoryWorkspace.SetupTarget"), T("RepositoryWorkspace.SetupTargetHint"), T("RepositoryWorkspace.SetupChoose"))
        ];
        for (int index = 0; index < _repositorySetupSteps.Length; index++)
        {
            SetupStepRow row = _repositorySetupSteps[index];
            row.Done.Visibility = steps[index].Done ? Visibility.Visible : Visibility.Collapsed;
            row.Number.Visibility = steps[index].Done ? Visibility.Collapsed : Visibility.Visible;
            row.Title.Text = steps[index].Title;
            row.Detail.Text = steps[index].Detail;
            row.Action.Content = steps[index].Action;
            row.Action.Visibility = steps[index].Done ? Visibility.Collapsed : Visibility.Visible;
            row.Action.IsEnabled = !_repositoryWorkspaceBusy;
        }
    }

    private void UpdateRepositoryEmptyState()
    {
        if (_repositoryEmptyState is null) return;
        _modList.UpdateEmptyKind(_services.Workspace.SecondLevelItems.Count, _services.Workspace.Characters.Selected is not null);
        ModListEmptyKind kind = _modList.EmptyKind;
        _repositoryEmptyState.Visibility = kind == ModListEmptyKind.None ? Visibility.Collapsed : Visibility.Visible;
        _repositoryEmptyState.Glyph = kind == ModListEmptyKind.NoMatches ? "\uE721" : "\uE8B5";
        string character = _services.Workspace.Characters.Selected?.Name ?? string.Empty;
        _repositoryEmptyState.Title = kind switch
        {
            ModListEmptyKind.NoMatches => T("RepositoryWorkspace.NoMatchingModsTryAnotherSearch"),
            ModListEmptyKind.NoMods => T("RepositoryWorkspace.NoModsForCharacter", character),
            _ => T("RepositoryWorkspace.SelectACharacter")
        };
        _repositoryEmptyState.Hint = kind == ModListEmptyKind.NoMods ? T("RepositoryWorkspace.DropArchivesToImport", character) : string.Empty;
        RepositorySetup setup = CurrentRepositorySetup();
        bool offerImport = kind == ModListEmptyKind.NoMods;
        bool showSetup = kind != ModListEmptyKind.NoMatches && !setup.IsComplete;
        _repositoryEmptyButtons!.Visibility = offerImport ? Visibility.Visible : Visibility.Collapsed;
        _repositoryEmptyAdopt!.Visibility = offerImport ? Visibility.Visible : Visibility.Collapsed;
        _repositorySetupCard!.Visibility = showSetup ? Visibility.Visible : Visibility.Collapsed;
        if (showSetup) UpdateRepositorySetupCard(setup);
        _repositoryEmptyState.ShowActions = offerImport || showSetup;
        _repositoryEmptyImport!.Content = RepositoryIconLabel("\uE8E5", T("Localization.ImportMod"));
        _repositoryEmptyOnline!.Content = RepositoryIconLabel("\uE774", T("RepositoryWorkspace.FindOnline"));
        _repositoryEmptyAdopt.Content = T("RepositoryWorkspace.AdoptExistingFolder");
        _repositoryEmptyImport.IsEnabled = _repositoryEmptyOnline.IsEnabled = _repositoryEmptyAdopt.IsEnabled = !_repositoryWorkspaceBusy;
        CharacterFolderHintTextBlock.Visibility = _services.Workspace.Characters.All.Sum(item => item.Children.Count) == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SyncRepositorySelectionV4(SecondLevelFolderItem? item)
    {
        if (!_repositoryV4Ready) return;
        _modList.SelectedMod = item;
        _syncingRepositorySelection = true;
        try
        {
            SecondLevelListView.SelectedItem = _modList.VisibleMods.Contains(item!) ? item : null;
            UpdateRepositoryCoverSelectionV4();
        }
        finally { _syncingRepositorySelection = false; }
        UpdateRepositorySelectedMetadataV4();
    }

    private void UpdateRepositoryCoverSelectionV4()
    {
        foreach (var mod in _modList.VisibleMods)
            mod.CoverSelectionThickness = new Thickness(_modList.IsSelected(mod) ? 2 : 0);
    }

    private void OnRepositoryCoverClicked(object sender, RoutedEventArgs args)
    {
        if (_syncingRepositorySelection || _repositoryWorkspaceBusy) return;
        if (sender is FrameworkElement { DataContext: SecondLevelFolderItem mod }) SecondLevelListView.SelectedItem = mod;
    }

    // Rows that stay are not prepared again by the lists: what they show is looked up again here, and changes only when
    // it is different.
    private void RefreshShownRowsV4()
    {
        for (int index = 0; index < _modList.VisibleMods.Count; index++)
        {
            SecondLevelFolderItem mod = _modList.VisibleMods[index];
            if (SecondLevelListView.ContainerFromIndex(index) is null && _repositoryCoverRepeater?.TryGetElement(index) is null) continue;
            LoadRepositoryCoverV4(mod);
            _ = EnsureModSizeAsync(mod);
            _ = EnsureModShortcutCountAsync(mod);
        }
    }

    private async void LoadRepositoryCoverV4(SecondLevelFolderItem mod)
    {
        try
        {
            int decode = _modList.View == RepositoryWorkspaceView.Covers ? _coverDecodeWidth : 420;
            if (mod.CoverIsCurrent && mod.CoverImageSource is not null && mod.CoverDecodeWidth >= decode || !_repositoryCoversLoading.Add(mod)) return;
            try
            {
                if (ModPreviewImagePolicy.GetPreviewCandidates(mod.Files, _host.ImageExtensions).Count == 0)
                {
                    if (mod.CoverImageSource is not null) (mod.CoverStamp, mod.CoverImageSource) = (null, null);
                    return;
                }
                IReadOnlySet<string>? iniReferenced = await EnsureModIniReferencedImagesAsync(mod.Path, mod.Files);
                string? path = ModPreviewImagePolicy.SelectPreviewImage(
                    mod.Files,
                    _host.ImageExtensions,
                    PreferredLocalPreviewFile(mod.Path),
                    iniReferenced);
                if (path is null || !File.Exists(path) || new FileInfo(path).Length > ImageService.MaxImageBytes) return;
                string stamp = ImageService.StampOf(path);
                if (mod.CoverImageSource is null || mod.CoverStamp != stamp || mod.CoverDecodeWidth < decode)
                {
                    BitmapImage bitmap = await ImageService.LoadLocalBitmapAsync(path, decodePixelWidth: decode);
                    (mod.CoverStamp, mod.CoverDecodeWidth, mod.CoverImageSource) = (stamp, decode, bitmap);
                }
                mod.CoverIsCurrent = true;
            }
            catch (Exception exception) { _host.LogApplicationIssue("Repository cover", exception); }
            finally { _repositoryCoversLoading.Remove(mod); }
            // The cards grew while it was loading.
            if (_modList.View == RepositoryWorkspaceView.Covers && mod.CoverImageSource is not null && _coverDecodeWidth > decode) LoadRepositoryCoverV4(mod);
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("LoadRepositoryCoverV4", ex);
        }
    }

    private void UpdateRepositorySelectedMetadataV4()
    {
        if (_repositorySelectedPath is null) return;
        var mod = GetSelectedSecondLevelItem();
        _repositorySelectedPath.Text = mod is null ? T("RepositoryWorkspace.SelectAMod") : RepositoryWorkspacePolicy.DisplayPath(Paths.Source, mod.Path);
        ToolTipService.SetToolTip(_repositorySelectedPath, mod?.Path);
        RepositoryOpenModFolderButton.IsEnabled = mod is not null && !_repositoryWorkspaceBusy;
        _repositoryCopyModPath!.IsEnabled = mod is not null;
        _repositoryOpenDetails!.IsEnabled = mod is not null && !_repositoryWorkspaceBusy;
        _repositoryEditSource!.IsEnabled = _repositoryAddTags!.IsEnabled = mod is not null && !_repositoryWorkspaceBusy;
        UpdateRepositoryInfoSource();
        string[] tags = mod is null ? [] : LocalModTags(mod.Path);
        _repositoryInfoTags!.Children.Clear();
        foreach (string tag in tags)
        {
            _repositoryInfoTags.Children.Add(new Border
            {
                Padding = new Thickness(8, 1, 8, 2), CornerRadius = new CornerRadius(4),
                Background = GetAppThemeBrush("AppSecondaryDefaultBrush"),
                Child = new TextBlock { Text = tag, FontSize = 12 }
            });
        }
        _repositoryInfoNoTags!.Visibility = tags.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _ = UpdateRepositoryInfoSizeAsync(mod);
        UpdateRepositoryPreviewCaption(mod);
        UpdateFetchOnlinePreviewButton();
        if (mod is not null) _ = EnsureModShortcutCountAsync(mod);
        UpdateRepositoryInfoKeys(mod);
        // With links, deploying replaces the character's deployed Mod (unless it keeps several); say which one.
        WorkspaceRepository? repository = _services.Repositories.Selected;
        bool links = repository?.UseDirectoryLinks == true;
        // EFF's copies take each other's place as links do.
        bool replaces = repository?.ReplacesSameCharacter == true;
        bool several = replaces && mod is not null && AllowsMultipleMods(repository!, mod.Path);
        string? replaced = mod is null || !replaces || ModTone(mod) == ModStateTone.Deployed || several ? null
            : RepositoryWorkspacePolicy.ReplacedByDeploy(_services.Workspace.SecondLevelItems.Where(item => item.Character == mod.Character).Select(item => (item.Name, ModTone(item))), mod.Name);
        RepositoryDeploymentHintTextBlock.Text = replaced is not null
            ? T("RepositoryWorkspace.DeployReplaces", mod!.Character, replaced)
            : repository?.IsEff == true && links && !several ? T("Eff.DeployHintLinks")
            : repository?.IsEff == true && !links ? T(several ? "Eff.DeployHintSeveral" : "Eff.DeployHint")
            : several ? T("RepositoryWorkspace.LinkDeploymentKeepsOtherMods")
            : links ? T("RepositoryWorkspace.LinkDeploymentReplacesTheSameCharacter")
            : T("RepositoryWorkspace.CopyDeploymentKeepsARecoverableBackup");
        UpdateDeployButtonLabel();
    }

    private void UpdateRepositoryInfoKeys(SecondLevelFolderItem? mod)
    {
        int shortcuts = mod is null ? 0 : ModShortcutCount(mod);
        if (ShortcutTab is not null) ShortcutTab.Header = shortcuts > 0 ? T("Common.Shortcuts") + " · " + shortcuts : T("Common.Shortcuts");
        _repositoryInfoKeys?.SetValue(TextBlock.TextProperty, shortcuts == 0 ? T("RepositoryWorkspace.InfoNone") : T("RepositoryWorkspace.InfoSlots", shortcuts));
    }

    private void UpdateRepositoryInfoSlots(int slots, string? current)
    {
        PersistentSlotsTab.Header = slots > 0 ? T("RefinedWorkspace.StateSlots") + " · " + slots : T("RefinedWorkspace.StateSlots");
        _repositoryInfoSlots?.SetValue(TextBlock.TextProperty, slots == 0 ? T("RepositoryWorkspace.InfoNone")
            : current is null ? T("RepositoryWorkspace.InfoSlots", slots) : T("RepositoryWorkspace.InfoSlotsCurrent", slots, current));
    }

    // The deploy button toggles: on a deployed Mod it removes it, so say so.
    internal void UpdateDeployButtonLabel()
    {
        SecondLevelFolderItem? mod = GetSelectedSecondLevelItem();
        bool removes = mod is not null && ModTone(mod) == ModStateTone.Deployed;
        ToggleCopyButton.Content = removes ? T("LocalLibrary.RemoveFromTarget") : T("Localization.DeployMod");
        // Removing uses the fixed red danger colour, deploying the accent colour (J8).
        ToggleCopyButton.Style = (Style)Application.Current.Resources[removes ? "DangerAccentButtonStyle" : "PrimaryButtonStyle"];
    }

    private void UpdateRepositoryInfoSource()
    {
        if (_repositoryInfoSource is null) return;
        string link = GetSelectedSecondLevelItem() is null ? string.Empty : (ModLinkTextBox.Text ?? string.Empty).Trim();
        ((TextBlock)_repositoryInfoSource.Content).Text =
            Uri.TryCreate(link, UriKind.Absolute, out Uri? uri) ? uri.Host + uri.AbsolutePath.TrimEnd('/') : link;
        ToolTipService.SetToolTip(_repositoryInfoSource, link.Length == 0 ? null : link);
        _repositoryInfoSource.Visibility = link.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _repositoryInfoSourceEmpty!.Visibility = link.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateFetchOnlinePreviewButton();
    }

    private (int ItemId, string? FallbackPreviewUrl) ResolveGameBananaPreviewSource(SecondLevelFolderItem? mod)
    {
        if (mod is null)
        {
            return (0, null);
        }

        if (_services.Tracking.Origins.TryGetValue(mod.Path, out TrackedModOrigin? origin) && origin.ItemId > 0)
        {
            return (origin.ItemId, origin.PreviewUrl);
        }

        string currentLink = (ModLinkTextBox.Text ?? string.Empty).Trim();
        if (GameBananaWeb.TryParseModId(currentLink, out int boxItemId))
        {
            return (boxItemId, null);
        }

        if (_services.ShortcutBindings.Links.TryGetValue(mod.Path, out string? savedLink)
            && GameBananaWeb.TryParseModId(savedLink, out int savedItemId))
        {
            return (savedItemId, null);
        }

        return (0, null);
    }

    private void UpdateFetchOnlinePreviewButton()
    {
        if (_repositoryFetchOnlinePreviewButton is null)
        {
            return;
        }

        SecondLevelFolderItem? mod = GetSelectedSecondLevelItem();
        (int itemId, _) = ResolveGameBananaPreviewSource(mod);
        bool show = PreviewHintTextBlock.Visibility == Visibility.Visible
            && mod is not null
            && itemId > 0
            && string.IsNullOrWhiteSpace(FindPreviewImageForMod(mod.Path, mod.Files));
        _repositoryFetchOnlinePreviewButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
        {
            return;
        }

        bool isFetching = _fetchingOnlinePreviews.Contains(mod!.Path);
        _repositoryFetchOnlinePreviewButton.IsEnabled = !isFetching && !_repositoryWorkspaceBusy;
        _repositoryFetchOnlinePreviewButton.Content = RepositoryIconLabel(
            "\uE896",
            T(isFetching ? "LocalLibrary.FetchingOnlinePreview" : "LocalLibrary.FetchOnlinePreview"));
    }

    private async void OnFetchOnlinePreviewClicked(object sender, RoutedEventArgs e)
    {
        await _host.RunUiActionAsync("OnFetchOnlinePreviewClicked", async () =>
        {
            SecondLevelFolderItem? mod = GetSelectedSecondLevelItem();
            (int itemId, string? fallbackPreviewUrl) = ResolveGameBananaPreviewSource(mod);
            if (mod is null || itemId <= 0 || !_fetchingOnlinePreviews.Add(mod.Path))
            {
                return;
            }

            string modPath = mod.Path;
            UpdateFetchOnlinePreviewButton();
            try
            {
                string? savedUrl = await _services.OnlineDownloads.FetchAndSaveLocalModPreviewAsync(
                    modPath,
                    itemId,
                    fallbackPreviewUrl);
                if (string.IsNullOrWhiteSpace(savedUrl))
                {
                    _services.Status.Notify(T("LocalLibrary.OnlinePreviewUnavailable"), InfoBarSeverity.Warning);
                    return;
                }

                SecondLevelFolderItem targetMod = _services.Workspace.SecondLevelItems.FirstOrDefault(
                    item => string.Equals(item.Path, modPath, StringComparison.OrdinalIgnoreCase)) ?? mod;
                List<string> liveFiles = Directory.Exists(modPath) ? GetFiles(modPath) : targetMod.Files;
                targetMod.Files.Clear();
                targetMod.Files.AddRange(liveFiles);

                _modIniReferencedImagesCache.Remove(modPath);
                await EnsureModIniReferencedImagesAsync(modPath, targetMod.Files, forceRefresh: true);
                string? previewPath = FindPreviewImageForMod(modPath, targetMod.Files);
                if (!string.IsNullOrWhiteSpace(previewPath) && File.Exists(previewPath))
                {
                    targetMod.CoverImageSource = await ImageService.LoadLocalBitmapAsync(previewPath, decodePixelWidth: 420);
                    targetMod.CoverStamp = ImageService.StampOf(previewPath);
                }

                if (string.Equals(GetSelectedSecondLevelItem()?.Path, modPath, StringComparison.OrdinalIgnoreCase))
                {
                    UpdatePreviewForDirectory(modPath, targetMod.Files);
                    UpdateRepositoryPreviewCaption(targetMod);
                }

                _services.Status.Notify(T("LocalLibrary.OnlinePreviewFetched"));
            }
            catch (Exception ex)
            {
                _host.LogApplicationIssue("Fetch local Mod preview", ex);
                _services.Status.Notify(T("LocalLibrary.OnlinePreviewFetchFailed") + ex.Message, InfoBarSeverity.Error);
            }
            finally
            {
                _fetchingOnlinePreviews.Remove(modPath);
                UpdateFetchOnlinePreviewButton();
            }
        });
    }

    private Button CreatePreviewNavigationButton(string glyph, HorizontalAlignment alignment, int delta)
    {
        var button = new Button
        {
            Width = 30,
            Height = 30,
            MinWidth = 30,
            MinHeight = 30,
            Padding = new Thickness(0),
            Margin = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x73, 0, 0, 0)),
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            Content = new FontIcon { Glyph = glyph, FontSize = 13 },
            Visibility = Visibility.Collapsed
        };
        button.Click += async (_, _) => await _host.RunUiActionAsync("StepSelectedPreviewImageAsync", () => StepSelectedPreviewImageAsync(delta));
        return button;
    }

    private void UpdatePreviewNavigationButtonLabels()
    {
        if (_repositoryPreviousPreviewButton is not null)
        {
            string prevLabel = T("Dialogs.PreviousImage");
            ToolTipService.SetToolTip(_repositoryPreviousPreviewButton, prevLabel);
            AutomationProperties.SetName(_repositoryPreviousPreviewButton, prevLabel);
        }

        if (_repositoryNextPreviewButton is not null)
        {
            string nextLabel = T("Dialogs.NextImage");
            ToolTipService.SetToolTip(_repositoryNextPreviewButton, nextLabel);
            AutomationProperties.SetName(_repositoryNextPreviewButton, nextLabel);
        }

        if (_repositorySetCoverPreviewButton is not null && _repositorySetCoverPreviewLabel is not null)
        {
            string setCoverLabel = T("LocalLibrary.SetAsCover");
            _repositorySetCoverPreviewLabel.Text = setCoverLabel;
            ToolTipService.SetToolTip(_repositorySetCoverPreviewButton, setCoverLabel);
            AutomationProperties.SetName(_repositorySetCoverPreviewButton, setCoverLabel);
        }
    }

    private async void OnSetShownPreviewAsCoverClicked(object sender, RoutedEventArgs e)
    {
        await _host.RunUiActionAsync("OnSetShownPreviewAsCoverClicked", async () =>
        {
            SecondLevelFolderItem? mod = GetSelectedSecondLevelItem();
            if (mod is null || _repositoryWorkspaceBusy || string.IsNullOrWhiteSpace(_repositoryShownPreviewPath))
            {
                return;
            }

            IReadOnlyList<string> candidates = GetPreviewCandidatesForMod(mod.Path, mod.Files);
            string? shown = candidates.FirstOrDefault(
                image => string.Equals(image, _repositoryShownPreviewPath, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(shown) || !File.Exists(shown))
            {
                return;
            }

            string? preferredFileName = candidates.Count > 0
                && string.Equals(shown, candidates[0], StringComparison.OrdinalIgnoreCase)
                ? null
                : Path.GetFileName(shown);
            RememberLocalPreviewFile(mod.Path, preferredFileName);
            mod.CoverImageSource = PreviewImage.Source
                ?? await ImageService.LoadLocalBitmapAsync(shown, decodePixelWidth: 420);
            mod.CoverStamp = ImageService.StampOf(shown);
            if (string.Equals(GetSelectedSecondLevelItem()?.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
            {
                UpdateRepositoryPreviewCaption(mod);
            }
            _services.Status.Notify(T("LocalLibrary.PreviewUpdated", mod.Name));
        });
    }

    internal IReadOnlySet<string>? TryGetCachedModIniReferencedImages(string? modPath)
        => !string.IsNullOrWhiteSpace(modPath) && _modIniReferencedImagesCache.TryGetValue(modPath, out HashSet<string>? cached)
            ? cached
            : null;

    internal async Task<IReadOnlySet<string>?> EnsureModIniReferencedImagesAsync(
        string? modPath,
        IReadOnlyList<string> files,
        bool forceRefresh = false)
    {
        if (string.IsNullOrWhiteSpace(modPath)
            || ModPreviewImagePolicy.GetPreviewCandidates(files, _host.ImageExtensions).Count == 0)
        {
            return null;
        }

        if (!forceRefresh && _modIniReferencedImagesCache.TryGetValue(modPath, out HashSet<string>? cached))
        {
            return cached;
        }

        string[] extensions = _host.ImageExtensions;
        HashSet<string> collected = await Task.Run(() => Directory.Exists(modPath)
            ? ModPreviewImagePolicy.CollectIniReferencedImagePaths(modPath, extensions)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        _modIniReferencedImagesCache[modPath] = collected;
        return collected;
    }

    internal string? PreferredLocalPreviewFile(string? modPath)
        => !string.IsNullOrWhiteSpace(modPath) && LocalModRelativePath(modPath) is { } relativePath
            ? SelectedLocalLibrary()?.PreviewFileFor(relativePath)
            : null;

    internal void RememberLocalPreviewFile(string? modPath, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(modPath)
            || LocalModRelativePath(modPath) is not { } relativePath
            || SelectedLocalLibrary() is not { } library)
        {
            return;
        }

        if (library.SetPreviewFile(relativePath, fileName))
        {
            _host.SaveShellConfig();
        }
    }

    private async Task StepSelectedPreviewImageAsync(int delta)
    {
        SecondLevelFolderItem? mod = GetSelectedSecondLevelItem();
        if (mod is null || _repositoryWorkspaceBusy)
        {
            return;
        }

        List<string> liveFiles = await Task.Run(() => Directory.Exists(mod.Path)
            ? GetFiles(mod.Path)
            : mod.Files.Where(File.Exists).ToList());
        if (liveFiles.Count > 0)
        {
            mod.Files.Clear();
            mod.Files.AddRange(liveFiles);
        }

        await EnsureModIniReferencedImagesAsync(mod.Path, mod.Files, forceRefresh: true);
        if (!string.Equals(GetSelectedSecondLevelItem()?.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        IReadOnlyList<string> candidates = GetPreviewCandidatesForMod(mod.Path, mod.Files);
        string? current = !string.IsNullOrWhiteSpace(_repositoryShownPreviewPath)
            && candidates.Any(path => string.Equals(path, _repositoryShownPreviewPath, StringComparison.OrdinalIgnoreCase))
            ? _repositoryShownPreviewPath
            : FindPreviewImageForMod(mod.Path, mod.Files);
        string? cursor = current;
        int maxAttempts = Math.Max(0, candidates.Count - 1);
        int requestVersion = ++_previewImageRequestVersion;
        bool anyFailed = false;
        try
        {
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                string? next = ModPreviewImagePolicy.StepPreviewCandidate(candidates, cursor, delta);
                if (string.IsNullOrWhiteSpace(next)
                    || string.Equals(next, current, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                bool loaded = await SetPreviewImageAsync(next, requestVersion, updateCoverImage: false);
                if (requestVersion != _previewImageRequestVersion
                    || !string.Equals(GetSelectedSecondLevelItem()?.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (loaded)
                {
                    return;
                }

                anyFailed = true;
                cursor = next;
            }

            if (anyFailed)
            {
                UpdateRepositoryPreviewCaption(mod);
                _services.Status.Notify(T("LocalLibrary.TheImageCouldNotBeLoaded"), InfoBarSeverity.Warning);
            }
            else
            {
                UpdateRepositoryPreviewCaption(mod);
            }
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Step local Mod preview", ex);
            _services.Status.Notify(T("LocalLibrary.TheImageCouldNotBeLoaded"), InfoBarSeverity.Warning);
        }
    }

    // The preview frame names the shown image and where it sits among the Mod's images.
    private void UpdateRepositoryPreviewCaption(SecondLevelFolderItem? mod)
    {
        if (_repositoryPreviewCaption is null || _repositoryPreviewCaptionHost is not { } caption) return;
        IReadOnlyList<string> images = mod is null
            ? []
            : GetPreviewCandidatesForMod(mod.Path, mod.Files);
        string? shown = null;
        if (!string.IsNullOrWhiteSpace(_repositoryShownPreviewPath))
        {
            shown = images.FirstOrDefault(image => string.Equals(image, _repositoryShownPreviewPath, StringComparison.OrdinalIgnoreCase));
        }

        string? cover = mod is null ? null : FindPreviewImageForMod(mod.Path, mod.Files);
        shown ??= cover;
        bool hasMultiple = shown is not null && images.Count > 1;
        if (_repositoryPreviousPreviewButton is not null)
        {
            _repositoryPreviousPreviewButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
            _repositoryPreviousPreviewButton.IsEnabled = hasMultiple && !_repositoryWorkspaceBusy;
        }

        if (_repositoryNextPreviewButton is not null)
        {
            _repositoryNextPreviewButton.Visibility = hasMultiple ? Visibility.Visible : Visibility.Collapsed;
            _repositoryNextPreviewButton.IsEnabled = hasMultiple && !_repositoryWorkspaceBusy;
        }

        if (_repositorySetCoverPreviewButton is not null)
        {
            bool canSetAsCover = hasMultiple
                && shown is not null
                && !string.Equals(shown, cover, StringComparison.OrdinalIgnoreCase);
            _repositorySetCoverPreviewButton.Visibility = canSetAsCover ? Visibility.Visible : Visibility.Collapsed;
            _repositorySetCoverPreviewButton.IsEnabled = canSetAsCover && !_repositoryWorkspaceBusy;
        }

        if (shown is null)
        {
            caption.Visibility = Visibility.Collapsed;
            return;
        }

        int index = -1;
        for (int i = 0; i < images.Count; i++)
        {
            if (string.Equals(images[i], shown, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        _repositoryPreviewCaption.Text = $"{Path.GetFileName(shown)} · {Math.Max(index, 0) + 1} / {Math.Max(images.Count, 1)}";
        caption.Visibility = Visibility.Visible;
    }

    private async Task UpdateRepositoryInfoSizeAsync(SecondLevelFolderItem? mod)
    {
        if (_repositoryInfoSize is null) return;
        int revision = ++_repositorySizeRevision;
        if (mod is null)
        {
            _repositoryInfoSize.Text = "—";
            return;
        }
        _repositoryInfoSize.Text = "…";
        long? bytes = mod.SizeBytes ?? await EnsureModSizeAsync(mod);
        if (bytes is long size && revision == _repositorySizeRevision && !_services.IsClosing)
            _repositoryInfoSize.Text = T("RepositoryWorkspace.SizeAndFiles", OnlineDownloadService.FormatFileSize(size), mod.FilesCount);
    }

    private void CopySelectedModPath()
    {
        if (GetSelectedSecondLevelItem() is not { } mod) return;
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(mod.Path);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            _services.Workspace.Status = T("RepositoryWorkspace.PathCopied", mod.Path);
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Copy Mod path", ex);
            _services.Workspace.Status = T("RepositoryWorkspace.PathNotCopied");
        }
    }

    private void RefreshRepositoryCountsV4()
    {
        if (RepositoryCountTextBlock is null) return;
        foreach (FirstLevelFolderItem character in _services.Workspace.Characters.All) character.ActiveCount = character.Children.Count(mod => ModTone(mod) == ModStateTone.Deployed);
        int deployed = _services.Workspace.Characters.All.Sum(character => character.ActiveCount);
        RefreshAllCharactersButton();
        RepositoryCountTextBlock.Text = T("RepositoryWorkspace.CharactersMods", FirstCountTextBlock.Text, SecondCountTextBlock.Text, deployed);
    }

    // What the page says about the current repository: its name in the picker, its loader's menu and what it still needs.
    // Every change of the repository comes here, and so does showing the page, because repositories are also named, added
    // and removed elsewhere. The picker is filled again only for another list: its own choice leads here as well.
    internal void RefreshRepositoryHeader()
    {
        if (!_repositoryV4Ready) return;
        RefreshLoaderMenu();
        RefreshLoaderNotice();
        if (RepositoryWorkspacePicker is null) return;
        _refreshingRepositoryPicker = true;
        try
        {
            if (!RepositoryWorkspacePicker.Items.OfType<ComboBoxItem>().Select(item => ((string?)item.Tag, item.Content as string))
                .SequenceEqual(_services.Repositories.Items.Select(repository => ((string?)repository.Id, (string?)repository.Name))))
            {
                RepositoryWorkspacePicker.Items.Clear();
                foreach (var repository in _services.Repositories.Items) RepositoryWorkspacePicker.Items.Add(new ComboBoxItem { Content = repository.Name, Tag = repository.Id });
            }
            RepositoryWorkspacePicker.SelectedItem = RepositoryWorkspacePicker.Items.OfType<ComboBoxItem>().FirstOrDefault(item => (string?)item.Tag == _services.Repositories.SelectedId);
            RepositoryWorkspacePicker.PlaceholderText = T("RepositoryWorkspace.SelectRepository");
        }
        finally { _refreshingRepositoryPicker = false; }
    }

    internal void RefreshCombinationWorkspaceV4()
    {
        if (_combinationPresetList is null || _refreshingCombinationWorkspace) return;
        _refreshingCombinationWorkspace = true;
        try
        {
            _combinationPresetList.Items.Clear();
            foreach (var profile in _services.Combinations.CurrentRepositoryProfiles())
            {
                var label = new StackPanel { Spacing = 5, Margin = new Thickness(2, 8, 2, 8) };
                var name = RepositoryColumns(GridLength.Auto, new GridLength(1, GridUnitType.Star));
                name.Children.Add(new FontIcon { Glyph = "\uE8F1", FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
                var nameText = new TextBlock { Text = profile.Name, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(nameText, 1); name.Children.Add(nameText);
                if (_services.PresetPreviews.CreatePresetPreviewImage(profile.PreviewFile, 160, 90) is { } thumbnail) label.Children.Add(thumbnail);
                label.Children.Add(name);
                label.Children.Add(new TextBlock { Text = T("RepositoryWorkspace.Mods2", profile.ModRelativePaths.Count, T(profile.IncludesPersistentState ? "RepositoryWorkspace.SetAndState" : "RepositoryWorkspace.SetOnly")), FontSize = 12 });
                _combinationPresetList.Items.Add(new ListViewItem { Content = label, Tag = profile.Id, HorizontalContentAlignment = HorizontalAlignment.Stretch });
            }
            _combinationPresetList.SelectedItem = _combinationPresetList.Items.OfType<ListViewItem>().FirstOrDefault(item => (string?)item.Tag == _services.Combinations.SelectedId);
            var selected = _services.Combinations.Selected();
            _combinationMemberTitle!.Text = selected?.Name ?? T("RepositoryWorkspace.ModsInPreset");
            _combinationMemberPanel!.Children.Clear();
            if (selected is not null)
                _combinationMemberPanel.Children.Add(_services.PresetPreviews.CreatePresetPreviewEditor(selected.RepositoryId, selected.Id, selected.PreviewFile,
                    file => selected.PreviewFile = file, RefreshConfigurationProfiles));
            if (selected is null)
            {
                var empty = new TextBlock { Text = T("RepositoryWorkspace.NoCombinationPresetsYetDeployYour"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 20, 8, 8) };
                _combinationMemberPanel.Children.Add(empty);
            }
            else foreach (string relative in selected.ModRelativePaths)
            {
                int values = selected.PersistentStates.FirstOrDefault(state => string.Equals(state.ModRelativePath, relative, StringComparison.OrdinalIgnoreCase))?.Values.Count ?? 0;
                var body = new StackPanel { Spacing = 5 };
                body.Children.Add(new TextBlock { Text = Path.GetFileName(relative), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                body.Children.Add(new TextBlock { Text = Path.GetDirectoryName(relative), FontSize = 12, TextWrapping = TextWrapping.Wrap });
                body.Children.Add(new TextBlock { Text = selected.IncludesPersistentState ? T("RepositoryWorkspace.SavedPersistentValues", values) : T("RepositoryWorkspace.DeploymentSetOnly"), FontSize = 12 });
                var row = RepositoryColumns(GridLength.Auto, new GridLength(1, GridUnitType.Star));
                row.Children.Add(new FontIcon { Glyph = "\uE8A5", FontSize = 20, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(body, 1); row.Children.Add(body);
                _combinationMemberPanel.Children.Add(RepositoryCard(row));
            }
            _combinationPresetList.IsEnabled = !_repositoryWorkspaceBusy;
        }
        finally { _refreshingCombinationWorkspace = false; }
    }

    private void SetRepositoryWorkspaceBusyV4(bool busy)
    {
        _repositoryWorkspaceBusy = busy;
        RefreshRepositoryStatusV4();
        if (!_repositoryV4Ready) return;
        _repositoryCoverGrid!.IsEnabled = !busy;
        _repositoryModSearch!.IsEnabled = !busy;
        RepositoryWorkspacePicker.IsEnabled = !busy;
        _combinationPresetList!.IsEnabled = !busy;
        foreach (var button in _repositoryModeButtons) button.IsEnabled = !busy;
        UpdateRepositorySelectedMetadataV4();
        UpdateRepositoryEmptyState();
    }

    // Narrow windows show the details pane as a drawer over the Mod list (stage J7-b, the design canvas's
    // half-screen board) instead of a dialog: the Details button or tapping a Mod opens it; its close button, Esc,
    // the presets view or a window wide enough for three columns close it.
    private Grid? _detailDrawer;
    private Grid? _detailDrawerBody;
    private Border? _detailDrawerShadowReceiver;
    private Button? _detailDrawerClose;
    private TextBlock? _detailDrawerTitle;
    private ScrollViewer? _detailDrawerPreviewScroll;
    private UIElement? _detailDrawerPreviewContent;
    private bool _workspaceDetailsInline = true;

    internal bool IsModDetailsDrawerOpen => _repositoryDetailDialogOpen;

    private Task ShowRepositoryDetailsV4Async()
    {
        OpenModDetailsDrawer();
        return Task.CompletedTask;
    }

    private void EnsureModDetailsDrawer()
    {
        if (_detailDrawer is not null) return;
        _detailDrawerShadowReceiver = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Canvas.SetZIndex(_detailDrawerShadowReceiver, 9);
        _detailDrawerTitle = new TextBlock { FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _detailDrawerClose = new Button { Width = 32, Height = 32, Padding = new Thickness(0), Content = new FontIcon { Glyph = "\uE711", FontSize = 14 }, Style = (Style)Application.Current.Resources["SecondaryButtonStyle"] };
        AutomationProperties.SetAutomationId(_detailDrawerClose, "CloseModDetailsDrawerButton");
        _detailDrawerClose.Click += (_, _) => CloseModDetailsDrawer();
        var header = RepositoryColumns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        header.Children.Add(_detailDrawerTitle);
        Grid.SetColumn(_detailDrawerClose, 1);
        header.Children.Add(_detailDrawerClose);
        _detailDrawerBody = new Grid();
        var content = RepositoryRows(GridLength.Auto, new GridLength(1, GridUnitType.Star));
        content.Children.Add(header);
        Grid.SetRow(_detailDrawerBody, 1);
        content.Children.Add(_detailDrawerBody);
        var surface = new Border
        {
            Child = content,
            Style = (Style)Application.Current.Resources["DetailDrawerStyle"]
        };
        var shadow = new ThemeShadow();
        shadow.Receivers.Add(_detailDrawerShadowReceiver);
        surface.Shadow = shadow;
        surface.Translation = new System.Numerics.Vector3(0, 0, 32);
        _detailDrawer = new Grid { HorizontalAlignment = HorizontalAlignment.Right, Visibility = Visibility.Collapsed, Children = { surface } };
        AutomationProperties.SetAutomationId(_detailDrawer, "ModDetailsDrawer");
        Canvas.SetZIndex(_detailDrawer, 10);
        WorkspaceWorkbench.Children.Add(_detailDrawerShadowReceiver);
        WorkspaceWorkbench.Children.Add(_detailDrawer);
        // Esc closes the drawer before anything else on the page sees it.
        WorkspacePageHost.AddHandler(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler((_, args) =>
        {
            if (args.Key != Windows.System.VirtualKey.Escape || !_repositoryDetailDialogOpen) return;
            CloseModDetailsDrawer();
            args.Handled = true;
        }), true);
        // Tapping a Mod in a narrow window opens its details.
        SecondLevelListView.AddHandler(UIElement.TappedEvent, new Microsoft.UI.Xaml.Input.TappedEventHandler((_, args) =>
        {
            if (_workspaceDetailsInline || args.OriginalSource is not DependencyObject source || !IsInsideListItem(source)) return;
            OpenModDetailsDrawer();
        }), true);
    }

    private static bool IsInsideListItem(DependencyObject source)
    {
        for (DependencyObject? node = source; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ListViewItem) return true;
        return false;
    }

    private void OpenModDetailsDrawer()
    {
        if (_repositoryDetailDialogOpen || _repositoryWorkspaceBusy || _workspaceDetailsInline || GetSelectedSecondLevelItem() is null) return;
        EnsureModDetailsDrawer();
        _repositoryDetailDialogOpen = true;
        RepositoryDetach(WorkspaceDetailHost);
        WorkspaceDetailHost.Visibility = Visibility.Visible;
        // A short window scrolls the preview body, never the pinned deploy action.
        _detailDrawerPreviewContent = PreviewCard.Child;
        PreviewCard.Child = null;
        _detailDrawerPreviewScroll = new ScrollViewer
        {
            Content = _detailDrawerPreviewContent,
            Padding = ScrollGutter.Right,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        PreviewCard.Child = _detailDrawerPreviewScroll;
        EdgeFade.Attach(_detailDrawerPreviewScroll);
        _detailDrawerBody!.Children.Add(WorkspaceDetailHost);
        _detailDrawerTitle!.Text = T("RepositoryWorkspace.ModDetails");
        ToolTipService.SetToolTip(_detailDrawerClose!, T("Common.Close"));
        AutomationProperties.SetName(_detailDrawerClose!, T("Common.Close"));
        _detailDrawer!.Visibility = Visibility.Visible;
        _detailDrawerShadowReceiver!.Visibility = Visibility.Visible;
        UpdateRepositoryWorkspaceLayoutV4();
        _detailDrawerClose!.Focus(FocusState.Programmatic);
    }

    private void CloseModDetailsDrawer()
    {
        if (!_repositoryDetailDialogOpen) return;
        _detailDrawerBody!.Children.Remove(WorkspaceDetailHost);
        if (_detailDrawerPreviewScroll is not null)
        {
            _detailDrawerPreviewScroll.Content = null;
            PreviewCard.Child = _detailDrawerPreviewContent;
            _detailDrawerPreviewScroll = null;
        }
        WorkspaceWorkbench.Children.Add(WorkspaceDetailHost);
        _detailDrawer!.Visibility = Visibility.Collapsed;
        _detailDrawerShadowReceiver!.Visibility = Visibility.Collapsed;
        _repositoryDetailDialogOpen = false;
        UpdateRepositoryWorkspaceLayoutV4();
        if (_repositoryOpenDetails is { Visibility: Visibility.Visible }) _repositoryOpenDetails.Focus(FocusState.Programmatic);
    }

    private static Grid RepositoryRows(params GridLength[] rows)
    {
        var grid = new Grid { RowSpacing = 10 };
        foreach (var row in rows) grid.RowDefinitions.Add(new RowDefinition { Height = row });
        return grid;
    }

    private static Grid RepositoryColumns(params GridLength[] columns)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        foreach (var column in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = column });
        return grid;
    }

    private static TextBlock RepositoryText(double size, bool semibold = false) => new()
    {
        FontSize = size, FontWeight = semibold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Border RepositoryCard(UIElement child) => new()
    {
        Style = (Style)Application.Current.Resources["CardBorderStyle"], Child = child,
        Padding = new Thickness(12), CornerRadius = new CornerRadius(6)
    };

    internal static StackPanel RepositoryIconLabel(string glyph, string label)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new FontIcon { Glyph = glyph, FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    internal static Button RepositoryButton(string glyph, RoutedEventHandler click)
    {
        var button = new Button { Style = (Style)Application.Current.Resources["SecondaryButtonStyle"], MinHeight = 34,
            CornerRadius = new CornerRadius(4), Content = new FontIcon { Glyph = glyph, FontSize = 16 } };
        button.Click += click;
        return button;
    }

    private static void RepositoryDecorateButton(Button button, string glyph, bool iconOnly = false)
    {
        void Decorate()
        {
            if (button.Content is not string label) return;
            button.Content = iconOnly ? new FontIcon { Glyph = glyph, FontSize = 16 }
                : RepositoryIconLabel(glyph, label);
            ToolTipService.SetToolTip(button, label);
            AutomationProperties.SetName(button, label);
        }
        button.CornerRadius = new CornerRadius(4);
        button.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => Decorate());
        Decorate();
    }

    private void RepositoryDetach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel when panel.Children.Contains(element): panel.Children.Remove(element); return;
            case Border border when ReferenceEquals(border.Child, element): border.Child = null; return;
            case ContentControl control when ReferenceEquals(control.Content, element): control.Content = null; return;
        }
        // During construction, WinUI may not expose Parent for an unloaded subtree.
        // Detach through the owned logical children, before assigning a second parent.
        foreach (var root in new FrameworkElement?[] { _host.Root, CategoryCard, ModCard, WorkspaceActionsGrid,
            WorkspaceDetailHost, PreviewCard, ShortcutCard, CombinationProfileControlsHost, WorkspaceStatusCard })
            if (root is not null && RepositoryRemoveOwnedChild(root, element)) return;
    }

    private static bool RepositoryRemoveOwnedChild(FrameworkElement root, FrameworkElement element)
    {
        if (root is Panel panel)
        {
            if (panel.Children.Contains(element)) { panel.Children.Remove(element); return true; }
            foreach (var child in panel.Children.OfType<FrameworkElement>().ToArray())
                if (RepositoryRemoveOwnedChild(child, element)) return true;
        }
        if (root is Border border && border.Child is FrameworkElement borderChild)
        {
            if (ReferenceEquals(borderChild, element)) { border.Child = null; return true; }
            if (RepositoryRemoveOwnedChild(borderChild, element)) return true;
        }
        if (root is ContentControl control && control.Content is FrameworkElement content)
        {
            if (ReferenceEquals(content, element)) { control.Content = null; return true; }
            if (RepositoryRemoveOwnedChild(content, element)) return true;
        }
        if (root is TabView tabs)
            foreach (var tab in tabs.TabItems.OfType<FrameworkElement>())
                if (RepositoryRemoveOwnedChild(tab, element)) return true;
        return false;
    }

    private void RepositoryMove(FrameworkElement element, Panel parent, int row = 0, int column = 0)
    {
        RepositoryDetach(element);
        Grid.SetRow(element, row); Grid.SetColumn(element, column); Grid.SetColumnSpan(element, 1); Grid.SetRowSpan(element, 1);
        parent.Children.Add(element);
    }

    // The dashboard's copy/link switch changed the repository (the window saved it): the selected Mod's state again.
    internal void OnLinkDeploymentChanged()
    {
        ApplySecondLevelSelectionState(GetSelectedSecondLevelItem(), preserveStatus: true);
    }
}
