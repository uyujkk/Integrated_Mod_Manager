using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// OV-30: the selected character's outfits, in a menu in the Mod card's heading. Applying one shows the combination
// restore's preview, reduced to this character, and runs that restore; the service works out what it leaves alone.
public sealed partial class WorkspacePage
{
    // The menu lists only the starred outfits (OV-31); until the page is left.
    private bool _outfitFavoritesOnly;

    private void OnCharacterOutfitsOpening(object? sender, object e) => FillOutfitMenu(CharacterOutfitsMenu);

    private void FillOutfitMenu(MenuFlyout menu)
    {
        menu.Items.Clear();
        if (_services.Workspace.Characters.Selected is not { } item || _services.Repositories.Selected is not { } repository) return;
        string character = item.Name;
        bool ready = !_services.Combinations.IsApplying && !_services.Slots.IsRestoring;
        IReadOnlyList<ModConfigurationProfile> outfits = _services.Outfits.For(character);
        foreach (ModConfigurationProfile outfit in outfits.Where(outfit => outfit.Favorite || !_outfitFavoritesOnly))
        {
            var entry = new MenuFlyoutSubItem { Text = (outfit.Favorite ? "★ " : string.Empty) + outfit.Name, IsEnabled = ready };
            AutomationProperties.SetAutomationId(entry, "OutfitMenuItem");
            AutomationProperties.SetName(entry, outfit.Name);
            if (_services.PresetPreviews.CreatePresetPreviewImage(outfit.PreviewFile, 32, 32)?.Source is { } picture) entry.Icon = new ImageIcon { Source = picture };
            entry.Items.Add(Item(outfit.IncludesPersistentState ? T("Outfits.ApplyWithValues") : T("Outfits.Apply"), "OutfitApply",
                () => ApplyOutfitAsync(repository, outfit, CombinationRestoreMode.Full)));
            if (outfit.IncludesPersistentState)
                entry.Items.Add(Item(T("Outfits.ApplyModsOnly"), "OutfitApplyModsOnly", () => ApplyOutfitAsync(repository, outfit, CombinationRestoreMode.ModsOnly)));
            entry.Items.Add(Item(T("Outfits.Update"), "OutfitUpdate", () => SaveOutfitAsync(repository, character, outfit)));
            entry.Items.Add(Item(outfit.Favorite ? T("Outfits.Unstar") : T("Outfits.Star"), "OutfitStar", () => { _services.Outfits.ToggleFavorite(outfit); return Task.CompletedTask; }));
            // Changing or clearing the picture never touches the outfit itself.
            var pictures = new MenuFlyoutSubItem { Text = T("PresetPreview.SetPreview") };
            AutomationProperties.SetAutomationId(pictures, "OutfitPicture");
            _services.PresetPreviews.AddPresetPreviewItems(pictures.Items, repository.Id, outfit.Id, outfit.PreviewFile, file => outfit.PreviewFile = file,
                () => ShowAppNotification(outfit.PreviewFile is null ? T("Outfits.PictureCleared", outfit.Name) : T("Outfits.PictureSet", outfit.Name)));
            entry.Items.Add(pictures);
            entry.Items.Add(new MenuFlyoutSeparator());
            entry.Items.Add(Item(T("Outfits.Delete"), "OutfitDelete", () => DeleteOutfitAsync(outfit)));
            menu.Items.Add(entry);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        MenuFlyoutItem save = Item(T("Outfits.SaveCurrent"), "OutfitSaveCurrent", () => SaveOutfitAsync(repository, character, null));
        save.IsEnabled = ready;
        menu.Items.Add(save);
        if (_outfitFavoritesOnly || outfits.Any(outfit => outfit.Favorite))
        {
            var starred = new ToggleMenuFlyoutItem { Text = T("Outfits.FavoritesOnly"), IsChecked = _outfitFavoritesOnly };
            AutomationProperties.SetAutomationId(starred, "OutfitFavoritesOnly");
            starred.Click += (_, _) => _outfitFavoritesOnly = starred.IsChecked;
            menu.Items.Add(starred);
        }

        MenuFlyoutItem Item(string text, string id, Func<Task> run)
        {
            var entry = new MenuFlyoutItem { Text = text };
            AutomationProperties.SetAutomationId(entry, id);
            entry.Click += async (_, _) =>
            {
                try { await run(); }
                catch (Exception ex) { _host.ReportUiActionFailure(id, ex); }
            };
            return entry;
        }
    }

    private async Task SaveOutfitAsync(WorkspaceRepository repository, string character, ModConfigurationProfile? existing)
    {
        IReadOnlyList<string> enabled;
        string userIni = CombinationUserIniTextBox.Text.Trim();
        try
        {
            enabled = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(repository.SourcePath, repository.TargetPath, _services.Install.OwnsCopy(repository)));
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Outfit capture", ex);
            await ShowMessageAsync(ex.Message, T("Outfits.NotSaved"));
            return;
        }
        var dialog = new OutfitDialog(_services, character, enabled, existing, userIni.Length > 0 && File.Exists(userIni));
        if (await _services.Dialogs.ShowAsync(dialog.Dialog) != ContentDialogResult.Primary || _services.IsClosing) return;
        if (!ReferenceEquals(_services.Repositories.Selected, repository)) return;
        _services.Combinations.SetBusy(true);
        try
        {
            ModConfigurationProfile saved = await _services.Outfits.SaveAsync(repository, character, dialog.Name, dialog.Mods, dialog.IncludeValues, userIni, existing);
            ShowAppNotification(T("Outfits.Saved", saved.Name, saved.ModRelativePaths.Count, saved.PersistentStates.Sum(state => state.Values.Count)));
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Outfit capture", ex);
            await ShowMessageAsync(ex.Message, T("Outfits.NotSaved"));
        }
        finally { _services.Combinations.SetBusy(false); }
    }

    private async Task ApplyOutfitAsync(WorkspaceRepository repository, ModConfigurationProfile outfit, CombinationRestoreMode mode)
    {
        string userIni = CombinationUserIniTextBox.Text.Trim();
        // Taking over external folders records them and shows the preview again, as for a combination preset.
        while (await RestorePlanOnceAsync(repository, outfit.Name, mode, outfit.PreviewFile, async () =>
        {
            OutfitApplyPlan plan = await _services.Outfits.PrepareAsync(outfit, repository, userIni, mode);
            return (plan.Restore, plan.Change);
        })) { }
    }

    private async Task DeleteOutfitAsync(ModConfigurationProfile outfit)
    {
        if (!await ShowDangerConfirmAsync(T("Outfits.DeleteConfirm", outfit.Name), T("Outfits.Delete"), T("Dialogs.Delete"))) return;
        _services.Outfits.Delete(outfit);
        ShowAppNotification(T("Outfits.Deleted", outfit.Name));
    }
}
