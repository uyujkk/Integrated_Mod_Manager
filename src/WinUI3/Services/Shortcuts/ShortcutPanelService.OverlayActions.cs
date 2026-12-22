using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

// The overlay's requests (IShortcutOverlayActions, stage J5b), answered with the code that answered them in the window.
internal sealed partial class ShortcutPanelService : IShortcutOverlayActions
{
    bool IShortcutOverlayActions.IsClosing => _services.IsClosing;

    bool IShortcutOverlayActions.IsSavingFromOverlay => _savingOverlaySinglePreset;

    bool IShortcutOverlayActions.ReduceMotion => _services.ShellSettings.ReduceMotion;

    bool IShortcutOverlayActions.OverlayGuideSeen
    {
        get => _services.ShellSettings.OverlayGuideSeen;
        set
        {
            if (_services.ShellSettings.OverlayGuideSeen == value) return;
            _services.ShellSettings.OverlayGuideSeen = value;
            _services.Configuration.SaveShellDeferred();
        }
    }

    bool IShortcutOverlayActions.HotkeyAvailable => _shortcutPanelHotkey is not null;

    async Task IShortcutOverlayActions.EnsureShortcutsReadAsync()
    {
        if (_shortcutsPrepared) return;
        Prepare();
        await RefreshShortcutModsAsync();
    }

    void IShortcutOverlayActions.RefreshTargets() => RefreshShortcutTargets();

    Task IShortcutOverlayActions.RefreshDeployedModsAsync() => RefreshDeployedModsAsync();

    bool IShortcutOverlayActions.IsModDeployed(ShortcutModOption option) => IsShortcutModDeployed(option);

    Task IShortcutOverlayActions.SendShortcutAsync(DetectedModShortcut shortcut) => SendShortcutFromPanelAsync(shortcut);

    void IShortcutOverlayActions.SetInputEnabled(bool enable) => SetShortcutInputFromOverlay(enable);

    Task IShortcutOverlayActions.SaveCombinationPresetAsync() => QuickSaveCombinationFromOverlayAsync();

    Task IShortcutOverlayActions.SaveSingleModPresetAsync() => SaveSingleModPresetFromOverlayAsync();

    Task IShortcutOverlayActions.RefreshFromDiskAsync() => RefreshOverlayFromDiskAsync();

    Task IShortcutOverlayActions.RefreshGameAsync() => RefreshGameFromOverlayAsync();

    // OV-20: the loader reads the Mods and their values again on its reload key, reload_config in d3dx.ini [Hunting]
    // (normally F10; the loader saves its values to d3dx_user.ini first). The key goes only to the chosen game window
    // while sending is on, and only when d3dx.ini names one key it can send; otherwise nothing is sent and the status
    // says how to do it by hand.
    private async Task RefreshGameFromOverlayAsync()
    {
        if (_shortcuts.SendInProgress || _services.Slots.IsRestoring || _services.Combinations.IsApplying) return;
        WorkspaceRepository? repository = _services.Repositories.Selected;
        string? userIni = repository?.PersistentUserIniPath is { Length: > 0 } configured ? configured
            : SlotService.TryGetDefaultPersistentIniPath(repository);
        string text;
        if (userIni is null) text = T("Overlay.RefreshGameNoLoader");
        else
        {
            LoaderReloadKeySetting setting = await Task.Run(() => LoaderReloadKeySetting.ReadBeside(userIni));
            if (setting.Plan is not { } plan)
            {
                text = setting.Status == LoaderReloadKeyStatus.Unsupported
                    ? T("Overlay.RefreshGameUnsupported", setting.Expression ?? string.Empty)
                    : T("Overlay.RefreshGameNoKey", LoaderReloadKeySetting.D3dxIniBeside(userIni));
            }
            else if (!_shortcuts.InputEnabled || _shortcuts.SelectedTarget is not ShortcutTarget target)
            {
                text = T("Overlay.RefreshGameNotArmed", setting.Expression ?? string.Empty);
            }
            else
            {
                _shortcuts.SendInProgress = true;
                try
                {
                    // Sent only while the chosen window is in front and still the same one; otherwise it throws.
                    await _shortcutInput.SendCompletelyAsync(target, plan, 120, _shortcuts.InputMode, _services.Language.Current);
                    text = T("Overlay.RefreshGameSent", setting.Expression ?? string.Empty);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    text = T("Overlay.RefreshGameNotSent", exception.Message, setting.Expression ?? string.Empty);
                }
                finally { _shortcuts.SendInProgress = false; }
            }
        }
        if (_services.IsClosing) return;
        _shortcuts.StatusText = text;
        RefreshShortcutOverlay();
    }

    ModPersistentSlot[] IShortcutOverlayActions.OverlaySlots(out string? modPath) => _services.Slots.OverlaySlots(out modPath);

    ModPersistentSlot[] IShortcutOverlayActions.SavedSlots(out string? modPath) => _services.Slots.SavedSlots(out modPath);

    Task IShortcutOverlayActions.RememberCharacterAsync() => RememberCharacterFromOverlayAsync();

    ModPersistentSlot? IShortcutOverlayActions.CurrentSlot(ModPersistentSlot[] slots) => SlotService.CurrentPersistentSlot(slots);

    string? IShortcutOverlayActions.ModRelativePath(string? modPath) => SlotService.TryGetCurrentModRelativePath(_services.Repositories.Selected, modPath);

    async Task<ImageSource?> IShortcutOverlayActions.LoadModPictureAsync(string modPath, int decodeWidth)
    {
        try
        {
            string? picture = await Task.Run(() => OverlayModGallery.FindPicture(modPath, MainWindow.ImageExtensions) is { } found
                && new FileInfo(found).Length <= ImageService.MaxImageBytes ? found : null);
            return picture is null ? null : await ImageService.LoadLocalBitmapAsync(picture, decodeWidth);
        }
        // A damaged, locked or vanished picture is the Mod's, not the app's: the row shows the placeholder.
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or IOException
            or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    IReadOnlyList<OverlayCombinationPreset> IShortcutOverlayActions.CombinationPresets()
    {
        if (_services.Repositories.Selected is not { SourcePath: { Length: > 0 } source }) return [];
        bool Exists(string relative) => !Path.IsPathRooted(relative) && !relative.Split('\\', '/').Contains("..")
            && Directory.Exists(Path.Combine(source, relative));
        // Null until the game folder was read: the presets are then not compared.
        IEnumerable<string>? enabled = _shortcutDeployedMods;
        return _services.Combinations.CurrentRepositoryProfiles().Select(profile => new OverlayCombinationPreset(
            profile.Id, profile.Name, profile.PreviewFile, profile.ModRelativePaths,
            CombinationPresetPreview.Compare(profile.ModRelativePaths,
                profile.IncludesPersistentState ? profile.PersistentStates.Sum(state => state.Values.Count) : 0, Exists, enabled))).ToList();
    }

    void IShortcutOverlayActions.OpenModFolder(string modPath) => _services.Dialogs.OpenDirectory(modPath, T("Common.ModFolder"));

    // OV-05: a favourite belongs to the repository the overlay lists, so a Mod of the same name elsewhere is not starred.
    IReadOnlyList<string> IShortcutOverlayActions.FavoriteMods()
        => OverlayFavorites.Of(_shortcuts.OverlayFavorites, _services.Repositories.Selected?.Id);

    void IShortcutOverlayActions.ToggleFavoriteMod(string relativePath)
    {
        if (_services.Repositories.Selected?.Id is { } repository)
            _shortcuts.OverlayFavorites = OverlayFavorites.Toggle(_shortcuts.OverlayFavorites, repository, relativePath);
    }

    void IShortcutOverlayActions.RemoveFavoriteMod(string relativePath)
    {
        if (_services.Repositories.Selected?.Id is { } repository)
            _shortcuts.OverlayFavorites = OverlayFavorites.Remove(_shortcuts.OverlayFavorites, repository, relativePath);
    }

    void IShortcutOverlayActions.SetTextInput(bool active)
    {
        if (_overlay.Window is not { } overlay) return;
        overlay.SetKeyboardInputEnabled(active);
        if (!active && _shortcuts.SelectedTarget is ShortcutTarget target) ShortcutInputService.FocusTarget(target);
    }

    Task IShortcutOverlayActions.SwitchSlotAsync(string slotId, string modPath) => _services.Slots.SwitchSlotFromOverlayAsync(slotId, modPath);

    Task IShortcutOverlayActions.RetryReloadAsync() => _services.Slots.RetryOverlayReloadAsync();

    Task IShortcutOverlayActions.ShowSlotGalleryAsync() => ShowOverlaySlotGalleryAsync();

    Task IShortcutOverlayActions.FrameCurrentSlotPictureAsync() => FrameCurrentSlotPreviewAsync();

    Image? IShortcutOverlayActions.CreatePresetPreviewImage(string? previewFile, double width, double height) => _services.PresetPreviews.CreatePresetPreviewImage(previewFile, width, height);

    Task IShortcutOverlayActions.RunAsync(string operation, Func<Task> action) => _runUiAction(operation, action);

    void IShortcutOverlayActions.ReportFailure(string operation, Exception error) => _reportFailure(operation, error);

    void IShortcutOverlayActions.LogIssue(string operation, Exception error) => _log(operation, error);
}
