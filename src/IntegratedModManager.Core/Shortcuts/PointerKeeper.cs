namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// Tells the game's hand on the pointer from the user's. A game that shows the pointer only under Alt puts it in the middle of
/// its window whenever Alt is up, also a while later when a reload held it up. The user's own moves go there in small steps.
/// </summary>
public sealed class PointerKeeper(int x, int y)
{
    private const int Middle = 48, Jump = 96, SmallJump = 8;

    /// <summary>Where the user has the pointer.</summary>
    public (int X, int Y) Home { get; private set; } = (x, y);

    /// <summary>
    /// Takes the pointer's place now. The answer is where to put it back when the game pulled it to <paramref name="middle"/>;
    /// otherwise it is null and the place is the user's new one.
    /// </summary>
    public (int X, int Y)? Look((int X, int Y) now, (int X, int Y) middle)
    {
        int step = Distance(Home, now), off = Distance(now, middle);
        if (off <= 1 ? step > SmallJump : off <= Middle && step > Jump) return Home;
        Home = now;
        return null;
    }

    private static int Distance((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
