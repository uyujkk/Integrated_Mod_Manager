using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

internal sealed class ShortcutPrivilegeException(string message) : InvalidOperationException(message);

/// <summary>User-triggered foreground keyboard input. No hooks or game-process access.</summary>
internal sealed partial class ShortcutInputService : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private bool busy;
    // A game that reads the keys once a frame must see them up between two presses, or both look like one: three frames at 60.
    private const int ReleasedMilliseconds = 50;
    // Long enough to look around on the overlay with Alt down after a click.
    private const int LongestHoldMilliseconds = 30000;
    private long lastSend;

    public static IReadOnlyList<ShortcutTarget> ListTargets()
    {
        var result = new List<ShortcutTarget>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == Environment.ProcessId) return true;
            try
            {
                using var process = Process.GetProcessById((int)pid);
                var title = new StringBuilder(512);
                GetWindowText(hwnd, title, title.Capacity);
                result.Add(new(hwnd, pid, process.StartTime.ToUniversalTime().Ticks, $"{title} · {process.ProcessName} ({pid})", process.ProcessName));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // The process ended or cannot be read: not a target.
            return result.Count < 200;
        }, 0);
        return result.OrderBy(t => t.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public async Task<string> SendAsync(ShortcutTarget target, ShortcutKeyPlan plan, int holdMilliseconds,
        ShortcutInputMode mode = ShortcutInputMode.ScanCode, string language = UiLanguagePolicy.English, nint pointerWindow = 0)
        => (await SendWithResultAsync(target, plan, holdMilliseconds, mode, language, pointerWindow)).Report;

    /// <summary>
    /// Sends the keys and throws, with the report, when Windows rejected their release: a key the caller relies on, such
    /// as the loader's reload key, is then not taken for sent (external review P2-16). <paramref name="arrived"/> tells when the
    /// loader has the key: under a held Alt it is then up at once, and until then it is pressed again.
    /// </summary>
    public async Task SendCompletelyAsync(ShortcutTarget target, ShortcutKeyPlan plan, int holdMilliseconds,
        ShortcutInputMode mode = ShortcutInputMode.ScanCode, string language = UiLanguagePolicy.English, nint pointerWindow = 0, Func<bool>? arrived = null)
    {
        (string report, bool released) = await SendWithResultAsync(target, plan, holdMilliseconds, mode, language, pointerWindow, arrived);
        if (!released) throw new InvalidOperationException(report);
    }

    // Released: every key pressed was released as well.
    private async Task<(string Report, bool Released)> SendWithResultAsync(ShortcutTarget target, ShortcutKeyPlan plan, int holdMilliseconds,
        ShortcutInputMode mode, string language, nint pointerWindow = 0, Func<bool>? arrived = null)
    {
        if (busy) throw new InvalidOperationException(T(language, "ShortcutInput.Busy"));
        if (lifetime.IsCancellationRequested) throw new OperationCanceledException();
        busy = true;
        var pressed = new List<ushort>();
        AltReleaseMonitor? pointer = null;
        Input[] down = [];
        Input[] up = [];
        uint downSent = 0, upSent = 0;
        bool? keyStateObserved = null;
        string? failure = null;
        string security = string.Empty;
        string report = string.Empty;
        bool released = true;
        int lastError = 0;
        var timing = Stopwatch.StartNew();
        try
        {
            if (!Matches(target)) throw new InvalidOperationException(T(language, "ShortcutInput.TargetChanged"));
            ShortcutSecurity own = ShortcutProcessSecurity.Read((uint)Environment.ProcessId);
            ShortcutSecurity destination = ShortcutProcessSecurity.Read(target.ProcessId);
            security = $"sender={own.Summary}; target={destination.Summary}";
            switch (ShortcutPrivilegePolicy.Evaluate(own.Integrity, own.UiAccess, destination.Integrity, destination.Error))
            {
                case ShortcutPrivilegeVerdict.TargetHigher:
                    throw new ShortcutPrivilegeException(T(language, "ShortcutInput.TargetHigher"));
                case ShortcutPrivilegeVerdict.TargetUnreadable:
                    throw new ShortcutPrivilegeException(T(language, "ShortcutInput.TargetUnreadable"));
            }
            if (IsIconic(target.Handle)) ShowWindow(target.Handle, 9);
            // A window that has to come forward first needs a moment before it takes keys; one in front does not.
            bool inFront = GetForegroundWindow() == target.Handle;
            if (!inFront) SetForegroundWindow(target.Handle);
            int wait = (int)Math.Clamp(lastSend + ReleasedMilliseconds - Environment.TickCount64, inFront ? 0 : 80, 80);
            if (wait > 0) await Task.Delay(wait, lifetime.Token);
            if (!Matches(target) || GetForegroundWindow() != target.Handle)
                throw new InvalidOperationException(T(language, "ShortcutInput.CannotFocusTarget"));
            ushort[] sendKeys = [.. plan.Keys];
            Input[] lift = [];
            if (pointerWindow != 0 && IsKeyDown(0x12))
            {
                // Alt exposes the pointer. Reuse it for Alt chords, otherwise temporarily lift only that side.
                ushort alt = IsKeyDown(0xA4) ? (ushort)0xA4 : (ushort)0xA5;
                static bool IsAlt(ushort key) => key is 0x12 or 0xA4 or 0xA5;
                if (!IsKeyDown(alt) || (IsKeyDown(0xA4) && IsKeyDown(0xA5))
                    || new ushort[] { 0x10, 0x11, 0x5B, 0x5C }.Concat(plan.Keys).Concat(plan.ForbiddenKeys)
                        .Any(key => !IsAlt(key) && IsKeyDown(key)))
                    throw new InvalidOperationException(T(language, "ShortcutInput.ReleaseKeysFirst"));
                if (plan.Keys.Any(IsAlt))
                {
                    if (plan.Keys.Count < 2 || IsAlt(plan.Keys[^1]) || plan.Keys.Any(key => IsAlt(key) && key != alt && key != 0x12))
                        throw new InvalidOperationException(T(language, "ShortcutInput.ReleaseKeysFirst"));
                    sendKeys = [.. plan.Keys.Where(key => !IsAlt(key))];
                }
                else
                {
                    pointer = new AltReleaseMonitor(pointerWindow, alt);
                    if (!pointer.Ready || !IsKeyDown(alt)) throw new InvalidOperationException(T(language, "ShortcutInput.ReleaseKeysFirst"));
                    pointerGuard = PointerGuard.Lift(pointerGuard, target.Handle, alt);
                    lift = [pointer.Lift()];
                }
            }
            else await WaitForReleaseAsync(target, plan, language);
            if (mode == ShortcutInputMode.ScanCode && plan.Keys.Any(k => k is >= 0x60 and <= 0x69 or 0x6E)
                && (GetKeyState(0x90) & 1) == 0)
                throw new InvalidOperationException(T(language, "ShortcutInput.NumLockNeeded"));
            uint thread = GetWindowThreadProcessId(target.Handle, out _);
            nint layout = GetKeyboardLayout(thread);
            down = [.. lift, .. sendKeys.Select(k => KeyInput(k, false, mode, layout))];
            up = sendKeys.Reverse().Select(k => KeyInput(k, true, mode, layout)).ToArray();
            downSent = SendInput((uint)down.Length, down, Marshal.SizeOf<Input>());
            lastError = downSent == down.Length ? 0 : Marshal.GetLastWin32Error();
            pressed.AddRange(sendKeys.Take((int)downSent - lift.Length));
            if (downSent != down.Length)
                throw new InvalidOperationException(T(language, "ShortcutInput.InputRejected", downSent, down.Length, lastError));
            bool watched = pointer is not null && arrived is not null;
            long until = Environment.TickCount64 + (watched ? 900 : Math.Clamp(holdMilliseconds, 60, 2000)), again = Environment.TickCount64 + 130;
            while (Environment.TickCount64 < until)
            {
                await Task.Delay(watched ? 5 : 20, lifetime.Token);
                if (watched && arrived!()) break;
                if (!Matches(target) || GetForegroundWindow() != target.Handle)
                    throw new InvalidOperationException(T(language, "ShortcutInput.FocusChanged"));
                // EFF takes its key only with Alt up, and the keyboard may have brought Alt back before EFF looked.
                if (watched && Environment.TickCount64 >= again)
                {
                    Input[] press = [.. up, pointer!.Lift(), .. down.Skip(lift.Length)];
                    if (SendInput((uint)press.Length, press, Marshal.SizeOf<Input>()) != press.Length)
                        throw new InvalidOperationException(T(language, "ShortcutInput.InputRejected", 0, press.Length, Marshal.GetLastWin32Error()));
                    again = Environment.TickCount64 + 130;
                }
                else if (watched && pointer!.IsBack) SendInput(1, [pointer.Lift()], Marshal.SizeOf<Input>());
                keyStateObserved = keyStateObserved == true || plan.Keys.All(k => (GetAsyncKeyState(k) & 0x8000) != 0);
            }
            report = keyStateObserved == true
                ? T(language, "ShortcutInput.AcceptedObserved")
                : T(language, "ShortcutInput.AcceptedNotObserved");
        }
        catch (Exception ex) { failure = ex.Message; throw; }
        finally
        {
            if (pressed.Count > 0)
            {
                // Reuse the exact layout and encoding from key-down, including partial sends.
                Input[] release = downSent == down.Length ? up : up.Skip(up.Length - pressed.Count).ToArray();
                upSent = SendInput((uint)release.Length, release, Marshal.SizeOf<Input>());
                if (upSent != release.Length)
                {
                    failure = "Windows rejected key-release input.";
                    MainWindow.LogApplicationIssueWithStack("Shortcut key release", new InvalidOperationException("Windows rejected key-release input."));
                    report = T(language, "ShortcutInput.ReleaseRejected");
                    released = false;
                }
            }
            if (pointer is not null)
            {
                // Let pending physical release events reach the UI thread before restoring Alt.
                await Task.Delay(20);
                if (!pointer.RestoreAndClose())
                {
                    released = false;
                    report = T(language, "ShortcutInput.ReleaseRejected");
                    failure = report;
                }
                if (pointer.Released || !released) pointerGuard?.Stop();
                else pointerGuard?.Restored();
            }
            WriteInputDiagnostic(new { Utc = DateTimeOffset.UtcNow, TargetPid = target.ProcessId,
                Mode = mode.ToString(), Keys = plan.Keys.Select(k => $"0x{k:X2}").ToArray(),
                Packets = down.Select(i => new { i.Data.Keyboard.Vk, i.Data.Keyboard.Scan, i.Data.Keyboard.Flags }).ToArray(),
                DurationMs = holdMilliseconds, ElapsedMs = timing.ElapsedMilliseconds,
                DownAccepted = downSent, UpAccepted = upSent, KeyStateObserved = keyStateObserved,
                Security = security, Foreground = GetForegroundWindow().ToInt64(), Failure = failure, LastError = lastError });
            lastSend = Environment.TickCount64;
            busy = false;
        }
        return (report, released);
    }

    private static string T(string language, string key, params object?[] values) => UiText.Format(language, key, values);

    /// <summary>The window that listens for the release of Alt while a key goes out under it.</summary>
    public nint PointerWindow { get; set; }

    /// <summary>Waits a moment until at most Alt is held, which shows the game's pointer.</summary>
    internal static async Task WaitForPointerKeyOnlyAsync()
    {
        long until = Environment.TickCount64 + 5000;
        while (((HeldModifiers() & ~HotkeyChord.Alt) != 0 || IsKeyDown(0x5B) || IsKeyDown(0x5C)) && Environment.TickCount64 < until) await Task.Delay(15);
    }

    /// <summary>A key is held that would change the chord; it goes out once that is let go.</summary>
    public event Action? WaitingForRelease;

    /// <summary>
    /// Waits until the user holds no key that would change the chord, and throws when that takes too long or the game is left.
    /// Keys held by the user are never released or altered here. Holding one is usual: Endfield shows the pointer, which a
    /// click on the overlay needs, only while Alt is down.
    /// </summary>
    public async Task WaitForReleaseAsync(ShortcutTarget target, ShortcutKeyPlan plan, string language = UiLanguagePolicy.English)
    {
        ushort[] modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5];
        ushort[] keys = [.. modifiers, .. plan.Keys, .. plan.ForbiddenKeys];
        bool Held() => keys.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0);
        if (!Held()) return;
        // Only the pointer gesture should queue a delayed send. Other conflicts still fail immediately.
        if ((GetAsyncKeyState(0x12) & 0x8000) == 0)
            throw new InvalidOperationException(T(language, "ShortcutInput.ReleaseKeysFirst"));
        WaitingForRelease?.Invoke();
        long until = Environment.TickCount64 + LongestHoldMilliseconds;
        while (true)
        {
            if (Environment.TickCount64 >= until) throw new InvalidOperationException(T(language, "ShortcutInput.ReleaseKeysFirst"));
            if (!IsTargetForeground(target)) throw new InvalidOperationException(T(language, "ShortcutInput.FocusChanged"));
            if (Held())
            {
                await Task.Delay(15, lifetime.Token);
                continue;
            }
            // The game must see Alt up for a full interval. Focus may change during this last delay.
            await Task.Delay(ReleasedMilliseconds, lifetime.Token);
            if (!IsTargetForeground(target)) throw new InvalidOperationException(T(language, "ShortcutInput.FocusChanged"));
            if (!Held()) return;
        }
    }

    private static bool Matches(ShortcutTarget target)
    {
        if (!IsWindow(target.Handle) || !IsWindowVisible(target.Handle)) return false;
        GetWindowThreadProcessId(target.Handle, out uint pid);
        if (pid != target.ProcessId) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.StartTime.ToUniversalTime().Ticks == target.StartTicks;
        }
        catch { return false; }
    }

    internal static bool IsTargetForeground(ShortcutTarget target) => Matches(target) && GetForegroundWindow() == target.Handle;
    internal static nint ForegroundWindow => GetForegroundWindow();

    /// <summary>The chosen window is still the same process's window.</summary>
    internal static bool IsRunning(ShortcutTarget target) => Matches(target);

    /// <summary>The window is one of the manager's own.</summary>
    internal static bool IsOwnWindow(nint window) => GetWindowThreadProcessId(window, out uint pid) != 0 && pid == Environment.ProcessId;

    /// <summary>The window belongs to a game the manager knows by its process.</summary>
    internal static bool IsGameWindow(nint window)
    {
        GetWindowThreadProcessId(window, out uint pid);
        if (pid == 0 || pid == Environment.ProcessId) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return GameWindowDetection.Find([new GameWindowCandidate(process.ProcessName, string.Empty)]) == 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>The key is down now, whichever window gets it.</summary>
    internal static bool IsKeyDown(uint key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;
    /// <summary>Whether the key is down, and whether it was pressed since this was asked last (another program may have taken that).</summary>
    internal static (bool Down, bool Since) KeyPressed(uint key)
    {
        short state = GetAsyncKeyState((int)key);
        return (state < 0, (state & 1) != 0);
    }

    /// <summary>Ctrl, Alt and Shift as they are held now, as a <see cref="HotkeyChord"/> has them.</summary>
    internal static uint HeldModifiers()
        => (IsKeyDown(0x11) ? HotkeyChord.Control : 0) | (IsKeyDown(0x12) ? HotkeyChord.Alt : 0) | (IsKeyDown(0x10) ? HotkeyChord.Shift : 0);

    /// <summary>The usable chord the user holds down now, read from the keys themselves; null when there is none.</summary>
    internal static HotkeyChord? HeldChord()
    {
        uint modifiers = HeldModifiers();
        if (modifiers == 0) return null;
        for (uint key = 0x21; key <= 0x7B; key++)
            if (new HotkeyChord(modifiers, key) is { IsValid: true } chord && IsKeyDown(key)) return chord;
        return null;
    }

    /// <summary>Waits until Ctrl, Alt, Shift and the Windows keys are up; false when one is still held at the end.</summary>
    internal static async Task<bool> WaitForModifiersReleasedAsync(TimeSpan limit)
    {
        long until = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        while (new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0))
        {
            if (Environment.TickCount64 >= until) return false;
            await Task.Delay(25);
        }
        return true;
    }

    internal static bool FocusTarget(ShortcutTarget target)
    {
        if (!Matches(target)) return false;
        if (IsIconic(target.Handle)) ShowWindow(target.Handle, 9);
        return GetForegroundWindow() == target.Handle || SetForegroundWindow(target.Handle);
    }

    /// <summary>One of the manager's own windows to the front, which Windows allows right after a click on it.</summary>
    internal static bool BringToFront(nint window) => GetForegroundWindow() == window || SetForegroundWindow(window);

    private static Input KeyInput(ushort key, bool up, ShortcutInputMode mode, nint layout)
    {
        ushort physical = key switch { 0x10 => 0xA0, 0x11 => 0xA2, 0x12 => 0xA4, _ => key };
        var packet = KeyboardInputPacket.Create(key, MapVirtualKeyEx(physical, 4, layout), up, mode);
        return new() { Type = 1, Data = new() { Keyboard = new()
        { Vk = packet.VirtualKey, Scan = packet.Scan, Flags = packet.Flags } } };
    }

    private static void WriteInputDiagnostic(object entry)
    {
        try
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "diagnostics");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "shortcut-input.jsonl");
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.Move(path, path + ".previous", true);
            File.AppendAllText(path, JsonSerializer.Serialize(entry) + Environment.NewLine);
        }
        catch { /* A local diagnostic failure must not interrupt key release. */ }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        pointerGuard?.Stop();
    }

    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)] private struct KeyboardInput
    { public ushort Vk, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput
    { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    private delegate bool EnumWindowProc(nint hwnd, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowProc callback, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, nint layout);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
