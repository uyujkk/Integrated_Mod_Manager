using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Dispatching;

namespace ModFolderCopier.WinUI;

// OV-34: a random Mod of the shown character every few minutes. The repository's own choice, off until the user picks an
// interval, and only where the game takes a switched Mod up by itself (OV-21). It counts while the game window is in front,
// never asks anything over the game: a Mod with something to decide is passed over, and a failure pauses it.
internal sealed partial class ShortcutPanelService
{
    // Tries before a turn is given up because every Mod picked has something to decide.
    private const int TimedPicks = 4;
    private readonly TimedShuffle _timed = new();
    private DispatcherQueueTimer? _timedTimer;
    private bool _timedRunning;
    // The Mods the timer switches itself are no switches by the user.
    private bool _switchingByTimer;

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

    private bool CanShuffleByTimer => !_services.IsClosing && RefreshesAfterSwitch && _shortcuts.SelectedMod is not null
        && _shortcuts.SelectedTarget is { } target && ShortcutInputService.IsTargetForeground(target);

    private bool BusyForTimer => _timedRunning || IsChanging || _gameRefresh.IsOwed || _overlay.IsAsking;

    private void AskTimedShuffle()
    {
        if (_services.IsClosing)
        {
            _timedTimer?.Stop();
            return;
        }
        bool due = _timed.Ask(DateTimeOffset.Now, CanShuffleByTimer, BusyForTimer);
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
        if (_timedRunning || _shortcuts.SelectedMod is not { } shown) return;
        _timedRunning = true;
        try
        {
            string character = OverlayModGallery.CharacterOf(shown.Label);
            var overlay = (IShortcutOverlayActions)this;
            for (int tried = 0; tried < TimedPicks; tried++)
            {
                (ShortcutModOption? pick, string? reason) = overlay.PickRandomMod(character);
                if (pick is null || !overlay.SwitchesOnStep(pick))
                {
                    _shortcuts.StatusText = T("TimedShuffle.Skipped", reason ?? T("TimedShuffle.SeveralAllowed", character));
                    return;
                }
                OverlayModToggleCheck check = await overlay.CheckModToggleAsync(pick.Path);
                // Looked at again just before the change: the user may have left the game or gone to another character.
                if (!CanShuffleByTimer || IsChanging || _timed.IsPaused || !_timed.IsOn || _shortcuts.SelectedMod is not { } now
                    || !string.Equals(OverlayModGallery.CharacterOf(now.Label), character, StringComparison.OrdinalIgnoreCase)) return;
                if (!check.CanRun || (check.Lines.Count > 0 && !check.NothingToDecide)) continue;
                _switchingByTimer = true;
                ModToggleOutcome outcome;
                try
                {
                    _shortcuts.SelectedMod = pick;
                    outcome = await RunModToggleCheckAsync(check);
                }
                finally { _switchingByTimer = false; }
                if (outcome.Succeeded || _services.IsClosing) return;
                // The next try would most likely fail the same way, so the user looks at it first.
                _timed.Pause();
                ShowTimedShuffle();
                _shortcuts.ReportError(T("TimedShuffle.Failed") + "\n" + outcome.Message);
                return;
            }
            _shortcuts.StatusText = T("TimedShuffle.Skipped", T("TimedShuffle.AllAsk", character));
        }
        finally { _timedRunning = false; }
    }
}
