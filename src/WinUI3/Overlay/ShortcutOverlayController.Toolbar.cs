using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// OV-09: the overlay as one row, in its own title bar: the character with its Mod, where the Mod is in the list, previous
// and next, and the way back to the whole panel. A narrow row leaves out the less needed buttons, and what cannot be used
// now is disabled. It uses the Mods page's own steps and checks; when there is something to decide or to read, the whole
// panel comes for as long as that takes.
internal sealed partial class ShortcutOverlayController
{
    private Grid? _toolbar;
    private FrameworkElement? _titleHost;
    private TextBlock? _toolbarText, _toolbarPosition;
    private Button? _toolbarPrevious, _toolbarNext, _toolbarShuffle, _toolbarUndo, _toolbarRestore;
    private ToggleSwitch? _toolbarToggle;
    // The whole panel is shown for a check although the toolbar is on.
    private bool _toolbarSuspended;

    /// <summary>Whether the overlay is one row now.</summary>
    public bool ToolbarShown => _shortcuts.OverlayToolbar && !_toolbarSuspended;

    private Grid BuildToolbar()
    {
        _toolbarText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextStyle"], VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush
        };
        AutomationProperties.SetAutomationId(_toolbarText, "OverlayToolbarText");
        _toolbarPosition = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Foreground = TextBrush };
        AutomationProperties.SetAutomationId(_toolbarPosition, "OverlayToolbarPosition");
        _toolbarPrevious = ToolbarButton((char)0xE76B, T("Overlay.PreviousMod"), T("Overlay.StepHint"), "OverlayToolbarPrevious", () => StepModAsync(-1));
        _toolbarNext = ToolbarButton((char)0xE76C, T("Overlay.NextMod"), T("Overlay.StepHint"), "OverlayToolbarNext", () => StepModAsync(1));
        _toolbarShuffle = ToolbarButton((char)0xE8B1, T("Overlay.Shuffle"), T("Overlay.ShuffleHint"), "OverlayToolbarShuffle", ShuffleAsync);
        _toolbarUndo = ToolbarButton((char)0xE7A7, T("Overlay.UndoLast"), T("Overlay.UndoLastHint"), "OverlayToolbarUndo", BeginUndoLastAsync);
        var bar = new Grid { ColumnSpacing = 2, Visibility = Visibility.Collapsed };
        FrameworkElement[] parts = [WithTextShadow(_toolbarText), _toolbarPrevious, WithTextShadow(_toolbarPosition), _toolbarNext, _toolbarShuffle, _toolbarUndo];
        for (int column = 0; column < parts.Length; column++)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = column == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn(parts[column], column);
            bar.Children.Add(parts[column]);
        }
        // Its own width, so that the row does not move as the number grows.
        bar.ColumnDefinitions[2].MinWidth = OverlayLayoutPolicy.ToolbarPositionWidth;
        AutomationProperties.SetAutomationId(bar, "OverlayToolbar");
        _toolbar = bar;
        return bar;
    }

    private Button ToolbarButton(char glyph, string name, string hint, string id, Func<Task> action)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph.ToString(), FontSize = 12 }, Width = OverlayLayoutPolicy.ToolbarButtonWidth, Height = 32, Padding = new Thickness(0),
            Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetHelpText(button, hint);
        ToolTipService.SetToolTip(button, name + "\n" + hint);
        button.Click += async (_, _) => await action();
        return button;
    }

    // The way back to the whole panel, beside close as long as the row is shown.
    private Button BuildToolbarRestoreButton()
    {
        _toolbarRestore = ToolbarButton((char)0xE70D, T("OverlayView.ToolbarRestore"), T("OverlayView.ToolbarRestoreHint"), "OverlayToolbarRestore", () =>
        {
            _shortcuts.OverlayToolbar = false;
            return Task.CompletedTask;
        });
        _toolbarRestore.Visibility = Visibility.Collapsed;
        return _toolbarRestore;
    }

    private ToggleSwitch BuildToolbarToggle()
    {
        _toolbarToggle = new ToggleSwitch
        {
            Header = T("OverlayView.Toolbar"), IsOn = ToolbarShown, OnContent = T("Common.On"), OffContent = T("Common.Off")
        };
        ToolTipService.SetToolTip(_toolbarToggle, T("OverlayView.ToolbarHint"));
        AutomationProperties.SetAutomationId(_toolbarToggle, "OverlayToolbarToggle");
        AutomationProperties.SetName(_toolbarToggle, T("OverlayView.Toolbar"));
        _toolbarToggle.Toggled += (_, _) =>
        {
            if (_syncing || _toolbarToggle.IsOn == ToolbarShown) return;
            _moreFlyout?.Hide();
            bool on = _toolbarToggle.IsOn;
            _toolbarSuspended = false;
            if (_shortcuts.OverlayToolbar == on) ApplyToolbar();
            else _shortcuts.OverlayToolbar = on;
        };
        return _toolbarToggle;
    }

    // One row or the whole panel: the row takes the title's place, and the panel below is put away.
    private void ApplyToolbar()
    {
        if (_toolbar is null || _titleHost is null || _toolbarRestore is null) return;
        bool shown = ToolbarShown;
        if (shown)
        {
            EndGuide();
            EndGallerySearch();
            // The row steps through the character's Mods; a search or another list is not visible there.
            if (_galleryList != OverlayModList.Character || _gallerySearch.Length > 0)
            {
                _galleryList = OverlayModList.Character;
                if (_gallerySearchBox is not null) _gallerySearchBox.Text = string.Empty;
                _gallerySearch = string.Empty;
                RenderGallery();
            }
        }
        // Closer together in the row, for the character's name in a narrow panel.
        if (_titleBar is not null) _titleBar.ColumnSpacing = shown ? 4 : 8;
        _titleHost.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
        _toolbar.Visibility = _toolbarRestore.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (_toolbarToggle is not null)
        {
            bool syncing = _syncing;
            _syncing = true;
            try { _toolbarToggle.IsOn = shown; }
            finally { _syncing = syncing; }
        }
        ApplyPictureWidth();
        UpdateStatus();
        UpdateToolbar();
        ArrangeToolbar();
        Window?.SetToolbar(shown);
        QueueFit();
    }

    // What the row says and which of its buttons can be used, always as on the Mods page.
    private void UpdateToolbar()
    {
        if (_toolbar is null || _toolbarText is null || _toolbarPosition is null) return;
        string text = _galleryCurrent is { } current
            ? OverlayModGallery.CharacterOf(current.Label) + " · " + OverlayModGallery.NameOf(Path.GetFileName(current.Path))
            : _galleryCharacter ?? T("ShortcutPanel.SelectAMod");
        _toolbarText.Text = text;
        ToolTipService.SetToolTip(_toolbarText, _galleryCurrent?.Label ?? text);
        _toolbarPosition.Text = _galleryPosition?.Text ?? string.Empty;
        _toolbarPrevious!.IsEnabled = _galleryPrevious?.IsEnabled ?? false;
        _toolbarNext!.IsEnabled = _galleryNext?.IsEnabled ?? false;
        // A random Mod needs one to pick from.
        _toolbarShuffle!.IsEnabled = _galleryShown.Count > 0 && (_galleryShuffle?.IsEnabled ?? false);
        _toolbarUndo!.IsEnabled = _galleryUndo?.IsEnabled ?? false;
    }

    // The less needed buttons go as the row gets narrower; a failure's icon takes the place of one.
    private void ArrangeToolbar()
    {
        if (_titleBar is null || _moreButton is null || _ballButton is null || _toolbarShuffle is null || _toolbarUndo is null) return;
        int extras = !ToolbarShown ? int.MaxValue
            : OverlayLayoutPolicy.ToolbarExtras(_titleBar.ActualWidth, _statusButton is { Visibility: Visibility.Visible });
        _toolbarShuffle.Visibility = extras > 0 ? Visibility.Visible : Visibility.Collapsed;
        _toolbarUndo.Visibility = extras > 1 ? Visibility.Visible : Visibility.Collapsed;
        _moreButton.Visibility = extras > 2 ? Visibility.Visible : Visibility.Collapsed;
        _ballButton.Visibility = extras > 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Something to decide or to read: the whole panel, on the page that shows it.
    private void SuspendToolbar()
    {
        if (!ToolbarShown) return;
        _toolbarSuspended = true;
        ApplyToolbar();
    }

    // That is done: back to the row.
    private void ResumeToolbar()
    {
        if (!_toolbarSuspended) return;
        _toolbarSuspended = false;
        ApplyToolbar();
    }
}
