using System.Diagnostics;
using System.Runtime.InteropServices;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

internal sealed partial class ShortcutInputService
{
    private PointerGuard? pointerGuard;

    /// <summary>
    /// Keeps the pointer where the user has it while Alt is held. While Alt is lifted for a key the game turns the view with the
    /// mouse and puts the pointer in the middle of its window, and it may do so again long after Alt is back: a reload holds it up.
    /// So this goes on until the user lets go of Alt or the game had time enough, over all keys sent meanwhile. The second key of
    /// a switch must not take the middle for the user's place.
    /// </summary>
    private sealed class PointerGuard
    {
        private const int LiftedMilliseconds = 10_000, RestoredMilliseconds = 5_000, GoneMilliseconds = 80;
        private readonly nint game;
        private readonly ushort side;
        private readonly PointerKeeper keeper;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private volatile bool lifted = true, stopped;
        private long until = LiftedMilliseconds;

        private PointerGuard(nint game, ushort side, ScreenPoint place)
        {
            this.game = game;
            this.side = side;
            keeper = new(place.X, place.Y);
        }

        /// <summary>Call before Alt is lifted: goes on with <paramref name="current"/> while it runs, or starts where the pointer is.</summary>
        public static PointerGuard? Lift(PointerGuard? current, nint game, ushort side)
        {
            if (current is { stopped: false } && current.game == game && current.side == side)
            {
                current.lifted = true;
                Interlocked.Exchange(ref current.until, current.clock.ElapsedMilliseconds + LiftedMilliseconds);
                // It may have ended just now.
                if (!current.stopped) return current;
            }
            current?.Stop();
            if (!GetCursorPos(out ScreenPoint place)) return null;
            var guard = new PointerGuard(game, side, place);
            // A thread of its own: the window is busy showing the switch just when the pointer is pulled.
            new Thread(guard.Run) { IsBackground = true, Name = "Pointer under Alt" }.Start();
            return guard;
        }

        /// <summary>Alt is down again.</summary>
        public void Restored()
        {
            Interlocked.Exchange(ref until, clock.ElapsedMilliseconds + RestoredMilliseconds);
            lifted = false;
        }

        public void Stop() => stopped = true;

        private void Run()
        {
            int pulls = 0;
            long lastPull = 0, gone = 0;
            string end = "stopped";
            while (!stopped)
            {
                long now = clock.ElapsedMilliseconds;
                if (now >= Interlocked.Read(ref until)) { end = "time"; break; }
                if (GetForegroundWindow() != game) { end = "window"; break; }
                if (lifted) gone = 0;
                else if (!IsKeyDown(side))
                {
                    // The pointer is the game's again.
                    if (gone == 0) gone = now;
                    else if (now - gone >= GoneMilliseconds) { end = "alt"; break; }
                }
                else
                {
                    gone = 0;
                    if (GetCursorPos(out ScreenPoint place) && Middle() is { } middle && keeper.Look((place.X, place.Y), middle) is { } home)
                    {
                        SetCursorPos(home.X, home.Y);
                        pulls++;
                        lastPull = now;
                    }
                }
                Thread.Sleep(5);
            }
            stopped = true;
            WriteInputDiagnostic(new { Utc = DateTimeOffset.UtcNow, PointerPutBack = pulls, LastAtMs = lastPull, WatchedMs = clock.ElapsedMilliseconds, End = end });
        }

        private (int X, int Y)? Middle()
        {
            if (!GetClientRect(game, out ClientBox box)) return null;
            var middle = new ScreenPoint { X = box.Right / 2, Y = box.Bottom / 2 };
            return ClientToScreen(game, ref middle) ? (middle.X, middle.Y) : null;
        }

        [StructLayout(LayoutKind.Sequential)] private struct ScreenPoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct ClientBox { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint point);
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out ClientBox box);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref ScreenPoint point);
    }

    // A physical Alt release must win over the temporary logical key-up. Listen only during the click,
    // using the same window message mechanism as WheelPointer. No other key is stored or intercepted.
    private sealed class AltReleaseMonitor
    {
        private readonly nint window;
        private readonly ushort side;
        private readonly SubclassProc callback;
        private bool lifted, released;
        public bool Ready { get; }
        /// <summary>The user let go of Alt while it was lifted.</summary>
        public bool Released => released;

        public AltReleaseMonitor(nint window, ushort side)
        {
            this.window = window;
            this.side = side;
            callback = OnMessage;
            if (SetWindowSubclass(window, callback, 84, 0)) Ready = Listen(0x100, window);
        }

        private Input AltInput(bool up)
        {
            Input packet = KeyInput(side, up, ShortcutInputMode.ScanCode, GetKeyboardLayout(0));
            packet.Data.Keyboard.Extra = Marker;
            return packet;
        }

        /// <summary>Alt is down again though the keys need it up: its keyboard repeats it, and it was not let go.</summary>
        public bool IsBack => lifted && !released && IsKeyDown(side);

        /// <summary>Alt's release, to go out in one piece with the keys: held down, the keyboard presses Alt again every 30 ms or so.</summary>
        public Input Lift()
        {
            lifted = true;
            return AltInput(up: true);
        }

        public bool RestoreAndClose()
        {
            try { return !lifted || released || IsKeyDown(side) || SendInput(1, [AltInput(up: false)], Marshal.SizeOf<Input>()) == 1; }
            finally
            {
                if (Ready) Listen(1, 0);
                RemoveWindowSubclass(window, callback, 84);
            }
        }

        private const uint Marker = 0x494D4D41;
        private nint OnMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
        {
            if (message == 0xFF)
            {
                int size = Marshal.SizeOf<RawKeyboard>();
                if (GetRawInputData(lParam, 0x10000003, out RawKeyboard key, ref size, Marshal.SizeOf<RawHeader>()) == size
                    && key.Header.Type == 1 && key.Extra != Marker && key.MakeCode == 0x38
                    && (key.Flags & 1) != 0 && ((key.Flags & 2) != 0) == (side == 0xA5)) released = true;
            }
            return DefSubclassProc(hwnd, message, wParam, lParam);
        }

        private static bool Listen(uint flags, nint target)
            => RegisterRawInputDevices([new RawInputDevice { UsagePage = 1, Usage = 6, Flags = flags, Target = target }], 1, Marshal.SizeOf<RawInputDevice>());

        [StructLayout(LayoutKind.Sequential)] private struct RawKeyboard
        {
            public RawHeader Header;
            public ushort MakeCode, Flags, Reserved, VKey;
            public uint Message, Extra;
        }
        private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);
        [StructLayout(LayoutKind.Sequential)] private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public nint Target; }
        [StructLayout(LayoutKind.Sequential)] private struct RawHeader { public uint Type, Size; public nint Device, Parameter; }
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, int size);
        [DllImport("user32.dll")] private static extern int GetRawInputData(nint input, uint command, out RawKeyboard data, ref int size, int headerSize);
        [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
        [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
        [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
    }
}
