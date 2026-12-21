using IntegratedModManager.Core.Presets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// OV-26: the Presets page lists the repository's combination presets below the Mod's own state slots, so a saved set
// can be found in game. A card shows its picture, how many Mods and values it holds, what applying it would change
// and which of its Mods are gone. Opening a card only previews: nothing is written. Applying from the overlay comes
// later (OV-27…OV-29); until then the Apply button is shown disabled and says where to restore it.
internal sealed partial class ShortcutOverlayController
{
    private const int CombinationPictureWidth = 72, CombinationPictureHeight = 44;
    private TextBlock? _combinationHeader;
    private StackPanel? _combinationList;
    private string _combinationSignature = string.Empty;
    // The card whose Mods are listed; kept while the app runs.
    private string? _combinationOpened;

    private void AddCombinationSection(StackPanel panel)
    {
        _combinationHeader = new TextBlock { FontSize = 12, Foreground = TextBrush, Opacity = .8, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(_combinationHeader, "OverlayCombinationHeader");
        Border header = Label(_combinationHeader);
        header.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(header);
        _combinationList = new StackPanel { Spacing = 4 };
        panel.Children.Add(_combinationList);
        _combinationSignature = string.Empty;
    }

    private void UpdateCombinationSection()
    {
        if (_combinationHeader is null || _combinationList is null) return;
        IReadOnlyList<OverlayCombinationPreset> presets = _actions.CombinationPresets();
        string signature = _combinationOpened + "#" + string.Join("|", presets.Select(preset =>
            $"{preset.Id}/{preset.Name}/{preset.PreviewFile}/{preset.Preview.Match}/{preset.Preview.ModCount}/{preset.Preview.ValueCount}/"
            + string.Join(",", preset.Preview.Missing) + "/" + string.Join(",", preset.Preview.ToEnable) + "/" + string.Join(",", preset.Preview.ToDisable)));
        if (signature == _combinationSignature) return;
        _combinationSignature = signature;
        _combinationHeader.Text = presets.Count == 0
            ? T("Overlay.CombinationsNone", T("ShortcutPanel.SavePreset"), T("Overlay.SaveCombinationPreset"))
            : T("Overlay.CombinationsHeader", presets.Count);
        _combinationList.Children.Clear();
        foreach (OverlayCombinationPreset preset in presets)
        {
            _combinationList.Children.Add(CombinationCard(preset));
            if (preset.Id == _combinationOpened) _combinationList.Children.Add(CombinationDetails(preset));
        }
        QueueFit();
    }

    // What the card says under the name: the counts, then the one line that matters most.
    private string CombinationState(CombinationPresetPreview preview) =>
        preview.Missing.Count > 0 ? T("Overlay.CombinationMissing", preview.Missing.Count)
        : preview.Match switch
        {
            CombinationMatch.Current => T("Overlay.CombinationCurrent"),
            CombinationMatch.ModsMatchValuesUnchecked => T("Overlay.CombinationModsMatch"),
            CombinationMatch.Unknown => T("Overlay.CombinationChangesUnknown"),
            _ => T("Overlay.CombinationChanges", preview.ToEnable.Count, preview.ToDisable.Count)
        };

    private Button CombinationCard(OverlayCombinationPreset preset)
    {
        CombinationPresetPreview preview = preset.Preview;
        bool current = preview.Match == CombinationMatch.Current;
        string counts = T("Overlay.CombinationCounts", preview.ModCount, preview.ValueCount), state = CombinationState(preview);

        var picture = new Border
        {
            Width = CombinationPictureWidth, Height = CombinationPictureHeight, CornerRadius = new CornerRadius(4), Background = ElementBrush,
            Child = (UIElement?)_actions.CreatePresetPreviewImage(preset.PreviewFile, CombinationPictureWidth, CombinationPictureHeight)
                ?? new FontIcon { Glyph = "\uE8B9", FontSize = 18, Foreground = TextBrush, Opacity = .55 }
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = current ? "● " + preset.Name : preset.Name, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush,
            FontWeight = current ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal
        });
        text.Children.Add(new TextBlock { Text = counts, FontSize = 12, Foreground = TextBrush, Opacity = .8 });
        // A missing Mod is marked with a sign, not a colour: the overlay's text colour is the user's.
        text.Children.Add(new TextBlock
        {
            Text = preview.Missing.Count > 0 ? "⚠ " + state : state, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Opacity = preview.Missing.Count > 0 ? 1 : .8, Foreground = TextBrush
        });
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
            BorderThickness = new Thickness(current ? 2 : 1)
        };
        AutomationProperties.SetAutomationId(button, "OverlayCombinationItem");
        AutomationProperties.SetName(button, preset.Name);
        AutomationProperties.SetHelpText(button, counts + " · " + state);
        // Opening a card lists its Mods; a second click closes it. Only reads.
        button.Click += (_, _) =>
        {
            _combinationOpened = _combinationOpened == preset.Id ? null : preset.Id;
            UpdateCombinationSection();
        };
        return button;
    }

    private Border CombinationDetails(OverlayCombinationPreset preset)
    {
        CombinationPresetPreview preview = preset.Preview;
        var details = new StackPanel { Spacing = 3 };
        AutomationProperties.SetAutomationId(details, "OverlayCombinationDetails");
        foreach (string mod in preset.Mods)
        {
            bool missing = preview.Missing.Contains(mod, StringComparer.OrdinalIgnoreCase);
            string? status = missing ? T("Overlay.CombinationModMissing")
                : preview.Match == CombinationMatch.Unknown ? null
                : preview.ToEnable.Contains(mod, StringComparer.OrdinalIgnoreCase) ? T("Overlay.CombinationModWillEnable")
                : T("Overlay.ModStateEnabled");
            var line = new TextBlock
            {
                Text = (missing ? "⚠ " : string.Empty) + (status is null ? mod : mod + " · " + status), FontSize = 12,
                TextWrapping = TextWrapping.Wrap, Foreground = TextBrush
            };
            AutomationProperties.SetAutomationId(line, "OverlayCombinationMod");
            details.Children.Add(line);
        }
        if (preview.ToDisable.Count > 0)
        {
            details.Children.Add(new TextBlock
            {
                Text = T("Overlay.CombinationWillDisable", string.Join(", ", preview.ToDisable)), FontSize = 12,
                TextWrapping = TextWrapping.Wrap, Foreground = TextBrush, Opacity = .85
            });
        }
        // Not offered in the overlay yet: shown, disabled, with where to do it instead.
        var apply = new Button
        {
            Content = T("Overlay.CombinationApply"), IsEnabled = false, Style = SecondaryButton, Foreground = TextBrush,
            AllowFocusOnInteraction = false, Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(0, 4, 0, 0)
        };
        AutomationProperties.SetAutomationId(apply, "OverlayCombinationApply");
        AutomationProperties.SetHelpText(apply, T("Overlay.CombinationApplyLater"));
        details.Children.Add(apply);
        details.Children.Add(new TextBlock
        {
            Text = T("Overlay.CombinationApplyLater"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush, Opacity = .75
        });
        return new Border
        {
            Child = details, Background = ElementBrush, CornerRadius = (CornerRadius)Application.Current.Resources["ControlCornerRadius"],
            Padding = new Thickness(10, 6, 10, 8)
        };
    }
}
