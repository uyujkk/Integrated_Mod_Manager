using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>
/// What the Shortcuts overlay asks the app to do (stage J5b). The overlay (ShortcutOverlayController) only shows
/// and lays out; everything that reaches the game, the loader files or the presets stays behind this interface,
/// implemented by ShortcutPanelService (by the window until stage J finish, step 8b), so moving the overlay changed none of it.
/// </summary>
/// <summary>A combination preset as the overlay's Presets page shows it.</summary>
internal sealed record OverlayCombinationPreset(string Id, string Name, string? PreviewFile, IReadOnlyList<string> Mods, CombinationPresetPreview Preview);

internal interface IShortcutOverlayActions
{
    /// <summary>The app is closing; the overlay does nothing more.</summary>
    bool IsClosing { get; }

    /// <summary>A preset is being saved from the overlay; it must not be hidden or reopened meanwhile.</summary>
    bool IsSavingFromOverlay { get; }

    /// <summary>The app's reduce-motion setting: the panel shows and hides without fading.</summary>
    bool ReduceMotion { get; }

    /// <summary>The overlay's tour was shown once (saved with the settings); the ⋯ menu shows it again.</summary>
    bool OverlayGuideSeen { get; set; }

    /// <summary>The global hotkey is registered, so click-through can be undone.</summary>
    bool HotkeyAvailable { get; }

    /// <summary>Reads the Mods and windows once, before the overlay first opens without the page.</summary>
    Task EnsureShortcutsReadAsync();

    /// <summary>Looks for the game window again.</summary>
    void RefreshTargets();

    /// <summary>Reads again which Mods are enabled in the game folder.</summary>
    Task RefreshDeployedModsAsync();

    bool IsModDeployed(ShortcutModOption option);

    Task SendShortcutAsync(DetectedModShortcut shortcut);

    /// <summary>Arms or pauses input, looking for the game window first.</summary>
    void SetInputEnabled(bool enable);

    Task SaveCombinationPresetAsync();

    Task SaveSingleModPresetAsync();

    /// <summary>Reads the Mod's INI and slots again (after F10). Sends nothing to the game.</summary>
    Task RefreshFromDiskAsync();

    /// <summary>
    /// Sends the loader's reload key from d3dx.ini to the chosen game window, so the game reads the Mods and their values
    /// again (OV-20). Sends nothing, and says what to do by hand, when the key is not known or no window is armed.
    /// </summary>
    Task RefreshGameAsync();

    /// <summary>The state slots of the overlay's Mod (none unless hot switching is on), and that Mod's folder.</summary>
    ModPersistentSlot[] OverlaySlots(out string? modPath);

    /// <summary>The state slots saved for the overlay's Mod, whether or not hot switching is on, and that Mod's folder.</summary>
    ModPersistentSlot[] SavedSlots(out string? modPath);

    /// <summary>The slot whose values the game has now, if known.</summary>
    ModPersistentSlot? CurrentSlot(ModPersistentSlot[] slots);

    /// <summary>The Mod's folder relative to the repository, part of what makes the slot row change.</summary>
    string? ModRelativePath(string? modPath);

    /// <summary>Writes the slot's values and sends F10.</summary>
    Task SwitchSlotAsync(string slotId, string modPath);

    /// <summary>Sends F10 again for the last switch whose key did not go out, without writing again (OV-08).</summary>
    Task RetryReloadAsync();

    /// <summary>
    /// The selected repository's combination presets, each compared with the Mods the game has enabled (OV-26). Only
    /// reads; applying them is not offered in the overlay yet.
    /// </summary>
    IReadOnlyList<OverlayCombinationPreset> CombinationPresets();

    Task ShowSlotGalleryAsync();

    Task FrameCurrentSlotPictureAsync();

    /// <summary>
    /// Saves what the game shows now as one more reference of the chosen Mod's character and starts recognising;
    /// without a recognition region yet, choosing one comes first.
    /// </summary>
    Task RememberCharacterAsync();

    Image? CreatePresetPreviewImage(string? previewFile, double width, double height);

    /// <summary>A Mod's picture for the Mods page (OV-04), decoded small; null when it has none or it cannot be read.</summary>
    Task<ImageSource?> LoadModPictureAsync(string modPath, int decodeWidth);

    /// <summary>Opens a Mod's folder in Explorer.</summary>
    void OpenModFolder(string modPath);

    /// <summary>
    /// The Mods page's search box needs the keyboard: the overlay takes it while the box is used and gives it back to
    /// the game afterwards. Clicking keys never takes it.
    /// </summary>
    void SetTextInput(bool active);

    /// <summary>Runs an action the way the window runs clicks: errors are reported, never thrown.</summary>
    Task RunAsync(string operation, Func<Task> action);

    void ReportFailure(string operation, Exception error);

    /// <summary>Writes a problem to the log without telling the user (what the hotkey path always did).</summary>
    void LogIssue(string operation, Exception error);
}
