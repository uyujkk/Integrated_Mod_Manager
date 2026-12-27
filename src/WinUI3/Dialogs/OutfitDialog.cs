using IntegratedModManager.Core.Presets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Saving what a character wears as an outfit (OV-30), from the workspace or in the overlay: the name, the character's
/// enabled Mods, the enabled Mods of other folders that go with it, and whether to keep their loader values.
/// </summary>
internal sealed class OutfitDialog
{
    private readonly List<(string Mod, CheckBox Box)> _mods = [];
    private readonly TextBox _name;
    private readonly CheckBox _values;

    public ContentDialog Dialog { get; }
    public string Name => _name.Text.Trim();
    public IReadOnlyList<string> Mods => [.. _mods.Where(item => item.Box.IsChecked == true).Select(item => item.Mod)];
    public bool IncludeValues => _values.IsChecked == true;

    /// <param name="enabled">The Mods enabled now, "Folder\Mod".</param>
    /// <param name="existing">The outfit to update; null for a new one.</param>
    /// <param name="hasUserIni">The loader's file is known, so values can be read.</param>
    /// <param name="overlayRoot">Set when shown in the overlay, which is always dark.</param>
    public OutfitDialog(AppServices services, string character, IReadOnlyList<string> enabled, ModConfigurationProfile? existing, bool hasUserIni, XamlRoot? overlayRoot = null)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        _name = new TextBox { Header = T("Outfits.Name"), MaxLength = 120, Text = existing?.Name ?? string.Empty };
        AutomationProperties.SetAutomationId(_name, "OutfitNameBox");
        TextBlock error = DialogLayout.FieldError();
        var content = new StackPanel { Spacing = 8, MinWidth = 320 };
        content.Children.Add(_name);
        content.Children.Add(error);

        // A weapon or an effect that one of the character's outfits has is hers: checked already.
        var companions = services.Outfits.For(character).SelectMany(outfit => outfit.ModRelativePaths).ToHashSet(StringComparer.OrdinalIgnoreCase);
        ILookup<bool, string> groups = enabled.ToLookup(mod => string.Equals(CharacterOutfits.FolderOf(mod), character, StringComparison.OrdinalIgnoreCase));
        void Add(string heading, IEnumerable<string> mods, Func<string, bool> isChecked, Func<string, string> label, string empty)
        {
            content.Children.Add(new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            string[] list = [.. mods];
            if (list.Length == 0) content.Children.Add(new TextBlock { Text = empty, TextWrapping = TextWrapping.Wrap, Opacity = .7 });
            foreach (string mod in list)
            {
                var box = new CheckBox { Content = label(mod), IsChecked = isChecked(mod), MinHeight = 28 };
                AutomationProperties.SetAutomationId(box, "OutfitModCheckBox");
                box.Checked += (_, _) => Validate();
                box.Unchecked += (_, _) => Validate();
                _mods.Add((mod, box));
                content.Children.Add(box);
            }
        }
        Add(T("Outfits.OwnMods", character), groups[true], _ => true, mod => Path.GetFileName(mod), T("Outfits.NoOwnMods", character));
        Add(T("Outfits.OtherMods"), groups[false], companions.Contains, mod => mod.Replace("\\", " · "), T("Outfits.NoOtherMods"));

        _values = new CheckBox { Content = T("Outfits.IncludeValues"), IsEnabled = hasUserIni, IsChecked = hasUserIni && (existing?.IncludesPersistentState ?? true), Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetAutomationId(_values, "OutfitIncludeValuesCheckBox");
        content.Children.Add(_values);
        bool eff = services.Repositories.Selected?.IsEff == true;
        string valuesHint = hasUserIni ? T(eff ? "Eff.ValuesHint" : "Outfits.ValuesHint") : T(eff ? "Eff.NoValues" : "Outfits.NoUserIni");
        content.Children.Add(new TextBlock { Text = valuesHint, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .7 });

        Dialog = new ContentDialog
        {
            Title = existing is null ? T("Outfits.SaveTitle", character) : T("Outfits.UpdateTitle", existing.Name),
            Content = new ScrollViewer { Content = content, MaxHeight = 460, Padding = new Thickness(0, 0, 12, 0) },
            PrimaryButtonText = T("Common.Save"), CloseButtonText = T("Common.Cancel"), DefaultButton = ContentDialogButton.Primary
        };
        if (overlayRoot is not null)
        {
            Dialog.XamlRoot = overlayRoot;
            Dialog.RequestedTheme = ElementTheme.Dark;
        }
        _name.TextChanged += (_, _) => Validate();
        Dialog.Opened += (_, _) => _name.Focus(FocusState.Programmatic);
        Validate();

        void Validate()
        {
            bool taken = services.Outfits.IsNameTaken(character, _name.Text, existing?.Id);
            error.Text = taken ? T("Outfits.NameTaken", character) : string.Empty;
            Dialog!.IsPrimaryButtonEnabled = _name.Text.Trim().Length > 0 && !taken && _mods.Any(item => item.Box.IsChecked == true);
        }
    }
}
