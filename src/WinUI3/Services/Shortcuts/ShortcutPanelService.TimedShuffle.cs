using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Dispatching;

namespace ModFolderCopier.WinUI;

// OV-34: a random Mod of the shown character every few minutes. The repository's own choice, off until the user picks an
// interval, and only where the game takes a switched Mod up by itself (OV-21). It counts while the game window is in front,
// never asks anything over the game: a Mod with something to decide is passed over, and a failure pauses it.
internal sealed partial class ShortcutPanelService
{
    // Tries before a turn is given up because every Mod picked has something to decide.
    private const int QuietPicks = 4;
    private readonly TimedShuffle _timed = new();
    private DispatcherQueueTimer? _timedTimer;
    // A random Mod is coming by itself: by the timer, at the game's start or with a character (OV-34 to OV-36).
    private bool _shufflingByItself;

    // The repository's interval, read with the repository or set by the user; the clock runs only while there is one.
    private void ReadTimedShuffle()
    {
        int? seconds = RefreshesAfterSwitch ? _services.Repositories.Selected?.TimedShuffleSeconds : null;
        if (seconds == _shortcuts.TimedShuffleSeconds) return;
        _shortcuts.TimedShuffleSeconds = seconds;
        _timed.Set(seconds);
        if (!_timed.IsOn) _timedTimer?.Stop();
        else
        {
            if (_timedTimer is null)
            {
                _timedTimer = _dispatcher.CreateTimer();
                _timedTimer.Interval = TimeSpan.FromSeconds(1);
                _timedTimer.Tick += (_, _) => AskTimedShuffle();
            }
            _timedTimer.Start();
        }
        ShowTimedShuffle();
    }

    void IShortcutOverlayActions.SetTimedShuffle(int? seconds)
    {
        if (_services.Repositories.Selected is not { } repository || !_shortcuts.CanRefreshAfterSwitch) return;
        repository.TimedShuffleSeconds = seconds is > 0 ? seconds : null;
        // Without it a switched Mod would not show until the user presses the key.
        if (seconds is > 0) _shortcuts.RefreshAfterSwitch = true;
        _services.Configuration.SaveShell();
        ReadTimedShuffle();
    }

    void IShortcutOverlayActions.PauseTimedShuffle(bool pause)
    {
        if (pause) _timed.Pause();
        else _timed.Resume();
        AskTimedShuffle();
    }

    private bool CanShuffleByItself => !_services.IsClosing && RefreshesAfterSwitch && _shortcuts.SelectedMod is not null
        && _shortcuts.SelectedTarget is { } target && ShortcutInputService.IsTargetForeground(target);

    private bool BusyWithMods => _shufflingByItself || IsChanging || _gameRefresh.IsOwed || _overlay.IsAsking;

    private void AskTimedShuffle()
    {
        if (_services.IsClosing)
        {
            _timedTimer?.Stop();
            return;
        }
        bool due = _timed.Ask(DateTimeOffset.Now, CanShuffleByItself, BusyWithMods);
        ShowTimedShuffle();
        if (due) _ = _runUiAction("Timed shuffle", ShuffleByTimerAsync);
    }

    private void ShowTimedShuffle()
    {
        _shortcuts.TimedShufflePaused = _timed.IsPaused;
        _shortcuts.TimedShuffleText = !_timed.IsOn ? string.Empty
            : _timed.IsPaused ? T("TimedShuffle.Paused")
            : _timed.Next is { } next ? T("TimedShuffle.Next", next.ToLocalTime().ToString("T"))
            : T("TimedShuffle.Waiting");
    }

    private async Task ShuffleByTimerAsync()
    {
        if (_shortcuts.SelectedMod is not { } shown) return;
        string character = OverlayModGallery.CharacterOf(shown.Label);
        // The user may have gone to another character meanwhile.
        (ModToggleOutcome? outcome, string? skipped) = await ShuffleQuietlyAsync(character, () => CanShuffleByItself && _timed is { IsOn: true, IsPaused: false }
            && _shortcuts.SelectedMod is { } now && string.Equals(OverlayModGallery.CharacterOf(now.Label), character, StringComparison.OrdinalIgnoreCase));
        if (_services.IsClosing) return;
        if (skipped is not null) _shortcuts.StatusText = T("TimedShuffle.Skipped", skipped);
        if (outcome is null or { Succeeded: true }) return;
        // The next try would most likely fail the same way, so the user looks at it first.
        _timed.Pause();
        ShowTimedShuffle();
        _shortcuts.ReportError(T("TimedShuffle.Failed") + "\n" + outcome.Message);
    }

    /// <summary>
    /// A random Mod of the character without a question, over the running game. What it did; or why nothing came; or neither,
    /// when <paramref name="still"/> no longer holds just before the change.
    /// </summary>
    private async Task<(ModToggleOutcome? Outcome, string? Skipped)> ShuffleQuietlyAsync(string character, Func<bool> still)
    {
        if (_shufflingByItself) return (null, null);
        _shufflingByItself = true;
        try
        {
            var overlay = (IShortcutOverlayActions)this;
            for (int tried = 0; tried < QuietPicks; tried++)
            {
                (ShortcutModOption? pick, string? reason) = overlay.PickRandomMod(character);
                if (pick is null || !overlay.SwitchesOnStep(pick)) return (null, reason ?? T("TimedShuffle.SeveralAllowed", character));
                OverlayModToggleCheck check = await overlay.CheckModToggleAsync(pick.Path);
                if (!still() || IsChanging) return (null, null);
                if (!check.CanRun || (check.Lines.Count > 0 && !check.NothingToDecide)) continue;
                // Not the user's choice: following the character goes on, and comes back to this Mod.
                _characterPreferredMods[RoleOf(pick)] = pick.Path;
                _characterAutoSelecting = true;
                try { _shortcuts.SelectedMod = pick; }
                finally { _characterAutoSelecting = false; }
                return (await RunModToggleCheckAsync(check), null);
            }
            return (null, T("TimedShuffle.AllAsk", character));
        }
        finally { _shufflingByItself = false; }
    }
}
