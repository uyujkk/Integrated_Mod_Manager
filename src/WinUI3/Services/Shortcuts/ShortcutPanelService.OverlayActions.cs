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
