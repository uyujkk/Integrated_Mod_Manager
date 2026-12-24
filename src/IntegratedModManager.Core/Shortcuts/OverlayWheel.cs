using IntegratedModManager.Core.Layout;

namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// The wheel shown while a hotkey is held (OV-37): what is on it, where each entry is, and where the wheel goes. Sizes are
/// DIP, places on the screen pixels.
/// </summary>
public static class OverlayWheel
{
    public const int MaxEntries = 8;
    public const double Size = 600, EntryDistance = 175, EntryWidth = 90, EntryHeight = 80;

    /// <summary>
    /// Outside the entries, small pictures of a Mod's presets lie one over the other, so that their number is seen: how far from
    /// the middle, how large, and how far apart, which is a little more for the chosen Mod.
    /// </summary>
    public const double StackDistance = 262, StackWidth = 28, StackHeight = 20, StackStep = 16, StackChosenStep = 19;

    private const int MostStacked = 6;

    /// <summary>Within this distance of the middle nothing is chosen, and letting go cancels.</summary>
    public const double DeadZone = 60;

    /// <summary>How far the pointer goes before anything is chosen: at a screen's edge the wheel does not open around it.</summary>
    public const double StartDistance = 8;

    /// <summary>
    /// The same for a Mod's presets, which open while the pointer rests on the Mod: a hand that is only not quite still
    /// chooses none of them.
    /// </summary>
    public const double PresetStartDistance = 24;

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
        (double from, double to) = Sector(index, count);
        return Toward((from + to) / 2, EntryDistance);
    }

    /// <summary>The directions that choose an entry, clockwise from the top in radians: from its left edge to its right one.</summary>
    public static (double From, double To) Sector(int index, int count)
    {
        double middle = 2 * Math.PI * index / count, half = Math.PI / count;
        return (middle - half, middle + half);
    }

    /// <summary>The point in a direction at a distance, from the wheel's middle.</summary>
    public static (double X, double Y) Toward(double angle, double distance) => (Math.Sin(angle) * distance, -Math.Cos(angle) * distance);

    /// <summary>How many of a Mod's presets are shown as small pictures, and how many a number stands for, which takes a picture's place.</summary>
    public static (int Pictures, int More) Stack(int presets) => presets <= MostStacked ? (presets, 0) : (MostStacked - 1, presets - MostStacked + 1);

    /// <summary>Where the middle of a small picture outside an entry is: from left to right, and at the wheel's sides from top to bottom.</summary>
    public static (double X, double Y) StackPlace(int index, int count, int picture, int pictures, double step)
    {
        (double from, double to) = Sector(index, count);
        double middle = (from + to) / 2, along = (picture - (pictures - 1) / 2.0) * step / StackDistance;
        const double Level = .01;
        bool turned = Math.Cos(middle) < -Level || Math.Cos(middle) <= Level && Math.Sin(middle) < 0;
        return Toward(turned ? middle - along : middle + along, StackDistance);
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
    private readonly double scale, startDistance;
    private bool ended;

    /// <param name="count">How many entries the wheel has.</param>
    /// <param name="start">Where the pointer was when the wheel opened.</param>
    /// <param name="middle">The wheel's middle, elsewhere at a screen's edge.</param>
    /// <param name="startDistance">How far the pointer goes before anything is chosen.</param>
    public OverlayWheelSession(int count, (int X, int Y) start, (int X, int Y) middle, double scale, double startDistance = OverlayWheel.StartDistance)
    {
        this.count = count;
        this.start = Pointer = Hand = start;
        this.middle = middle;
        this.scale = scale;
        this.startDistance = startDistance;
    }

    /// <summary>Where the pointer is, or would be if the game did not keep it in place.</summary>
    public (int X, int Y) Pointer { get; private set; }

    /// <summary>Where the hand went: on and on, where the pointer stays at the wheel's edge. It tells whether the mouse is still.</summary>
    public (int X, int Y) Hand { get; private set; }

    /// <summary>The pointer went far enough for its direction to count.</summary>
    public bool Moved { get; private set; }

    /// <summary>The entry that letting go now would use; -1 for none.</summary>
    public int Chosen { get; private set; } = -1;

    public void MoveTo(int x, int y)
    {
        if (ended) return;
        Pointer = Hand = (x, y);
        Moved |= Math.Max(Math.Abs(x - start.X), Math.Abs(y - start.Y)) > startDistance * scale;
        Chosen = Moved ? OverlayWheel.EntryAt((x - middle.X) / scale, (y - middle.Y) / scale, count) : -1;
    }

    /// <summary>
    /// The mouse moved by this much while the game hides the pointer and keeps it in place. The point stays on the wheel, so
    /// that the way back to the middle is short.
    /// </summary>
    public void MoveBy(int x, int y)
    {
        double toX = Pointer.X + x - middle.X, toY = Pointer.Y + y - middle.Y;
        double distance = Math.Sqrt(toX * toX + toY * toY), most = OverlayWheel.EntryDistance * scale;
        double shorter = distance > most ? most / distance : 1;
        (int X, int Y) hand = (Hand.X + x, Hand.Y + y);
        MoveTo((int)Math.Round(middle.X + toX * shorter), (int)Math.Round(middle.Y + toY * shorter));
        Hand = hand;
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

/// <summary>
/// Keeping the mouse still on one place of the wheel goes a level on: from a Mod to its presets, from their middle back. The
/// wheel shows how much of that time is over, so that nobody is taken along by surprise.
/// </summary>
public sealed class OverlayWheelDwell
{
    /// <summary>Long enough to look at a Mod and read its name.</summary>
    public const int Milliseconds = 900;

    /// <summary>So long nothing is shown yet: most choices are made faster.</summary>
    public const int QuietMilliseconds = 250;

    /// <summary>A hand is never quite still: within this distance (DIP) it counts as that.</summary>
    public const double StillDistance = 10;

    private int? place;
    private (int X, int Y) still;
    private long since;
    private bool told;

    /// <summary>True once for each stay, when it has lasted long enough. Moving on begins it again, also on the same place.</summary>
    /// <param name="now">In milliseconds, from a clock that never goes back.</param>
    /// <param name="hand">Where the mouse is, or would be without the wheel's edge (<see cref="OverlayWheelSession.Hand"/>).</param>
    public bool StaysOn(int here, (int X, int Y) hand, double scale, long now)
    {
        if (place != here || Math.Max(Math.Abs(hand.X - still.X), Math.Abs(hand.Y - still.Y)) > StillDistance * scale)
        {
            // What was told stays told until another place: a small move afterwards is no new stay.
            told &= place == here;
            (place, still, since) = (here, hand, now);
            return false;
        }
        if (told || now - since < Milliseconds) return false;
        return told = true;
    }

    /// <summary>How much of the shown time is over, 0 to 1.</summary>
    public double Share(long now) => place is null || told ? 0 : Math.Clamp((now - since - QuietMilliseconds) / (double)(Milliseconds - QuietMilliseconds), 0, 1);
}
