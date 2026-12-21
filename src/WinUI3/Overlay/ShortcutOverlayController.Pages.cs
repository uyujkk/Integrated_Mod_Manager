using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>The overlay's pages (OV-03): the Mods, the presets (state slots) and the keys, below the controls.</summary>
internal enum OverlayPage
{
    Mods,
    Presets,
    Keys
}

// OV-03: the Mod, the window and sending stay at the top; below them one page at a time, so finding a preset in game
// does not mean scrolling past every key. Each page scrolls on its own and keeps its place while another is shown.
// Switching pages never touches the chosen window, sending, the compact view or click-through, and never takes the
// keyboard from the game.
internal sealed partial class ShortcutOverlayController
{
    private SelectorBar? _pageBar;
    private readonly Dictionary<OverlayPage, ScrollViewer> _pages = [];
    private readonly Dictionary<OverlayPage, double> _pageOffsets = [];
    // Kept while the app runs, also across a language rebuild; the keys first, as before the pages.
    private OverlayPage _page = OverlayPage.Keys;
    private StackPanel? _modsPanel;
    private string _modsSignature = string.Empty;

    /// <summary>The page the overlay shows.</summary>
    public OverlayPage Page => _page;

    private SelectorBar BuildPageBar()
    {
        var bar = new SelectorBar { AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(bar, "OverlayPageBar");
        foreach ((OverlayPage page, string text, string id) in new[]
        {
            (OverlayPage.Mods, T("Overlay.PageMods"), "OverlayModsTab"),
            (OverlayPage.Presets, T("Overlay.PagePresets"), "OverlayPresetsTab"),
            (OverlayPage.Keys, T("Overlay.PageKeys"), "OverlayKeysTab")
        })
        {
            var item = new SelectorBarItem { Text = text, Tag = page, AllowFocusOnInteraction = false, Foreground = TextBrush };
            AutomationProperties.SetAutomationId(item, id);
            bar.Items.Add(item);
        }
        bar.SelectionChanged += (_, _) =>
        {
            if (_syncing || bar.SelectedItem?.Tag is not OverlayPage page || page == _page) return;
            ShowPage(page);
        };
        _pageBar = bar;
        return bar;
    }

    // A page's scrolling area; only the shown page is visible.
    private ScrollViewer AddPage(Grid host, OverlayPage page, FrameworkElement content, string automationId)
    {
        var scroll = new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Visibility = page == _page ? Visibility.Visible : Visibility.Collapsed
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
        if (_pages.TryGetValue(_page, out ScrollViewer? leaving)) _pageOffsets[_page] = leaving.VerticalOffset;
        _page = page;
        foreach ((OverlayPage key, ScrollViewer scroll) in _pages)
            scroll.Visibility = key == page ? Visibility.Visible : Visibility.Collapsed;
        SelectPageItem();
        if (page != OverlayPage.Mods) EndGallerySearch();
        ApplyPictureWidth();
        // A page that was collapsed has no extent until the next layout; scroll it back after that.
        if (_pages.TryGetValue(page, out ScrollViewer? shown) && _pageOffsets.TryGetValue(page, out double offset) && offset > 0)
            _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => shown.ChangeView(null, offset, null, true));
        QueueFit();
    }

    private void SelectPageItem()
    {
        if (_pageBar is null) return;
        SelectorBarItem? item = _pageBar.Items.FirstOrDefault(candidate => candidate.Tag is OverlayPage page && page == _page);
        if (ReferenceEquals(_pageBar.SelectedItem, item)) return;
        bool syncing = _syncing;
        _syncing = true;
        try { _pageBar.SelectedItem = item; }
        finally { _syncing = syncing; }
    }

    // Slot pictures widen the panel, but only while the Presets page shows them.
    private void ApplyPictureWidth() => Window?.SetPictureWidth(_slotPicturesShown && _page == OverlayPage.Presets ? PictureModeWidth : null);

    // What the shown page holds: the window is as tall as the controls, this and the footer (QueueFit).
    private FrameworkElement? ShownPageContent => _pages.TryGetValue(_page, out ScrollViewer? scroll) ? scroll.Content as FrameworkElement : null;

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
    private StackPanel? _galleryCheck;
    private bool _modToggleBusy;
    private string? _modToggleFor;
    private string? _galleryCharacter;
    private string? _galleryFollowedMod;
    private string _gallerySearch = string.Empty;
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

        // The Mod being browsed, whether it is enabled, and its folder.
        var details = new Grid { ColumnSpacing = 6 };
        details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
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
            Content = T("Overlay.OpenModFolder"), Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), FontSize = 12
        };
        AutomationProperties.SetAutomationId(open, "OverlayModOpenFolder");
        Grid.SetColumn(open, 2);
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
        IReadOnlyList<ShortcutModOption> shown = OverlayModGallery.Select(all, option => option.Label, _galleryCharacter, _gallerySearch);
        bool[] enabled = shown.Select(_actions.IsModDeployed).ToArray();
        bool currentEnabled = current is not null && _actions.IsModDeployed(current);
        bool currentReplaces = current is not null && _actions.ReplacesOnEnable(current);
        string signature = string.Join("|", characters) + "#" + _galleryCharacter + "#" + _gallerySearch + "#" + current?.Path + currentEnabled + currentReplaces + "#"
            + string.Join("|", shown.Select((option, index) => (enabled[index] ? "+" : "-") + option.Label));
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
            _galleryCharacterBox.SelectedItem = searching ? null : characters.FirstOrDefault(
                character => string.Equals(character, _galleryCharacter, StringComparison.OrdinalIgnoreCase));
            _galleryCharacterBox.IsEnabled = characters.Count > 0;
        }
        finally { _syncing = syncing; }

        _galleryDetails.Text = current is null ? T("Overlay.ModsChooseOne")
            : T("Overlay.ModShownDetail", current.Label, currentEnabled ? T("Overlay.ModStateEnabled") : T("Overlay.ModStateNotEnabled"));
        _galleryOpenFolder.IsEnabled = current is not null;
        UpdateModToggleButton(current, currentEnabled);
        // A check or result belongs to the Mod it was made for, or to the character whose look it restores.
        if (_modToggleFor is not null && !string.Equals(current?.Path, _modToggleFor, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(RestoreKey(_galleryCharacter), _modToggleFor, StringComparison.OrdinalIgnoreCase)) HideModCheck();

        int generation = ++_galleryGeneration;
        _modsPanel.Children.Clear();
        if (shown.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = all.Length == 0 ? T("Overlay.ModsPageEmpty") : T("Overlay.ModSearchNoMatch", _gallerySearch.Trim()),
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush
            };
            AutomationProperties.SetAutomationId(empty, "OverlayModsEmptyText");
            Border label = Label(empty);
            label.Padding = new Thickness(12, 10, 12, 10);
            _modsPanel.Children.Add(label);
        }
        for (int index = 0; index < shown.Count; index++)
            _modsPanel.Children.Add(ModRow(shown[index], ReferenceEquals(shown[index], current), enabled[index], searching, generation));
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
    private async Task BeginModToggleAsync()
    {
        if (_galleryCurrent is not { } current || _modToggleBusy) return;
        SetModToggleBusy(true);
        try
        {
            ShowModCheck(current.Path, [T("Overlay.ToggleChecking")], null);
            OverlayModToggleCheck check = await _actions.CheckModToggleAsync(current.Path);
            // The browsed Mod changed while reading: this check is for another one.
            if (!string.Equals(_galleryCurrent?.Path, current.Path, StringComparison.OrdinalIgnoreCase)) return;
            if (check.CanRun && check.Lines.Count == 0)
            {
                await RunModToggleAsync(current.Path, OverlayModGallery.NameOf(Path.GetFileName(current.Path)), check);
                return;
            }
            ShowModCheck(current.Path, [check.Title, .. check.Lines], check);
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
        string message;
        SetModToggleBusy(true);
        try
        {
            ShowModCheck(key, [T("Overlay.ToggleRunning", name)], null);
            message = await _actions.RunModToggleAsync(check);
        }
        finally { SetModToggleBusy(false); }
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
            Child = text, Background = ElementBrush, CornerRadius = (CornerRadius)Application.Current.Resources["ControlCornerRadius"],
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
                    Content = T(check.Restores ? "Overlay.RestoreConfirm" : check.Replaces ? "Overlay.ToggleConfirmReplace"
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
                if (check is { CanRun: true }) ShowModCheck(modPath, [T("Overlay.ToggleCancelled")], null);
                else HideModCheck();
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
        if (_galleryCheck is null) return;
        _galleryCheck.Children.Clear();
        _galleryCheck.Visibility = Visibility.Collapsed;
        QueueFit();
    }

    // One Mod: its picture (or a placeholder), its name, and whether it is browsed and enabled.
    private Button ModRow(ShortcutModOption option, bool browsing, bool enabled, bool withCharacter, int generation)
    {
        string name = OverlayModGallery.NameOf(option.Label), character = OverlayModGallery.CharacterOf(option.Label);
        string title = withCharacter && character.Length > 0 ? character + " · " + name : name;
        string state = enabled ? T("Overlay.ModStateEnabled") : T("Overlay.ModStateNotEnabled");
        if (browsing) state = T("Overlay.ModStateBrowsing") + " · " + state;

        var picture = new Border
        {
            Width = ModPictureWidth, Height = ModPictureHeight, CornerRadius = new CornerRadius(4), Background = ElementBrush, Tag = option.Path,
            Child = new FontIcon { Glyph = "\uE8B9", FontSize = 18, Foreground = TextBrush, Opacity = .55 }
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = title, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush,
            FontWeight = browsing ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
        });
        text.Children.Add(new TextBlock { Text = state, FontSize = 12, Foreground = TextBrush, Opacity = enabled ? .8 : .6 });
        var layout = new Grid { ColumnSpacing = 10 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.Children.Add(picture);
        Grid.SetColumn(text, 1);
        layout.Children.Add(text);

        var button = new Button
        {
            Content = layout, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Foreground = TextBrush, AllowFocusOnInteraction = false, Style = SecondaryButton, Padding = new Thickness(6, 5, 8, 5),
            BorderThickness = new Thickness(browsing ? 2 : 1)
        };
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
        return button;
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
