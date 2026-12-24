using System.Runtime.InteropServices;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Holds the action hotkeys (OV-23) while the game window is in front: Windows keeps a registered hotkey from every
/// other program, so they are registered only then and given back as soon as another window comes forward. Used from
/// the window's own thread, as RegisterHotKey asks.
/// </summary>
internal sealed class OverlayHotkeyRegistrar : IDisposable
{
    // 0x494D and 0x494E are the overlay's own hotkey, registered for the same window (ShortcutPanelHotkey).
    private const int FirstId = 0x4950, ProbeId = 0x494F, HeldId = 0x494A;
    // Holding the keys sends one press, not a row of them.
    private const uint NoRepeat = 0x4000;
    private readonly nint handle;
    private readonly WindowProc callback;
    private readonly Action<OverlayHotkeyAction> pressed;
    private readonly HashSet<int> registered = [];
    // Side buttons cannot be registered: they are watched for the same time, and reach the game as well.
    private readonly SideButtonWatcher sideButtons;

    public OverlayHotkeyRegistrar(nint handle, Action<OverlayHotkeyAction> pressed)
    {
        this.handle = handle;
        this.pressed = pressed;
        callback = OnMessage;
        sideButtons = new SideButtonWatcher(pressed);
        if (!SetWindowSubclass(handle, callback, 82, 0)) throw new InvalidOperationException("Action hotkey window setup failed.");
    }

    /// <summary>Registers these and no others; returns the actions whose keys another program holds.</summary>
    public IReadOnlyList<OverlayHotkeyAction> Register(IReadOnlyList<OverlayHotkeyBinding> bindings)
    {
        Release();
        var refused = new List<OverlayHotkeyAction>();
        foreach (OverlayHotkeyBinding binding in bindings.Where(binding => !binding.Chord.IsMouse))
        {
            int id = FirstId + (int)binding.Action;
            if (RegisterHotKey(handle, id, binding.Modifiers | NoRepeat, binding.Key)) registered.Add(id);
            else refused.Add(binding.Action);
        }
        sideButtons.Start(bindings);
        return refused;
    }

    public void Release()
    {
        sideButtons.Stop();
        foreach (int id in registered) UnregisterHotKey(handle, id);
        registered.Clear();
    }

    /// <summary>Whether Windows would give these keys out now. Nothing stays registered.</summary>
    public bool IsFree(HotkeyChord chord)
    {
        if (chord.IsMouse) return true;
        if (!RegisterHotKey(handle, ProbeId, chord.Modifiers | NoRepeat, chord.Key)) return false;
        UnregisterHotKey(handle, ProbeId);
        return true;
    }

    /// <summary>
    /// Keeps a key from the game until disposed, alone and with these modifiers, as far as Windows gives it out. Pressing it
    /// does nothing here: whoever asked reads whether it is down.
    /// </summary>
    public IDisposable HoldKey(uint key, uint modifiers)
    {
        RegisterHotKey(handle, HeldId, NoRepeat, key);
        RegisterHotKey(handle, HeldId + 1, modifiers | NoRepeat, key);
        return new HeldKey(handle);
    }

    private sealed class HeldKey(nint handle) : IDisposable
    {
        public void Dispose()
        {
            UnregisterHotKey(handle, HeldId);
            UnregisterHotKey(handle, HeldId + 1);
        }
    }

    public void Dispose()
    {
        Release();
        RemoveWindowSubclass(handle, callback, 82);
    }

    private nint OnMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        // A press still in the queue when its hotkey was released no longer counts.
        if (message == 0x0312 && (int)wParam is >= FirstId and var hotkey && Enum.IsDefined((OverlayHotkeyAction)(hotkey - FirstId)))
        {
            if (registered.Contains(hotkey)) pressed((OverlayHotkeyAction)(hotkey - FirstId));
            return 0;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private delegate nint WindowProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, WindowProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, WindowProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
}
