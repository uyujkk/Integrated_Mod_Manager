using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// OV-30: a character's outfits on the overlay's Mods page. Applying one changes the Mods only: its values go into the
// loader's file, which the running game would write over, so they are restored in the main window with the game closed.
internal sealed partial class ShortcutPanelService
{
    IReadOnlyList<OverlayOutfit> IShortcutOverlayActions.Outfits(string character)
    {
        if (_services.Repositories.Selected is not { } repository) return [];
        // Not compared until the game folder was read.
        return [.. _services.Outfits.For(character).Select(outfit =>
        {
            CharacterOutfitChange change = _services.Outfits.Compare(outfit, repository, _shortcutDeployedMods ?? []);
            return new OverlayOutfit(outfit.Id, outfit.Name, _shortcutDeployedMods is not null && change.IsCurrent, change.Missing.Count,
                outfit.Favorite, outfit.PreviewFile);
        })];
    }

    async Task<OverlayModToggleCheck> IShortcutOverlayActions.CheckOutfitAsync(string outfitId)
    {
        ModConfigurationProfile? outfit = _services.Outfits.Items.FirstOrDefault(item => item.Id == outfitId);
        if (outfit is null || _services.Repositories.Selected is not { } repository || outfit.RepositoryId != repository.Id)
            return new(true, T("Overlay.ToggleContextChanged"), [], false, null);
        string title = T("Outfits.CheckTitle", outfit.Name);
        OutfitApplyPlan plan = await _services.Outfits.PrepareAsync(outfit, repository, string.Empty, CombinationRestoreMode.ModsOnly);
        CharacterOutfitChange change = plan.Change;
        if (change.IsCurrent) return new(true, title, [T("Outfits.AlreadyWorn")], false, null);

        string separator = T("Common.ListSeparator");
        var lines = new List<string>();
        if (change.Missing.Count > 0) lines.Add(T("Outfits.WillMiss", string.Join(separator, change.Missing)));
        // What blocks it besides Mods that are gone, which the line above names.
        foreach (CombinationPreviewIssue issue in plan.Restore.Preview.Issues.Where(issue => issue.Code != CombinationPreviewIssueCode.MissingMod))
            lines.Add(CombinationRestoreDialog.IssueText(_services, issue.Code) + (issue.Subject.Length > 0 ? " · " + issue.Subject : string.Empty));
        if (change.Enable.Count > 0) lines.Add(T("Outfits.WillEnable", string.Join(separator, change.Enable.Select(OverlayModGallery.NameOf))));
        if (change.Disable.Count > 0) lines.Add(T("Outfits.WillDisable", string.Join(separator, change.Disable.Select(OverlayModGallery.NameOf))));
        foreach (SharedOutfitMod shared in change.Shared)
            lines.Add(shared.Kept ? T("Outfits.WillKeepShared", OverlayModGallery.NameOf(shared.Mod), string.Join(separator, shared.Characters))
                : T("Outfits.WillUseShared", OverlayModGallery.NameOf(shared.Mod), string.Join(separator, shared.Characters)));
        bool plain = change.Shared.Count == 0;
        string? note = null;
        if (plan.Restore.Preview.CanRestore && _services.ShellSettings.EnableConflictDetection)
        {
            CombinationConflicts conflicts = await _services.CombinationRestore.FindConflictsAsync(plan.Restore);
            plain &= OnlySharedKeys(conflicts.Files, conflicts.Ini.Select(item => item.Summary));
            note = SharedKeysNote(conflicts.Ini.Select(item => item.Summary));
            foreach ((string heading, IReadOnlyList<string> found) in _services.Install.ConflictSections(conflicts.Files, conflicts.Ini))
            {
                lines.Add(heading);
                lines.AddRange(found.Take(OverlayConflictLines).Select(line => "• " + line));
                if (found.Count > OverlayConflictLines) lines.Add(T("Overlay.ToggleMore", found.Count - OverlayConflictLines));
            }
        }
        if (outfit.IncludesPersistentState && outfit.PersistentStates.Any(state => state.Values.Count > 0)) lines.Add(T("Outfits.ValuesInMainWindow"));
        return new(true, title, lines, plan.Restore.Preview.CanRestore, plan, NothingToDecide: plain, Wears: true, Note: note);
    }

    private async Task<ModToggleOutcome> RunOutfitAsync(OutfitApplyPlan plan, string? note)
    {
        WorkspaceRepository repository = plan.Restore.Repository;
        if (_services.Combinations.IsApplying || _services.Slots.IsRestoring
            || _services.DeploymentGate.TryEnter(new DeploymentContext("outfit", repository.Id, repository.TargetPath, null, plan.Outfit.Character)) is not { } lease)
            return new(false, Message: T("Overlay.ToggleBusy"));
        using (lease)
        {
            _services.Combinations.SetBusy(true);
            try
            {
                CombinationRestoreOutcome outcome = await _services.CombinationRestore.RunAsync(plan.Restore);
                string text = outcome.Errors.Count > 0 ? string.Join("\n", outcome.Errors)
                    : T(RefreshesAfterSwitch ? "Outfits.AppliedRefreshing" : "Outfits.AppliedInGame", plan.Outfit.Name, plan.Change.Enable.Count, plan.Change.Disable.Count)
                        + (outcome.RecordsNote.Length > 0 ? "\n" + outcome.RecordsNote : string.Empty)
                        + (note is null ? string.Empty : "\n" + note);
                if (!_services.IsClosing) _shortcuts.StatusText = text;
                // The workspace's lists read the loader folder again.
                _services.ModToggle.NotifyDeployedElsewhere(repository.TargetPath);
                return new(true, Message: text, Undone: outcome.Errors.Count == 0);
            }
            finally
            {
                if (!_services.IsClosing)
                {
                    _services.Combinations.SetBusy(false);
                    RefreshShortcutOverlay();
                }
            }
        }
    }

    private ModConfigurationProfile? OutfitById(string id) => _services.Outfits.Items.FirstOrDefault(outfit => outfit.Id == id);

    void IShortcutOverlayActions.ToggleOutfitFavorite(string outfitId)
    {
        if (OutfitById(outfitId) is not { } outfit) return;
        _services.Outfits.ToggleFavorite(outfit);
        RefreshShortcutOverlay();
    }

    async Task IShortcutOverlayActions.PictureOutfitAsync(string outfitId)
    {
        if (OutfitById(outfitId) is not { } outfit || SavingFromOverlay) return;
        if (_shortcuts.SelectedTarget is not { } target)
        {
            _shortcuts.ReportError(T("PresetPreview.SelectGameWindow"));
            return;
        }
        ShortcutInputService.FocusTarget(target);
        CharacterFrame? frame = _services.PresetPreviews.CropToDefaultRegion(await _services.PresetPreviews.CaptureTargetFrameAsync(target, _overlay.Window));
        string? stored = await _services.PresetPreviews.StorePresetPreviewAsync(outfit.RepositoryId, outfit.Id, frame);
        if (_services.IsClosing) return;
        // Without a usable picture the old one stays.
        if (stored is null)
        {
            _shortcuts.ReportError(T("PresetPreview.CannotUse"));
            return;
        }
        outfit.PreviewFile = stored;
        _services.Configuration.SaveShell();
        _shortcuts.StatusText = T("Outfits.PictureSet", outfit.Name);
        _overlay.InvalidateGallery();
        RefreshShortcutOverlay();
    }

    void IShortcutOverlayActions.ClearOutfitPicture(string outfitId)
    {
        if (OutfitById(outfitId) is not { PreviewFile: { } file } outfit) return;
        outfit.PreviewFile = null;
        // The picture goes only once the settings no longer name it.
        try { _services.Configuration.SaveShell(throwOnError: true); }
        catch (Exception ex)
        {
            outfit.PreviewFile = file;
            _log("Clear outfit picture", ex);
            _shortcuts.ReportError(T("PresetPreview.NotSaved", ex.Message));
            return;
        }
        _services.PresetPreviews.DeletePresetPreview(file);
        _shortcuts.StatusText = T("Outfits.PictureCleared", outfit.Name);
        RefreshShortcutOverlay();
    }

    async Task IShortcutOverlayActions.SaveOutfitAsync(string character)
    {
        if (_savingOverlaySinglePreset || _services.Combinations.IsApplying || (_shortcuts.SendInProgress && !_services.Slots.IsRestoring)) return;
        if (_overlay.Window is not { Content: FrameworkElement root } overlay || _services.Repositories.Selected is not { } repository) return;
        _savingOverlaySinglePreset = true;
        if (!await WaitForOverlayCaptureAsync()) { _savingOverlaySinglePreset = false; return; }
        _services.Combinations.SetBusy(true);
        try
        {
            string userIni = (repository.PersistentUserIniPath is { Length: > 0 } configured ? configured : SlotService.TryGetDefaultPersistentIniPath(repository)) ?? string.Empty;
            IReadOnlyList<string> enabled = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(repository.SourcePath, repository.TargetPath, _services.Install.OwnsCopy(repository)));
            var dialog = new OutfitDialog(_services, character, enabled, null, userIni.Length > 0 && File.Exists(userIni), root.XamlRoot);
            overlay.SetKeyboardInputEnabled(true);
            ContentDialogResult result;
            try { result = await _services.Dialogs.ShowAsync(dialog.Dialog); }
            finally
            {
                if (ReferenceEquals(_overlay.Window, overlay)) overlay.SetKeyboardInputEnabled(false);
                if (_shortcuts.SelectedTarget is ShortcutTarget target) ShortcutInputService.FocusTarget(target);
            }
            if (result != ContentDialogResult.Primary || _services.IsClosing || !ReferenceEquals(_services.Repositories.Selected, repository)) return;
            // Before F10, which disturbs the picture for a moment; only when preset pictures are on.
            CharacterFrame? picture = _services.PresetPreviews.CropToDefaultRegion(await _services.PresetPreviews.CapturePresetPreviewAsync());
            // The loader writes its values first; without it the user decides whether the file as it is will do.
            if (dialog.IncludeValues && !await PrepareOverlayCaptureAsync(userIni)) return;
            ModConfigurationProfile saved = await _services.Outfits.SaveAsync(repository, character, dialog.Name, dialog.Mods, dialog.IncludeValues, userIni);
            saved.PreviewFile = await _services.PresetPreviews.StorePresetPreviewAsync(repository.Id, saved.Id, picture);
            if (saved.PreviewFile is not null) _services.Configuration.SaveShell();
            _shortcuts.StatusText = T("Outfits.Saved", saved.Name, saved.ModRelativePaths.Count, saved.PersistentStates.Sum(state => state.Values.Count))
                + _services.PresetPreviews.PresetPreviewNote(saved.PreviewFile);
        }
        catch (Exception ex)
        {
            _log("Overlay outfit capture", ex);
            if (!_services.IsClosing) _shortcuts.ReportError(T("Outfits.NotSaved") + ": " + OverlayCaptureError(ex));
        }
        finally
        {
            _savingOverlaySinglePreset = false;
            if (!_services.IsClosing)
            {
                _services.Combinations.SetBusy(false);
                RefreshShortcutOverlay(bindingsChanged: true);
            }
        }
    }
}
