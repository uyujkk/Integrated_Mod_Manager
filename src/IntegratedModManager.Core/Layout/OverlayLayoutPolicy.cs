namespace IntegratedModManager.Core.Layout;

/// <summary>Where the overlay was on one display, in DIP relative to that display's work area (saved in beta-shell.json).</summary>
public sealed class OverlayPlacement
{
    /// <summary>The display: its device name and resolution, so another monitor on the same port is a new display.</summary>
    public string Display { get; set; } = string.Empty;
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }

    /// <summary>The tallest the user made it; the panel is as tall as its content up to this.</summary>
    public double MaxHeight { get; set; }
}

/// <summary>A display's work area in physical pixels and its scale (DPI / 96).</summary>
public sealed record OverlayDisplay(string Key, WindowRect WorkArea, double Scale);

/// <summary>
/// The overlay's size and place: remembered per display (last used first), restored on that display while it is
/// connected and inside its work area, otherwise on the game's display (else the primary one) at the default spot;
/// snapped to the work area's edges while it is dragged near them; moved back onto a connected display when its own
/// is unplugged or its work area shrinks (OV-11). Sizes are DIP, so a scale change on the display keeps the look.
/// </summary>
public static class OverlayLayoutPolicy
{
    public const double DefaultWidth = 420, DefaultMaxHeight = 860, MinimumWidth = 300, MinimumHeight = 120, Margin = 20, SnapDistance = 16;

    /// <summary>The panel as one row (OV-09): its height, and the widths its parts are laid out with.</summary>
    public const double ToolbarHeight = 40, ToolbarButtonWidth = 32, ToolbarPositionWidth = 34;

    /// <summary>
    /// How many of the row's less needed buttons (random, undo, menu, ball) fit in a row this wide (DIP, without the window's
    /// invisible resize frame): none in the narrowest panel, where the character still has room for a short name, and one
    /// more for every 40 DIP. The default width has two and a readable name.
    /// </summary>
    /// <param name="status">A failure's icon is shown and takes the room of one.</param>
    public static int ToolbarExtras(double width, bool status)
        => Math.Clamp((int)Math.Floor((width - MinimumWidth) / 40) - (status ? 1 : 0), 0, 4);

    /// <summary>The panel put away as a ball (OV-10): its size, and how far the pointer goes before that is a drag and no click (DIP).</summary>
    public const double BallSize = 48, DragDistance = 4;

    public static bool IsDrag(int x, int y, double scale) => Math.Max(Math.Abs(x), Math.Abs(y)) > DragDistance * scale;

    /// <summary>
    /// Where the ball appears: its last place on the panel's display, else the panel's top right corner, where the button
    /// that puts it away is; wholly inside the work area. Without places it keeps a ball itself on a connected display.
    /// </summary>
    public static WindowRect BallBounds(IReadOnlyList<OverlayPlacement> places, IReadOnlyList<OverlayDisplay> displays, WindowRect panel, int width, int height)
    {
        var ball = new WindowRect(panel.X + panel.Width - width, panel.Y, width, height);
        if (DisplayOf(displays, panel) is not { } display) return ball;
        if (places.FirstOrDefault(place => place.Display == display.Key) is { } place)
        {
            ball = ball with
            {
                X = display.WorkArea.X + (int)Math.Round(place.Left * display.Scale),
                Y = display.WorkArea.Y + (int)Math.Round(place.Top * display.Scale)
            };
        }
        return Clamp(ball, display);
    }

    /// <summary>Text sizes the compact view offers for the keys; the full view uses the body size (14).</summary>
    public static readonly int[] CompactFontSizes = [12, 14, 16, 18, 20];

    public const int DefaultCompactFontSize = 14;

    /// <summary>A saved size, or the default when it is missing or not one of the offered sizes.</summary>
    public static int CompactFontSize(int? saved) => saved is { } size && CompactFontSizes.Contains(size) ? size : DefaultCompactFontSize;

    /// <summary>The display a key names, or null when it is not connected now.</summary>
    public static OverlayDisplay? Find(IReadOnlyList<OverlayDisplay> displays, string? key)
        => string.IsNullOrEmpty(key) ? null : displays.FirstOrDefault(display => display.Key == key);

    /// <summary>
    /// Where to open: the most recent placement whose display is connected, clamped into its work area; with none
    /// (first use, or its display was unplugged), the top right of <paramref name="fallback"/> at the default size:
    /// the game's display when known (OV-11), else the primary display.
    /// </summary>
    /// <param name="height">The panel's height when it is not its largest one: a toolbar at the bottom stays there.</param>
    public static (WindowRect Bounds, double MaxHeight, OverlayDisplay Display) Restore(
        IReadOnlyList<OverlayPlacement> placements, IReadOnlyList<OverlayDisplay> displays, OverlayDisplay fallback, double? height = null)
    {
        OverlayDisplay primary = fallback;
        foreach (OverlayPlacement placement in placements)
        {
            if (Find(displays, placement.Display) is not { } display) continue;
            double maxHeight = Math.Max(MinimumHeight, placement.MaxHeight > 0 ? placement.MaxHeight : DefaultMaxHeight);
            return (Clamp(Bounds(display, placement.Left, placement.Top, placement.Width, height ?? maxHeight), display), maxHeight, display);
        }
        double scale = primary.Scale;
        double width = Math.Min(DefaultWidth, primary.WorkArea.Width / scale);
        double left = primary.WorkArea.Width / scale - width - Margin;
        return (Clamp(Bounds(primary, left, Margin, width, height ?? DefaultMaxHeight), primary), DefaultMaxHeight, primary);
    }

    /// <summary>The placement to remember for a window on a display (replacing that display's, moved to the front).</summary>
    public static List<OverlayPlacement> Remember(IReadOnlyList<OverlayPlacement> placements, WindowRect window, OverlayDisplay display, double maxHeight)
    {
        double scale = display.Scale;
        var placement = new OverlayPlacement
        {
            Display = display.Key,
            Left = Math.Round((window.X - display.WorkArea.X) / scale, 1),
            Top = Math.Round((window.Y - display.WorkArea.Y) / scale, 1),
            Width = Math.Round(window.Width / scale, 1),
            MaxHeight = Math.Round(Math.Max(MinimumHeight, maxHeight), 1)
        };
        var result = new List<OverlayPlacement> { placement };
        result.AddRange(placements.Where(other => other.Display != display.Key).Take(7));
        return result;
    }

    /// <summary>
    /// The display to fall back to when no saved one is connected: the one the game window is mostly on, else the
    /// primary display (OV-11).
    /// </summary>
    public static OverlayDisplay FallbackDisplay(IReadOnlyList<OverlayDisplay> displays, WindowRect? game, OverlayDisplay primary)
        => game is { Width: > 0, Height: > 0 } window && displays.Count > 0 && DisplayOf(displays, window) is { } display ? display : primary;

    /// <summary>
    /// Where the panel goes when it lies over another window it must not cover, moved as little as possible; null when it
    /// does not touch it, or fits nowhere beside it.
    /// </summary>
    public static WindowRect? StayClear(WindowRect window, WindowRect other, WindowRect workArea, int gap)
    {
        if (window.X >= other.X + other.Width || other.X >= window.X + window.Width || window.Y >= other.Y + other.Height || other.Y >= window.Y + window.Height) return null;
        WindowRect[] places =
        [
            window with { Y = other.Y + other.Height + gap }, window with { Y = other.Y - gap - window.Height },
            window with { X = other.X - gap - window.Width }, window with { X = other.X + other.Width + gap }
        ];
        WindowRect[] free = [.. places.Where(place => Contains(workArea, place)).OrderBy(place => Math.Abs(place.X - window.X) + Math.Abs(place.Y - window.Y))];
        return free.Length > 0 ? free[0] : null;
    }

    /// <summary>
    /// The panel moved back where it can be reached after the displays changed (one unplugged, a resolution or work
    /// area change), keeping its size where it fits: into the display it is mostly on, or, when it is on none, to the
    /// most recent placement on a connected display, else the default spot on <paramref name="fallback"/>. Null when
    /// it is already wholly inside a work area, so a panel the user placed stays put.
    /// </summary>
    public static WindowRect? KeepReachable(WindowRect window, IReadOnlyList<OverlayDisplay> displays,
        IReadOnlyList<OverlayPlacement> placements, OverlayDisplay fallback)
    {
        if (displays.Any(display => Contains(display.WorkArea, window))) return null;
        OverlayDisplay? on = null;
        long best = 0;
        foreach (OverlayDisplay display in displays)
        {
            long overlap = Overlap(window, display.WorkArea);
            if (overlap > best) (on, best) = (display, overlap);
        }
        WindowRect moved = on is not null ? Clamp(window, on) : Restore(placements, displays, fallback).Bounds;
        return moved == window ? null : moved;
    }

    /// <summary>A window being dragged: an edge within <see cref="SnapDistance"/> DIP of the work area's edge sticks to it.</summary>
    public static WindowRect Snap(WindowRect moving, OverlayDisplay display)
    {
        double distance = SnapDistance * display.Scale;
        WindowRect area = display.WorkArea;
        int x = moving.X, y = moving.Y;
        if (Math.Abs(moving.X - area.X) <= distance) x = area.X;
        else if (Math.Abs(moving.X + moving.Width - (area.X + area.Width)) <= distance) x = area.X + area.Width - moving.Width;
        if (Math.Abs(moving.Y - area.Y) <= distance) y = area.Y;
        else if (Math.Abs(moving.Y + moving.Height - (area.Y + area.Height)) <= distance) y = area.Y + area.Height - moving.Height;
        return moving with { X = x, Y = y };
    }

    /// <summary>The display a window is mostly on (the largest overlap), or the nearest by its centre.</summary>
    public static OverlayDisplay? DisplayOf(IReadOnlyList<OverlayDisplay> displays, WindowRect window)
    {
        OverlayDisplay? best = null;
        long bestArea = 0;
        foreach (OverlayDisplay display in displays)
        {
            long overlap = Overlap(window, display.WorkArea);
            if (overlap > bestArea) (best, bestArea) = (display, overlap);
        }
        if (best is not null) return best;
        int cx = window.X + window.Width / 2, cy = window.Y + window.Height / 2;
        return displays.OrderBy(display => Distance(cx, cy, display.WorkArea)).FirstOrDefault();
    }

    /// <summary>The panel's height for its content: at least the minimum, at most what the user allowed and the work area.</summary>
    public static int FitHeight(double contentDip, double maxHeightDip, double scale, int workAreaHeight, int frame)
    {
        int wanted = (int)Math.Round(Math.Clamp(contentDip, MinimumHeight, Math.Max(MinimumHeight, maxHeightDip)) * scale) + frame;
        return Math.Max((int)Math.Round(MinimumHeight * scale), Math.Min(wanted, workAreaHeight - (int)Math.Round(Margin * 2 * scale)));
    }

    private static WindowRect Bounds(OverlayDisplay display, double left, double top, double width, double height)
    {
        double scale = display.Scale;
        return new WindowRect(display.WorkArea.X + (int)Math.Round(left * scale), display.WorkArea.Y + (int)Math.Round(top * scale),
            (int)Math.Round(Math.Max(MinimumWidth, width) * scale), (int)Math.Round(height * scale));
    }

    // Inside the work area: no larger than it, and moved in rather than shrunk.
    private static WindowRect Clamp(WindowRect window, OverlayDisplay display)
    {
        WindowRect area = display.WorkArea;
        int width = Math.Min(window.Width, area.Width), height = Math.Min(window.Height, area.Height);
        int x = Math.Clamp(window.X, area.X, area.X + area.Width - width);
        int y = Math.Clamp(window.Y, area.Y, area.Y + area.Height - height);
        return new WindowRect(x, y, width, height);
    }

    private static bool Contains(WindowRect area, WindowRect window)
        => window.X >= area.X && window.Y >= area.Y && window.X + window.Width <= area.X + area.Width && window.Y + window.Height <= area.Y + area.Height;

    private static long Overlap(WindowRect a, WindowRect b)
    {
        long width = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        long height = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        return width > 0 && height > 0 ? width * height : 0;
    }

    private static double Distance(int x, int y, WindowRect area)
    {
        double dx = Math.Max(0, Math.Max(area.X - x, x - (area.X + area.Width)));
        double dy = Math.Max(0, Math.Max(area.Y - y, y - (area.Y + area.Height)));
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
