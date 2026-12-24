using IntegratedModManager.Core.Layout;

namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// The wheel shown while a hotkey is held (OV-37): what is on it, where each entry is, and where the wheel goes. Sizes are
/// DIP, places on the screen pixels.
/// </summary>
public static class OverlayWheel
{
    public const int MaxEntries = 8;
    public const double Size = 460, EntryDistance = 165, EntryWidth = 104, EntryHeight = 84;

    /// <summary>Within this distance of the middle nothing is chosen, and letting go cancels.</summary>
    public const double DeadZone = 60;

    /// <summary>How far the pointer goes before anything is chosen: at a screen's edge the wheel does not open around it.</summary>
    public const double StartDistance = 8;

    /// <summary>
    /// The starred Mods, the character's other Mods where there is room, then the outfits. When there are more starred Mods and
    /// outfits than fit, the outfits get up to half of the places. The order is always the same, so that a direction can be
    /// learnt: what was used last changes nothing.
    /// </summary>
    public static IReadOnlyList<T> Entries<T>(IReadOnlyList<T> starred, IReadOnlyList<T> others, IReadOnlyList<T> outfits)
    {
        int worn = Math.Min(outfits.Count, Math.Max(MaxEntries - starred.Count, MaxEntries / 2));
        int first = Math.Min(starred.Count, MaxEntries - worn);
        return [.. starred.Take(first), .. others.Take(MaxEntries - worn - first), .. outfits.Take(worn)];
    }

    /// <summary>Where an entry's middle is, from the wheel's middle: the first at the top, the others clockwise.</summary>
    public static (double X, double Y) Place(int index, int count)
    {
        double angle = 2 * Math.PI * index / count;
        return (Math.Sin(angle) * EntryDistance, -Math.Cos(angle) * EntryDistance);
    }

    /// <summary>The entry in the direction of a point given from the wheel's middle; -1 in the dead zone and on an empty wheel.</summary>
    public static int EntryAt(double x, double y, int count)
    {
        if (count <= 0 || Math.Sqrt(x * x + y * y) < DeadZone) return -1;
        double turn = Math.Atan2(x, -y) / (2 * Math.PI);
        return ((int)Math.Round(turn * count) % count + count) % count;
    }

    /// <summary>The wheel around a point, moved so that all of it is in the display's work area.</summary>
    public static WindowRect Bounds(int x, int y, OverlayDisplay display)
    {
        ArgumentNullException.ThrowIfNull(display);
        WindowRect area = display.WorkArea;
        int side = Math.Min((int)Math.Round(Size * display.Scale), Math.Min(area.Width, area.Height));
        return new WindowRect(Math.Clamp(x - side / 2, area.X, area.X + area.Width - side), Math.Clamp(y - side / 2, area.Y, area.Y + area.Height - side), side, side);
    }
}

/// <summary>One press of the wheel's hotkey: what the pointer chooses, and that it ends once, with a choice or without.</summary>
public sealed class OverlayWheelSession
{
    private readonly int count;
    private readonly (int X, int Y) start, middle;
    private readonly double scale;
    private (int X, int Y) pointer;
    private bool moved, ended;

    /// <param name="count">How many entries the wheel has.</param>
    /// <param name="start">Where the pointer was when the wheel opened.</param>
    /// <param name="middle">The wheel's middle, elsewhere at a screen's edge.</param>
    public OverlayWheelSession(int count, (int X, int Y) start, (int X, int Y) middle, double scale)
    {
        this.count = count;
        this.start = pointer = start;
        this.middle = middle;
        this.scale = scale;
    }

    /// <summary>The entry that letting go now would use; -1 for none.</summary>
    public int Chosen { get; private set; } = -1;

    public void MoveTo(int x, int y)
    {
        if (ended) return;
        pointer = (x, y);
        moved |= Math.Max(Math.Abs(x - start.X), Math.Abs(y - start.Y)) > OverlayWheel.StartDistance * scale;
        Chosen = moved ? OverlayWheel.EntryAt((x - middle.X) / scale, (y - middle.Y) / scale, count) : -1;
    }

    /// <summary>
    /// The mouse moved by this much while the game hides the pointer and keeps it in place. The point stays on the wheel, so
    /// that the way back to the middle is short.
    /// </summary>
    public void MoveBy(int x, int y)
    {
        double toX = pointer.X + x - middle.X, toY = pointer.Y + y - middle.Y;
        double distance = Math.Sqrt(toX * toX + toY * toY), most = OverlayWheel.EntryDistance * scale;
        double shorter = distance > most ? most / distance : 1;
        MoveTo((int)Math.Round(middle.X + toX * shorter), (int)Math.Round(middle.Y + toY * shorter));
    }

    /// <summary>The key was let go: the entry to use, or -1. Only the first end counts.</summary>
    public int Release()
    {
        int chosen = ended ? -1 : Chosen;
        ended = true;
        return chosen;
    }

    /// <summary>Esc, or the game is no longer in front: nothing is used.</summary>
    public void Cancel()
    {
        ended = true;
        Chosen = -1;
    }
}
