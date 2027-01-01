using IntegratedModManager.Core.Online;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace ModFolderCopier.WinUI;

public sealed partial class MainWindow
{
    private void RegisterTrackedTextInputs(WorkspacePage page)
    {
        // The dashboard's path boxes are registered when that page is created (GetPage).
        AttachTrackedTextInput(page.FirstLevelSearchTextBox);
        AttachTrackedTextInput(page.ModLinkTextBox);
    }

    private void AttachTrackedTextInput(TextBox box)
    {
        box.GotFocus += OnTrackedTextBoxGotFocus;
        box.LostFocus += OnTrackedTextBoxLostFocus;
    }

    private void OnTrackedTextBoxGotFocus(object sender, RoutedEventArgs e)
    {
        _lastFocusedTextBox = sender as TextBox;
    }

    private void OnTrackedTextBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(_lastFocusedTextBox, sender))
        {
            _lastFocusedTextBox = null;
        }
    }

    // Set by a page switch whose refreshes have not run yet, so a quick second switch still refreshes the lists.
    private bool _pendingRepositoryRefresh;
    private int _shellStateVersion;

    private void ApplyShellState(bool refreshRepository)
    {
        // What the click must show at once: the page and the navigation's selection, in this frame. The refreshes
        // below used to run first and held the selection back by 50-100 ms on every switch (J8 follow-up).
        // The Convert page is there only for a game with both kinds of Mods, and with its plugin.
        if (_shell.CurrentSection == PrimarySection.Convert && !_services.Plugins.CanConvertIn(_services.Repositories.Selected))
            _shell.CurrentSection = EffService.IsEndfield(_services.Repositories.Selected) ? PrimarySection.Plugins : PrimarySection.Repository;
        bool entered = ShowPage(GetPage(_shell.CurrentSection));
        RefreshPrimaryNavigationVisuals();
        RefreshPageHint();
        if (_shell.CurrentSection == PrimarySection.Shortcuts) MarkShortcutsVisited();
        if (_shell.CurrentSection == PrimarySection.Shortcuts)
        {
            _shortcutsPage!.EnsureBuilt();
            _services.ShortcutPanel.Prepare();
            _ = _services.ShortcutPanel.RefreshSafelyAsync();
        }

        UpdateShellLayout();
        // The rest runs right after that frame; a newer switch replaces a refresh that has not run yet.
        _pendingRepositoryRefresh |= refreshRepository;
        // The page that is shown already comes in again only with another content.
        if (entered || _pendingRepositoryRefresh) AnimateSectionEntrance(GetActiveSectionElement());
        RootGrid.Focus(FocusState.Programmatic);

        int version = ++_shellStateVersion;
        RootGrid.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (version != _shellStateVersion || _services.IsClosing) return;
            RefreshShellStateAfterSwitch();
        });
    }

    private void RefreshShellStateAfterSwitch()
    {
        if (_shell.CurrentSection is PrimarySection.Dashboard or PrimarySection.Repository or PrimarySection.Online)
        {
            ApplySelectedRepositoryToInputs();
        }

        // Language changes and background operations update their own controls. A page switch
        // only refreshes the destination, so hidden pages don't rebuild lists or rescan files.
        switch (_shell.CurrentSection)
        {
            case PrimarySection.Dashboard:
                RefreshDashboard();
                RefreshRepositoryActionButtons();
                break;
            case PrimarySection.Repository:
                _workspaceView?.RefreshRepositoryHeader();
                RefreshConfigurationProfiles();
                if (_pendingRepositoryRefresh)
                {
                    _pendingRepositoryRefresh = false;
                    _ = RefreshListsAsync();
                }
                break;
            case PrimarySection.Online:
                _onlineView?.RefreshOnlinePaneV2();
                break;
            case PrimarySection.Updates:
                RefreshUpdatesPane();
                break;
            case PrimarySection.Settings:
                RefreshSettingsPane();
                break;
        }

        SaveShellConfig();
    }

    // A page joins the host the first time it is shown and then stays in the window; a switch only changes which page
    // is visible. Taking the page out of the window and putting it back (until 4.8.1) unloaded all of it and laid it out
    // again on every switch: each Online card reloaded and looked up its install state, which held the first frame for
    // 100-200 ms with real data and stalled the navigation's selection animation. Hidden (collapsed) pages take no
    // layout, input or Narrator time; the pages that did work on Loaded/Unloaded follow their visibility instead.
    // The page that is left fades out under the new one, which has its place and the input at once. False when the page
    // was shown already.
    private bool ShowPage(UserControl page)
    {
        HideLeavingPage();
        if (!PageContentHost.Children.Contains(page)) PageContentHost.Children.Add(page);
        else if (page.Visibility == Visibility.Visible) return false;
        foreach (UIElement child in PageContentHost.Children.ToArray())
        {
            if (ReferenceEquals(child, page)) child.Visibility = Visibility.Visible;
            else if (child.Visibility == Visibility.Visible) LeavePage(child);
        }
        return true;
    }

    private UIElement? _leavingPage;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _leavingPageTimer;

    private void LeavePage(UIElement page)
    {
        if (ShouldReduceAnimations)
        {
            page.Visibility = Visibility.Collapsed;
            return;
        }
        _leavingPage = page;
        page.IsHitTestVisible = false;
        Motion.Leave(page);
        if (_leavingPageTimer is null)
        {
            _leavingPageTimer = DispatcherQueue.CreateTimer();
            _leavingPageTimer.IsRepeating = false;
            _leavingPageTimer.Interval = TimeSpan.FromMilliseconds(Motion.LeaveMs);
            _leavingPageTimer.Tick += (_, _) => HideLeavingPage();
        }
        _leavingPageTimer.Start();
    }

    // Also before the next switch: only one page at a time is on its way out.
    private void HideLeavingPage()
    {
        _leavingPageTimer?.Stop();
        if (_leavingPage is not { } page) return;
        _leavingPage = null;
        page.Visibility = Visibility.Collapsed;
        page.IsHitTestVisible = true;
        Motion.Restore(page);
    }

    // Each page container stays alive in its wrapper, so switching keeps scroll positions,
    // selections and loading work, as when the hidden pages were only collapsed.
    private readonly Dictionary<PrimarySection, UserControl> _pages = [];

    private void InitializePageHost()
    {
        // Settings (J2), the dashboard (J4), Updates (J3), Shortcuts (J5) and, since stage J finish steps 5b and 7b, the
        // Online page (J6) and the Mod workspace (J7) are created the first time they are shown (stage J finish, step 1) and kept from then on. They talk to the window only through AppServices and their
        // view models and draw from the current state when they are made, so a language, theme or data change before
        // then needs no catching up.
    }

    // The page for a section: made on first use, then kept, so switching keeps scroll positions and selections.
    private UserControl GetPage(PrimarySection section)
    {
        if (_pages.TryGetValue(section, out UserControl? page)) return page;
        page = section switch
        {
            PrimarySection.Dashboard => CreateDashboardPage(),
            PrimarySection.Updates => new UpdatesPage(_services),
            PrimarySection.Shortcuts => _shortcutsPage = new ShortcutsPage(_services),
            PrimarySection.Settings => new SettingsPage(_services),
            PrimarySection.Plugins => new PluginsPage(_services),
            PrimarySection.Convert => new ConvertPage(_services) { OpenPlugins = () => NavigateToPrimarySection(PrimarySection.Plugins), SaveSettings = () => SaveShellConfig() },
            PrimarySection.Online => CreateOnlinePage(),
            PrimarySection.Repository => CreateWorkspacePage(),
            _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
        };
        _pages[section] = page;
        return page;
    }

    // The Online page reaches the window only through IOnlineHost and AppServices; downloads run without it.
    private OnlinePage CreateOnlinePage()
    {
        var page = new OnlinePage(_services, this);
        _onlineView = page;
        page.InitializeAfterCreation();
        return page;
    }

    // The Mod workspace reaches the window only through IWorkspaceHost and AppServices. The scan, the status line and the
    // path actions run without it (WorkspaceService); made later, it draws the lists already scanned.
    private WorkspacePage CreateWorkspacePage()
    {
        var page = new WorkspacePage(_services, this);
        _workspaceView = page;
        AttachWorkspacePageEvents();
        page.FirstLevelListView.ItemsSource = _services.Workspace.Characters.Visible;
        page.SecondLevelListView.ItemsSource = _services.Workspace.SecondLevelItems;
        RegisterTrackedTextInputs(page);
        page.BuildShortcutRows();
        page.LoadDefaultShortcutTemplate();
        page.LoadLinkForCurrentMod(null);
        try
        {
            page.InitializeRefinedWorkspace();
            page.InitializeRepositoryWorkspaceV4();
        }
        catch (Exception ex)
        {
            TraceStartupStage("Refined workspace initialization failed: " + ex);
            throw;
        }
        ApplyWorkspaceDensity(_services.Appearance.IsCompact);
        // The status line keeps what the scan or an action wrote before the page existed.
        string status = _services.Workspace.Status;
        page.ApplyLanguage();
        page.ShowLoadedLists();
        if (status.Length > 0) _services.Workspace.Status = status;
        page.UpdateRefinedWorkspaceLayout();
        return page;
    }

    // An action that shows something in the Mod workspace makes the page if it does not exist yet.
    private WorkspacePage EnsureWorkspacePage() => _workspaceView ?? (WorkspacePage)GetPage(PrimarySection.Repository);

    // The character list follows the repository whether or not the Online page exists (the page redraws its strip).
    private void EnsureOnlineCharacterOptions(WorkspaceRepository? repository)
    {
        if (_onlineView is null) _services.OnlineCharacters.Ensure(repository);
        else _onlineView.EnsureOnlineCharacterOptionsForRepository(repository);
    }

    private DashboardPage CreateDashboardPage()
    {
        var page = new DashboardPage(_services);
        // The dashboard's path boxes take part in the window's text-box tracking (stage J4).
        foreach (TextBox box in page.PathTextBoxes) AttachTrackedTextInput(box);
        return page;
    }

    private UIElement GetActiveSectionElement() => GetPage(_shell.CurrentSection);

    private void AnimateSectionEntrance(UIElement element)
    {
        if (element.Visibility != Visibility.Visible) return;
        // The page comes up a little while it fades in over the one that is left, so there is no empty moment between
        // them (an empty, faint start read as lag in J8).
        Motion.Enter(element, ShouldReduceAnimations, rise: 14, fadeMs: 200, moveMs: 360);
    }

    private void RefreshRepositoryActionButtons()
    {
        // Deleting lives in each repository card's menu, which disables it for the last repository.
        Dashboard.CanEditRepository = GetSelectedRepository() is not null && _services.Repositories.SelectedId is not null;
    }

    private void OnWindowSizeChanged(object sender, Microsoft.UI.Xaml.WindowSizeChangedEventArgs args)
    {
        UpdateShellLayout();
    }

    private void UpdateShellLayout()
    {
        double width = Bounds.Width;
        ShellLayoutMode nextMode = width switch
        {
            < 1120 => ShellLayoutMode.Minimal,
            < 1440 => ShellLayoutMode.Compact,
            _ => ShellLayoutMode.Expanded
        };

        if (ShellNavigationView is null || PagesHostGrid is null)
        {
            return;
        }

        if (_shell.CurrentSection == PrimarySection.Online)
            _onlineView?.UpdateOnlineResponsiveLayout(width);
        ApplyTitleBarSearchVisibility();
        // The Settings and Updates pages lay themselves out when their own size changes.
        if (_shell.CurrentSection == PrimarySection.Repository)
            _workspaceView?.UpdateRefinedWorkspaceLayout();

        // The navigation view opens its labelled pane from 1440 px (ExpandedModeThresholdWidth) unless
        // the user collapsed it; below that it shows icons.
        bool expanded = nextMode == ShellLayoutMode.Expanded && !_shell.NavigationCollapsed;
        if (_shellLayoutMode == nextMode && _primaryNavExpanded == expanded)
        {
            return;
        }

        _shellLayoutMode = nextMode;
        _primaryNavExpanded = expanded;
        ApplyPageMargins();
        ApplyPrimaryNavigationContent();
    }

    // Page margins from the Windows layout guidance: wider on wide windows, tighter in compact density.
    private void ApplyPageMargins()
    {
        bool wide = _shellLayoutMode == ShellLayoutMode.Expanded;
        bool compact = _shell.InterfaceDensity == InterfaceDensity.Compact;
        double side = wide ? (compact ? 24 : 36) : (compact ? 16 : 24);
        double top = wide ? (compact ? 16 : 24) : (compact ? 8 : 16);
        PagesHostGrid.Margin = new Thickness(side, top, side, top);
    }

    private void ApplyPrimaryNavigationContent()
    {
        _workspaceView?.UpdateRefinedWorkspaceLanguage();
        SetNavigationItem(DashboardNavButton, T("Shell.Dashboard"), T("Shell.Dashboard"));
        ApplyHelpLanguage();
        SetNavigationItem(RepositoryNavButton, T("Shell.Repositories"), T("Shell.Repositories"));
        SetNavigationItem(OnlineNavButton, T("Shell.Online"), T("Shell.OnlineMods"));
        SetNavigationItem(UpdatesNavButton, T("Shell.Updates"), T("Shell.Updates"));
        SetNavigationItem(ShortcutsNavButton, T("Common.Shortcuts"), T("Common.ModShortcuts"));
        SetNavigationItem(ConvertNavButton, T("Shell.Convert"), T("Shell.Convert"));
        SetNavigationItem(PluginsNavButton, T("Shell.Plugins"), T("Shell.Plugins"));
        SetNavigationItem(SettingsNavButton, T("Shell.Settings"), T("Shell.Settings"));
        RefreshUpdatesNavBadge();
        NavTasksLabelTextBlock.Text = T("Shell.Downloads");
        string searchName = T("CommandPalette.Placeholder") + " (Ctrl+K)";
        TitleBarSearchBox.PlaceholderText = searchName;
        AutomationProperties.SetName(TitleBarSearchBox, searchName);
        AutomationProperties.SetName(TitleBarSearchButton, searchName);
        ToolTipService.SetToolTip(TitleBarSearchButton, searchName);
        RefreshNavTasks();
    }

    // The label shows in the open pane; the name (sometimes longer) is the tooltip and what Narrator reads.
    private static void SetNavigationItem(NavigationViewItem item, string label, string name)
    {
        item.Content = label;
        ToolTipService.SetToolTip(item, name);
        AutomationProperties.SetName(item, name);
    }

    // Updates carries a badge with the number of Mods that have a new version.
    private void RefreshUpdatesNavBadge()
    {
        if (UpdatesNavInfoBadge is null) return;
        int count = UpdatesView.AvailableUpdateCount;
        UpdatesNavInfoBadge.Value = count;
        UpdatesNavInfoBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Another repository or plugin: the Convert page may come or go, and whoever is on it goes elsewhere.
    private void OnConversionMayHaveChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_services.IsClosing) return;
        if (_shell.CurrentSection == PrimarySection.Convert && !_services.Plugins.CanConvertIn(_services.Repositories.Selected)) ApplyShellState(refreshRepository: false);
        else RefreshPrimaryNavigationVisuals();
    });

    // The navigation view shows the current page as its selected item.
    private void RefreshPrimaryNavigationVisuals()
    {
        NavigationViewItem item = _shell.CurrentSection switch
        {
            PrimarySection.Repository => RepositoryNavButton,
            PrimarySection.Online => OnlineNavButton,
            PrimarySection.Updates => UpdatesNavButton,
            PrimarySection.Shortcuts => ShortcutsNavButton,
            PrimarySection.Plugins => PluginsNavButton,
            PrimarySection.Convert => ConvertNavButton,
            PrimarySection.Settings => SettingsNavButton,
            _ => DashboardNavButton
        };
        ConvertNavButton.Visibility = _services.Plugins.CanConvertIn(_services.Repositories.Selected) ? Visibility.Visible : Visibility.Collapsed;
        if (!ReferenceEquals(ShellNavigationView.SelectedItem, item)) ShellNavigationView.SelectedItem = item;
    }

    private void OnShellNavigationItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is not NavigationViewItem { Tag: string tag } item) return;
        var routed = new RoutedEventArgs();
        switch (tag)
        {
            case "Dashboard": OnDashboardNavClicked(item, routed); break;
            case "Repository": OnRepositoryNavClicked(item, routed); break;
            case "Online": OnOnlineNavClicked(item, routed); break;
            case "Updates": OnUpdatesNavClicked(item, routed); break;
            case "Shortcuts": OnShortcutsNavClicked(item, routed); break;
            case "Plugins": NavigateToPrimarySection(PrimarySection.Plugins); break;
            case "Convert": NavigateToPrimarySection(PrimarySection.Convert); break;
            case "Settings": OnSettingsNavClicked(item, routed); break;
            // Later: after this event the navigation takes the focus back to the item, which would close the list at once.
            case "Downloads": DispatcherQueue.TryEnqueue(() => FlyoutBase.ShowAttachedFlyout(item)); break;
        }
    }

    private NavigationIndicator? _navigationIndicator;

    // Only the menu button is the user's choice, and it is remembered in the wide layout. The control also opens the pane
    // by itself when the window gets wide; that used to be saved as the choice and is put back instead.
    private void OnShellNavigationLoaded(object sender, RoutedEventArgs e)
    {
        ShellNavigationView.Loaded -= OnShellNavigationLoaded;
        _navigationIndicator = new NavigationIndicator(ShellNavigationView, () => ShouldReduceAnimations);
        if (FindNamed<Button>(ShellNavigationView, "TogglePaneButton") is { } toggle) toggle.Click += OnShellNavigationToggleClicked;
        ApplyNavigationChoice();
    }

    private void OnShellNavigationToggleClicked(object sender, RoutedEventArgs e)
    {
        if (ShellNavigationView.DisplayMode != NavigationViewDisplayMode.Expanded) return;
        _shell.NavigationCollapsed = !_shell.NavigationCollapsed;
        ApplyNavigationChoice();
        UpdateShellLayout();
        SaveShellConfig();
    }

    private void OnShellNavigationDisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args) => ApplyNavigationChoice();

    private void OnShellNavigationPaneToggled(NavigationView sender, object args) => ApplyNavigationChoice();

    // Later: the control may still be opening or closing the pane, and a click on the menu button is told about after it.
    private void ApplyNavigationChoice() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_services.IsClosing || ShellNavigationView.DisplayMode != NavigationViewDisplayMode.Expanded) return;
        if (ShellNavigationView.IsPaneOpen == _shell.NavigationCollapsed) ShellNavigationView.IsPaneOpen = !_shell.NavigationCollapsed;
    });

    internal static T? FindNamed<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T found && found.Name == name) return found;
            if (FindNamed<T>(child, name) is { } inner) return inner;
        }
        return null;
    }

    // The title bar search box is the entry to the Ctrl+K palette, which has the search itself.
    private void OnTitleBarSearchGotFocus(object sender, RoutedEventArgs e) => OpenCommandPalette();

    private Brush GetAppThemeBrush(string resourceKey)
    {
        // The App*Brush tokens of Themes/Tokens.xaml, in the theme the window shows.
        return ThemeTokens.Get(resourceKey, _services.Appearance.ThemeKey);
    }

    private void OnRepositoryNavClicked(object sender, RoutedEventArgs e)
    {
        SaveSelectedRepositoryFromInputs();
        _shell.CurrentSection = PrimarySection.Repository;
        ApplyShellState(refreshRepository: true);
    }

    private void OnOnlineNavClicked(object sender, RoutedEventArgs e)
    {
        SaveSelectedRepositoryFromInputs();
        if (_services.Repositories.SelectedId is null && _services.Repositories.Items.Count > 0)
        {
            _services.Repositories.SelectedId = _services.Repositories.Items[0].Id;
        }

        _shell.CurrentSection = PrimarySection.Online;
        WorkspaceRepository? repository = GetSelectedRepository();
        if (repository is not null)
        {
            _ = _services.CharacterCatalog.EnsureAsync(repository, forceReload: false);
        }

        ApplyShellState(refreshRepository: false);
    }

    private void OnUpdatesNavClicked(object sender, RoutedEventArgs e)
    {
        SaveSelectedRepositoryFromInputs();
        _shell.CurrentSection = PrimarySection.Updates;
        ApplyShellState(refreshRepository: false);
    }

    private void OnSettingsNavClicked(object sender, RoutedEventArgs e)
    {
        SaveSelectedRepositoryFromInputs();
        _shell.CurrentSection = PrimarySection.Settings;
        ApplyShellState(refreshRepository: false);
    }

    private async void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            TraceStartupStage("RootGrid loaded");
            RootGrid.Loaded -= OnRootGridLoaded;
            InitializeAccessibilityFeatures();
            TraceStartupStage("Accessibility initialized");
            ApplyTheme(_services.Appearance.IsDark);
            ApplyTitleBarSearchVisibility();
            RestoreWindowPlacement();
            if (_onlineView is { } onlinePage)
            {
                onlinePage.UpdateOnlineWorkspaceWidthConstraint();
                DispatcherQueue.TryEnqueue(onlinePage.UpdateOnlineWorkspaceWidthConstraint);
            }
            _ = Task.Run(_services.Images.TrimCache);
            _services.AppUpdates.DetectLocalUpdatePackage();
            await _services.Install.RefreshBackupListAsync();

            if (_services.Downloads.RestoredInterrupted > 0)
                ShowAppNotification(T("Shell.InterruptedTasksRestored", _services.Downloads.RestoredInterrupted));
            await _services.Workspace.NotifyInterruptedImportsAsync();
            await ChooseFirstInstallGameAsync();
            // The "First steps" card is part of the dashboard, so it needs no wait for the startup dialogs.
            RefreshGettingStarted();
            _ = RunUiActionAsync("Show what's new", ShowWhatsNewOnceAsync);
            _ = RunUiActionAsync("Automatic shuffle", async () =>
            {
                if (await _services.ShortcutPanel.OnManagerStartedAsync() is { } told) ShowAppNotification(told, InfoBarSeverity.Informational);
            });

            if (_services.AppUpdates.HasUnpromptedLocalPackage)
            {
                await _services.AppUpdates.PromptAndStartLocalUpdateAsync();
            }
            else
            {
                await _services.AppUpdates.CheckForUpdatesIfDueAsync();
            }
        }
        catch (Exception ex)
        {
            ReportUiActionFailure("OnRootGridLoaded", ex);
        }
    }

    // Mods that are being changed in the loader folder are finished first: ended in the middle, a copy would stay half made
    // and "undo" would know nothing of it. While a question is open nothing is written, so that does not hold the window.
    private bool _closingWhenDone;

    private async void OnWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        bool Writes() => _services.DeploymentGate.AnyHeld && !_services.Dialogs.IsDialogOpen;
        if (!Writes()) return;
        args.Cancel = true;
        if (_closingWhenDone) return;
        _closingWhenDone = true;
        try
        {
            ShowAppNotification(T("Shell.ClosesWhenModsAreDone"), InfoBarSeverity.Informational);
            // Something that never ends must not keep the window for good.
            for (long until = Environment.TickCount64 + 60_000; Writes() && Environment.TickCount64 < until;) await Task.Delay(100);
            Close();
        }
        catch (Exception ex) { ReportUiActionFailure("Close when the Mods are done", ex); }
        finally { _closingWhenDone = false; }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _services.ShortcutPanel.Shutdown();
        _onlineView?.BeginClosing();
        UiCrashDiagnostics.RecordAction("Window closed", width: RootGrid.ActualWidth, height: RootGrid.ActualHeight, closed: true);
        _services.IsClosing = true;
        _services.Downloads.Persist();
        _workspaceView?._bundleOperationCancellation?.Cancel();
        _workspaceView?._existingModImportCancellation?.Cancel();
        _services.IsClosing = true;
        _onlineView?.FinishClosing();
        _services.OnlineDownloads.DownloadActions.CancelPreparation();
        _services.AiTools.Shutdown();
        _services.Plugins.Shutdown();
        foreach (DownloadTaskItem task in _services.Downloads.Tasks.Where(task => DownloadProgressPolicy.IsActive(task.State)))
            if (task.Session?.CanCancel != false) task.Cancellation.Cancel();
        _services.Workspace.CancelScan();
        RootGrid.ActualThemeChanged -= OnRootActualThemeChanged;
        SaveWindowPlacement();
        SaveShellConfig();
        _services.Tray.Dispose();
        // The app ends with its last window, not with this one: a hidden one that was left over kept the process running, and
        // starting the manager again only led to that process, which has nothing left to show.
        // Ending the thread's event loop does it; Application.Exit leaves the process running while such a window is there.
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().EnqueueEventLoopExit();
    }

    private async void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        try
        {
            if (_services.Combinations.IsApplying || _services.Slots.IsRestoring) return;
            bool controlDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
            bool altDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);

            if (e.Key == VirtualKey.Tab
                || WorkspacePage.IsModifierDown(VirtualKey.LeftWindows) || WorkspacePage.IsModifierDown(VirtualKey.RightWindows)
                || (altDown && e.Key is VirtualKey.Escape or VirtualKey.F4)) return;

            // Ctrl+K is a keyboard accelerator (InitializeCommandPaletteShortcut); while the
            // palette is open its search box owns the keys.
            if (IsCommandPaletteOpen) return;

            if (controlDown && e.Key == VirtualKey.F)
            {
                (_shell.CurrentSection == PrimarySection.Online && _onlineView is not null ? _onlineView.OnlineSearchTextBox : _workspaceView?.FirstLevelSearchTextBox)?.Focus(FocusState.Keyboard);
                e.Handled = true;
                return;
            }

            if (controlDown && e.Key == VirtualKey.U)
            {
                NavigateToPrimarySection(PrimarySection.Updates);
                e.Handled = true;
                return;
            }

            if (altDown && e.Key is >= VirtualKey.Number1 and <= VirtualKey.Number5)
            {
                NavigateToPrimarySection((PrimarySection)((int)e.Key - (int)VirtualKey.Number1));
                e.Handled = true;
                return;
            }

            if (e.Key == VirtualKey.Escape && _onlineView?.OnlineDetailDrawer.Visibility == Visibility.Visible)
            {
                await _onlineView!.CloseOnlineDetailPaneAsync();
                e.Handled = true;
                return;
            }

            if (FocusManager.GetFocusedElement(this.Content.XamlRoot) is TextBox)
            {
                return;
            }

            if (e.Key == VirtualKey.F5)
            {
                if (_shell.CurrentSection == PrimarySection.Online)
                {
                    if (_onlineView is not null) await _onlineView.LoadOnlineModsAsync(forceReload: true);
                }
                else
                {
                    await RefreshListsAsync();
                }
                e.Handled = true;
                return;
            }

            // Only on the repository page, with the Mod list focused and nothing running: from another page, or while
            // the list is being refilled, Enter would deploy or remove a Mod the user cannot see (PR #200 re-check).
            // A held key repeats: only the first press counts (external review P2-10).
            if (e.Key == VirtualKey.Enter && !e.KeyStatus.WasKeyDown)
            {
                if (_shell.CurrentSection == PrimarySection.Repository && _workspaceView is { IsWorkspaceBusy: false } view
                    && view.ModListHasFocus() && view.GetSelectedSecondLevelItem() is { } item)
                {
                    await view.ToggleDirectoryCopyAsync(item);
                    e.Handled = true;
                    return;
                }
            }

            // Mod shortcut rows describe controls used inside the game, not manager
            // navigation/deployment commands. Never run them on Alt+Tab or other keys.
        }
        catch (Exception ex)
        {
            ReportUiActionFailure("OnRootKeyDown", ex);
        }
    }

    private void OnRootGridPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (ShouldPreservePointerFocus(e.OriginalSource as DependencyObject))
        {
            return;
        }

        ClearFocusedTextInput();
        (GetCurrentShellFocusTarget() ?? RootGrid).Focus(FocusState.Programmatic);
    }

    private static bool ShouldPreservePointerFocus(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is TextBox or Button or ComboBox or ListView or ListViewItem)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void ClearFocusedTextInput()
    {
        if (_lastFocusedTextBox is null)
        {
            return;
        }

        try
        {
            _lastFocusedTextBox.Select(0, 0);
        }
        catch (Exception)
        {
            // The text box may already be unloaded; clearing its selection is cosmetic.
        }
    }

    private UIElement? GetCurrentShellFocusTarget()
    {
        return _shell.CurrentSection switch
        {
            PrimarySection.Dashboard => DashboardNavButton,
            PrimarySection.Repository => RepositoryNavButton,
            PrimarySection.Updates => UpdatesNavButton,
            PrimarySection.Shortcuts => ShortcutsNavButton,
            PrimarySection.Plugins => PluginsNavButton,
            PrimarySection.Convert => ConvertNavButton,
            PrimarySection.Settings => SettingsNavButton,
            _ => OnlineNavButton
        };
    }

    private void ApplyTheme(bool dark)
    {
        _services.Appearance.IsDark = dark;
        RootGrid.RequestedTheme = _systemHighContrast
            ? ElementTheme.Default
            : dark ? ElementTheme.Dark : ElementTheme.Light;
        ApplyWindowChrome(dark);
        // The pages recolour what they drew in code (MainWindow.AppearanceEvents.cs).
        _services.Appearance.NotifyThemeChanged();
        ApplyLanguage();
    }

    // The app header row doubles as the title bar, so the window has one top row instead of two.
    private void InitializeAppTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        try
        {
            if (Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
            {
                AppWindow.TitleBar.PreferredHeightOption = Microsoft.UI.Windowing.TitleBarHeightOption.Tall;
            }
        }
        catch (Exception ex)
        {
            TraceStartupStage("Title bar height could not be applied: " + ex.Message);
        }
        // The TitleBar control keeps its search box clickable and the rest of the bar draggable.
    }

    private void ApplyWindowChrome(bool dark)
    {
        try
        {
            if (!Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
            {
                return;
            }

            var titleBar = AppWindow.TitleBar;
            var foreground = dark ? Colors.White : Colors.Black;
            var inactiveForeground = dark
                ? ColorHelper.FromArgb(160, 255, 255, 255)
                : ColorHelper.FromArgb(150, 0, 0, 0);
            var hoverBackground = dark
                ? ColorHelper.FromArgb(28, 255, 255, 255)
                : ColorHelper.FromArgb(20, 0, 0, 0);

            // Content extends under the caption buttons; keep them transparent over the app background.
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonHoverBackgroundColor = hoverBackground;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedBackgroundColor = hoverBackground;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = inactiveForeground;
        }
        catch
        {
            // Older Windows builds can reject title-bar color customization.
        }
    }

    private void ApplyWindowIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
        }
        catch (Exception ex)
        {
            TraceStartupStage("Window icon could not be applied: " + ex.Message);
        }
    }
}
