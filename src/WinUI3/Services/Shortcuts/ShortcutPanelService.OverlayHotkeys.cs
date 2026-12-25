using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Dispatching;

namespace ModFolderCopier.WinUI;

// OV-23: hotkeys for what the overlay does, without opening it. None is assigned by default. They exist only while the
// chosen game window is in front, so no other program loses a key, and each goes through the overlay's own checks: what
// needs a decision opens the overlay with that check instead of running.
internal sealed partial class ShortcutPanelService
{
    private OverlayHotkeyRegistrar? _actionHotkeys;
    private DispatcherQueueTimer? _actionHotkeyWatch;
    private readonly HotkeyRepeatGuard _actionHotkeyGuard = new();
    private nint _frontWindow;
    private bool _actionHotkeysHeld;
    // The user switched sending off on the overlay: it stays off until the game comes to the front the next time.
    private readonly SendingPause _sendingPause = new();
    // The page is recording a chord: the overlay's own hotkey must reach the page as well.
    private bool _recordingHotkey;

    private HotkeyChord? OverlayChord => _shortcuts.HotkeyEnabled ? new HotkeyChord(_shortcuts.HotkeyModifiers, _shortcuts.HotkeyKey) : null;

    private void StartActionHotkeys()
    {
        _actionHotkeys = new OverlayHotkeyRegistrar(_windowHandle, action => _dispatcher.TryEnqueue(() => _ = RunActionHotkeyAsync(action)));
        _actionHotkeyWatch = _dispatcher.CreateTimer();
        _actionHotkeyWatch.Interval = TimeSpan.FromMilliseconds(200);
        _actionHotkeyWatch.Tick += (_, _) => FollowGameWindow();
        ApplyActionHotkeys();
    }

    // The assigned hotkeys changed: the old ones stop at once.
    private void ApplyActionHotkeys()
    {
        _actionHotkeys?.Release();
        _actionHotkeysHeld = false;
        _shortcuts.ActionHotkeysRefused = [];
        if (_actionHotkeyWatch is null) return;
        if (_shortcuts.ActionHotkeys.Count == 0 && !_shortcuts.InputWithGame) { _actionHotkeyWatch.Stop(); return; }
        _frontWindow = 0;
        _actionHotkeyWatch.Start();
        FollowGameWindow();
    }

    // Looks which window is in front, five times a second while a hotkey is assigned or sending goes with the game; no hook is
    // installed.
    private void FollowGameWindow()
    {
        if (_services.IsClosing || _actionHotkeys is null) return;
        nint front = ShortcutInputService.ForegroundWindow;
        if (front != _frontWindow)
        {
            _frontWindow = front;
            // A known game came forward and no window is chosen: choose it, as opening the overlay does.
            if ((_shortcuts.SelectedTarget is not { } chosen || !ShortcutInputService.IsRunning(chosen)) && ShortcutInputService.IsGameWindow(front))
                RefreshShortcutTargets();
        }
        _sendingPause.Look(front, IsOverlayWindow(front));
        SwitchInputOnWithGame(front);
        bool wanted = !_recordingHotkey && _shortcuts.SelectedTarget is { } target && front == target.Handle;
        if (wanted == _actionHotkeysHeld) return;
        _actionHotkeysHeld = wanted;
        if (wanted) _shortcuts.ActionHotkeysRefused = _actionHotkeys.Register(_shortcuts.ActionHotkeys);
        else _actionHotkeys.Release();
    }

    // Sending goes on as the chosen game comes to the front, and again after something other than the user switched it off there,
    // such as reading the Mods anew. Only for a game the manager knows, and not where Windows would drop the keys.
    private void SwitchInputOnWithGame(nint front)
    {
        if (!_shortcuts.InputWithGame || _shortcuts.InputEnabled || _sendingPause.Paused || _shortcuts.PrivilegeWarning
            || _shortcuts.SelectedTarget is not { } target || target.Handle != front) return;
        if (ShortcutInputService.IsGameWindow(front)) _shortcuts.InputEnabled = true;
        // Another program: not asked again while it stays in front.
        else _sendingPause.Set(true, front, overlay: false);
    }

    // Any window of the manager's but its main one.
    private bool IsOverlayWindow(nint window) => window != _windowHandle && ShortcutInputService.IsOwnWindow(window);

    private void SetActionHotkey(OverlayHotkeyAction action, HotkeyChord chord)
    {
        (HotkeyConflict conflict, OverlayHotkeyAction? with) = OverlayHotkeyMap.Check(_shortcuts.ActionHotkeys, action, chord, OverlayChord);
        if (conflict == HotkeyConflict.None && _actionHotkeys?.IsFree(chord) == false) conflict = HotkeyConflict.System;
        _shortcuts.ActionHotkeyProblem = conflict switch
        {
            HotkeyConflict.None => null,
            HotkeyConflict.NotAllowed => new(action, T("ActionHotkeys.NotAllowed", ChordText(chord))),
            HotkeyConflict.OtherAction => new(action, T("ActionHotkeys.UsedByAction", ChordText(chord), ActionHotkeyName(with!.Value))),
            HotkeyConflict.OverlayHotkey => new(action, T("ActionHotkeys.UsedByOverlay", ChordText(chord))),
            _ => new(action, T("ActionHotkeys.UsedBySystem", ChordText(chord)))
        };
        if (conflict != HotkeyConflict.None) return;
        SaveActionHotkeys(OverlayHotkeyMap.Assign(_shortcuts.ActionHotkeys, action, chord));
    }

    private void SaveActionHotkeys(IReadOnlyList<OverlayHotkeyBinding> bindings)
    {
        _shortcuts.ActionHotkeys = bindings;
        if (OverlayHotkeyMap.Of(bindings, OverlayHotkeyAction.Wheel) is not null) _shortcuts.OffersWheel = false;
        ApplyActionHotkeys();
        _services.Configuration.SaveShell();
    }

    // While a chord is recorded no hotkey of the app is registered: Windows would keep its keys from the page.
    private void RecordActionHotkey(bool recording)
    {
        if (_recordingHotkey == recording) return;
        _recordingHotkey = recording;
        if (recording)
        {
            _shortcuts.ActionHotkeyProblem = null;
            _shortcutPanelHotkey?.Disable();
        }
        else if (_shortcuts.HotkeyEnabled)
        {
            _shortcuts.HotkeyRegistered = _shortcutPanelHotkey?.TrySet(_shortcuts.HotkeyModifiers, _shortcuts.HotkeyKey) == true;
        }
        FollowGameWindow();
    }

    /// <summary>The chord's name, on the page and in messages.</summary>
    internal string ChordText(HotkeyChord chord) => chord.Text(T("ActionHotkeys.MouseBack"), T("ActionHotkeys.MouseForward"));

    /// <summary>The action's name, on the page and in messages.</summary>
    internal string ActionHotkeyName(OverlayHotkeyAction action) => action switch
    {
        OverlayHotkeyAction.NextMod => T("ActionHotkeys.NextMod"),
        OverlayHotkeyAction.PreviousMod => T("ActionHotkeys.PreviousMod"),
        OverlayHotkeyAction.NextSlot => T("ActionHotkeys.NextSlot"),
        OverlayHotkeyAction.PreviousSlot => T("ActionHotkeys.PreviousSlot"),
        OverlayHotkeyAction.Favorite => T("ActionHotkeys.Favorite"),
        OverlayHotkeyAction.OriginalLook => T("ActionHotkeys.OriginalLook"),
        OverlayHotkeyAction.RandomMod => T("ActionHotkeys.RandomMod"),
        OverlayHotkeyAction.RandomSlot => T("ActionHotkeys.RandomSlot"),
        OverlayHotkeyAction.RandomOutfit => T("ActionHotkeys.RandomOutfit"),
        OverlayHotkeyAction.Wheel => T("ActionHotkeys.Wheel"),
        OverlayHotkeyAction.ToggleOverlay => T("ActionHotkeys.ToggleOverlay"),
        _ => T("ActionHotkeys.UndoLast")
    };

    // Another change is running, or the overlay is capturing or saving.
    private bool IsChanging => _services.Combinations.IsApplying || _services.Slots.IsRestoring || _shortcuts.SendInProgress || _characterCaptureBusy || SavingFromOverlay;

    private async Task RunActionHotkeyAsync(OverlayHotkeyAction action)
    {
        if (!_actionHotkeyGuard.TryEnter(Environment.TickCount64)) return;
        try
        {
            // Pressed in the game that was chosen, not in a window that took its place since.
            if (_services.IsClosing || _shortcuts.SelectedTarget is not { } target || !ShortcutInputService.IsTargetForeground(target)) return;
            if (action == OverlayHotkeyAction.ToggleOverlay) { _overlay.Toggle(); return; }
            // This press is dropped, not queued.
            if (IsChanging) return;
            if (!_shortcutsPrepared) await ((IShortcutOverlayActions)this).EnsureShortcutsReadAsync();
            switch (action)
            {
                case OverlayHotkeyAction.NextMod: await StepModByHotkeyAsync(action, 1); break;
                case OverlayHotkeyAction.PreviousMod: await StepModByHotkeyAsync(action, -1); break;
                case OverlayHotkeyAction.RandomMod: await ShuffleByHotkeyAsync(action); break;
                case OverlayHotkeyAction.RandomSlot: await RandomSlotByHotkeyAsync(action); break;
                case OverlayHotkeyAction.RandomOutfit: await RandomOutfitByHotkeyAsync(action); break;
                case OverlayHotkeyAction.Wheel: await HoldWheelAsync(action, target); break;
                case OverlayHotkeyAction.NextSlot: await StepSlotByHotkeyAsync(action, 1); break;
                case OverlayHotkeyAction.PreviousSlot: await StepSlotByHotkeyAsync(action, -1); break;
                case OverlayHotkeyAction.Favorite when _shortcuts.SelectedMod is { } mod:
                    ((IShortcutOverlayActions)this).ToggleFavoriteMod(mod.Label);
                    RefreshShortcutOverlay();
                    break;
                case OverlayHotkeyAction.OriginalLook when _shortcuts.SelectedMod is { } mod:
                    // The first line is what it disables; anything after it is for the user to know first.
                    OverlayModToggleCheck look = await ((IShortcutOverlayActions)this).CheckRestoreOriginalAsync(OverlayModGallery.CharacterOf(mod.Label));
                    await RunOrReviewAsync(action, look, look.Lines.Count == 1);
                    break;
                case OverlayHotkeyAction.UndoLast:
                    await RunOrReviewAsync(action, await ((IShortcutOverlayActions)this).CheckUndoLastAsync(), nothingToKnow: true);
                    break;
            }
        }
        catch (Exception ex)
        {
            _log("Action hotkey " + action, ex);
            if (_services.IsClosing) return;
            _shortcuts.ReportError(ex.Message);
            _overlay.Open();
        }
        finally { _actionHotkeyGuard.Exit(Environment.TickCount64); }
    }

    // The previous or next Mod of the shown Mod's character, in the overlay's order; in a character that allows one Mod it
    // is switched to, in one that allows several it is only shown, as the overlay's buttons do (OV-17).
    private async Task StepModByHotkeyAsync(OverlayHotkeyAction action, int step)
    {
        ShortcutModOption? current = _shortcuts.SelectedMod;
        var overlay = (IShortcutOverlayActions)this;
        IReadOnlyList<ShortcutModOption> mods = OverlayFavorites.FavoritesFirst(
            OverlayModGallery.Select(_shortcuts.ModOptions, option => option.Label, current is null ? null : OverlayModGallery.CharacterOf(current.Label), null),
            option => option.Label, overlay.FavoriteMods());
        int index = OverlayModGallery.Step(mods, current is null ? -1 : mods.ToList().IndexOf(current), step, option => Directory.Exists(option.Path));
        if (index < 0) return;
        ShortcutModOption next = mods[index];
        _shortcuts.SelectedMod = next;
        if (IsShortcutModDeployed(next) || !overlay.SwitchesOnStep(next)) return;
        OverlayModToggleCheck check = await overlay.CheckModToggleAsync(next.Path);
        await RunOrReviewAsync(action, check, check.NothingToDecide);
    }

    // Runs a check that leaves nothing to decide. Otherwise, or when it failed, the overlay opens and says why.
    private async Task RunOrReviewAsync(OverlayHotkeyAction action, OverlayModToggleCheck check, bool nothingToKnow)
    {
        if (!check.CanRun || !nothingToKnow)
        {
            await _overlay.ReviewAsync(action);
            return;
        }
        ModToggleOutcome outcome = await RunModToggleCheckAsync(check);
        if (outcome.Succeeded || _services.IsClosing) return;
        _shortcuts.ReportError(outcome.Message ?? string.Empty);
        _overlay.Open();
    }

    // The previous or next state slot of the shown Mod, by name, round from the last to the first. It needs switching from
    // the overlay turned on and sending armed, as a click on the slot does.
    private async Task StepSlotByHotkeyAsync(OverlayHotkeyAction action, int step)
    {
        ModPersistentSlot[] slots = _services.Slots.OverlaySlots(out string? modPath);
        if (slots.Length == 0 || modPath is null || !_services.Slots.CanHotReloadLoader)
        {
            if (slots.Length > 0) _shortcuts.ReportError(T("HotReload.NotArmed"));
            await _overlay.ReviewAsync(action);
            return;
        }
        int current = Array.IndexOf(slots, SlotService.CurrentPersistentSlot(slots));
        int next = current < 0 ? (step > 0 ? 0 : slots.Length - 1) : (current + step + slots.Length) % slots.Length;
        if (next == current) return;
        // The reload key is not sent while the user holds other keys, and this hotkey's own are still down.
        if (!await ShortcutInputService.WaitForModifiersReleasedAsync(TimeSpan.FromSeconds(2)))
        {
            _shortcuts.ReportError(T("ShortcutInput.ReleaseKeysFirst"));
            _overlay.Open();
            return;
        }
        await _services.Slots.SwitchSlotFromOverlayAsync(slots[next].Id, modPath);
        if (_shortcuts.HotApply is { Stage: HotApplyStage.Failed } && !_services.IsClosing) await _overlay.ReviewAsync(action);
    }
}
