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

/// <summary>A character's outfit on the Mods page (OV-30).</summary>
/// <param name="IsCurrent">The character wears exactly it, as far as Mods go.</param>
/// <param name="Missing">How many of its Mods the repository no longer has.</param>
internal sealed record OverlayOutfit(string Id, string Name, bool IsCurrent, int Missing, bool Favorite, string? PreviewFile);

/// <summary>One of the Mods and presets switched to last (OV-06). Showing it changes nothing: using it again goes through the usual checks.</summary>
/// <param name="Name">The Mod's path, or the preset's name.</param>
/// <param name="ModPath">The Mod, the slot's Mod or the outfit's character; empty for a combination preset.</param>
/// <param name="PresetId">The slot, the combination preset or the outfit; empty for a Mod.</param>
/// <param name="Mod">The Mod to browse, or the slot's Mod; null for a combination preset and when the Mod is gone.</param>
/// <param name="Available">The Mod or preset still exists.</param>
internal sealed record OverlayRecentUse(
    IntegratedModManager.Core.Shortcuts.RecentUseKind Kind, string Name, string ModPath, string PresetId, ShortcutModOption? Mod, bool Available);

/// <summary>
/// What enabling or disabling a Mod from the overlay would do (OV-14), read without writing anything.
/// </summary>
/// <param name="Enable">The Mod is not enabled, so the action enables it.</param>
/// <param name="Title">The heading of the check.</param>
/// <param name="Lines">What the user should know first: links of the same character it replaces, conflicts, or why it cannot run here.</param>
/// <param name="CanRun">The overlay may run it; otherwise only the main window can (a folder IMM did not make) or nothing can.</param>
/// <param name="Plan">The plan to run, passed back unchanged.</param>
/// <param name="Replaces">Enabling it disables the character's other enabled Mods in the same change (OV-16).</param>
/// <param name="Restores">It restores a character's original look, disabling all its Mods IMM put there (OV-18).</param>
/// <param name="NothingToDecide">
/// Its lines name at most the Mods a replace disables and shortcuts other enabled Mods use too, so the wheel, the hotkeys
/// and stepping to the next Mod run it at once (OV-17); the Enable button still shows them first.
/// </param>
/// <param name="Wears">It changes the character to an outfit (OV-30).</param>
/// <param name="Note">What is said with the result when the lines were not shown first.</param>
internal sealed record OverlayModToggleCheck(bool Enable, string Title, IReadOnlyList<string> Lines, bool CanRun, object? Plan, bool Replaces = false,
    bool Restores = false, bool NothingToDecide = false, bool Undoes = false, bool Wears = false, string? Note = null);

/// <param name="ManagerStart">When the manager starts, and the game does not run yet.</param>
/// <param name="GameStart">When the game starts.</param>
/// <param name="Entrance">When a character comes into the field, for those that take part.</param>
/// <param name="CharacterTakesPart">The character shown is one of them.</param>
/// <param name="Last">What happened the last time; null before the first.</param>
internal sealed record OverlayAutomaticShuffle(bool ManagerStart, bool GameStart, bool Entrance, bool CharacterTakesPart, int CooldownSeconds, string? Last);

/// <summary>What applying a combination preset from the overlay would do (OV-29).</summary>
/// <param name="Lines">What to know first: the change, conflicts, and what cannot be done here.</param>
/// <param name="Whole">Its Mods and values; null when the preset has no values or they cannot be restored here.</param>
/// <param name="Mods">Its Mods only; null when they cannot be changed or are the enabled ones already.</param>
/// <param name="NeedsMainWindow">Something of the preset is left for the main window.</param>
internal sealed record OverlayCombinationCheck(IReadOnlyList<string> Lines, OverlayModToggleCheck? Whole, OverlayModToggleCheck? Mods, bool NeedsMainWindow);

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

    /// <summary>After the short tour: the other pages are explained when they are first shown.</summary>
    void PlanPageHints();

    /// <summary>Whether the page is still to be explained; it counts as explained from then on.</summary>
    bool TakePageHint(OverlayPage page);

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

    /// <summary>The selected repository is one of EFF.</summary>
    bool UsesEff { get; }

    bool IsChinese { get; }

    /// <summary>What EFF says of the game's performance; null when it is not set up.</summary>
    Task<IntegratedModManager.Core.Eff.EffPerformance?> ReadEffPerformanceAsync();

    /// <summary>Sends the key of EFF's own panel to the chosen game window, or says why not.</summary>
    Task OpenEffPanelAsync();

    /// <summary>A random Mod of the shown character this often while the game is played; null turns it off (OV-34).</summary>
    void SetTimedShuffle(int? seconds);

    /// <summary>Holds the timed shuffle, or lets it go on with a whole interval.</summary>
    void PauseTimedShuffle(bool pause);

    /// <summary>When random Mods come by themselves in the selected repository, for the character shown (OV-35, OV-36).</summary>
    OverlayAutomaticShuffle AutomaticShuffle(string? character);

    void SetAutomaticShuffle(OverlayAutomaticShuffle choice, string? character);

    /// <summary>The user does not want the game refreshed after every switch (OV-21); the overlay does not ask again.</summary>
    void DeclineRefreshAfterSwitch();

    /// <summary>Gives the wheel a hotkey that nothing else uses, or says that there is none.</summary>
    Task SuggestWheelHotkeyAsync();

    /// <summary>The user closed the offer of a wheel hotkey: it does not come again.</summary>
    void DeclineWheel();

    /// <summary>Lets the loader keep the shaders it compiles, as the overlay offered.</summary>
    Task TurnOnShaderCacheAsync();

    /// <summary>The user closed that offer: it does not come again.</summary>
    void DeclineShaderCache();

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

    /// <summary>Checks what applying the preset would change, without changing anything (OV-29). RunModToggleAsync runs it.</summary>
    Task<OverlayCombinationCheck> CheckCombinationAsync(string presetId);

    /// <summary>Shows the preset in the main window's combination presets.</summary>
    void OpenCombinationInMainWindow(string presetId);

    Task ShowSlotGalleryAsync();

    Task FrameCurrentSlotPictureAsync();

    /// <summary>
    /// Saves what the game shows now as one more reference of the chosen Mod's character and starts recognising;
    /// without a recognition region yet, choosing one comes first.
    /// </summary>
    Task RememberCharacterAsync();

    /// <summary>Who the portrait in <see cref="ShortcutPageViewModel.UnnamedCharacter"/> can be; those with an enabled Mod come first.</summary>
    IReadOnlyList<(string Role, bool Enabled)> CharactersToName();

    /// <summary>Gives that portrait its name; null means it is not to be asked about.</summary>
    void NameCharacter(UnnamedCharacter unnamed, string? role);

    Image? CreatePresetPreviewImage(string? previewFile, double width, double height);

    /// <summary>The same picture alone, read in the background; null when there is none or it cannot be read.</summary>
    /// <param name="fill">It fills the box and is cut off, instead of being shown whole.</param>
    Task<ImageSource?> LoadPresetPictureAsync(string? previewFile, double width, double height, bool fill);

    /// <summary>A Mod's picture for the Mods page (OV-04), decoded small; null when it has none or it cannot be read.</summary>
    Task<ImageSource?> LoadModPictureAsync(string modPath, int decodeWidth);

    /// <summary>The avatar the main window shows for the character's folder; null when it has none or it is not loaded yet (OV-10).</summary>
    ImageSource? CharacterPicture(string character);

    /// <summary>
    /// Reads what enabling or disabling the Mod would do, with the main window's checks (OV-14): its links of the same
    /// character, shared files and INI sections, and folders IMM did not make, which only the main window handles.
    /// Writes nothing.
    /// </summary>
    Task<OverlayModToggleCheck> CheckModToggleAsync(string modPath);

    /// <summary>
    /// Enabling the Mod would replace another enabled Mod of its character, which allows only one (OV-16): the button
    /// then says Replace. Read from what the overlay already knows; nothing is read from disk.
    /// </summary>
    bool ReplacesOnEnable(ShortcutModOption option);

    /// <summary>
    /// The Mod's character allows only one Mod, so stepping to it with previous or next switches to it (OV-17); in a
    /// character that allows several, stepping only browses.
    /// </summary>
    bool SwitchesOnStep(ShortcutModOption option);

    /// <summary>
    /// What restoring <paramref name="character"/>'s original look would disable and what stays (OV-18), run like a
    /// toggle check with <see cref="RunModToggleAsync"/>. Writes nothing.
    /// </summary>
    Task<OverlayModToggleCheck> CheckRestoreOriginalAsync(string character);

    /// <summary>
    /// What undoing the last change would put back, or why the overlay cannot undo it (OV-19), run like a toggle check
    /// with <see cref="RunModToggleAsync"/>. Writes nothing.
    /// </summary>
    Task<OverlayModToggleCheck> CheckUndoLastAsync();

    /// <summary>
    /// Runs a check the user agreed to (OV-15) through the shared deploy service: one change per loader folder, checked
    /// again before any write. Returns the message to show.
    /// </summary>
    Task<(bool Succeeded, string Message)> RunModToggleAsync(OverlayModToggleCheck check);

    /// <summary>Opens a Mod's folder in Explorer.</summary>
    void OpenModFolder(string modPath);

    /// <summary>The paths ("Character\Mod") starred in the selected repository, in the order they were starred (OV-05).</summary>
    IReadOnlyList<string> FavoriteMods();

    /// <summary>Stars a Mod of the selected repository, or takes its star away; saved at once (OV-05).</summary>
    void ToggleFavoriteMod(string relativePath);

    /// <summary>Takes away the star of a Mod that is gone from the selected repository (OV-05).</summary>
    void RemoveFavoriteMod(string relativePath);

    /// <summary>
    /// A random Mod of the character that is not in use and has not come yet in this round (OV-24), or why there is none.
    /// It counts once it is enabled; nothing is changed here.
    /// </summary>
    (ShortcutModOption? Mod, string? Reason) PickRandomMod(string character);

    /// <summary>
    /// A random outfit of the character that is not worn, has all its Mods and has not come yet in this round (OV-33), or why
    /// there is none. It counts once it is worn; nothing is changed here.
    /// </summary>
    /// <param name="shown">The outfit whose check is open, so that asking again brings another.</param>
    (OverlayOutfit? Outfit, string? Reason) PickRandomOutfit(string character, string? shown);

    /// <summary>Switches to another slot of the shown Mod at random (OV-33): values only, no Mod changes.</summary>
    Task SwitchRandomSlotAsync();

    /// <summary>The character's outfits in the selected repository, by name (OV-30).</summary>
    IReadOnlyList<OverlayOutfit> Outfits(string character);

    /// <summary>What applying the outfit changes and what it leaves, run with <see cref="RunModToggleAsync"/>. Writes nothing.</summary>
    Task<OverlayModToggleCheck> CheckOutfitAsync(string outfitId);

    /// <summary>Asks for a name and saves what is enabled as an outfit of the character.</summary>
    Task SaveOutfitAsync(string character);

    /// <summary>Stars the outfit, or takes its star away (OV-31).</summary>
    void ToggleOutfitFavorite(string outfitId);

    /// <summary>Takes what the game shows now as the outfit's picture; the outfit itself does not change (OV-31).</summary>
    Task PictureOutfitAsync(string outfitId);

    /// <summary>Removes the manager's copy of the outfit's picture (OV-31).</summary>
    void ClearOutfitPicture(string outfitId);

    /// <summary>The Mod never comes at random (OV-24).</summary>
    bool IsShuffleExcluded(string relativePath);

    void ToggleShuffleExcluded(string relativePath);

    void SetShuffleFavoritesOnly(bool value);

    /// <summary>The Mods and presets switched to last in the selected repository, newest first (OV-06). Reads no file.</summary>
    IReadOnlyList<OverlayRecentUse> RecentUses();

    /// <summary>Forgets the selected repository's recent uses, and nothing else (OV-06).</summary>
    void ClearRecentUses();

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
