using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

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

    // The Mods page: every Mod of the repository, the one the overlay shows marked. Choosing one only shows its keys and
    // slots, like the Shortcuts page; nothing is deployed. A Mod that is not enabled says so.
    private void UpdateModsPage(ShortcutModOption[] all, ShortcutModOption? current)
    {
        if (_modsPanel is null) return;
        bool[] enabled = all.Select(_actions.IsModDeployed).ToArray();
        int currentIndex = Array.FindIndex(all, option => ReferenceEquals(option, current));
        string signature = currentIndex + "|" + string.Join("|", all.Select((option, index) => (enabled[index] ? "+" : "-") + option.Label));
        if (signature == _modsSignature) return;
        _modsSignature = signature;
        _modsPanel.Children.Clear();
        if (all.Length == 0)
        {
            var empty = new TextBlock { Text = T("Overlay.ModsPageEmpty"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush };
            AutomationProperties.SetAutomationId(empty, "OverlayModsEmptyText");
            Border label = Label(empty);
            label.Padding = new Thickness(12, 10, 12, 10);
            _modsPanel.Children.Add(label);
            return;
        }
        for (int index = 0; index < all.Length; index++)
        {
            ShortcutModOption option = all[index];
            string text = enabled[index] ? option.Label : T("Overlay.NotEnabledSuffix", option.Label);
            if (index == currentIndex) text = "● " + text;
            var button = new Button
            {
                Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Foreground = TextBrush, AllowFocusOnInteraction = false, Style = SecondaryButton,
                Opacity = enabled[index] ? 1 : .75
            };
            AutomationProperties.SetAutomationId(button, "OverlayModItem");
            AutomationProperties.SetName(button, text);
            ToolTipService.SetToolTip(button, text);
            button.Click += (_, _) =>
            {
                if (!ReferenceEquals(_shortcuts.SelectedMod, option)) _shortcuts.SelectedMod = option;
            };
            _modsPanel.Children.Add(button);
        }
        QueueFit();
    }
}
