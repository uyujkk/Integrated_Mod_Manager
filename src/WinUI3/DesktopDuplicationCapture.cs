using System.Runtime.InteropServices;
using IntegratedModManager.Core.Presets;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Screen pixels through the system's display duplication (DXGI Desktop Duplication): the graphics card keeps the last
/// desktop image and copies only the asked area to memory, about 0.5 ms for a HUD region where a screen-DC copy takes
/// about 18. Null whenever it cannot answer (an area across displays, a rotated display, a mode or full-screen change,
/// an HDR display, no free duplication: the system allows four per session), and the caller copies from the screen DC as before.
/// One display at a time, kept until <see cref="Release"/>. No process memory is read and nothing is injected.
/// </summary>
internal sealed unsafe class DesktopDuplicationCapture
{
    public static DesktopDuplicationCapture Shared { get; } = new();

    private const int WaitTimeout = unchecked((int)0x887A0027), AccessLost = unchecked((int)0x887A0026), NotFound = unchecked((int)0x887A0002);
    private const uint FormatBgra = 87, UsageDefault = 0, UsageStaging = 3, CpuRead = 0x20000, MapRead = 1;
    private static readonly Guid Factory1 = new("770aae78-f26f-4dba-a829-253c83d1b387"),
        Output1 = new("00cddea8-939b-4b83-a340-a685226666cc"), Output6 = new("068346e8-aaec-4b84-add7-137f513f77a1"), Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private readonly object _gate = new();
    private nint _device, _context, _duplication, _lastFrame, _staging, _monitor;
    private int _stagingWidth, _stagingHeight;
    private PixelRect _desktop;
    private bool _hasFrame;
    // After a failure, setting up again waits a little: a mode change settles, and a display that cannot be duplicated
    // (exclusive full screen, the secure desktop) is not asked again every 0.7 seconds.
    private long _retryAfter;

    /// <summary>Why the last setup or capture failed, for the log; null while it works.</summary>
    public string? LastFailure { get; private set; }

    /// <summary>The BGRA pixels of this screen area (alpha 255), or null to fall back.</summary>
    public byte[]? TryCapture(PixelRect area)
    {
        if (area.Width < 1 || area.Height < 1 || (long)area.Width * area.Height > 33_177_600) return null;
        lock (_gate)
        {
            try { return CaptureLocked(area); }
            catch (Exception error)
            {
                LastFailure = error.Message;
                ReleaseLocked();
                // What the display cannot do stays so until its mode changes.
                _retryAfter = Environment.TickCount64 + (error is NotSupportedException ? 30_000 : 5000);
                return null;
            }
        }
    }

    /// <summary>Gives the duplication back (recognition turned off or paused); the next capture sets it up again.</summary>
    public void Release()
    {
        lock (_gate) ReleaseLocked();
    }

    private byte[]? CaptureLocked(PixelRect area)
    {
        var bounds = new Rect { Left = area.X, Top = area.Y, Right = area.X + area.Width, Bottom = area.Y + area.Height };
        nint monitor = MonitorFromRect(ref bounds, 0);
        if (monitor == 0) return null;
        if (_duplication != 0 && monitor != _monitor) ReleaseLocked();
        if (_duplication == 0)
        {
            if (Environment.TickCount64 < _retryAfter) return null;
            Open(monitor);
        }
        if (area.Within(_desktop) is not { } box || !Refresh()) return null;
        return Copy(box);
    }

    // Takes the newest desktop image, if the display changed since the last one, into _lastFrame.
    private bool Refresh()
    {
        byte* info = stackalloc byte[64];
        nint resource;
        // The first image after setting up may take a moment; later, no new frame means nothing changed.
        long until = Environment.TickCount64 + 100;
        do
        {
            uint wait = _hasFrame ? 0u : (uint)Math.Max(0, until - Environment.TickCount64);
            int result = Call(_duplication, 8, wait, (nint)info, (nint)(&resource));
            if (result == WaitTimeout) return _hasFrame;
            if (result == AccessLost)
            {
                ReleaseLocked();
                _retryAfter = Environment.TickCount64 + 1000;
                return false;
            }
            Check(result);
            try
            {
                // Without a present time a frame has no newer desktop image: only the pointer moved, or nothing was shown since
                // setting up, and then its picture is all black. That one is never used either.
                if (*(long*)info != 0)
                {
                    nint texture = QueryInterface(resource, Texture2D);
                    try { CallVoid(_context, 47, _lastFrame, texture); }
                    finally { Release(texture); }
                    _hasFrame = true;
                }
            }
            finally
            {
                Release(resource);
                Call(_duplication, 14);
            }
        }
        while (!_hasFrame && Environment.TickCount64 < until);
        return _hasFrame;
    }

    private byte[] Copy(PixelRect box)
    {
        if (_staging == 0 || _stagingWidth != box.Width || _stagingHeight != box.Height)
        {
            if (_staging != 0) Release(_staging);
            // Cleared first: if creating fails, the release after the failure must not release the old one again.
            _staging = 0;
            _staging = CreateTexture(box.Width, box.Height, UsageStaging, CpuRead);
            (_stagingWidth, _stagingHeight) = (box.Width, box.Height);
        }
        uint* region = stackalloc uint[6] { (uint)box.X, (uint)box.Y, 0, (uint)(box.X + box.Width), (uint)(box.Y + box.Height), 1 };
        // CopySubresourceRegion(destination, 0, 0, 0, 0, source, 0, region)
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, nint, uint, uint*, void>)Slot(_context, 46))
            (_context, _staging, 0, 0, 0, 0, _lastFrame, 0, region);
        nint* mapped = stackalloc nint[2];
        Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, nint*, int>)Slot(_context, 14))(_context, _staging, 0, MapRead, 0, mapped));
        var pixels = new byte[checked(box.Width * box.Height * 4)];
        try
        {
            uint pitch = (uint)mapped[1];
            int row = box.Width * 4;
            for (int y = 0; y < box.Height; y++) Marshal.Copy(mapped[0] + (nint)(y * pitch), pixels, y * row, row);
        }
        finally { ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)Slot(_context, 15))(_context, _staging, 0); }
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return pixels;
    }

    // Finds the display's adapter and output, and duplicates that output with a device on the same adapter.
    private void Open(nint monitor)
    {
        Guid factoryId = Factory1;
        nint factory;
        Check(CreateDXGIFactory1(&factoryId, &factory));
        // DXGI_OUTPUT_DESC: name (64 bytes), desktop rectangle, attached, rotation, monitor.
        byte* description = stackalloc byte[96];
        try
        {
            for (uint a = 0; ; a++)
            {
                nint adapter;
                int found = Call(factory, 12, a, (nint)(&adapter));
                if (found == NotFound) break;
                Check(found);
                try
                {
                    for (uint o = 0; ; o++)
                    {
                        nint output;
                        int has = Call(adapter, 7, o, (nint)(&output));
                        if (has == NotFound) break;
                        Check(has);
                        try
                        {
                            Check(Call(output, 7, (nint)description));
                            if (*(nint*)(description + 88) != monitor) continue;
                            // A rotated display gives unrotated frames; the screen DC handles it instead.
                            if (*(int*)(description + 84) > 1) throw new NotSupportedException("Rotated display.");
                            // An HDR display's frames come converted without its brightness for ordinary pictures: far too bright,
                            // and a light scene is plain white. The screen DC gives the colours as they look.
                            if (IsHdr(output)) throw new NotSupportedException("HDR display.");
                            int* rectangle = (int*)(description + 64);
                            OpenOutput(adapter, output, monitor, new PixelRect(rectangle[0], rectangle[1], rectangle[2] - rectangle[0], rectangle[3] - rectangle[1]));
                            return;
                        }
                        finally { Release(output); }
                    }
                }
                finally { Release(adapter); }
            }
        }
        finally { Release(factory); }
        throw new InvalidOperationException("No output shows this display.");
    }

    private static bool IsHdr(nint output)
    {
        Guid id = Output6;
        nint output6;
        // Windows without this interface (before 10 1703) is taken as it was.
        if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(output, 0))(output, &id, &output6) < 0) return false;
        try
        {
            // DXGI_OUTPUT_DESC1: as DXGI_OUTPUT_DESC, then bits per colour, colour space and the display's brightness.
            byte* description = stackalloc byte[160];
            Check(Call(output6, 27, (nint)description));
            return *(int*)(description + 100) == 12; // RGB_FULL_G2084_NONE_P2020
        }
        finally { Release(output6); }
    }

    private void OpenOutput(nint adapter, nint output, nint monitor, PixelRect desktop)
    {
        try
        {
            // An adapter given means the driver type is "unknown"; BGRA support is what the desktop image needs.
            Check(D3D11CreateDevice(adapter, 0, 0, 0x20, 0, 0, 7, out _device, out _, out _context));
            nint output1 = QueryInterface(output, Output1);
            try
            {
                nint duplication;
                Check(Call(output1, 22, _device, (nint)(&duplication)));
                _duplication = duplication;
            }
            finally { Release(output1); }
            // DXGI_OUTDUPL_DESC starts with the mode's width and height.
            uint* description = stackalloc uint[9];
            CallVoid(_duplication, 7, (nint)description);
            _lastFrame = CreateTexture((int)description[0], (int)description[1], UsageDefault, 0);
            (_monitor, _desktop, _hasFrame) = (monitor, desktop, false);
        }
        catch
        {
            ReleaseLocked();
            throw;
        }
    }

    private nint CreateTexture(int width, int height, uint usage, uint cpuAccess)
    {
        // D3D11_TEXTURE2D_DESC: size, one mip level and array slice, BGRA, one sample, usage, no binding, CPU access.
        uint* description = stackalloc uint[11] { (uint)width, (uint)height, 1, 1, FormatBgra, 1, 0, usage, 0, cpuAccess, 0 };
        nint texture;
        Check(((delegate* unmanaged[Stdcall]<nint, uint*, nint, nint*, int>)Slot(_device, 5))(_device, description, 0, &texture));
        return texture;
    }

    private void ReleaseLocked()
    {
        foreach (nint item in new[] { _staging, _lastFrame, _duplication, _context, _device })
            if (item != 0) Release(item);
        (_staging, _lastFrame, _duplication, _context, _device, _monitor) = (0, 0, 0, 0, 0, 0);
        (_stagingWidth, _stagingHeight, _hasFrame) = (0, 0, false);
    }

    // ---- COM calls by vtable slot ----

    private static nint Slot(nint instance, int index) => (*(nint**)instance)[index];

    private static int Call(nint instance, int index)
        => ((delegate* unmanaged[Stdcall]<nint, int>)Slot(instance, index))(instance);

    // Concrete argument types only: the runtime cannot call through a function pointer with generic arguments.
    private static int Call(nint instance, int index, nint first)
        => ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(instance, index))(instance, first);

    private static int Call(nint instance, int index, nint first, nint second)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Slot(instance, index))(instance, first, second);

    private static int Call(nint instance, int index, uint first, nint second)
        => ((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)Slot(instance, index))(instance, first, second);

    private static int Call(nint instance, int index, uint first, nint second, nint third)
        => ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)Slot(instance, index))(instance, first, second, third);

    private static void CallVoid(nint instance, int index, nint first)
        => ((delegate* unmanaged[Stdcall]<nint, nint, void>)Slot(instance, index))(instance, first);

    private static void CallVoid(nint instance, int index, nint first, nint second)
        => ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)Slot(instance, index))(instance, first, second);

    private static nint QueryInterface(nint instance, Guid id)
    {
        nint result;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(instance, 0))(instance, &id, &result));
        return result;
    }

    private static void Release(nint instance) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(instance, 2))(instance);

    private static void Check(int result)
    {
        if (result < 0) Marshal.ThrowExceptionForHR(result);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref Rect rect, uint flags);
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(Guid* id, nint* factory);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags,
        nint levels, uint levelCount, uint sdkVersion, out nint device, out int level, out nint context);
}
