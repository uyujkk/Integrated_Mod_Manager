using System.Runtime.InteropServices;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Notices the mouse's side buttons while the game window is in front and a side button is assigned. Windows gives such
/// buttons to nobody as hotkeys, and a hook would see (and delay) every move of the mouse, so the buttons' state is read
/// about 60 times a second instead. Nothing is kept from the game.
/// </summary>
internal sealed class SideButtonWatcher(Action<OverlayHotkeyAction> pressed)
{
    private const int LookEveryMilliseconds = 10;
    private CancellationTokenSource? _watch;

    /// <summary>Watches for these and no others; those with a keyboard key are left out.</summary>
    public void Start(IEnumerable<OverlayHotkeyBinding> bindings)
    {
        Stop();
        OverlayHotkeyBinding[] buttons = [.. bindings.Where(binding => binding.Chord.IsMouse)];
        if (buttons.Length == 0) return;
        var watch = _watch = new CancellationTokenSource();
        _ = Task.Run(() => WatchAsync(buttons, watch.Token));
    }

    public void Stop()
    {
        _watch?.Cancel();
        _watch?.Dispose();
        _watch = null;
    }

    private async Task WatchAsync(OverlayHotkeyBinding[] bindings, CancellationToken stop)
    {
        uint[] buttons = [HotkeyChord.MouseBack, HotkeyChord.MouseForward];
        // Held already when the game came forward: not a press in the game. This first look also clears earlier clicks.
        bool[] down = [.. buttons.Select(button => GetAsyncKeyState((int)button) < 0)];
        while (true)
        {
            try { await Task.Delay(LookEveryMilliseconds, stop); }
            catch (OperationCanceledException) { return; }
            for (int index = 0; index < buttons.Length; index++)
            {
                short state = GetAsyncKeyState((int)buttons[index]);
                // The lowest bit: pressed and let go since the last look.
                bool press = !down[index] && state != 0;
                down[index] = state < 0;
                if (press && OverlayHotkeyMap.ForMouse(bindings, buttons[index], ShortcutInputService.HeldModifiers()) is { } action) pressed(action);
            }
        }
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
}
