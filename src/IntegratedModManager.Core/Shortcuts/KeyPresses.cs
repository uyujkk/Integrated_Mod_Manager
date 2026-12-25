namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// Tells the presses of a key from looks at it, some 30 times a second. A key let go and pressed again between two looks is down
/// at both; that it was pressed since tells the two presses apart, but only before a held key begins to repeat.
/// </summary>
public sealed class KeyPresses
{
    /// <summary>Milliseconds after a press; Windows repeats a held key after 250 at the earliest.</summary>
    public const int BeforeRepeating = 200;

    private bool held;
    private long? pressedAt;

    /// <param name="now">In milliseconds.</param>
    /// <param name="down">The key is down now.</param>
    /// <param name="since">It was pressed since the last look.</param>
    /// <param name="watched">Whether the last look was one as well; if not, a key that is down may have been held for long.</param>
    /// <returns>Whether this is a new press.</returns>
    public bool Look(long now, bool down, bool since, bool watched)
    {
        bool press = watched && (held ? since && now - pressedAt < BeforeRepeating : down || since);
        held = down;
        pressedAt = press ? now : watched ? pressedAt : null;
        return press;
    }
}
