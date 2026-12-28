using IntegratedModManager.Core.Eff;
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

    void IShortcutOverlayActions.PlanPageHints()
    {
        _services.ShellSettings.OverlayPageHints.UnionWith([nameof(OverlayPage.Presets), nameof(OverlayPage.Keys)]);
        _services.Configuration.SaveShellDeferred();
    }

    bool IShortcutOverlayActions.TakePageHint(OverlayPage page)
    {
        if (!_services.ShellSettings.OverlayPageHints.Remove(page.ToString())) return false;
        _services.Configuration.SaveShellDeferred();
        return true;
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
        // Who lets the game follow every switch by itself (OV-21) has agreed to this key already.
        (bool sent, string text) = await SendReloadKeyAsync(_services.Repositories.Selected, _shortcuts.InputEnabled || RefreshesAfterSwitch);
        if (sent) _gameRefresh.Drop();
        if (_services.IsClosing) return;
        _shortcuts.StatusText = text;
        if (sent) OfferShaderCacheAfterRefresh();
        RefreshShortcutOverlay();
    }

    // Sends the key once, to the chosen window only; says what was sent, or why nothing was and what to press by hand.
    private async Task<(bool Sent, string Text)> SendReloadKeyAsync(WorkspaceRepository? repository, bool allowed)
    {
        string? userIni = repository?.PersistentUserIniPath is { Length: > 0 } configured ? configured
            : SlotService.TryGetDefaultPersistentIniPath(repository);
        if (userIni is null) return (false, T(_services.Repositories.Selected?.IsEff == true ? "Eff.NotReady" : "Overlay.RefreshGameNoLoader"));
        LoaderReloadKeySetting setting = await Task.Run(() => LoaderReloadKeySetting.ReadBeside(userIni));
        string key = setting.Expression ?? string.Empty;
        if (setting.Plan is not { } plan)
        {
            return (false, setting.Status == LoaderReloadKeyStatus.Unsupported
                ? T("Overlay.RefreshGameUnsupported", key)
                : T("Overlay.RefreshGameNoKey", LoaderReloadKeySetting.D3dxIniBeside(userIni)));
        }
        if (!allowed || _shortcuts.SelectedTarget is not ShortcutTarget target) return (false, T("Overlay.RefreshGameNotArmed", key));
        _shortcuts.SendInProgress = true;
        try
        {
            // EFF writes what came of it in its log, so there the answer is known and not only that the key went out.
            if (EffStateEngine.Handles(userIni))
            {
                EffReloadResult answer = await EffReload.SendAsync(userIni,
                    _ => _shortcutInput.SendCompletelyAsync(target, plan, 120, _shortcuts.InputMode, _services.Language.Current));
                return (answer.Status == EffReloadStatus.Confirmed, _services.Slots.EffReloadText(answer, key));
            }
            // Sent only while the chosen window is in front and still the same one; otherwise it throws.
            await _shortcutInput.SendCompletelyAsync(target, plan, 120, _shortcuts.InputMode, _services.Language.Current);
            return (true, T("Overlay.RefreshGameSent", key));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (false, T("Overlay.RefreshGameNotSent", exception.Message, key));
        }
        finally { _shortcuts.SendInProgress = false; }
    }

    bool IShortcutOverlayActions.UsesEff => _services.Repositories.Selected?.IsEff == true;

    bool IShortcutOverlayActions.IsChinese => _services.Language.IsChinese;

    // EFF's own settings file, beside its log.
    private string? EffAnchor => _services.Repositories.Selected is { IsEff: true, PersistentUserIniPath: { Length: > 0 } anchor } ? anchor : null;

    Task<EffPerformance?> IShortcutOverlayActions.ReadEffPerformanceAsync()
        => EffAnchor is { } anchor ? Task.Run<EffPerformance?>(() => EffPerformance.Read(anchor)) : Task.FromResult<EffPerformance?>(null);

    // The key goes the way of every other: to the chosen window only, with sending on, and once Alt is out of its way.
    async Task IShortcutOverlayActions.OpenEffPanelAsync()
    {
        if (_shortcuts.SendInProgress || EffAnchor is not { } anchor) return;
        LoaderReloadKeySetting setting = await Task.Run(() => LoaderReloadKeySetting.ParseEffPanel(File.Exists(anchor) ? File.ReadAllText(anchor) : null));
        string key = setting.Expression ?? "INSERT";
        if (setting.Plan is not { } plan) _shortcuts.StatusText = T("OverlayPerformance.KeyUnsupported", key);
        else if (!_shortcuts.InputEnabled || _shortcuts.SelectedTarget is not ShortcutTarget target) _shortcuts.StatusText = T("OverlayPerformance.NotArmed", key);
        else
        {
            _shortcuts.SendInProgress = true;
            try
            {
                await _shortcutInput.SendCompletelyAsync(target, plan, 120, _shortcuts.InputMode, _services.Language.Current);
                _shortcuts.StatusText = T("OverlayPerformance.Sent", key);
            }
            catch (Exception exception) when (exception is not OperationCanceledException) { _shortcuts.StatusText = T("OverlayPerformance.NotSent", exception.Message, key); }
            finally { _shortcuts.SendInProgress = false; }
        }
        RefreshShortcutOverlay();
    }

    ModPersistentSlot[] IShortcutOverlayActions.OverlaySlots(out string? modPath) => _services.Slots.OverlaySlots(out modPath);

    ModPersistentSlot[] IShortcutOverlayActions.SavedSlots(out string? modPath) => _services.Slots.SavedSlots(out modPath);

    Task IShortcutOverlayActions.RememberCharacterAsync() => RememberCharacterFromOverlayAsync();

    IReadOnlyList<(string Role, bool Enabled)> IShortcutOverlayActions.CharactersToName() => CharactersToName();

    void IShortcutOverlayActions.NameCharacter(UnnamedCharacter unnamed, string? role) => NameCharacter(unnamed, role);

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

    ImageSource? IShortcutOverlayActions.CharacterPicture(string character)
        => _services.Workspace.Characters.All.FirstOrDefault(item => string.Equals(item.Name, character, StringComparison.OrdinalIgnoreCase))?.AvatarImageSource;

    Task IShortcutOverlayActions.SwitchSlotAsync(string slotId, string modPath) => _services.Slots.SwitchSlotFromOverlayAsync(slotId, modPath);

    Task IShortcutOverlayActions.RetryReloadAsync() => _services.Slots.RetryOverlayReloadAsync();

    Task IShortcutOverlayActions.ShowSlotGalleryAsync() => ShowOverlaySlotGalleryAsync();

    Task IShortcutOverlayActions.FrameCurrentSlotPictureAsync() => FrameCurrentSlotPreviewAsync();

    Image? IShortcutOverlayActions.CreatePresetPreviewImage(string? previewFile, double width, double height) => _services.PresetPreviews.CreatePresetPreviewImage(previewFile, width, height);

    Task<ImageSource?> IShortcutOverlayActions.LoadPresetPictureAsync(string? previewFile, double width, double height, bool fill)
        => _services.PresetPreviews.LoadPresetPictureAsync(previewFile, width, height, fill);

    Task IShortcutOverlayActions.RunAsync(string operation, Func<Task> action) => _runUiAction(operation, action);

    void IShortcutOverlayActions.ReportFailure(string operation, Exception error) => _reportFailure(operation, error);

    void IShortcutOverlayActions.LogIssue(string operation, Exception error) => _log(operation, error);
}
