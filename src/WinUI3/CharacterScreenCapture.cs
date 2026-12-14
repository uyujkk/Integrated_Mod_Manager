using System.Runtime.InteropServices;

namespace ModFolderCopier.WinUI;

internal sealed record CharacterFrame(int Width, int Height, byte[] Bgra);

/// <summary>Visible desktop pixels in the selected game's client rectangle. No process-memory reads.</summary>
internal static class CharacterScreenCapture
{
    public static bool OverlapsRegion(nint overlay, ShortcutTarget target, IntegratedModManager.Core.Online.CharacterScreenRegion region)
    {
        if (!GetClientRect(target.Handle, out var client) || !GetWindowRect(overlay, out var panel)) return true;
        var origin = new Point();
        if (!ClientToScreen(target.Handle, ref origin)) return true;
        double left = origin.X + region.X * client.Right, top = origin.Y + region.Y * client.Bottom;
        return panel.Left < left + region.Width * client.Right && panel.Right > left
            && panel.Top < top + region.Height * client.Bottom && panel.Bottom > top;
    }
    public static IntegratedModManager.Core.Presets.PixelRect? ClientScreenRect(nint window)
    {
        var origin = new Point();
        if (!GetClientRect(window, out var client) || !ClientToScreen(window, ref origin)) return null;
        return new(origin.X, origin.Y, client.Right, client.Bottom);
    }

    /// <summary>Whatever the screen shows in this area, with no foreground requirement. Null when it cannot be read.</summary>
    public static byte[]? CaptureScreenArea(IntegratedModManager.Core.Presets.PixelRect area)
    {
        if (area.Width < 1 || area.Height < 1 || (long)area.Width * area.Height > 33_177_600) return null;
        nint screen = GetDC(0), memory = 0, bitmap = 0, previous = 0;
        try
        {
            memory = CreateCompatibleDC(screen);
            var info = new BitmapInfo { Size = 40, Width = area.Width, Height = -area.Height, Planes = 1, Bits = 32 };
            bitmap = CreateDIBSection(screen, ref info, 0, out nint pixels, 0, 0);
            if (memory == 0 || bitmap == 0 || pixels == 0) return null;
            previous = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.X, area.Y, 0x00CC0020)) return null;
            var bytes = new byte[checked(area.Width * area.Height * 4)];
            Marshal.Copy(pixels, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            if (previous != 0 && memory != 0) SelectObject(memory, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            if (screen != 0) ReleaseDC(0, screen);
        }
    }

    /// <summary>
    /// Only the part of the game's client area that the region covers (as fractions of it), with the same checks as
    /// <see cref="Capture"/>: the game in front and fully on screen.
    /// </summary>
    public static CharacterFrame CaptureRegion(ShortcutTarget target, IntegratedModManager.Core.Online.CharacterScreenRegion region, string language)
    {
        if (!region.IsValid) throw new ArgumentException("Invalid region.", nameof(region));
        (Point origin, int width, int height) = CheckedClientArea(target, language);
        int left = Math.Clamp((int)Math.Floor(region.X * width), 0, width - 1), top = Math.Clamp((int)Math.Floor(region.Y * height), 0, height - 1);
        int right = Math.Clamp((int)Math.Ceiling((region.X + region.Width) * width), left + 1, width);
        int bottom = Math.Clamp((int)Math.Ceiling((region.Y + region.Height) * height), top + 1, height);
        var area = new IntegratedModManager.Core.Presets.PixelRect(origin.X + left, origin.Y + top, right - left, bottom - top);
        // The display duplication first (far cheaper every 0.7 seconds), the screen DC when it cannot answer.
        if (DesktopDuplicationCapture.Shared.TryCapture(area) is { } pixels)
        {
            if (!ShortcutInputService.IsTargetForeground(target)) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.FocusChangedDuringCapture"));
            return new(area.Width, area.Height, pixels);
        }
        return Blit(target, language, area.X, area.Y, area.Width, area.Height);
    }

    public static CharacterFrame Capture(ShortcutTarget target, string language)
    {
        (Point origin, int width, int height) = CheckedClientArea(target, language);
        return Blit(target, language, origin.X, origin.Y, width, height);
    }

    // The game's client area on screen, refusing a game that is not in front, too small or partly off screen.
    private static (Point Origin, int Width, int Height) CheckedClientArea(ShortcutTarget target, string language)
    {
        if (!ShortcutInputService.IsTargetForeground(target)) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.KeepGameInForeground"));
        if (!GetClientRect(target.Handle, out var rect)) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.CannotReadTargetBounds"));
        var origin = new Point();
        if (!ClientToScreen(target.Handle, ref origin)) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.CannotLocateTarget"));
        int width = rect.Right, height = rect.Bottom;
        if (width < 32 || height < 32 || (long)width * height > 33_177_600) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.UnsupportedTargetSize"));
        // Reject partly offscreen windows rather than matching unrelated desktop pixels.
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77);
        if (origin.X < left || origin.Y < top || origin.X + width > left + GetSystemMetrics(78)
            || origin.Y + height > top + GetSystemMetrics(79)) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.TargetMustBeOnScreen"));
        return (origin, width, height);
    }

    private static CharacterFrame Blit(ShortcutTarget target, string language, int x, int y, int width, int height)
    {
        nint screen = GetDC(0), memory = 0, bitmap = 0, previous = 0;
        try
        {
            memory = CreateCompatibleDC(screen);
            var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
            bitmap = CreateDIBSection(screen, ref info, 0, out nint pixels, 0, 0);
            if (memory == 0 || bitmap == 0 || pixels == 0) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.CannotAllocateSurface"));
            previous = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, width, height, screen, x, y, 0x00CC0020 | 0x40000000))
                throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.CaptureFailed"));
            var bytes = new byte[checked(width * height * 4)];
            Marshal.Copy(pixels, bytes, 0, bytes.Length);
            for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
            if (!ShortcutInputService.IsTargetForeground(target)) throw new InvalidOperationException(UiText.Get(language, "ScreenCapture.FocusChangedDuringCapture"));
            return new(width, height, bytes);
        }
        finally
        {
            if (previous != 0 && memory != 0) SelectObject(memory, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memory != 0) DeleteDC(memory);
            if (screen != 0) ReleaseDC(0, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int XPels, YPels; public uint Used, Important; }
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref Point point);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint pixels, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dc, int x, int y, int width, int height, nint source, int sx, int sy, uint operation);
}
