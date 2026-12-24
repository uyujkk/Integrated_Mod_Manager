using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// The wheel's hotkey without having to think one up: the one key besides the overlay's own that is worth remembering. The
// Shortcuts page has a button for it, and the overlay offers it once, to a user who switches Mods there again and again.
internal sealed partial class ShortcutPanelService
{
    private const string WheelOfferId = "overlay-wheel";
    private const int SwitchesBeforeWheelOffer = 3;
    // Reading a large repository must not keep the user waiting: Mods that are not in the game only decide between free keys.
    private static readonly TimeSpan OtherModsTime = TimeSpan.FromSeconds(3);
    private int _switchesWithoutWheel;
    private bool _suggestingWheel;

    private bool HasWheelHotkey => OverlayHotkeyMap.Of(_shortcuts.ActionHotkeys, OverlayHotkeyAction.Wheel) is not null;

    Task IShortcutOverlayActions.SuggestWheelHotkeyAsync()
    {
        MarkWheelOffered();
        return SuggestWheelHotkeyAsync(fromOverlay: true);
    }

    void IShortcutOverlayActions.DeclineWheel() => MarkWheelOffered();

    private void MarkWheelOffered()
    {
        _shortcuts.OffersWheel = false;
        if (_services.ShellSettings.ClosedPageHints.Add(WheelOfferId)) _services.Configuration.SaveShellDeferred();
    }

    // One question at a time: the game's refresh and how long it takes come first.
    private void OfferWheelAfterSwitches()
    {
        if (HasWheelHotkey || _services.ShellSettings.ClosedPageHints.Contains(WheelOfferId)) return;
        if (++_switchesWithoutWheel >= SwitchesBeforeWheelOffer && !_shortcuts.OffersRefreshAfterSwitch && !_shortcuts.OffersShaderCache) _shortcuts.OffersWheel = true;
    }

    private async Task SuggestWheelHotkeyAsync(bool fromOverlay = false)
    {
        if (_suggestingWheel) return;
        _suggestingWheel = true;
        try
        {
            if (!_shortcutsPrepared) await ((IShortcutOverlayActions)this).EnsureShortcutsReadAsync();
            ILookup<bool, string> mods = _shortcuts.ModOptions.ToLookup(IsShortcutModDeployed, option => option.Path);
            (List<string> enabled, List<string> others) = await Task.Run(() => (KeysOf(mods[true], null), KeysOf(mods[false], OtherModsTime)));
            // Meanwhile the user may have recorded one.
            if (_services.IsClosing || HasWheelHotkey) return;
            HotkeyChord? free = WheelHotkeySuggestion.Choose(enabled, others, chord =>
                OverlayHotkeyMap.Check(_shortcuts.ActionHotkeys, OverlayHotkeyAction.Wheel, chord, OverlayChord).Conflict == HotkeyConflict.None
                && _actionHotkeys?.IsFree(chord) != false);
            if (free is { } chosen) SetActionHotkey(OverlayHotkeyAction.Wheel, chosen);
            else _shortcuts.ActionHotkeyProblem = new(OverlayHotkeyAction.Wheel, T("ActionHotkeys.NoSuggestion"));
            if (!fromOverlay) return;
            if (OverlayHotkeyMap.Of(_shortcuts.ActionHotkeys, OverlayHotkeyAction.Wheel) is { } set) _shortcuts.StatusText = T("Wheel.OfferDone", ChordText(set));
            else _shortcuts.ReportError(_shortcuts.ActionHotkeyProblem?.Text ?? T("ActionHotkeys.NoSuggestion"));
            RefreshShortcutOverlay();
        }
        finally { _suggestingWheel = false; }
    }

    // A Mod that cannot be read has no say.
    private static List<string> KeysOf(IEnumerable<string> folders, TimeSpan? limit)
    {
        long until = limit is { } time ? Environment.TickCount64 + (long)time.TotalMilliseconds : long.MaxValue;
        List<string> keys = [];
        foreach (string folder in folders)
        {
            if (Environment.TickCount64 > until) break;
            try { keys.AddRange(ModShortcutScanner.ScanDirectory(folder, activeOnly: true).Select(shortcut => shortcut.RawKey)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return keys;
    }
}
