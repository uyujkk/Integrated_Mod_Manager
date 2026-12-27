using System.Globalization;
using System.Numerics;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace ModFolderCopier.WinUI;

public sealed partial class OnlinePage
{
    internal void UpdateOnlineResponsiveLayout(double windowWidth)
    {
        TraceOnlineUiState("Responsive layout");
        if (OnlineDetailsHost is null
            || OnlineWorkspaceGrid is null
            || OnlineCharacterRailColumn is null
            || OnlineResultsColumn is null
            || OnlineCharacterRailRow is null
            || OnlineResultsRow is null
            || OnlineCharacterRailHost is null
            || OnlineResultsHost is null
            || OnlineCharacterAvatarPanel is null
            || OnlineCharacterRailScrollViewer is null
            || OnlineCharacterRailHintTextBlock is null)
        {
            return;
        }

        // The details drawer floats over the page, so it never takes width from the content.
        double onlineContentWidth = OnlineDetailsHost.ActualWidth > 0
            ? OnlineDetailsHost.ActualWidth
            : windowWidth;

        OnlineCharacterRailLayout railLayout = OnlineLayoutPolicy.CharacterRail(onlineContentWidth, _host.Root.ActualHeight);
        // Narrow pages fold the rail into the toolbar's character list (stage J6-b); categories without characters
        // have neither (issue #129).
        bool showCharacters = IsOnlineCharacterView();
        bool railHidden = railLayout.Collapsed || !showCharacters;
        _onlineCharacterRailCollapsed = railLayout.Collapsed && showCharacters;
        // The same width folds the top-level category tabs into the toolbar's drop-down.
        _onlineNarrowLayout = railLayout.Collapsed;
        UpdateOnlineCategoryFold();
        OnlineCharacterRailHost.Visibility = railHidden ? Visibility.Collapsed : Visibility.Visible;
        OnlineCharacterComboBox.Visibility = _onlineCharacterRailCollapsed ? Visibility.Visible : Visibility.Collapsed;
        bool useHorizontalCharacterRail = railLayout.Horizontal && showCharacters;
        bool characterRailModeChanged = _useHorizontalOnlineCharacterRail != useHorizontalCharacterRail;
        _useHorizontalOnlineCharacterRail = useHorizontalCharacterRail;
        if (useHorizontalCharacterRail)
        {
            OnlineCharacterRailColumn.Width = new GridLength(1, GridUnitType.Star);
            OnlineResultsColumn.Width = new GridLength(0);
            OnlineCharacterRailRow.Height = GridLength.Auto;
            OnlineResultsRow.Height = new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(OnlineCharacterRailHost, 0);
            Grid.SetRow(OnlineCharacterRailHost, 0);
            Grid.SetColumn(OnlineResultsHost, 0);
            Grid.SetRow(OnlineResultsHost, 1);
            OnlineCharacterRailHost.MaxHeight = 148;
            OnlineCharacterRailHost.Padding = new Thickness(10);
            OnlineCharacterAvatarPanel.Orientation = Orientation.Horizontal;
            OnlineCharacterAvatarPanel.HorizontalAlignment = HorizontalAlignment.Left;
            OnlineCharacterAvatarPanel.Margin = new Thickness(0, 0, 0, 12);
            OnlineCharacterRailScrollViewer.HorizontalScrollMode = ScrollMode.Enabled;
            OnlineCharacterRailScrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            OnlineCharacterRailScrollViewer.VerticalScrollMode = ScrollMode.Disabled;
            OnlineCharacterRailScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            OnlineCharacterRailHintTextBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            OnlineCharacterRailColumn.Width = new GridLength(showCharacters ? railLayout.ColumnWidth : 0);
            OnlineWorkspaceGrid.ColumnSpacing = railHidden ? 0 : 12;
            OnlineResultsColumn.Width = new GridLength(1, GridUnitType.Star);
            OnlineCharacterRailRow.Height = new GridLength(1, GridUnitType.Star);
            OnlineResultsRow.Height = new GridLength(0);
            Grid.SetColumn(OnlineCharacterRailHost, 0);
            Grid.SetRow(OnlineCharacterRailHost, 0);
            Grid.SetColumn(OnlineResultsHost, 1);
            Grid.SetRow(OnlineResultsHost, 0);
            OnlineCharacterRailHost.ClearValue(FrameworkElement.MaxHeightProperty);
            // The scroll bar runs along the rail's edge; the cards keep just the room it widens into.
            OnlineCharacterRailHost.Padding = new Thickness(10, 10, 4, 10);
            OnlineCharacterAvatarPanel.Orientation = Orientation.Vertical;
            OnlineCharacterAvatarPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
            OnlineCharacterRailScrollViewer.HorizontalScrollMode = ScrollMode.Disabled;
            OnlineCharacterRailScrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            OnlineCharacterRailScrollViewer.VerticalScrollMode = ScrollMode.Enabled;
            OnlineCharacterRailScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            OnlineCharacterRailHintTextBlock.Visibility = Visibility.Collapsed;
        }

        UpdateOnlineCharacterRailGutter();
        UpdateOnlineToolbarLayout();
        if (characterRailModeChanged)
        {
            _onlineCharacterStripSignature = null;
            RefreshOnlineCharacterAvatarStrip();
        }

        // 45 % of the page (400-600 px); narrow pages give it the whole results area (stage J6-b).
        double resultsWidth = OnlineResultsHost.ActualWidth > 0 ? OnlineResultsHost.ActualWidth : onlineContentWidth;
        OnlineDetailDrawerLayout drawerLayout = OnlineLayoutPolicy.DetailDrawer(onlineContentWidth, resultsWidth);
        OnlineDetailDrawer.Width = drawerLayout.Width;
        _onlineDetailDrawerFullWidth = drawerLayout.FullWidth;
        UpdateOnlineDetailCloseButton();
        // The preview keeps a 16:9 frame at the drawer's width instead of a fixed height.
        OnlineDetailHeroBorder.Height = Math.Clamp(Math.Round((OnlineDetailDrawer.Width - 70) * 9 / 16), 220, 400);
        ApplyOnlineDrawerReservation();
    }

    private bool _onlineCharacterRailCollapsed;
    // A page too narrow for the character rail; the top-level category tabs fold into the toolbar's drop-down too.
    private bool _onlineNarrowLayout;

    // Width of a button label at the toolbar's text size, measured apart from the tree (no layout feedback).
    private static double MeasureOnlineLabel(string text)
    {
        var label = new TextBlock { Text = text };
        label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return label.DesiredSize.Width;
    }

    // Columns: [category drop-down][search][sort][buttons]. One toolbar row while the search box keeps
    // OnlineLayoutPolicy.MinSearchWidth; otherwise the search box (and, on a narrow page, the category drop-down) gets
    // the first row and sort, filters (and, without the rail, the character list) the second. The saved-items and
    // download-options buttons show their labels where there is room and keep icon, tooltip and name without them.
    private void UpdateOnlineToolbarLayout()
    {
        // Desired sizes come from the last layout pass (both sit in Auto columns, so they are their natural sizes);
        // measuring elements in the tree from here could start a layout cycle.
        double resultsWidth = OnlineResultsHost.ActualWidth;
        if (resultsWidth <= 0) return;
        bool labelsShown = OnlineSavedItemsTextBlock.Visibility == Visibility.Visible;
        double labels = MeasureOnlineLabel(OnlineSavedItemsTextBlock.Text) + MeasureOnlineLabel(OnlineDownloadOptionsTextBlock.Text) + 2 * 8;
        double filterText = MeasureOnlineLabel(OnlineWorkFilterTextBlock.Text) + 8;
        double buttons = Math.Max(0, OnlineToolbarButtonsPanel.DesiredSize.Width - (labelsShown ? labels : 0)
            + (OnlineWorkFilterTextBlock.Visibility == Visibility.Visible ? 0 : filterText));
        bool forcedTwoRows = _onlineCharacterRailCollapsed || _onlineCategoryFolded;
        bool oneRowWithLabels = !forcedTwoRows && !OnlineLayoutPolicy.ToolbarOnTwoRows(resultsWidth, 176 + buttons + labels + 16);
        bool twoRows = forcedTwoRows || OnlineLayoutPolicy.ToolbarOnTwoRows(resultsWidth, 176 + buttons + 16);
        // On the second row the sort box (and the character list beside it) keep at least 140 px each.
        bool showLabels = oneRowWithLabels
            || (twoRows && resultsWidth - (_onlineCharacterRailCollapsed ? 2 * 140 : 140) - buttons - 3 * 8 >= labels);
        Visibility labelVisibility = showLabels ? Visibility.Visible : Visibility.Collapsed;
        OnlineSavedItemsTextBlock.Visibility = OnlineDownloadOptionsTextBlock.Visibility = labelVisibility;

        // Beside the character list the sort box needs its 140 px for its text. The filter's own text goes first: its colour
        // and the chip below say when it narrows the list, and the tooltip has the rest.
        double sortRoom = _onlineCategoryFolded ? resultsWidth - OnlineCategoryDropDownButton.DesiredSize.Width - buttons - 2 * 8 : (resultsWidth - buttons - 2 * 8) / 2;
        OnlineWorkFilterTextBlock.Visibility = _onlineCharacterRailCollapsed && sortRoom < 140 ? Visibility.Collapsed : Visibility.Visible;

        // Row spacing only between rows that are used (the filter row and the error bar carry their own top margins).
        OnlineToolbarGrid.RowSpacing = 0;
        OnlineSortHost.Margin = OnlineToolbarButtonsPanel.Margin = OnlineCharacterComboBox.Margin = new Thickness(0, twoRows ? 8 : 0, 0, 0);
        OnlineCategoryDropDownButton.Visibility = _onlineCategoryFolded ? Visibility.Visible : Visibility.Collapsed;
        // An empty first column would still add its spacing, so the search box starts there unless the drop-down does.
        Grid.SetRow(OnlineSearchTextBox, 0);
        Grid.SetColumn(OnlineSearchTextBox, _onlineCategoryFolded ? 1 : 0);
        Grid.SetColumnSpan(OnlineSearchTextBox, (twoRows ? 4 : 2) - (_onlineCategoryFolded ? 1 : 0));
        int row = twoRows ? 1 : 0;
        Grid.SetRow(OnlineCharacterComboBox, row);
        Grid.SetRow(OnlineSortHost, row);
        Grid.SetRow(OnlineToolbarButtonsPanel, row);
        Grid.SetColumn(OnlineToolbarButtonsPanel, 3);
        Grid.SetColumn(OnlineCharacterComboBox, 0);
        Grid.SetColumnSpan(OnlineCharacterComboBox, 2);
        if (!twoRows)
        {
            OnlineSortColumn.Width = new GridLength(176);
            Grid.SetColumn(OnlineSortHost, 2);
            Grid.SetColumnSpan(OnlineSortHost, 1);
        }
        else if (_onlineCharacterRailCollapsed)
        {
            // Character list and sort share the row: under the category drop-down the list takes that column and the
            // sort box the rest; without it they split the row evenly.
            OnlineSortColumn.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetColumnSpan(OnlineCharacterComboBox, _onlineCategoryFolded ? 1 : 2);
            Grid.SetColumn(OnlineSortHost, _onlineCategoryFolded ? 1 : 2);
            Grid.SetColumnSpan(OnlineSortHost, _onlineCategoryFolded ? 2 : 1);
        }
        else
        {
            // The sort box takes what the buttons leave; a fixed column here would add to the drop-down's width.
            OnlineSortColumn.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetColumn(OnlineSortHost, 0);
            Grid.SetColumnSpan(OnlineSortHost, 3);
        }
    }

    private void OnOnlineHeaderSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) UpdateOnlineHeaderLayout();
    }

    // The refresh label goes when the status would keep less than OnlineLayoutPolicy.MinHeaderStatusWidth;
    // the button keeps its icon, tooltip and automation name.
    private void UpdateOnlineHeaderLayout()
    {
        double headerWidth = OnlineHeaderGrid.ActualWidth;
        if (headerWidth <= 0) return;
        var label = new TextBlock { Text = RefreshOnlineButtonTextBlock.Text };
        label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double progress = OnlineDownloadProgressPanel.Visibility == Visibility.Visible ? OnlineDownloadProgressPanel.Width + 10 : 0;
        // Title, view switch, the refresh icon and padding, and the column spacing.
        double other = OnlineTitlePanel.DesiredSize.Width + OnlineLayoutTogglePanel.ActualWidth + 8 + 42 + 30 + progress;
        bool showLabel = OnlineLayoutPolicy.ShowRefreshLabel(headerWidth, other, label.DesiredSize.Width + 8);
        RefreshOnlineButtonTextBlock.Visibility = showLabel ? Visibility.Visible : Visibility.Collapsed;
        // A status cut to a letter or two says nothing; below the minimum it hides (the footer still shows the page).
        double statusRoom = headerWidth - other - (showLabel ? label.DesiredSize.Width + 8 : 0)
            - (OnlineCacheStatusBorder.Visibility == Visibility.Visible ? OnlineCacheStatusBorder.ActualWidth + 8 : 0);
        OnlineStatusBorder.Visibility = statusRoom >= OnlineLayoutPolicy.MinHeaderStatusWidth ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool _onlineDetailDrawerFullWidth;

    // Covering the whole results area, the drawer's close button reads as "back to results".
    private void UpdateOnlineDetailCloseButton()
    {
        string label = _onlineDetailDrawerFullWidth ? T("OnlineDetails.BackToResults") : T("Common.Close");
        ((FontIcon)CloseOnlineDetailButton.Content).Glyph = _onlineDetailDrawerFullWidth ? "\uE72B" : "\uE711";
        ToolTipService.SetToolTip(CloseOnlineDetailButton, label);
        AutomationProperties.SetName(CloseOnlineDetailButton, label);
    }

    // The drawer floats over the cards with the system shadow on the transparent layer under it.
    private void InitializeOnlineDetailShadow()
    {
        var shadow = new ThemeShadow();
        shadow.Receivers.Add(OnlineDetailShadowReceiver);
        OnlineDetailPaneBorder.Shadow = shadow;
        OnlineDetailPaneBorder.Translation = new System.Numerics.Vector3(0, 0, 32);
    }

    internal bool IsOnlineDetailOpen => OnlineDetailDrawer.Visibility == Visibility.Visible;

    // While the drawer is open the cards make room for it: only the results area narrows and
    // re-flows into fewer columns of the same tile size, so no card sits under the drawer.
    // The toolbar, rail and paging keep their full width. If not even one column would fit
    // beside the drawer (narrow windows), it overlays the cards instead.
    private double GetOnlineDrawerReservation()
    {
        if (OnlineDetailDrawer is null || OnlineResultsHost is null || !IsOnlineDetailOpen) return 0;
        double reserved = OnlineDetailDrawer.Width + 12;
        return OnlineResultsHost.ActualWidth - reserved >= OnlineLayoutPolicy.PreferredTileWidth ? reserved : 0;
    }

    private void ApplyOnlineDrawerReservation()
    {
        var margin = new Thickness(0, 0, GetOnlineDrawerReservation(), 0);
        OnlineVirtualizedGridView.Margin = margin;
        OnlineVirtualizedListView.Margin = margin;
        DispatcherQueue.TryEnqueue(UpdateOnlineWorkspaceWidthConstraint);
    }

    // Empty and not-ready states use the shared EmptyState (stage J6-b) instead of a hand-built card.
    private EmptyState CreateOnlineEmptyState(string glyph, string title, string hint, UIElement? action = null)
        => new() { Glyph = glyph, Title = title, Hint = hint, Actions = action, Margin = new Thickness(0, 24, 0, 0), VerticalAlignment = VerticalAlignment.Top };

    private void OnOnlineEmptyClearFiltersClicked(object sender, RoutedEventArgs e) => OnClearOnlineFiltersClicked(sender, e);

    // Placeholder cards shaped like the current view (rows or tiles), shown under the loading ring.
    private void ShowOnlineLoadingPlaceholders()
    {
        Brush fill = GetAppThemeBrush("AppInsetBackgroundBrush");
        Brush shade = GetAppThemeBrush("AppAccentSoftBrush");
        if (_services.Online.Page.CardLayoutMode == OnlineCardLayoutMode.Grid)
        {
            double width = OnlineResultsHost.ActualWidth > 0 ? OnlineResultsHost.ActualWidth - 12 : OnlineLayoutPolicy.PreferredTileWidth;
            OnlineGridTileLayout tiles = OnlineLayoutPolicy.GridTiles(width);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < tiles.Columns; i++)
            {
                var tile = new Border
                {
                    Width = tiles.ItemWidth - 2 * OnlineLayoutPolicy.TileMargin,
                    Height = tiles.ItemHeight - 2 * OnlineLayoutPolicy.TileMargin,
                    Margin = new Thickness(OnlineLayoutPolicy.TileMargin),
                    CornerRadius = new CornerRadius(8),
                    Background = fill
                };
                tile.Child = new Border { Height = tiles.ImageHeight, VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(8, 8, 0, 0), Background = shade };
                row.Children.Add(tile);
            }
            OnlineLoadingPlaceholderHost.Content = row;
            return;
        }

        var rows = new StackPanel { Spacing = 7, Margin = new Thickness(0, 0, 12, 0) };
        for (int i = 0; i < 4; i++)
        {
            var card = new Border { Height = 166, CornerRadius = new CornerRadius(8), Background = fill, Padding = new Thickness(16) };
            card.Child = new Border { Width = 264, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(8), Background = shade };
            rows.Children.Add(card);
        }
        OnlineLoadingPlaceholderHost.Content = rows;
    }

    private void ShowOnlineLoadError(string message)
    {
        OnlineErrorInfoBar.Title = T("OnlineFeed.OnlineLoadFailed");
        OnlineErrorInfoBar.Message = message;
        if (OnlineErrorInfoBar.ActionButton is not Button retry)
        {
            retry = new Button();
            retry.Click += OnRefreshOnlineModsClicked;
            OnlineErrorInfoBar.ActionButton = retry;
        }
        retry.Content = T("DownloadTasks.Retry");
        OnlineErrorInfoBar.Visibility = Visibility.Visible;
        OnlineErrorInfoBar.IsOpen = true;
    }

    private void HideOnlineLoadError()
    {
        OnlineErrorInfoBar.IsOpen = false;
        OnlineErrorInfoBar.Visibility = Visibility.Collapsed;
    }

    private void AnimateOnlineCardsEntrance()
    {
        if (!_animateOnlineCardsOnNextRefresh)
        {
            return;
        }

        _animateOnlineCardsOnNextRefresh = false;
        // A new page of results, another category or character: the cards come in instead of being swapped in.
        Motion.Enter(GetOnlineResultsElement(), _services.Appearance.ReduceAnimations(), rise: 14);
    }

    private void OnOnlineSortSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_restoringBrowseControls) return;
        if (OnlineSortComboBox.SelectedItem is ComboBoxItem { Tag: OnlineSortMode sortMode })
        {
            if (_services.Online.Page.SortMode == sortMode) return;
            ResetOnlineBrowsePosition();
            bool newRequest = OnlineBrowseOrder.ServerSort(_services.Online.Page.SortMode) != OnlineBrowseOrder.ServerSort(sortMode);
            _services.Online.Page.SortMode = sortMode;
            if (newRequest)
            {
                // Issue #129: a site-sorted list is another request, from its first page.
                _services.Online.Page.ResetPaging();
                _lastLoadedOnlineConfigKey = null;
                _ = LoadOnlineModsAsync(forceReload: false);
            }
            RefreshOnlinePaneV2();
            _host.SaveShellConfigDeferred();
        }
    }

    private void OnOnlineListLayoutClicked(object sender, RoutedEventArgs e)
    {
        SetOnlineCardLayout(OnlineCardLayoutMode.List);
    }

    private void OnOnlineGridLayoutClicked(object sender, RoutedEventArgs e)
    {
        SetOnlineCardLayout(OnlineCardLayoutMode.Grid);
    }

    private void SetOnlineCardLayout(OnlineCardLayoutMode layoutMode)
    {
        if (_services.Online.Page.CardLayoutMode == layoutMode)
        {
            return;
        }

        CaptureOnlineBrowseSession();
        _pendingBrowsePosition = _activeBrowseSessionKey is not null && _services.Online.Preferences.BrowseSessions.TryGetValue(_activeBrowseSessionKey, out var savedPosition) ? savedPosition : new();
        _services.Online.Page.CardLayoutMode = layoutMode;
        _animateOnlineCardsOnNextRefresh = true;
        _host.SaveShellConfigDeferred();
        RefreshOnlinePaneV2();
    }

    private FrameworkElement GetOnlineResultsElement()
    {
        return _services.Online.Page.CardLayoutMode == OnlineCardLayoutMode.Grid
            ? OnlineVirtualizedGridView
            : OnlineVirtualizedListView;
    }

    private void UpdateOnlineCardLayoutControls()
    {
        bool showGrid = _services.Online.Page.CardLayoutMode == OnlineCardLayoutMode.Grid;
        OnlineVirtualizedListView.Visibility = showGrid ? Visibility.Collapsed : Visibility.Visible;
        OnlineVirtualizedGridView.Visibility = showGrid ? Visibility.Visible : Visibility.Collapsed;
        ApplySecondaryNavButtonVisual(OnlineListLayoutButton, !showGrid);
        ApplySecondaryNavButtonVisual(OnlineGridLayoutButton, showGrid);

        ToolTipService.SetToolTip(OnlineListLayoutButton, T("OnlineCards.ListView"));
        ToolTipService.SetToolTip(OnlineGridLayoutButton, T("OnlineCards.GridView"));
        AutomationProperties.SetName(OnlineListLayoutButton, T("OnlineCards.SwitchToListView"));
        AutomationProperties.SetName(OnlineGridLayoutButton, T("OnlineCards.SwitchToGridView"));
    }

    private void OnOnlineListCardPresenterDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is ContentControl presenter)
        {
            presenter.Content = args.NewValue is OnlineModCard mod
                ? CreateOnlineModRow(mod)
                : null;
        }
    }

    private void OnOnlineGridCardPresenterDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is ContentControl presenter)
        {
            presenter.Content = args.NewValue is OnlineModCard mod
                ? CreateOnlineModTile(mod)
                : null;
        }
    }

    private void OnOnlineResultsHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        TraceOnlineUiState("Results size changed");
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) UpdateOnlineToolbarLayout();
        if (_services.Online.Page.CardLayoutMode == OnlineCardLayoutMode.Grid)
        {
            UpdateOnlineGridCardMetrics(GetOnlineGridAvailableWidth(e.NewSize.Width));
        }
    }

    // The window's SizeChanged runs before the page is measured again, so its rail width
    // used the old content width after maximizing. Re-run once the page has its new size;
    // this only changes the rail and drawer inside the host, never the host itself.
    // The page's size can change while it is hidden. When it is shown again the host's
    // SizeChanged can arrive before the grid has re-created its item panel, which left the
    // tiles sized for the old width; the panel's Loaded and the grid's own size catch up.
    private void OnOnlineGridPanelLoaded(object sender, RoutedEventArgs e)
        => UpdateOnlineGridCardMetrics(GetOnlineGridAvailableWidth(OnlineVirtualizedGridView.ActualWidth));

    private void OnOnlineGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5)
            UpdateOnlineGridCardMetrics(GetOnlineGridAvailableWidth(e.NewSize.Width));
    }

    private void OnOnlineDetailsHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5) UpdateOnlineResponsiveLayout(_host.Bounds.Width);
    }

    private void OnOnlineWorkspaceGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        TraceOnlineUiState("Workspace size changed");
        UpdateOnlineWorkspaceWidthConstraint();
    }

    internal void UpdateOnlineWorkspaceWidthConstraint()
    {
        if (OnlineResultsHost is null
            || OnlineWorkspaceGrid is null
            || OnlineVirtualizedGridView is null)
        {
            return;
        }

        // SplitView already measures its content after reserving the inline details pane.
        // Explicit widths created a feedback loop because the next calculation used the
        // centered position of the previously narrowed workspace.
        OnlineWorkspaceGrid.ClearValue(FrameworkElement.WidthProperty);
        OnlineResultsHost.ClearValue(FrameworkElement.WidthProperty);

        if (_services.Online.Page.CardLayoutMode == OnlineCardLayoutMode.Grid)
        {
            double availableWidth = OnlineVirtualizedGridView.ActualWidth > 0
                ? OnlineVirtualizedGridView.ActualWidth
                : OnlineResultsHost.ActualWidth;
            UpdateOnlineGridCardMetrics(GetOnlineGridAvailableWidth(availableWidth));
        }
    }

    private double GetOnlineGridAvailableWidth(double fallbackWidth)
    {
        double resultsWidth = OnlineResultsHost?.ActualWidth ?? 0;
        double availableWidth = resultsWidth > 0 ? resultsWidth : fallbackWidth;
        return Math.Max(0, availableWidth - GetOnlineDrawerReservation() - 14);
    }

    private void UpdateOnlineGridCardMetrics(double availableWidth)
    {
        if (availableWidth <= 0 || OnlineVirtualizedGridView.ItemsPanelRoot is not ItemsWrapGrid itemsPanel)
        {
            return;
        }

        OnlineGridTileLayout layout = OnlineLayoutPolicy.GridTiles(availableWidth);
        if (Math.Abs(itemsPanel.ItemWidth - layout.ItemWidth) > 0.5) itemsPanel.ItemWidth = layout.ItemWidth;
        if (Math.Abs(itemsPanel.ItemHeight - layout.ItemHeight) > 0.5) itemsPanel.ItemHeight = layout.ItemHeight;
    }

    // List rows and grid tiles are XAML controls bound to one view model; the window supplies
    // the actions, the cached preview, the author link and the live download state.
    // A rail that scrolls keeps room for its scroll bar, which widens over the cards when pointed at, so the favorite
    // stars stay clear of it; a rail that fits keeps the same space on both sides.
    internal void UpdateOnlineCharacterRailGutter()
    {
        if (_useHorizontalOnlineCharacterRail) return;
        double right = OnlineCharacterRailScrollViewer.ScrollableHeight > 0 ? 14 : 4;
        if (OnlineCharacterAvatarPanel.Margin.Right != right) OnlineCharacterAvatarPanel.Margin = new Thickness(0, 0, right, 0);
    }

    private UIElement CreateOnlineModRow(OnlineModCard mod) => AttachOnlineModView(new OnlineModRow(CreateOnlineTileModel(mod)));

    private UIElement CreateOnlineModTile(OnlineModCard mod) => AttachOnlineModView(new OnlineModTile(CreateOnlineTileModel(mod)));

    private OnlineModTileViewModel CreateOnlineTileModel(OnlineModCard mod)
    {
        var model = new OnlineModTileViewModel(mod,
            openPage: () => _host.RunUiActionAsync("_host.OpenExternalUrlAsync", () => _services.Dialogs.OpenExternalUrlAsync(mod.ProfileUrl, T("Common.OpenPageFailed"))),
            download: () => _host.RunUiActionAsync("_services.OnlineDownloads.DownloadAndExtractOnlineModAsync", () => _services.OnlineDownloads.DownloadAndExtractOnlineModAsync(mod)),
            toggleSaved: () => ToggleSavedOnlineMod(mod))
        {
            CharacterLabel = _services.OnlineDownloads.GetOnlineCharacterDisplayName(mod.CharacterName),
            PreviewPlaceholder = T("OnlineCards.NoPreview"),
            HeatLabel = T("OnlineCards.HEAT"),
            OpenPageToolTip = T("OnlineCards.OpenOriginalPage")
        };
        UpdateOnlineTileMetrics(model);
        return model;
    }

    private TView AttachOnlineModView<TView>(TView view) where TView : UserControl, IOnlineModView
    {
        OnlineModTileViewModel model = view.ViewModel;
        OnlineModCard mod = model.Mod;
        view.ContextFlyout = CreateOnlineCardMenu(mod);
        if (model.HasPreview)
        {
            if (_services.Images.TryGetMemoryCachedBitmap(mod.PreviewUrl, decodePixelWidth: 640) is { } cached)
            {
                view.Preview.Source = cached;
            }
            else
            {
                CancellationTokenSource? previewCancellation = null;
                void StartPreviewLoad()
                {
                    if (view.Preview.Source is not null || previewCancellation is not null)
                    {
                        return;
                    }

                    var cts = new CancellationTokenSource();
                    previewCancellation = cts;
                    _ = LoadOnlineTilePreviewAsync(view.Preview, mod.PreviewUrl!, cts, () =>
                    {
                        if (ReferenceEquals(previewCancellation, cts))
                        {
                            previewCancellation = null;
                        }
                    });
                }

                view.Loaded += (_, _) => StartPreviewLoad();
                view.Unloaded += (_, _) =>
                {
                    CancellationTokenSource? active = previewCancellation;
                    previewCancellation = null;
                    if (active is null)
                    {
                        return;
                    }

                    try { active.Cancel(); }
                    catch (ObjectDisposedException) { }
                };
                StartPreviewLoad();
            }
        }
        view.Author.Content = CreateOnlineAuthorLink(mod);
        view.PointerEntered += (_, _) => AnimateOnlineModCardHover(view.Card, true);
        view.PointerExited += (_, _) => AnimateOnlineModCardHover(view.Card, false);
        TrackOnlineCardMetrics(view, () =>
        {
            UpdateOnlineTileMetrics(model);
            ApplyOnlineLoader(model);
        });
        TrackOnlineTileState(view, $"{T("OnlineCards.Updated")} {mod.UpdatedAt:yyyy-MM-dd}");
        return view;
    }

    private async Task LoadOnlineTilePreviewAsync(
        Image preview,
        string url,
        CancellationTokenSource cancellation,
        Action onCompleted)
    {
        try
        {
            await _services.Images.LoadCachedAsync(preview, url, cancellation.Token);
        }
        finally
        {
            onCompleted();
            cancellation.Dispose();
        }
    }

    private void UpdateOnlineTileMetrics(OnlineModTileViewModel model)
    {
        OnlineModCard mod = model.Mod;
        model.HotnessText = mod.HotnessScore.ToString("F1", CultureInfo.CurrentCulture);
        model.HotnessToolTip = $"{T("OnlineCards.Hotness")}: {model.HotnessText}";
        model.LikesText = FormatCompactMetric(mod.Likes);
        model.ViewsText = FormatCompactMetric(mod.Views);
        model.DownloadsText = FormatCompactMetric(mod.Downloads);
        model.StatsToolTip = string.Join(" · ",
            $"{T("OnlineCards.Likes")}: {mod.Likes:N0}",
            $"{T("OnlineCards.Views")}: {mod.Views:N0}",
            $"{T("OnlineCards.Downloads")}: {mod.Downloads:N0}");
    }

    private async void OnOnlineResultItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OnlineModCard mod)
            await _host.RunUiActionAsync("ShowOnlineModDetailsAsync", () => ShowOnlineModDetailsAsync(mod));
    }

    private string FormatCompactMetric(int value) => OnlineBrowseOrder.CompactCount(value, IsChineseUi);

    private void AnimateOnlineModCardHover(Border card, bool isPointerOver)
    {
        card.Background = GetAppThemeBrush(isPointerOver ? "AppSecondarySelectedBrush" : "AppInsetBackgroundBrush");
        if (_services.Appearance.ReduceAnimations())
        {
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(card);
        visual.StopAnimation("Scale");
        visual.CenterPoint = new Vector3((float)(card.ActualWidth / 2d), (float)(card.ActualHeight / 2d), 0f);
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.Duration = TimeSpan.FromMilliseconds(isPointerOver ? 150 : 120);
        float value = isPointerOver ? 1.006f : 1f;
        scale.InsertKeyFrame(1f, new Vector3(value, value, 1f), easing);
        visual.StartAnimation("Scale", scale);
    }

    private Border CreateOnlineInstalledIndicator(string installedPath)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.Children.Add(new FontIcon
        {
            Glyph = "\uE73E",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        });
        content.Children.Add(new TextBlock
        {
            Text = T("Common.Installed"),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });

        var indicator = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = GetAppThemeBrush("AppAccentSoftBrush"),
            BorderBrush = GetAppThemeBrush("AppNavSelectedBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 4, 8, 4),
            Child = content
        };
        ToolTipService.SetToolTip(
            indicator,
            T("OnlineCards.InstalledAt", installedPath));
        return indicator;
    }
}
