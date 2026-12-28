using System.Runtime.InteropServices;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

internal sealed partial class ShortcutInputService
{
    // A physical Alt release must win over the temporary logical key-up. Listen only during the click,
    // using the same window message mechanism as WheelPointer. No other key is stored or intercepted.
    private sealed class AltReleaseMonitor
    {
        private readonly nint window;
        private readonly ushort side;
        private readonly SubclassProc callback;
        private bool lifted, released;
        public bool Ready { get; }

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
