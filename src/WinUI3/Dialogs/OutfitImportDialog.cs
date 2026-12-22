using IntegratedModManager.Core.Presets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Importing an outfit file (OV-32): for which character, under which name, and which of its Mods this repository does not
/// have. A taken name cannot be confirmed, so nothing is ever replaced.
/// </summary>
internal static class OutfitImportDialog
{
    /// <param name="characters">The repository's character folders.</param>
    /// <param name="available">The repository's Mods, "Folder\Mod".</param>
    /// <returns>The character, the name and what the file becomes for it; null when cancelled.</returns>
    public static async Task<(string Character, string Name, OutfitSharePreview Preview)?> ShowAsync(AppServices services, OutfitShareFile file,
        IReadOnlyList<string> characters, string suggested, IReadOnlyList<string> available, string? game, double windowHeight)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        var target = new ComboBox { Header = T("OutfitShare.Character"), HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = characters, SelectedItem = suggested };
        AutomationProperties.SetAutomationId(target, "OutfitImportCharacter");
        var name = new TextBox { Header = T("Outfits.Name"), MaxLength = 120 };
        AutomationProperties.SetAutomationId(name, "OutfitNameBox");
        TextBlock error = DialogLayout.FieldError();
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(summary, "OutfitImportSummary");
        var otherGame = new InfoBar { Severity = InfoBarSeverity.Warning, IsClosable = false, Message = T("PresetShare.OtherGame", file.Game, game) };
        var missing = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(missing, "OutfitImportMissing");
        var content = new StackPanel { Spacing = 10, MinWidth = 340, MaxWidth = 560 };
        foreach (UIElement part in new UIElement[] { otherGame, target, name, error, summary, missing }) content.Children.Add(part);
        var dialog = new ContentDialog
        {
            Title = T("OutfitShare.ImportTitle", file.Name),
            Content = new ScrollViewer { Content = content, MaxHeight = Math.Max(220, windowHeight - 260), Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = T("OutfitShare.ImportButton"), CloseButtonText = T("Common.Cancel"), DefaultButton = ContentDialogButton.Primary
        };
        OutfitSharePreview preview = null!;
        bool named = false;
        target.SelectionChanged += (_, _) => ForCharacter();
        name.TextChanged += (_, _) => { named = named || name.FocusState != FocusState.Unfocused; Validate(); };
        ForCharacter();
        return await services.Dialogs.ShowAsync(dialog) == ContentDialogResult.Primary && target.SelectedItem is string chosen
            ? (chosen, name.Text.Trim(), preview) : null;

        void ForCharacter()
        {
            if (target.SelectedItem is not string character) { Validate(); return; }
            preview = OutfitShareService.Preview(file, character, available, game);
            otherGame.IsOpen = !preview.SameGame;
            otherGame.Visibility = preview.SameGame ? Visibility.Collapsed : Visibility.Visible;
            summary.Text = T("OutfitShare.Summary", preview.Mods.Count, preview.Mods.Count - preview.Missing.Count, preview.Mods.Sum(mod => mod.Values.Count));
            missing.Text = preview.Missing.Count == 0 ? string.Empty : T("OutfitShare.Missing", string.Join("\n", preview.Missing.Take(30)));
            // A free name for this character, until the user typed one.
            if (!named) name.Text = services.Outfits.UniqueName(character, file.Name);
            Validate();
        }

        void Validate()
        {
            string? character = target.SelectedItem as string;
            bool taken = character is not null && services.Outfits.IsNameTaken(character, name.Text);
            error.Text = taken ? T("Outfits.NameTaken", character) : string.Empty;
            dialog.IsPrimaryButtonEnabled = character is not null && name.Text.Trim().Length > 0 && !taken;
        }
    }
}
