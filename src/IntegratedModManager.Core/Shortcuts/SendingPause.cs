namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// Remembers that the user switched sending off, for as long as the same window stays in front. The overlay's own windows do
/// not count: it takes the keyboard while a Mod is searched for, and going back to the game from there is no return to it.
/// </summary>
public sealed class SendingPause
{
    private nint place;

    /// <summary>Sending is not to be switched on by itself.</summary>
    public bool Paused { get; private set; }

    /// <param name="front">The window in front; 0 while Windows changes from one to another.</param>
    /// <param name="overlay">It is one of the overlay's.</param>
    public void Look(nint front, bool overlay)
    {
        if (front == 0 || overlay || front == place) return;
        place = front;
        Paused = false;
    }

    /// <summary>
    /// Sending was switched by hand, or the window in front is no game. That window counts as seen now: it may have come to the
    /// front a moment ago, and the next look must not take that for a return.
    /// </summary>
    public void Set(bool paused, nint front, bool overlay)
    {
        Look(front, overlay);
        Paused = paused;
    }
}
