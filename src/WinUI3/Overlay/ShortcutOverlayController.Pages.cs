using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

// OV-03: the Mod, the window and sending stay at the top; below them one page at a time, so finding a preset in game
// does not mean scrolling past every key. Each page scrolls on its own and keeps its place while another is shown.
// Switching pages never touches the chosen window, sending, the compact view or click-through, and never takes the
// keyboard from the game.
internal sealed partial class ShortcutOverlayController
{
    private SelectorBar? _pageBar;
    private readonly Dictionary<OverlayPage, ScrollViewer> _pages = [];
    private readonly Dictionary<OverlayPage, double> _pageOffsets = [];
    private StackPanel? _modsPanel;
    private string _modsSignature = string.Empty;

    /// <summary>The page the overlay shows, saved with the settings: opened again, it is where the user left it.</summary>
    public OverlayPage Page { get => _shortcuts.OverlayPage; private set => _shortcuts.OverlayPage = value; }

    private FrameworkElement BuildPageBar()
    {
        var bar = new SelectorBar { AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(bar, "OverlayPageBar");
        foreach ((OverlayPage page, string text, string id) in new[]
        {
            (OverlayPage.Mods, T("Overlay.PageMods"), "OverlayModsTab"),
            (OverlayPage.Presets, T("Overlay.PagePresets"), "OverlayPresetsTab"),
            (OverlayPage.Keys, T("Overlay.PageKeys"), "OverlayKeysTab"),
            (OverlayPage.Performance, T("Overlay.PagePerformance"), "OverlayPerformanceTab")
        })
        {
            var item = new SelectorBarItem { Text = text, Tag = page, AllowFocusOnInteraction = false, Foreground = TextBrush };
            AutomationProperties.SetAutomationId(item, id);
            if (Look.Style is OverlayStyle.Industrial or OverlayStyle.Heavy) FillWhenChosen(item);
            if (Look.Style is OverlayStyle.Heavy) (item.Margin, item.FontFamily, item.Background) = (new Thickness(0, 0, 2, 0), OverlayConsole.Lettering, Look.BlockBrush);
            if (page == OverlayPage.Performance)
            {
                _performanceTab = item;
                item.Visibility = _actions.UsesEff ? Visibility.Visible : Visibility.Collapsed;
            }
            bar.Items.Add(item);
        }
        bar.SelectionChanged += (_, _) =>
        {
            if (_syncing || bar.SelectedItem?.Tag is not OverlayPage page || page == Page) return;
            // Going elsewhere ends the tour, which would point at what is gone.
            EndGuide();
            ShowPage(page);
            ExplainPage(page);
        };
        _pageBar = bar;
        if (Look.Style is not OverlayStyle.Heavy) return bar;
        // A line of the accent that the tabs stand on; the bar itself draws no border.
        bar.Padding = new Thickness(0);
        return new Border { Child = bar, BorderBrush = Look.AccentBrush, BorderThickness = new Thickness(0, 0, 0, 1.5) };
    }

    // The industrial look's chosen tab is a filled block, and the heavy one's too. WinUI takes the fill away while the pointer is on it.
    private void FillWhenChosen(SelectorBarItem item)
    {
        item.Padding = new Thickness(12, 6, 12, 4);
        void Hold() => _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (ReferenceEquals(_pageBar?.SelectedItem, item)) VisualStateManager.GoToState(item, "SelectedNormal", false);
        });
        item.AddHandler(UIElement.PointerEnteredEvent, new PointerEventHandler((_, _) => Hold()), true);
        item.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Hold()), true);
        item.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Hold()), true);
        item.RegisterPropertyChangedCallback(ItemContainer.IsSelectedProperty, (_, _) => Hold());
    }

    // A page's scrolling area; only the shown page is visible.
    private ScrollViewer AddPage(Grid host, OverlayPage page, FrameworkElement content, string automationId)
    {
        var scroll = new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // The scroll bar runs in the panel's own margin, right of the content instead of over its last buttons.
            Margin = new Thickness(0, 0, -PanelMargin, 0), Padding = new Thickness(0, 0, PanelMargin, 0),
            Visibility = page == Page ? Visibility.Visible : Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(scroll, automationId);
        content.SizeChanged += (_, _) => QueueFit();
        _pages[page] = scroll;
        host.Children.Add(scroll);
        return scroll;
    }

    /// <summary>Shows a page and puts the others away, each keeping where it was scrolled to.</summary>
    public void ShowPage(OverlayPage page)
    {
        if (_pages.TryGetValue(Page, out ScrollViewer? leaving)) _pageOffsets[Page] = leaving.VerticalOffset;
        Page = page;
        foreach ((OverlayPage key, ScrollViewer scroll) in _pages)
            scroll.Visibility = key == page ? Visibility.Visible : Visibility.Collapsed;
        SelectPageItem();
        if (page != OverlayPage.Mods) EndGallerySearch();
        if (page == OverlayPage.Performance) StartPerformance();
        MarkPlace();
        // A page that was collapsed has no extent until the next layout; scroll it back after that.
        if (_pages.TryGetValue(page, out ScrollViewer? shown) && _pageOffsets.TryGetValue(page, out double offset) && offset > 0)
            _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => shown.ChangeView(null, offset, null, true));
        QueueFit();
    }

    private void SelectPageItem()
    {
        if (_pageBar is null) return;
        SelectorBarItem? item = _pageBar.Items.FirstOrDefault(candidate => candidate.Tag is OverlayPage page && page == Page);
        if (ReferenceEquals(_pageBar.SelectedItem, item)) return;
        bool syncing = _syncing;
        _syncing = true;
        try { _pageBar.SelectedItem = item; }
        finally { _syncing = syncing; }
    }

    // What the shown page holds: the window is as tall as the controls, this and the footer (QueueFit).
    private FrameworkElement? ShownPageContent => _pages.TryGetValue(Page, out ScrollViewer? scroll) ? scroll.Content as FrameworkElement : null;

    // ---- The Mods page (OV-04): the Mods of one character as a gallery, or every Mod whose name matches a search. A Mod
    // chosen here is only browsed: the overlay shows its keys and slots, like choosing it on the Shortcuts page, and
    // nothing is deployed. Each row says whether the Mod is enabled in the game, so browsing and enabled stay apart.

    private const int ModPictureWidth = 72, ModPictureHeight = 44;
    private ComboBox? _galleryCharacterBox;
    private TextBox? _gallerySearchBox;
    private TextBlock? _galleryDetails;
    private Button? _galleryOpenFolder;
    // OV-14 and OV-15: enabling or disabling the browsed Mod, the check shown first, and the result.
    private Button? _galleryToggle;
    // OV-18: restoring the shown character's original look; its check and result use the same panel.
    private Button? _galleryRestore;
    // OV-17: previous and next Mod of the list shown, and where the browsed one is in it.
    private Button? _galleryPrevious;
    private Button? _galleryNext;
    // OV-19: undoing the last change; its check and result use the same panel.
    private Button? _galleryUndo;
    private const string UndoKey = "undo-last";
    // OV-24: why there is nothing to pick at random; it belongs to no Mod.
    private const string ShuffleKey = "shuffle";
    private SplitButton? _galleryShuffle;
    // OV-30: the shown character's outfits, one button each, and saving another.
    private ScrollViewer? _outfitRow;
    private StackPanel? _outfitButtons;
    private TextBlock? _galleryPosition;
    private IReadOnlyList<ShortcutModOption> _galleryShown = [];
    private StackPanel? _galleryCheck;
    private bool _modToggleBusy;
    private string? _modToggleFor;
    // The check shown waits for a yes or a no.
    private bool _checkAsks;
    private string? _galleryCharacter;
    private string? _galleryFollowedMod;
    private string _gallerySearch = string.Empty;
    // What the page lists: one character's Mods, or from every character the starred ones (OV-05) or what was switched
    // to last (OV-06). Kept while the app runs.
    private enum OverlayModList { Character, Favorites, Recent }
    private OverlayModList _galleryList;
    private ToggleButton? _galleryFavoritesToggle;
    private ToggleButton? _galleryRecentToggle;
    private string _galleryCharacters = string.Empty;
    private bool _gallerySearchTyping;
    private ShortcutModOption[] _galleryAll = [];
    private ShortcutModOption? _galleryCurrent;
    // Bumped whenever the rows are rebuilt: a picture that arrives late for an older list is dropped.
    private int _galleryGeneration;
    // Pictures already read, by Mod folder (null: none or unreadable), until the overlay is built again.
    private readonly Dictionary<string, ImageSource?> _modPictures = new(StringComparer.OrdinalIgnoreCase);

    private StackPanel BuildModsPage()
    {
        var page = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Top };
        var filters = new Grid { ColumnSpacing = 6 };
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filters.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var character = _galleryCharacterBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = TextBrush };
        AutomationProperties.SetAutomationId(character, "OverlayModCharacterPicker");
        AutomationProperties.SetName(character, T("Overlay.ModCharacterPicker"));
        ToolTipService.SetToolTip(character, T("Overlay.ModCharacterPicker"));
        character.SelectionChanged += (_, _) =>
        {
            if (_syncing || character.SelectedItem is not string chosen) return;
            _galleryCharacter = chosen;
            // Choosing a character shows its Mods, so a search that was typed gives way.
            if (_gallerySearch.Length > 0 && _gallerySearchBox is not null) _gallerySearchBox.Text = string.Empty;
            RenderGallery();
        };
        filters.Children.Add(character);
        var search = _gallerySearchBox = new TextBox
        {
            PlaceholderText = T("Overlay.SearchMods"), Foreground = TextBrush, Text = _gallerySearch,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        AutomationProperties.SetAutomationId(search, "OverlayModSearch");
        AutomationProperties.SetName(search, T("Overlay.SearchMods"));
        Grid.SetColumn(search, 1);
        // The overlay never takes the keyboard from the game, except while the search box is used.
        search.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => BeginGallerySearch()), true);
        search.LostFocus += (_, _) => EndGallerySearch();
        search.KeyDown += (_, args) =>
        {
            if (args.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape)) return;
            args.Handled = true;
            EndGallerySearch();
        };
        search.TextChanged += (_, _) =>
        {
            if (search.Text == _gallerySearch) return;
            _gallerySearch = search.Text;
            RenderGallery();
        };
        filters.Children.Add(search);
        var restore = _galleryRestore = new Button
        {
            Content = T("Overlay.RestoreOriginal"), Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12, VerticalAlignment = VerticalAlignment.Stretch
        };
        AutomationProperties.SetAutomationId(restore, "OverlayRestoreOriginal");
        AutomationProperties.SetHelpText(restore, T("Overlay.RestoreOriginalHint"));
        ToolTipService.SetToolTip(restore, T("Overlay.RestoreOriginalHint"));
        Grid.SetColumn(restore, 2);
        restore.Click += async (_, _) => await BeginRestoreOriginalAsync();
        filters.Children.Add(restore);
        page.Children.Add(filters);

        _outfitButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _outfitRow = new ScrollViewer
        {
            Content = _outfitButtons, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        ScrollGutter.AttachRow(_outfitRow);
        page.Children.Add(_outfitRow);

        // The Mod being browsed, whether it is enabled, and its folder.
        var details = new Grid { ColumnSpacing = 6 };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _galleryDetails = new TextBlock
        {
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush, Opacity = .85, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(_galleryDetails, "OverlayModDetails");
        details.Children.Add(_galleryDetails);
        var open = _galleryOpenFolder = new Button
        {
            Content = new FontIcon { Glyph = "\uE838", FontSize = 12 }, Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(open, "OverlayModOpenFolder");
        AutomationProperties.SetName(open, T("Overlay.OpenModFolder"));
        ToolTipService.SetToolTip(open, T("Overlay.OpenModFolder"));
        Grid.SetColumn(open, 3);
        _galleryShuffle = BuildShuffleButton();
        Grid.SetColumn(_galleryShuffle, 2);
        details.Children.Add(_galleryShuffle);
        var toggle = _galleryToggle = new Button
        {
            Content = T("Overlay.EnableMod"), Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12
        };
        AutomationProperties.SetAutomationId(toggle, "OverlayModToggle");
        Grid.SetColumn(toggle, 1);
        toggle.Click += async (_, _) => await BeginModToggleAsync();
        details.Children.Add(toggle);
        open.Click += (_, _) =>
        {
            if (_galleryCurrent is { } current) _actions.OpenModFolder(current.Path);
        };
        details.Children.Add(open);
        page.Children.Add(details);
        page.Children.Add(BuildTimedShuffleRow());

        var stepping = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        var undo = _galleryUndo = new Button
        {
            Content = T("Overlay.UndoLast"), Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12
        };
        AutomationProperties.SetAutomationId(undo, "OverlayUndoLast");
        AutomationProperties.SetName(undo, T("Overlay.UndoLast"));
        AutomationProperties.SetHelpText(undo, T("Overlay.UndoLastHint"));
        ToolTipService.SetToolTip(undo, T("Overlay.UndoLast") + "\n" + T("Overlay.UndoLastHint"));
        undo.Click += async (_, _) => await BeginUndoLastAsync();
        stepping.Children.Add(undo);
        _galleryPrevious = StepButton("‹ " + T("Overlay.PreviousMod"), "OverlayModPrevious", -1);
        _galleryPosition = new TextBlock { FontSize = 12, Foreground = TextBrush, Opacity = .85, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(_galleryPosition, "OverlayModPosition");
        _galleryNext = StepButton(T("Overlay.NextMod") + " ›", "OverlayModNext", 1);
        stepping.Children.Add(_galleryPrevious);
        stepping.Children.Add(_galleryPosition);
        stepping.Children.Add(_galleryNext);
        // The two other lists stand on the left of the same row: in the row above they would cut the character's name.
        var lists = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _galleryFavoritesToggle = ListToggle(OverlayModList.Favorites, "★", "OverlayModFavoritesOnly", T("Overlay.FavoritesOnly"), T("Overlay.FavoritesOnlyHint"));
        // The icon takes the toggle's own colour, which turns dark on the accent background while it is on.
        _galleryRecentToggle = ListToggle(OverlayModList.Recent, new FontIcon { Glyph = "\uE81C", FontSize = 12 },
            "OverlayModRecent", T("Overlay.Recent"), T("Overlay.RecentHint"));
        lists.Children.Add(_galleryFavoritesToggle);
        lists.Children.Add(_galleryRecentToggle);
        var actions = new Grid { ColumnSpacing = 6 };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.Children.Add(lists);
        Grid.SetColumn(stepping, 1);
        actions.Children.Add(stepping);
        ShortenWhenNarrow(actions, [(undo, "↶"), (_galleryPrevious, "‹"), (_galleryNext, "›")]);
        page.Children.Add(actions);

        // What the toggle would do, shown before it runs when there is anything to know, and its result.
        _galleryCheck = new StackPanel { Spacing = 4, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(_galleryCheck, "OverlayModCheck");
        page.Children.Add(_galleryCheck);
        _modToggleFor = null;

        _modsPanel = new StackPanel { Spacing = 4 };
        page.Children.Add(_modsPanel);
        _modsSignature = string.Empty;
        _galleryCharacters = string.Empty;
        _gallerySearchTyping = false;
        return page;
    }

    // One of the two lists that replace the character's; the other one gives way, and off goes back to the character.
    private ToggleButton ListToggle(OverlayModList list, object content, string id, string name, string hint)
    {
        var toggle = new ToggleButton
        {
            Content = content, IsChecked = _galleryList == list, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12, VerticalAlignment = VerticalAlignment.Stretch
        };
        AutomationProperties.SetAutomationId(toggle, id);
        AutomationProperties.SetName(toggle, name);
        AutomationProperties.SetHelpText(toggle, hint);
        ToolTipService.SetToolTip(toggle, name + "\n" + hint);
        toggle.Checked += (_, _) => Show(list);
        toggle.Unchecked += (_, _) => Show(OverlayModList.Character);
        return toggle;

        void Show(OverlayModList shown)
        {
            if (_syncing || _galleryList == shown) return;
            _galleryList = shown;
            RenderGallery();
        }
    }

    // In a narrow panel, or a language with long words, the row's buttons keep only their signs; their names stay in the
    // tooltips and for screen readers. The width the words need is measured once here, not during layout.
    private void ShortenWhenNarrow(FrameworkElement row, (Button Button, string Sign)[] buttons)
    {
        const double ButtonFrame = 18, Gap = 6;
        string[] words = [.. buttons.Select(item => (string)item.Button.Content)];
        // The buttons, the position between them and the two list toggles.
        double needed = words.Sum(word => TextWidth(word) + ButtonFrame + Gap) + TextWidth("99/99") + Gap
            + TextWidth("★") + ButtonFrame + Gap + 12 + ButtonFrame;
        row.SizeChanged += (_, args) =>
        {
            bool full = args.NewSize.Width >= needed;
            for (int index = 0; index < buttons.Length; index++)
            {
                string content = full ? words[index] : buttons[index].Sign;
                if (!Equals(buttons[index].Button.Content, content)) buttons[index].Button.Content = content;
            }
        };
    }

    private static double TextWidth(string text, double size = 12)
    {
        var block = new TextBlock { Text = text, FontSize = size };
        block.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(block.DesiredSize.Width);
    }

    // Two buttons side by side while both texts fit, else one below the other, so that no word is cut off (OV-09).
    private void StackWhenNarrow(Grid row, Button first, Button second)
    {
        const double ButtonFrame = 26;
        double needed = Math.Max(TextWidth((string)first.Content, 14), TextWidth((string)second.Content, 14)) + ButtonFrame;
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.SizeChanged += (_, args) =>
        {
            bool fits = (args.NewSize.Width - row.ColumnSpacing) / 2 >= needed;
            if (fits == (Grid.GetRow(second) == 0)) return;
            Grid.SetRow(second, fits ? 0 : 1);
            Grid.SetColumn(second, fits ? 1 : 0);
            Grid.SetColumnSpan(first, fits ? 1 : 2);
            Grid.SetColumnSpan(second, fits ? 1 : 2);
            row.RowSpacing = fits ? 0 : 6;
            QueueFit();
        };
    }

    private void BeginGallerySearch()
    {
        if (_gallerySearchTyping || _gallerySearchBox is null) return;
        _gallerySearchTyping = true;
        _actions.SetTextInput(true);
        _gallerySearchBox.Focus(FocusState.Programmatic);
    }

    private void EndGallerySearch()
    {
        if (!_gallerySearchTyping) return;
        _gallerySearchTyping = false;
        _actions.SetTextInput(false);
    }

    private void UpdateModsPage(ShortcutModOption[] all, ShortcutModOption? current)
    {
        _galleryAll = all;
        _galleryCurrent = current;
        RenderGallery();
    }

    private void RenderGallery()
    {
        if (_modsPanel is null || _galleryCharacterBox is null || _galleryDetails is null || _galleryOpenFolder is null) return;
        ShortcutModOption[] all = _galleryAll;
        ShortcutModOption? current = _galleryCurrent;
        // The page follows the character of the Mod the overlay shows, also when recognition or the Shortcuts page
        // changes it; another character chosen here stays until the shown Mod changes again.
        if (current is not null && !string.Equals(current.Path, _galleryFollowedMod, StringComparison.OrdinalIgnoreCase))
        {
            _galleryFollowedMod = current.Path;
            _galleryCharacter = OverlayModGallery.CharacterOf(current.Label);
        }
        IReadOnlyList<string> characters = OverlayModGallery.Characters(all.Select(option => option.Label));
        if (_galleryCharacter is null || !characters.Contains(_galleryCharacter, StringComparer.OrdinalIgnoreCase))
            _galleryCharacter = characters.FirstOrDefault();
        bool searching = _gallerySearch.Trim().Length > 0;
        // Starred Mods come first in a character's list; "only favourites" lists them from every character, and the
        // ones whose folder is gone, so they can be removed. Choosing what is shown never changes what is deployed.
        IReadOnlyList<string> starred = _actions.FavoriteMods();
        var starredSet = starred.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool favoritesOnly = _galleryList == OverlayModList.Favorites, recentOnly = _galleryList == OverlayModList.Recent;
        // What was switched to last, with the presets; using one again goes through the same checks as ever (OV-06).
        IReadOnlyList<OverlayRecentUse> recents = recentOnly ? _actions.RecentUses() : [];
        if (recentOnly && searching) recents = recents.Where(use => use.Name.Contains(_gallerySearch.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
        // Nothing to step through in the recent list: every switch would reorder it.
        IReadOnlyList<ShortcutModOption> listed = recentOnly ? [] : favoritesOnly
            ? searching
                ? OverlayModGallery.Select(all.Where(option => starredSet.Contains(option.Label)), option => option.Label, null, _gallerySearch)
                : all.Where(option => starredSet.Contains(option.Label)).ToList()
            : OverlayModGallery.Select(all, option => option.Label, _galleryCharacter, _gallerySearch);
        IReadOnlyList<ShortcutModOption> shown = _galleryShown = OverlayFavorites.FavoritesFirst(listed, option => option.Label, starred);
        var present = all.Select(option => option.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> missing = favoritesOnly && !searching ? starred.Where(path => !present.Contains(path)).ToList() : [];
        bool[] enabled = shown.Select(_actions.IsModDeployed).ToArray();
        bool currentEnabled = current is not null && _actions.IsModDeployed(current);
        bool currentReplaces = current is not null && _actions.ReplacesOnEnable(current);
        // "Only favourites" counts for the outfits as well (OV-31).
        IReadOnlyList<OverlayOutfit> outfits = _galleryCharacter is { } wearer ? [.. _actions.Outfits(wearer).Where(outfit => outfit.Favorite || !favoritesOnly)] : [];
        string signature = string.Join("|", outfits) + "#" + string.Join("|", characters) + "#" + _galleryCharacter + "#" + _gallerySearch + "#" + current?.Path + currentEnabled + currentReplaces + "#"
            + string.Join("|", shown.Select((option, index) => (enabled[index] ? "+" : "-") + option.Label))
            + "#" + _galleryList + "#" + string.Join("|", starred) + "#" + string.Join("|", recents.Select(use =>
                $"{use.Kind}/{use.PresetId}/{use.Name}/{use.Available}/{use.Mod is not null && _actions.IsModDeployed(use.Mod)}"));
        if (signature == _modsSignature) return;
        _modsSignature = signature;

        bool syncing = _syncing;
        _syncing = true;
        try
        {
            string list = string.Join("|", characters);
            if (list != _galleryCharacters)
            {
                _galleryCharacters = list;
                _galleryCharacterBox.Items.Clear();
                foreach (string character in characters) _galleryCharacterBox.Items.Add(character);
            }
            _galleryCharacterBox.SelectedItem = searching || favoritesOnly || recentOnly ? null : characters.FirstOrDefault(
                character => string.Equals(character, _galleryCharacter, StringComparison.OrdinalIgnoreCase));
            _galleryCharacterBox.IsEnabled = characters.Count > 0 && _galleryList == OverlayModList.Character;
            if (_galleryFavoritesToggle is not null) _galleryFavoritesToggle.IsChecked = favoritesOnly;
            if (_galleryRecentToggle is not null) _galleryRecentToggle.IsChecked = recentOnly;
        }
        finally { _syncing = syncing; }

        _galleryDetails.Text = current is null ? T("Overlay.ModsChooseOne")
            : T("Overlay.ModShownDetail", current.Label, currentEnabled ? T("Overlay.ModStateEnabled") : T("Overlay.ModStateNotEnabled"));
        _galleryOpenFolder.IsEnabled = current is not null;
        UpdateModToggleButton(current, currentEnabled);
        UpdateOutfitRow(outfits);
        // A check or result belongs to the Mod it was made for, or to the character whose look it restores.
        if (_modToggleFor is not null && _modToggleFor != UndoKey && _modToggleFor != ShuffleKey
            && !_modToggleFor.StartsWith(OutfitKey(_galleryCharacter), StringComparison.OrdinalIgnoreCase) && !string.Equals(current?.Path, _modToggleFor, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(RestoreKey(_galleryCharacter), _modToggleFor, StringComparison.OrdinalIgnoreCase)) HideModCheck();

        int generation = ++_galleryGeneration;
        _modsPanel.Children.Clear();
        if (shown.Count == 0 && missing.Count == 0 && recents.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = all.Length == 0 ? T("Overlay.ModsPageEmpty")
                    : favoritesOnly && !searching ? T("Overlay.NoFavorites")
                    : recentOnly && !searching ? T("Overlay.NoRecent") : T("Overlay.ModSearchNoMatch", _gallerySearch.Trim()),
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush
            };
            AutomationProperties.SetAutomationId(empty, "OverlayModsEmptyText");
            Border label = Label(empty);
            label.Padding = new Thickness(12, 10, 12, 10);
            _modsPanel.Children.Add(label);
        }
        if (Look.Style is OverlayStyle.Heavy && shown.Count > 0)
            _modsPanel.Children.Add(ListHead(searching ? _gallerySearch.Trim() : favoritesOnly ? T("Overlay.FavoritesOnly") : _galleryCharacter ?? string.Empty,
                IndexIn(shown, current), shown.Count, enabled.Count(on => on)));
        for (int index = 0; index < shown.Count; index++)
            _modsPanel.Children.Add(ModRow(shown[index], ReferenceEquals(shown[index], current), enabled[index], searching || favoritesOnly,
                starredSet.Contains(shown[index].Label), generation, number: index + 1));
        foreach (string gone in missing) _modsPanel.Children.Add(MissingFavoriteRow(gone));
        if (recentOnly && recents.Count > 0 && !searching) _modsPanel.Children.Add(ClearRecentRow(recents.Count));
        foreach (OverlayRecentUse use in recents) _modsPanel.Children.Add(RecentRow(use, current, starredSet, generation));
        QueueFit();
    }

    private void UpdateModToggleButton(ShortcutModOption? current, bool enabled)
    {
        if (_galleryToggle is null) return;
        string text = T(enabled ? "Overlay.DisableMod" : current is not null && _actions.ReplacesOnEnable(current) ? "Overlay.ReplaceMod" : "Overlay.EnableMod");
        _galleryToggle.Content = text;
        AutomationProperties.SetName(_galleryToggle, text);
        // One request at a time from here; the deploy service also refuses a second change to the loader folder.
        _galleryToggle.IsEnabled = current is not null && !_modToggleBusy;
        if (_galleryRestore is not null) _galleryRestore.IsEnabled = _galleryCharacter is not null && !_modToggleBusy;
        if (_galleryUndo is not null) _galleryUndo.IsEnabled = !_modToggleBusy;
        foreach (Button outfit in _outfitButtons?.Children.OfType<Button>() ?? []) outfit.IsEnabled = !_modToggleBusy;
        if (_galleryShuffle is not null) _galleryShuffle.IsEnabled = _galleryCharacter is not null && !_modToggleBusy;
        UpdateStepping();
    }

    private Button StepButton(string text, string id, int step)
    {
        var button = new Button
        {
            Content = text, Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12, IsEnabled = false
        };
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, text);
        AutomationProperties.SetHelpText(button, T("Overlay.StepHint"));
        ToolTipService.SetToolTip(button, text + "\n" + T("Overlay.StepHint"));
        button.Click += async (_, _) => await StepModAsync(step);
        return button;
    }

    private static int IndexIn(IReadOnlyList<ShortcutModOption> shown, ShortcutModOption? current)
    {
        if (current is null) return -1;
        for (int index = 0; index < shown.Count; index++)
            if (string.Equals(shown[index].Path, current.Path, StringComparison.OrdinalIgnoreCase)) return index;
        return -1;
    }

    private static bool StillThere(ShortcutModOption option) => Directory.Exists(option.Path);

    // Where the browsed Mod is in the list, and whether there is another Mod to step to; ignored while a change runs.
    private void UpdateStepping()
    {
        if (_galleryPrevious is null || _galleryNext is null || _galleryPosition is null) return;
        IReadOnlyList<ShortcutModOption> shown = _galleryShown;
        int index = IndexIn(shown, _galleryCurrent);
        _galleryPosition.Text = shown.Count == 0 ? string.Empty : T("Overlay.ModPosition", index >= 0 ? (index + 1).ToString() : "–", shown.Count);
        _galleryPrevious.IsEnabled = !_modToggleBusy && OverlayModGallery.Step(shown, index, -1, StillThere) >= 0;
        _galleryNext.IsEnabled = !_modToggleBusy && OverlayModGallery.Step(shown, index, 1, StillThere) >= 0;
        MarkPlace();
        UpdateToolbar();
        UpdateBall();
    }

    // The heavy look's scale shows the browsed Mod's place in the list, which its head gives in numbers.
    private void MarkPlace()
    {
        if (Look.Style is not OverlayStyle.Heavy) return;
        if (_galleryPosition is not null) _galleryPosition.Visibility = Visibility.Collapsed;
        int index = Page == OverlayPage.Mods ? IndexIn(_galleryShown, _galleryCurrent) : -1;
        Window?.MarkPlace(index < 0 ? null : (double)index / Math.Max(1, _galleryShown.Count - 1));
    }

    // OV-17: browse the previous or next Mod; in a character that allows one Mod, switch to it as well.
    private async Task StepModAsync(int step)
    {
        if (_modToggleBusy) return;
        IReadOnlyList<ShortcutModOption> shown = _galleryShown;
        int index = OverlayModGallery.Step(shown, IndexIn(shown, _galleryCurrent), step, StillThere);
        if (index < 0) return;
        ShortcutModOption next = shown[index];
        if (!ReferenceEquals(_shortcuts.SelectedMod, next)) _shortcuts.SelectedMod = next;
        if (_actions.IsModDeployed(next) || !_actions.SwitchesOnStep(next)) return;
        await BeginModToggleAsync(next, stepping: true);
    }

    /// <summary>Draws the Mods page again although nothing in its list changed: a picture was replaced under its name.</summary>
    public void InvalidateGallery() => _modsSignature = string.Empty;

    private static string OutfitKey(string? character) => "outfit:" + character + ":";

    // Each outfit as a button; what it would change is always shown first. The one worn is marked, and one whose Mods are
    // gone says so with a sign, not a colour: the text colour is the user's.
    private void UpdateOutfitRow(IReadOnlyList<OverlayOutfit> outfits)
    {
        if (_outfitRow is null || _outfitButtons is null) return;
        _outfitRow.Visibility = _galleryCharacter is null ? Visibility.Collapsed : Visibility.Visible;
        _outfitButtons.Children.Clear();
        if (_galleryCharacter is not { } character) return;
        bool pictured = outfits.Any(outfit => outfit.PreviewFile is not null);
        _outfitButtons.Children.Add(new TextBlock { Text = T("Outfits.Title"), FontSize = 12, Foreground = TextBrush, Opacity = .8, VerticalAlignment = VerticalAlignment.Center });
        foreach (OverlayOutfit outfit in outfits)
        {
            Button apply = Chip((outfit.IsCurrent ? "● " : outfit.Missing > 0 ? "⚠ " : string.Empty) + (outfit.Favorite ? "★ " : string.Empty) + outfit.Name, "OverlayOutfit", outfit.Name);
            // With pictures the outfits are cards, and one without a picture keeps its place among them.
            if (pictured)
            {
                var card = new StackPanel { Spacing = 3, Width = OutfitPictureWidth };
                var frame = new Border
                {
                    Width = OutfitPictureWidth, Height = OutfitPictureHeight, CornerRadius = Look.PictureCorner, Background = ElementBrush,
                    Child = new FontIcon { Glyph = "\uE8B9", FontSize = 18, Foreground = TextBrush, Opacity = .55 }
                };
                if (_actions.CreatePresetPreviewImage(outfit.PreviewFile, OutfitPictureWidth, OutfitPictureHeight) is { } picture)
                {
                    picture.HorizontalAlignment = HorizontalAlignment.Center;
                    AutomationProperties.SetAutomationId(picture, "OverlayOutfitPicture");
                    frame.Child = picture;
                }
                var label = (TextBlock)apply.Content;
                apply.Content = card;
                label.MaxWidth = OutfitPictureWidth;
                card.Children.Add(frame);
                card.Children.Add(label);
                apply.Padding = new Thickness(5, 5, 5, 4);
            }
            apply.ContextFlyout = OutfitMenu(outfit);
            string state = outfit.IsCurrent ? T("Outfits.Worn") : outfit.Missing > 0 ? T("Outfits.MissingCount", outfit.Missing) : T("Outfits.ChipHint");
            AutomationProperties.SetHelpText(apply, state);
            ToolTipService.SetToolTip(apply, outfit.Name + "\n" + state + "\n" + T("Outfits.ContextHint"));
            apply.Click += async (_, _) => await BeginOutfitAsync(character, outfit);
            _outfitButtons.Children.Add(apply);
        }
        // Which outfits come follows the shown character and the options beside the shuffle button (OV-33); the pick is shown
        // like a chosen one, so what it changes is seen before it does.
        if (outfits.Count > 1)
        {
            Button shuffle = Chip(string.Empty, "OverlayOutfitShuffle", T("Outfits.Shuffle"));
            shuffle.Content = new FontIcon { Glyph = "\uE8B1", FontSize = 12 };
            ToolTipService.SetToolTip(shuffle, T("Outfits.Shuffle") + "\n" + T("Outfits.ShuffleHint"));
            shuffle.Click += async (_, _) =>
            {
                string prefix = OutfitKey(character);
                string? open = _modToggleFor?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true ? _modToggleFor[prefix.Length..] : null;
                (OverlayOutfit? pick, string? reason) = _actions.PickRandomOutfit(character, open);
                if (pick is null) ShowModCheck(ShuffleKey, [reason ?? string.Empty], null);
                else await BeginOutfitAsync(character, pick);
            };
            _outfitButtons.Children.Add(shuffle);
        }
        Button save = Chip(outfits.Count == 0 ? "＋ " + T("Outfits.SaveShort") : "＋", "OverlayOutfitSave", T("Outfits.SaveCurrent"));
        ToolTipService.SetToolTip(save, T("Outfits.SaveCurrent") + "\n" + T("Outfits.Hint", character));
        save.Click += (_, _) => _ = _actions.RunAsync("Save outfit", () => _actions.SaveOutfitAsync(character));
        _outfitButtons.Children.Add(save);

        Button Chip(string text, string id, string name)
        {
            var chip = new Button
            {
                Content = new TextBlock { Text = text, MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis }, Style = SecondaryButton, Foreground = TextBrush,
                AllowFocusOnInteraction = false, Padding = new Thickness(8, 2, 8, 3), FontSize = 12, IsEnabled = !_modToggleBusy
            };
            AutomationProperties.SetAutomationId(chip, id);
            AutomationProperties.SetName(chip, name);
            return chip;
        }
    }

    private const int OutfitPictureWidth = 84, OutfitPictureHeight = 64;

    // A right-click on an outfit: its star and its picture. Neither changes what the outfit holds.
    private MenuFlyout OutfitMenu(OverlayOutfit outfit)
    {
        var menu = new MenuFlyout();
        void Add(string text, string id, Action run)
        {
            var item = new MenuFlyoutItem { Text = text };
            AutomationProperties.SetAutomationId(item, id);
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Add(outfit.Favorite ? T("Outfits.Unstar") : T("Outfits.Star"), "OverlayOutfitStar", () => _actions.ToggleOutfitFavorite(outfit.Id));
        Add(T("Outfits.PictureFromGame"), "OverlayOutfitPictureFromGame", () => _ = _actions.RunAsync("Outfit picture", () => _actions.PictureOutfitAsync(outfit.Id)));
        if (outfit.PreviewFile is not null) Add(T("PresetPreview.Clear"), "OverlayOutfitPictureClear", () => _actions.ClearOutfitPicture(outfit.Id));
        return menu;
    }

    private async Task BeginOutfitAsync(string character, OverlayOutfit outfit)
    {
        if (_modToggleBusy) return;
        string key = OutfitKey(character) + outfit.Id;
        SetModToggleBusy(true);
        try
        {
            ShowModCheck(key, [T("Overlay.ToggleChecking")], null);
            OverlayModToggleCheck check = await _actions.CheckOutfitAsync(outfit.Id);
            if (!string.Equals(_galleryCharacter, character, StringComparison.OrdinalIgnoreCase)) return;
            ShowModCheck(key, [check.Title, .. check.Lines], check, outfit.Name);
        }
        catch (Exception exception)
        {
            HideModCheck();
            _actions.ReportFailure("Overlay outfit", exception);
        }
        finally { SetModToggleBusy(false); }
    }

    // OV-24: the button picks and switches; its arrow opens what may come: only favourites, and the character's Mods one
    // by one.
    private SplitButton BuildShuffleButton()
    {
        var options = new StackPanel { Spacing = 6, Width = 280, RequestedTheme = Theme };
        var shuffle = new SplitButton
        {
            Content = new FontIcon { Glyph = "\uE8B1", FontSize = 12 }, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), MinHeight = 24, VerticalAlignment = VerticalAlignment.Center,
            Flyout = new Flyout { Content = new ScrollViewer { Content = options, MaxHeight = 420, Padding = ScrollGutter.Right }, Placement = FlyoutPlacementMode.Bottom }
        };
        AutomationProperties.SetAutomationId(shuffle, "OverlayModShuffle");
        AutomationProperties.SetName(shuffle, T("Overlay.Shuffle"));
        AutomationProperties.SetHelpText(shuffle, T("Overlay.ShuffleHint"));
        ToolTipService.SetToolTip(shuffle, T("Overlay.Shuffle") + "\n" + T("Overlay.ShuffleHint"));
        shuffle.Click += async (_, _) => await ShuffleAsync();
        shuffle.Flyout.Opening += (_, _) => FillShuffleOptions(options);
        return shuffle;
    }

    private void FillShuffleOptions(StackPanel options)
    {
        options.Children.Clear();
        var favorites = new CheckBox { Content = T("Overlay.ShuffleFavoritesOnly"), IsChecked = _shortcuts.ShuffleFavoritesOnly, AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(favorites, "OverlayShuffleFavoritesOnly");
        favorites.Checked += (_, _) => _actions.SetShuffleFavoritesOnly(true);
        favorites.Unchecked += (_, _) => _actions.SetShuffleFavoritesOnly(false);
        options.Children.Add(favorites);
        options.Children.Add(new TextBlock
        {
            Text = T("Overlay.ShuffleMods", _galleryCharacter ?? string.Empty), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8, Margin = new Thickness(0, 4, 0, 0)
        });
        foreach (ShortcutModOption option in OverlayModGallery.Select(_galleryAll, option => option.Label, _galleryCharacter, null))
        {
            var comes = new CheckBox { Content = OverlayModGallery.NameOf(option.Label), IsChecked = !_actions.IsShuffleExcluded(option.Label), AllowFocusOnInteraction = false };
            AutomationProperties.SetAutomationId(comes, "OverlayShuffleMod");
            comes.Click += (_, _) =>
            {
                if (_actions.IsShuffleExcluded(option.Label) == comes.IsChecked) _actions.ToggleShuffleExcluded(option.Label);
            };
            options.Children.Add(comes);
        }
        options.Children.Add(BuildAutomaticShuffle());
    }

    private async Task ShuffleAsync()
    {
        if (_galleryCharacter is not { } character || _modToggleBusy) return;
        (ShortcutModOption? pick, string? reason) = _actions.PickRandomMod(character);
        if (pick is null)
        {
            ShowModCheck(ShuffleKey, [reason ?? string.Empty], null);
            return;
        }
        if (!ReferenceEquals(_shortcuts.SelectedMod, pick)) _shortcuts.SelectedMod = pick;
        if (_modToggleFor == ShuffleKey) HideModCheck();
        if (_actions.SwitchesOnStep(pick)) await BeginModToggleAsync(pick, stepping: true);
    }

    // OV-19: what undoing the last change would put back, or why it cannot, is always shown first.
    private async Task BeginUndoLastAsync()
    {
        if (_modToggleBusy) return;
        SetModToggleBusy(true);
        try
        {
            ShowModCheck(UndoKey, [T("Overlay.ToggleChecking")], null);
            OverlayModToggleCheck check = await _actions.CheckUndoLastAsync();
            ShowModCheck(UndoKey, [check.Title, .. check.Lines], check, T("Overlay.UndoConfirm"));
        }
        catch (Exception exception)
        {
            HideModCheck();
            _actions.ReportFailure("Overlay undo", exception);
        }
        finally { SetModToggleBusy(false); }
    }

    private static string? RestoreKey(string? character) => character is null ? null : "original-look:" + character;

    // OV-18: what restoring the shown character's look would disable is always shown first.
    private async Task BeginRestoreOriginalAsync()
    {
        if (_galleryCharacter is not { } character || _modToggleBusy) return;
        string key = RestoreKey(character)!;
        SetModToggleBusy(true);
        try
        {
            ShowModCheck(key, [T("Overlay.ToggleChecking")], null);
            OverlayModToggleCheck check = await _actions.CheckRestoreOriginalAsync(character);
            if (!string.Equals(_galleryCharacter, character, StringComparison.OrdinalIgnoreCase)) return;
            ShowModCheck(key, [check.Title, .. check.Lines], check, character);
        }
        catch (Exception exception)
        {
            HideModCheck();
            _actions.ReportFailure("Overlay original look", exception);
        }
        finally { SetModToggleBusy(false); }
    }

    // OV-14: the check comes first. With nothing to know it runs at once; otherwise the user reads it and goes on or
    // cancels, and cancelling writes nothing.
    // Stepping (OV-17) runs a change that leaves nothing to decide at once.
    private async Task BeginModToggleAsync(ShortcutModOption? target = null, bool stepping = false)
    {
        if ((target ?? _galleryCurrent) is not { } current || _modToggleBusy) return;
        SetModToggleBusy(true);
        try
        {
            ShowModCheck(current.Path, [T("Overlay.ToggleChecking")], null);
            OverlayModToggleCheck check = await _actions.CheckModToggleAsync(current.Path);
            // The browsed Mod changed while reading: this check is for another one.
            if (!string.Equals((_shortcuts.SelectedMod ?? _galleryCurrent)?.Path, current.Path, StringComparison.OrdinalIgnoreCase)) return;
            if (check.CanRun && (check.Lines.Count == 0 || stepping && check.NothingToDecide))
            {
                await RunModToggleAsync(current.Path, OverlayModGallery.NameOf(Path.GetFileName(current.Path)), check);
                return;
            }
            ShowModCheck(current.Path, [check.Title, .. check.Lines], check with { Note = null });
        }
        catch (Exception exception)
        {
            HideModCheck();
            _actions.ReportFailure("Overlay Mod toggle", exception);
        }
        finally { SetModToggleBusy(false); }
    }

    private async Task RunModToggleAsync(string key, string name, OverlayModToggleCheck check)
    {
        bool succeeded;
        string message;
        SetModToggleBusy(true);
        try
        {
            ShowModCheck(key, [T("Overlay.ToggleRunning", name)], null);
            (succeeded, message) = await _actions.RunModToggleAsync(check);
        }
        catch (Exception exception)
        {
            HideModCheck();
            _actions.ReportFailure("Overlay Mod change", exception);
            return;
        }
        finally { SetModToggleBusy(false); }
        // Done: nothing is left to read, so the toolbar comes back or stays (OV-09). A failure is read in the whole panel.
        if (succeeded && _shortcuts.OverlayToolbar)
        {
            HideModCheck();
            ResumeToolbar();
            return;
        }
        // The result stays until it is closed or another Mod or character is shown.
        ShowModCheck(key, [message], null);
    }

    private void SetModToggleBusy(bool busy)
    {
        _modToggleBusy = busy;
        UpdateModToggleButton(_galleryCurrent, _galleryCurrent is { } current && _actions.IsModDeployed(current));
    }

    // The check's lines and, when it can run here, its buttons; a check that cannot shows only Close. The key is the
    // Mod's folder, or the character for a restore (OV-18).
    private void ShowModCheck(string key, IReadOnlyList<string> lines, OverlayModToggleCheck? check, string? name = null)
    {
        if (_galleryCheck is null) return;
        string modPath = key;
        name ??= OverlayModGallery.NameOf(Path.GetFileName(key));
        _modToggleFor = key;
        _checkAsks = check is { CanRun: true };
        // A question, or a reason why nothing was done; "checking" and "running" need no reading.
        bool progress = check is null && _modToggleBusy;
        if (!progress && ToolbarShown)
        {
            SuspendToolbar();
            ShowPage(OverlayPage.Mods);
        }
        _galleryCheck.Children.Clear();
        var text = new StackPanel { Spacing = 2 };
        foreach (string line in lines.Where(line => line.Length > 0))
        {
            var block = new TextBlock { Text = line, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush };
            AutomationProperties.SetAutomationId(block, "OverlayModCheckLine");
            text.Children.Add(block);
        }
        var backing = new Border
        {
            Child = text, Background = ElementBrush, CornerRadius = Look.Corner,
            Padding = new Thickness(10, 6, 10, 6)
        };
        _galleryCheck.Children.Add(backing);
        bool asks = check is not null;
        if (asks || lines.Count > 0 && !_modToggleBusy)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
            if (check is { CanRun: true })
            {
                var confirm = new Button
                {
                    Content = check.Wears ? T("Outfits.Confirm") : T(check.Undoes ? "Overlay.UndoConfirm" : check.Restores ? "Overlay.RestoreConfirm" : check.Replaces ? "Overlay.ToggleConfirmReplace"
                        : check.Enable ? "Overlay.ToggleConfirmEnable" : "Overlay.ToggleConfirmDisable"),
                    Style = (Style)Application.Current.Resources["AccentButtonStyle"], AllowFocusOnInteraction = false,
                    Padding = new Thickness(10, 2, 10, 3), FontSize = 12
                };
                AutomationProperties.SetAutomationId(confirm, "OverlayModConfirm");
                confirm.Click += async (_, _) => await RunModToggleAsync(modPath, name, check);
                buttons.Children.Add(confirm);
            }
            var close = new Button
            {
                Content = T(check is { CanRun: true } ? "Overlay.ToggleCancel" : "Overlay.ToggleClose"), Style = SecondaryButton, Foreground = TextBrush,
                AllowFocusOnInteraction = false, Padding = new Thickness(10, 2, 10, 3), FontSize = 12
            };
            AutomationProperties.SetAutomationId(close, "OverlayModCancel");
            close.Click += (_, _) =>
            {
                if (check is { CanRun: true } && !_toolbarSuspended) ShowModCheck(modPath, [T("Overlay.ToggleCancelled")], null);
                else HideModCheck();
                ResumeToolbar();
            };
            buttons.Children.Add(close);
            _galleryCheck.Children.Add(buttons);
        }
        _galleryCheck.Visibility = Visibility.Visible;
        QueueFit();
    }

    private void HideModCheck()
    {
        _modToggleFor = null;
        _checkAsks = false;
        if (_galleryCheck is null) return;
        _galleryCheck.Children.Clear();
        _galleryCheck.Visibility = Visibility.Collapsed;
        QueueFit();
    }

    private Grid ClearRecentRow(int count)
    {
        var row = new Grid { ColumnSpacing = 6 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(Label(new TextBlock
        {
            Text = T("Overlay.RecentCount", count), FontSize = 12, Foreground = TextBrush, Opacity = .8, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        }));
        var clear = new Button
        {
            Content = T("Overlay.RecentClear"), Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(clear, "OverlayModRecentClear");
        AutomationProperties.SetHelpText(clear, T("Overlay.RecentClearHint"));
        ToolTipService.SetToolTip(clear, T("Overlay.RecentClearHint"));
        Grid.SetColumn(clear, 1);
        clear.Click += (_, _) =>
        {
            _actions.ClearRecentUses();
            RenderGallery();
        };
        row.Children.Add(clear);
        return row;
    }

    // One recent use (OV-06): a Mod is the page's own row; a preset is shown on the Presets page, which has its checks.
    private FrameworkElement RecentRow(OverlayRecentUse use, ShortcutModOption? current, IReadOnlySet<string> starred, int generation)
    {
        string kind = use.Kind switch
        {
            RecentUseKind.Mod => T("Overlay.RecentKindMod"),
            RecentUseKind.Slot => T("Overlay.RecentKindSlot"),
            RecentUseKind.Outfit => T("Overlay.RecentKindOutfit"),
            _ => T("Overlay.RecentKindCombination")
        };
        if (!use.Available)
        {
            var gone = new TextBlock
            {
                Text = T("Overlay.RecentGone", use.Name, kind), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush, Opacity = .7
            };
            AutomationProperties.SetAutomationId(gone, "OverlayModRecentGone");
            Border label = Label(gone);
            label.Padding = new Thickness(10, 6, 10, 6);
            return label;
        }
        if (use is { Kind: RecentUseKind.Mod, Mod: { } mod })
            return ModRow(mod, ReferenceEquals(mod, current), _actions.IsModDeployed(mod), withCharacter: true, starred.Contains(mod.Label), generation, kind);

        string detail = use.Kind == RecentUseKind.Slot
            ? kind + " · " + OverlayModGallery.CharacterOf(use.ModPath) + " · " + OverlayModGallery.NameOf(use.ModPath)
            : use.Kind == RecentUseKind.Outfit ? kind + " · " + use.ModPath : kind;
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = use.Name, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush });
        text.Children.Add(new TextBlock { Text = detail, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush, Opacity = .8 });
        var button = new Button
        {
            Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Foreground = TextBrush, AllowFocusOnInteraction = false, Style = SecondaryButton, Padding = new Thickness(10, 5, 8, 5)
        };
        Look.MarkRow(button, chosen: false);
        AutomationProperties.SetAutomationId(button, "OverlayModRecentPreset");
        AutomationProperties.SetName(button, use.Name);
        AutomationProperties.SetHelpText(button, detail);
        ToolTipService.SetToolTip(button, detail + "\n" + T("Overlay.RecentPresetHint"));
        button.Click += (_, _) =>
        {
            // An outfit is on this page: its character's list, where its button is.
            if (use.Kind == RecentUseKind.Outfit)
            {
                _galleryList = OverlayModList.Character;
                _galleryCharacter = use.ModPath;
                RenderGallery();
                return;
            }
            if (use.Mod is { } slotMod && !ReferenceEquals(_shortcuts.SelectedMod, slotMod)) _shortcuts.SelectedMod = slotMod;
            if (use.Kind == RecentUseKind.Combination)
            {
                _combinationOpened = use.PresetId;
                UpdateCombinationSection();
            }
            ShowPage(OverlayPage.Presets);
        };
        return button;
    }

    // A starred Mod whose folder is gone from the repository (OV-05): it stays listed until its star is taken away.
    private Grid MissingFavoriteRow(string relativePath)
    {
        var row = new Grid { ColumnSpacing = 6 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new TextBlock
        {
            Text = T("Overlay.FavoriteMissing", relativePath), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush,
            Opacity = .7, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(text, "OverlayModFavoriteMissing");
        Border label = Label(text);
        label.Padding = new Thickness(10, 6, 10, 6);
        row.Children.Add(label);
        var remove = new Button
        {
            Content = T("Overlay.RemoveFavorite"), Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(remove, "OverlayModFavoriteRemove");
        AutomationProperties.SetName(remove, T("Overlay.RemoveFavorite") + " · " + relativePath);
        Grid.SetColumn(remove, 1);
        remove.Click += (_, _) =>
        {
            _actions.RemoveFavoriteMod(relativePath);
            RenderGallery();
        };
        row.Children.Add(remove);
        return row;
    }

    // The heavy look's line above the list: the browsed Mod's place, whose Mods these are, and how many of them are enabled.
    private Grid ListHead(string whose, int index, int count, int enabled)
    {
        var head = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 4, 0, 1) };
        AutomationProperties.SetAutomationId(head, "OverlayModListHead");
        foreach (GridLength width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var place = new Border
        {
            BorderBrush = Look.MarkedBrush, BorderThickness = new Thickness(1), Padding = new Thickness(5, 2, 5, 1), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = (index < 0 ? "–" : (index + 1).ToString("00")) + "/" + count.ToString("00"), FontSize = 11, FontFamily = OverlayConsole.Lettering,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Look.MarkedBrush
            }
        };
        var name = new TextBlock { Text = whose, FontSize = 12, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush, VerticalAlignment = VerticalAlignment.Center };
        var line = new Border { Height = 5, BorderBrush = Look.EdgeBrush, BorderThickness = new Thickness(0, 1, 1, 0), Margin = new Thickness(0, 5, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var used = new TextBlock { Text = T("Overlay.EnabledCount", enabled), FontSize = 12, Foreground = TextBrush, Opacity = .85, VerticalAlignment = VerticalAlignment.Center };
        FrameworkElement[] parts = [place, name, line, used];
        for (int column = 0; column < parts.Length; column++)
        {
            Grid.SetColumn(parts[column], column);
            head.Children.Add(parts[column]);
        }
        return head;
    }

    // The heavy look has a box before the state, with a mark in it while the Mod is enabled.
    private Grid CheckedState(bool on, string state)
    {
        var line = new Grid { ColumnSpacing = 7, Margin = new Thickness(0, 2, 0, 0) };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var box = new Border { Width = 12, Height = 12, BorderThickness = new Thickness(1), BorderBrush = Look.EdgeBrush, Background = ElementBrush, VerticalAlignment = VerticalAlignment.Center };
        if (on)
        {
            box.BorderBrush = Look.MarkedBrush;
            box.Child = new Microsoft.UI.Xaml.Shapes.Rectangle { Width = 5, Height = 5, Fill = Look.MarkedBrush, RenderTransform = new RotateTransform { Angle = 45, CenterX = 2.5, CenterY = 2.5 } };
        }
        line.Children.Add(box);
        var text = new TextBlock { Text = state, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush, Opacity = on ? .85 : .65, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(text, 1);
        line.Children.Add(text);
        return line;
    }

    // One Mod: its picture (or a placeholder), its name, and whether it is browsed and enabled; its star beside it.
    private Grid ModRow(ShortcutModOption option, bool browsing, bool enabled, bool withCharacter, bool starred, int generation, string? kind = null, int number = 0)
    {
        string name = OverlayModGallery.NameOf(option.Label), character = OverlayModGallery.CharacterOf(option.Label);
        string title = withCharacter && character.Length > 0 ? character + " · " + name : name;
        string state = enabled ? T("Overlay.ModStateEnabled") : T("Overlay.ModStateNotEnabled");
        if (browsing) state = T("Overlay.ModStateBrowsing") + " · " + state;
        if (kind is not null) state += " · " + kind;

        var picture = new Border
        {
            Width = ModPictureWidth, Height = ModPictureHeight, CornerRadius = Look.PictureCorner, Background = ElementBrush, Tag = option.Path,
            Child = new FontIcon { Glyph = "\uE8B9", FontSize = 18, Foreground = TextBrush, Opacity = .55 }
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = browsing && Look.MarkedBrush is { } marked ? marked : TextBrush,
            FontWeight = browsing ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
        });
        if (Look.Style is OverlayStyle.Heavy)
            text.Children.Add(CheckedState(enabled, state));
        else
            text.Children.Add(new TextBlock { Text = state, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush, Opacity = enabled ? .8 : .6 });
        var layout = new Grid { ColumnSpacing = 10 };
        int first = 0;
        if (number > 0 && Look.Style is OverlayStyle.Heavy)
        {
            first = 1;
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.Children.Add(new Border
            {
                Width = 24, Margin = new Thickness(-3, 0, 0, 0), BorderBrush = Look.EdgeBrush, BorderThickness = new Thickness(0, 0, 1, 0),
                Child = new TextBlock
                {
                    Text = number.ToString("00"), FontSize = 11, FontFamily = OverlayConsole.Lettering, Opacity = browsing ? 1 : .65,
                    Foreground = browsing ? Look.MarkedBrush : TextBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            });
        }
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(picture, first);
        layout.Children.Add(picture);
        if (browsing && Look.Style is OverlayStyle.Heavy)
        {
            // Two corners around the picture; on a canvas, which does not cut what is outside it.
            var corners = new Canvas { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            corners.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = OverlayConsole.Drawing(FormattableString.Invariant(
                    $"M-3 6V-3H6M{ModPictureWidth - 6} {ModPictureHeight + 3}H{ModPictureWidth + 3}V{ModPictureHeight - 6}")),
                Stroke = Look.AccentBrush, StrokeThickness = 1.5
            });
            Grid.SetColumn(corners, first);
            layout.Children.Add(corners);
        }
        Grid.SetColumn(text, first + 1);
        layout.Children.Add(text);

        var button = new Button
        {
            Content = layout, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Foreground = TextBrush, AllowFocusOnInteraction = false, Style = SecondaryButton, Padding = new Thickness(6, 5, 8, 5)
        };
        Look.MarkRow(button, browsing);
        AutomationProperties.SetAutomationId(button, "OverlayModItem");
        AutomationProperties.SetName(button, title);
        AutomationProperties.SetHelpText(button, state);
        ToolTipService.SetToolTip(button, option.Label + "\n" + state);
        button.Click += (_, _) =>
        {
            if (!ReferenceEquals(_shortcuts.SelectedMod, option)) _shortcuts.SelectedMod = option;
        };

        // Pictures are read only for rows scrolled into view, once each.
        bool requested = false;
        picture.EffectiveViewportChanged += async (_, args) =>
        {
            Windows.Foundation.Rect viewport = args.EffectiveViewport;
            if (requested || viewport.Width <= 0 || viewport.Height <= 0 || viewport.Bottom < 0 || viewport.Top > picture.ActualHeight) return;
            requested = true;
            await ShowModPictureAsync(picture, option.Path, generation);
        };

        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(button);
        string starText = T(starred ? "Overlay.Unstar" : "Overlay.Star");
        var star = new Button
        {
            Content = starred ? "★" : "☆", Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 14, VerticalAlignment = VerticalAlignment.Stretch
        };
        AutomationProperties.SetAutomationId(star, "OverlayModFavorite");
        AutomationProperties.SetName(star, starText + " · " + title);
        ToolTipService.SetToolTip(star, starText);
        Grid.SetColumn(star, 1);
        star.Click += (_, _) =>
        {
            _actions.ToggleFavoriteMod(option.Label);
            RenderGallery();
        };
        row.Children.Add(star);
        return row;
    }

    private async Task ShowModPictureAsync(Border host, string modPath, int generation)
    {
        try
        {
            if (!_modPictures.TryGetValue(modPath, out ImageSource? source))
            {
                source = await _actions.LoadModPictureAsync(modPath, ModPictureWidth * 2);
                _modPictures[modPath] = source;
            }
            // A late picture belongs to the list it was asked for: by now the page may show another character.
            if (source is null || generation != _galleryGeneration || !Equals(host.Tag, modPath)) return;
            var image = new Image { Source = source, Stretch = Stretch.UniformToFill };
            AutomationProperties.SetAutomationId(image, "OverlayModPicture");
            host.Child = image;
        }
        catch (Exception exception) { _actions.LogIssue("Overlay Mod picture", exception); }
    }
}
