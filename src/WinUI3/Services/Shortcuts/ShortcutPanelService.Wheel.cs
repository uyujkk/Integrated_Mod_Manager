using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// OV-37: the wheel's hotkey. Holding it shows the shown character's starred Mods and its outfits around the pointer, moving
// the mouse only marks one, and letting go uses it through the same checks as the overlay's buttons. Letting go in the
// middle, Esc, another window coming forward and an entry that is gone by then change nothing.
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
        int chosen;
        _wheelOpen = true;
        try { chosen = await FollowWheelAsync(chord, target, character, entries); }
        finally { _wheelOpen = false; }
        // Something else may have begun while the key was held.
        if (chosen >= 0 && !_services.IsClosing && !IsChanging) await UseWheelEntryAsync(action, character!, entries[chosen]);
    }

    private IReadOnlyList<OverlayWheelEntry> WheelEntries(string character)
    {
        var overlay = (IShortcutOverlayActions)this;
        var starred = overlay.FavoriteMods().ToHashSet(StringComparer.OrdinalIgnoreCase);
        OverlayWheelEntry[] mods = [.. OverlayModGallery.Select(_shortcuts.ModOptions, option => option.Label, character, null)
            .Where(option => starred.Contains(option.Label))
            .Select(option => new OverlayWheelEntry(OverlayModGallery.NameOf(option.Label), option, null, IsShortcutModDeployed(option)))];
        // An outfit with a Mod that is gone needs the overlay; the starred ones come first.
        OverlayWheelEntry[] outfits = [.. overlay.Outfits(character).Where(outfit => outfit.Missing == 0).OrderByDescending(outfit => outfit.Favorite)
            .Select(outfit => new OverlayWheelEntry(outfit.Name, null, outfit, outfit.IsCurrent))];
        return OverlayWheel.Entries(mods, outfits);
    }

    // Until the key is let go; returns the entry to use, or -1.
    private async Task<int> FollowWheelAsync(HotkeyChord chord, ShortcutTarget target, string? character, IReadOnlyList<OverlayWheelEntry> entries)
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
        var session = new OverlayWheelSession(entries.Count, hidden ? middle : start, middle, bounds.Width / OverlayWheel.Size);
        OverlayWheelWindow wheel = _overlay.ShowWheel(entries, character is null ? T("ShortcutPanel.SelectAMod") : T("Wheel.Empty", character), bounds);
        try
        {
            while (true)
            {
                await Task.Delay(15);
                if (_services.IsClosing || !ShortcutInputService.IsTargetForeground(target) || ShortcutInputService.IsKeyDown(EscapeKey))
                {
                    session.Cancel();
                    return -1;
                }
                bool held = ShortcutInputService.IsKeyDown(chord.Key);
                (int x, int y) = pointer.TakeMoves();
                // Hidden since, such as when Alt was let go: the pointer's place says nothing from then on.
                hidden |= WheelPointer.IsHidden;
                if (!hidden) session.MoveTo(WheelPointer.Place.X, WheelPointer.Place.Y);
                else if (x != 0 || y != 0) session.MoveBy(x, y);
                if (!held) return session.Release();
                wheel.Choose(session.Chosen);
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
        _shortcuts.SelectedMod = mod;
        if (IsShortcutModDeployed(mod)) return;
        OverlayModToggleCheck check = await overlay.CheckModToggleAsync(mod.Path);
        // Enabled meanwhile: choosing it on the wheel never disables it.
        if (check.CanRun && !check.Enable) return;
        await RunOrReviewAsync(action, check, check.Lines.Count == 0 || check.OnlyReplaces);
    }

    private void ReportWheelEntryGone(OverlayWheelEntry entry) => _shortcuts.ReportError(T("Wheel.Gone", entry.Name));
}
