using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// OV-21: the game follows a switch made from the overlay, a hotkey or the wheel by itself. It is the repository's own choice,
// off until the user turns it on, and offered only for a game that was seen to show switched Mods on the loader's reload key.
// Only that key is sent, only to the chosen game window while it is in front, and once for changes made one after another.
internal sealed partial class ShortcutPanelService
{
    // After the last change: long enough for another press of the hotkey.
    private const int SettleMilliseconds = 250;
    private const int GiveUpMilliseconds = 10_000;
    private readonly GameRefreshQueue _gameRefresh = new();
    private bool _readingRefreshAfterSwitch;

    private bool RefreshesAfterSwitch => _shortcuts.CanRefreshAfterSwitch && _shortcuts.RefreshAfterSwitch;

    // Another repository has its own choice. Endfield (EFMI) was checked in the game on 2026-12-24.
    private void ReadRefreshAfterSwitch()
    {
        WorkspaceRepository? repository = _services.Repositories.Selected;
        _readingRefreshAfterSwitch = true;
        try
        {
            _shortcuts.CanRefreshAfterSwitch = repository is not null && _services.OnlineSource.IsEndfield(repository);
            _shortcuts.RefreshAfterSwitch = repository?.RefreshAfterSwitch == true;
            if (repository?.RefreshAfterSwitch is not null || !_shortcuts.CanRefreshAfterSwitch) _shortcuts.OffersRefreshAfterSwitch = false;
        }
        finally { _readingRefreshAfterSwitch = false; }
        ReadTimedShuffle();
    }

    private void SaveRefreshAfterSwitch()
    {
        if (_readingRefreshAfterSwitch || _services.Repositories.Selected is not { } repository) return;
        repository.RefreshAfterSwitch = _shortcuts.RefreshAfterSwitch;
        _shortcuts.OffersRefreshAfterSwitch = false;
        // Random Mods that come by themselves would go on without showing in the game.
        if (!_shortcuts.RefreshAfterSwitch) (repository.TimedShuffleSeconds, repository.ShuffleAtGameStart, repository.ShuffleOnEntrance) = (null, false, false);
        _services.Configuration.SaveShell();
        ReadTimedShuffle();
    }

    void IShortcutOverlayActions.DeclineRefreshAfterSwitch()
    {
        _shortcuts.OffersRefreshAfterSwitch = false;
        if (_services.Repositories.Selected is not { RefreshAfterSwitch: null } repository) return;
        repository.RefreshAfterSwitch = false;
        _services.Configuration.SaveShell();
    }

    /// <param name="ticket">From the queue; null when nothing changed or another change is still running.</param>
    /// <param name="changed">What the change did, kept in front of what became of the refresh.</param>
    private void RefreshGameAfter(int? ticket, string? changed)
    {
        if (ticket is not { } mine || _services.IsClosing) return;
        if (RefreshesAfterSwitch)
        {
            _ = _runUiAction("Refresh game after a switch", () => RefreshGameWhenSettledAsync(mine, changed));
            return;
        }
        // None comes by itself, so nothing may go on waiting for one, as the timed shuffle would.
        _gameRefresh.Drop();
        if (_shortcuts.CanRefreshAfterSwitch && _services.Repositories.Selected is { RefreshAfterSwitch: null }) _shortcuts.OffersRefreshAfterSwitch = true;
    }

    private async Task RefreshGameWhenSettledAsync(int ticket, string? changed)
    {
        WorkspaceRepository? repository = _services.Repositories.Selected;
        long until = Environment.TickCount64 + GiveUpMilliseconds;
        while (true)
        {
            // The key is not sent while the user holds others, and a hotkey's own may still be down.
            bool free = await ShortcutInputService.WaitForModifiersReleasedAsync(TimeSpan.FromMilliseconds(500)) && !IsChanging;
            await Task.Delay(SettleMilliseconds);
            if (_services.IsClosing || !_gameRefresh.IsCurrent(ticket)) return;
            if (!ReferenceEquals(repository, _services.Repositories.Selected))
            {
                _gameRefresh.Drop();
                return;
            }
            if (free && !IsChanging && await ShortcutInputService.WaitForModifiersReleasedAsync(TimeSpan.Zero)) break;
            if (Environment.TickCount64 < until) continue;
            if (!IsChanging) break; // Sending then says which keys are held.
            // Values are still being saved or restored: the key now would make the loader write over them.
            _gameRefresh.Drop();
            _shortcuts.ReportError((string.IsNullOrEmpty(changed) ? string.Empty : changed + "\n") + T("RefreshAfterSwitch.StillBusy") + "\n" + T("RefreshAfterSwitch.Retry"));
            RefreshShortcutOverlay();
            return;
        }
        if (!_gameRefresh.Take(ticket)) return;
        (bool sent, string text) = await SendReloadKeyAsync(repository, allowed: true);
        if (_services.IsClosing) return;
        string all = string.IsNullOrEmpty(changed) ? text : changed + "\n" + (sent ? T("RefreshAfterSwitch.Done") : text);
        // The Mods stay switched. The reason stays in view, and ⋯ → Refresh the game tries again.
        if (sent) _shortcuts.StatusText = all;
        else _shortcuts.ReportError(all + "\n" + T("RefreshAfterSwitch.Retry"));
        if (sent) OfferShaderCacheAfterRefresh();
        RefreshShortcutOverlay();
    }
}
