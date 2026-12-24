using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// OV-37: the wheel's hotkey. Holding it shows the shown character's Mods, starred ones first, and its outfits around the pointer, moving
// the mouse only marks one, and letting go uses it through the same checks as the overlay's buttons. Letting go in the
// middle, Esc, another window coming forward and an entry that is gone by then change nothing. Staying on a Mod with presets
// opens a wheel of those: letting go there at once still uses the Mod alone, so staying too long costs nothing.
internal sealed partial class ShortcutPanelService
{
    private const uint EscapeKey = 0x1B;
    // The character is not recognised meanwhile: the wheel may be over its region.
    private bool _wheelOpen;

    private async Task HoldWheelAsync(OverlayHotkeyAction action, ShortcutTarget target)
    {
        if (OverlayHotkeyMap.Of(_shortcuts.ActionHotkeys, action) is not { } chord) return;
        if (!ShortcutInputService.IsKeyDown(chord.Key))
        {
            // Only tapped, or let go while the Mods were read: nothing to show. But while a game that runs as administrator is
            // in front, Windows shows this app no key as held, and the user has to know why there is no wheel.
            UpdateShortcutPrivilegeNotice();
            if (!_shortcuts.PrivilegeWarning) return;
            _shortcuts.ReportError(_shortcuts.PrivilegeText);
            _overlay.Open();
            return;
        }
        string? character = _shortcuts.SelectedMod is { } shown ? OverlayModGallery.CharacterOf(shown.Label) : null;
        IReadOnlyList<OverlayWheelEntry> entries = character is null ? [] : WheelEntries(character);
        OverlayWheelEntry? chosen;
        _wheelOpen = true;
        try { chosen = await FollowWheelAsync(chord, target, character, entries); }
        finally { _wheelOpen = false; }
        // Something else may have begun while the key was held.
        if (chosen is not null && !_services.IsClosing && !IsChanging) await UseWheelEntryAsync(action, character!, chosen);
    }

    private IReadOnlyList<OverlayWheelEntry> WheelEntries(string character)
    {
        var overlay = (IShortcutOverlayActions)this;
        var starred = overlay.FavoriteMods().ToHashSet(StringComparer.OrdinalIgnoreCase);
        ILookup<bool, OverlayWheelEntry> mods = OverlayModGallery.Select(_shortcuts.ModOptions, option => option.Label, character, null)
            .ToLookup(option => starred.Contains(option.Label), option => new OverlayWheelEntry(OverlayModGallery.NameOf(option.Label), option, null, IsShortcutModDeployed(option),
                Presets: PresetsOf(option).Length));
        // An outfit with a Mod that is gone needs the overlay; the starred ones come first.
        OverlayWheelEntry[] outfits = [.. overlay.Outfits(character).Where(outfit => outfit.Missing == 0).OrderByDescending(outfit => outfit.Favorite)
            .Select(outfit => new OverlayWheelEntry(outfit.Name, null, outfit, outfit.IsCurrent))];
        return OverlayWheel.Entries([.. mods[true]], [.. mods[false]], outfits);
    }

    // The Mod's presets for its wheel, its own values last. Those alone, which the manager saves by itself, are no choice.
    private ModPersistentSlot[] PresetsOf(ShortcutModOption mod)
    {
        ModPersistentSlot[] slots = _services.Slots.SlotsOf(mod.Path);
        return slots.All(slot => slot.IsModDefault) ? [] : [.. slots.OrderBy(slot => slot.IsModDefault)];
    }

    private IReadOnlyList<OverlayWheelEntry> PresetEntries(OverlayWheelEntry mod)
    {
        ModPersistentSlot[] presets = PresetsOf(mod.Mod!);
        string? current = mod.Current ? SlotService.CurrentPersistentSlot(presets)?.Id : null;
        return [.. presets.Take(OverlayWheel.MaxEntries).Select(preset => new OverlayWheelEntry(preset.Name, mod.Mod, null, preset.Id == current, preset))];
    }

    // Until the key is let go; returns the entry to use, or null.
    private async Task<OverlayWheelEntry?> FollowWheelAsync(HotkeyChord chord, ShortcutTarget target, string? character, IReadOnlyList<OverlayWheelEntry> entries)
    {
        using var pointer = new WheelPointer(_windowHandle);
        // While it is held the game does not get Esc.
        using IDisposable? escape = _actionHotkeys?.HoldKey(EscapeKey, chord.Modifiers);
        bool hidden = WheelPointer.IsHidden;
        (int X, int Y) start = WheelPointer.Place;
        // Without a pointer the wheel is in the middle of the game.
        if (hidden && CharacterScreenCapture.ClientScreenRect(target.Handle) is { } game) start = (game.X + game.Width / 2, game.Y + game.Height / 2);
        OverlayDisplay display = ShortcutOverlayWindow.DisplayAt(start.X, start.Y);
        WindowRect bounds = OverlayWheel.Bounds(start.X, start.Y, display);
        (int X, int Y) middle = (bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        // Smaller than usual on a low display: the directions stay, the distances shrink with it.
        double scale = bounds.Width / OverlayWheel.Size;
        var session = new OverlayWheelSession(entries.Count, hidden ? middle : start, middle, scale);
        OverlayWheelWindow wheel = _overlay.ShowWheel(entries, T("ShortcutPanel.SelectAMod"), bounds);
        // The Mod whose presets are shown, and its presets.
        OverlayWheelEntry? mod = null;
        IReadOnlyList<OverlayWheelEntry> shown = entries;
        var dwell = new OverlayWheelDwell();
        try
        {
            while (true)
            {
                await Task.Delay(15);
                if (_services.IsClosing || !ShortcutInputService.IsTargetForeground(target) || ShortcutInputService.IsKeyDown(EscapeKey))
                {
                    session.Cancel();
                    return null;
                }
                bool held = ShortcutInputService.IsKeyDown(chord.Key);
                (int x, int y) = pointer.TakeMoves();
                // Hidden since, such as when Alt was let go: the pointer's place says nothing from then on.
                hidden |= WheelPointer.IsHidden;
                if (!hidden) session.MoveTo(WheelPointer.Place.X, WheelPointer.Place.Y);
                else if (x != 0 || y != 0) session.MoveBy(x, y);
                if (!held)
                {
                    int chosen = session.Release();
                    return chosen >= 0 ? shown[chosen] : session.Moved ? null : mod;
                }
                wheel.Choose(session.Chosen, resting: !session.Moved);
                if (!session.Moved || !dwell.StaysOn(session.Chosen, Environment.TickCount64)) continue;
                bool opens = mod is null && session.Chosen >= 0 && shown[session.Chosen].Presets > 0;
                if (!opens && (mod is null || session.Chosen >= 0)) continue;
                mod = opens ? shown[session.Chosen] : null;
                shown = mod is null ? entries : PresetEntries(mod);
                // The pointer stays where it is, in the direction of the Mod: a preset is chosen once it moves on.
                session = new(shown.Count, session.Pointer, middle, scale, mod is null ? OverlayWheel.StartDistance : OverlayWheel.PresetStartDistance);
                dwell = new();
                OverlayWheelWindow old = wheel;
                wheel = _overlay.ShowWheel(shown, T("ShortcutPanel.SelectAMod"), bounds, mod, mod is null ? 0 : mod.Presets - shown.Count);
                old.Close();
            }
        }
        finally { wheel.Close(); }
    }

    // Read again after the key was let go: what the wheel showed may be gone or in use by now.
    private async Task UseWheelEntryAsync(OverlayHotkeyAction action, string character, OverlayWheelEntry entry)
    {
        var overlay = (IShortcutOverlayActions)this;
        if (entry.Outfit is { } outfit)
        {
            if (overlay.Outfits(character).FirstOrDefault(item => item.Id == outfit.Id) is not { Missing: 0 } now) ReportWheelEntryGone(entry);
            else if (!now.IsCurrent) await WearOrReviewAsync(character, now);
            return;
        }
        if (_shortcuts.ModOptions.FirstOrDefault(option => string.Equals(option.Path, entry.Mod!.Path, StringComparison.OrdinalIgnoreCase)) is not { } mod || !Directory.Exists(mod.Path))
        {
            ReportWheelEntryGone(entry);
            return;
        }
        if (entry.Preset is { } preset)
        {
            await UsePresetAsync(action, mod, preset);
            return;
        }
        _shortcuts.SelectedMod = mod;
        if (IsShortcutModDeployed(mod)) return;
        OverlayModToggleCheck check = await overlay.CheckModToggleAsync(mod.Path);
        // Enabled meanwhile: choosing it on the wheel never disables it.
        if (check.CanRun && !check.Enable) return;
        await RunOrReviewAsync(action, check, check.NothingToDecide);
    }

    // Switches to the Mod when it is not in use and restores the preset, with one reload of the game for both. What needs a
    // decision, or turning on first, opens the overlay and changes nothing.
    private async Task UsePresetAsync(OverlayHotkeyAction action, ShortcutModOption mod, ModPersistentSlot preset)
    {
        if (_services.Slots.SlotsOf(mod.Path).FirstOrDefault(slot => slot.Id == preset.Id) is not { } slot)
        {
            _shortcuts.ReportError(T("Wheel.Gone", preset.Name));
            return;
        }
        _shortcuts.SelectedMod = mod;
        if (!_shortcuts.OverlaySlotSwitchEnabled || !_services.Slots.CanHotReloadLoader)
        {
            _shortcuts.ReportError(T(_shortcuts.OverlaySlotSwitchEnabled ? "HotReload.NotArmed" : "Wheel.PresetsOff"));
            await _overlay.ReviewAsync(OverlayHotkeyAction.NextSlot);
            return;
        }
        if (!IsShortcutModDeployed(mod))
        {
            OverlayModToggleCheck check = await ((IShortcutOverlayActions)this).CheckModToggleAsync(mod.Path);
            // Enabled meanwhile: only the preset is left to do.
            if (!check.CanRun || check.Enable)
            {
                await RunOrReviewAsync(action, check, check.NothingToDecide);
                if (_services.IsClosing || !IsShortcutModDeployed(mod)) return;
            }
        }
        // The preset's reload shows the Mod as well.
        _gameRefresh.Drop();
        // The reload key is not sent while the user holds other keys.
        if (!await ShortcutInputService.WaitForModifiersReleasedAsync(TimeSpan.FromSeconds(2)))
        {
            _shortcuts.ReportError(T("ShortcutInput.ReleaseKeysFirst"));
            _overlay.Open();
            return;
        }
        await _services.Slots.SwitchSlotFromOverlayAsync(slot.Id, mod.Path);
        if (_shortcuts.HotApply is { Stage: HotApplyStage.Failed } && !_services.IsClosing) await _overlay.ReviewAsync(OverlayHotkeyAction.NextSlot);
    }

    private void ReportWheelEntryGone(OverlayWheelEntry entry) => _shortcuts.ReportError(T("Wheel.Gone", entry.Name));
}
