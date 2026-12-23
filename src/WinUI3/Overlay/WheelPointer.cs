using System.Runtime.InteropServices;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The mouse while the wheel is open (OV-37). Mostly that is where the pointer is. A game that hides the pointer also puts it
/// back to the same place all the time, so there the mouse's own moves are read (raw input, only as long as the wheel is
/// open). Nothing is kept from the game and no hook is installed.
/// </summary>
internal sealed class WheelPointer : IDisposable
{
    private readonly nint handle;
    private readonly SubclassProc callback;
    private int movedX, movedY;
    // A mouse that reports places instead of moves, as over a remote connection: the last one.
    private (int X, int Y)? reported;

    public WheelPointer(nint handle)
    {
        this.handle = handle;
        callback = OnMessage;
        if (SetWindowSubclass(handle, callback, 83, 0)) Listen(0x100, handle); // RIDEV_INPUTSINK: also while the game is in front
    }

    /// <summary>The pointer's place on the screen.</summary>
    public static (int X, int Y) Place => GetCursorPos(out Point point) ? (point.X, point.Y) : (0, 0);

    public static bool IsHidden
    {
        get
        {
            var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
            return GetCursorInfo(ref info) && info.Flags == 0;
        }
    }

    /// <summary>How far the mouse moved since this was last asked.</summary>
    public (int X, int Y) TakeMoves()
    {
        (int X, int Y) moves = (movedX, movedY);
        movedX = movedY = 0;
        return moves;
    }

    public void Dispose()
    {
        Listen(0x1, 0); // RIDEV_REMOVE
        RemoveWindowSubclass(handle, callback, 83);
    }

    private static void Listen(uint flags, nint target)
        => RegisterRawInputDevices([new RawInputDevice { UsagePage = 1, Usage = 2, Flags = flags, Target = target }], 1, Marshal.SizeOf<RawInputDevice>());

    private nint OnMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == 0x00FF) // WM_INPUT
        {
            int size = Marshal.SizeOf<RawMouse>();
            if (GetRawInputData(lParam, 0x10000003, out RawMouse mouse, ref size, Marshal.SizeOf<RawHeader>()) > 0 && mouse.Header.Type == 0) Add(mouse);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void Add(RawMouse mouse)
    {
        if ((mouse.Flags & 1) == 0)
        {
            movedX += mouse.X;
            movedY += mouse.Y;
            return;
        }
        // Places are 0 to 65535 across the primary display, or across all displays.
        bool all = (mouse.Flags & 2) != 0;
        var at = ((int)((long)mouse.X * GetSystemMetrics(all ? 78 : 0) / 65535), (int)((long)mouse.Y * GetSystemMetrics(all ? 79 : 1) / 65535));
        if (reported is { } last)
        {
            movedX += at.Item1 - last.X;
            movedY += at.Item2 - last.Y;
        }
        reported = at;
    }

    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size; public uint Flags; public nint Cursor; public Point Place; }
    [StructLayout(LayoutKind.Sequential)] private struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public nint Target; }
    [StructLayout(LayoutKind.Sequential)] private struct RawHeader { public uint Type, Size; public nint Device, Parameter; }
    [StructLayout(LayoutKind.Sequential)] private struct RawMouse { public RawHeader Header; public ushort Flags; public uint Buttons, RawButtons; public int X, Y; public uint Extra; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, int size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(nint input, uint command, out RawMouse data, ref int size, int headerSize);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
}
