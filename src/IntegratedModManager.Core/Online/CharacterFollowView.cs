namespace IntegratedModManager.Core.Online;

/// <summary>
/// Which character the Shortcuts page and the overlay show while they follow the one in the field (OV-07). Only a
/// confirmed recognition (<see cref="CharacterImageMatcher"/>, <see cref="CharacterConfirmation"/>) moves the view;
/// unknown and jittering frames leave it. Locked, the view stays while recognition goes on, so unlocking goes straight
/// to the character in the field. It decides only what is shown: nothing here enables a Mod or sends a key.
/// </summary>
public sealed class CharacterFollowView
{
    /// <summary>The character recognised last; kept through frames that show none.</summary>
    public string? Recognized { get; private set; }

    /// <summary>The view stays where it is.</summary>
    public bool Locked { get; private set; }

    /// <summary>Following was turned off or another repository chosen.</summary>
    public void Reset()
    {
        Recognized = null;
        Locked = false;
    }

    /// <summary>One look at the game: the character to go to from <paramref name="shown"/>, or null to stay.</summary>
    /// <param name="confirmed">The character confirmed by this look; null while unknown or not yet stable.</param>
    public string? Observe(string? confirmed, string? shown)
    {
        if (confirmed is null) return null;
        Recognized = confirmed;
        return Target(shown);
    }

    /// <summary>
    /// The user chose a Mod of <paramref name="role"/>. One of the character in the field is part of following it;
    /// one of another character would be left again at the next look, so it locks the view.
    /// </summary>
    public void Choose(string? role)
    {
        if (role is not null && !Same(role, Recognized)) Locked = true;
    }

    /// <summary>Locks or unlocks the view; unlocked, returns the character to go back to, or null to stay.</summary>
    public string? SetLocked(bool locked, string? shown)
    {
        Locked = locked;
        return Target(shown);
    }

    /// <summary>
    /// The Mod to show for a character: the one the user chose for it before, else the one used last, else the first;
    /// among its enabled Mods when it has any, since only those react in the game. <c>Guessed</c> when there were
    /// several and nothing told which. Index -1 without Mods.
    /// </summary>
    /// <param name="recent">Mods by use, last first.</param>
    public static (int Index, bool Guessed) ModFor(IReadOnlyList<string> mods, Func<string, bool> enabled, string? preferred, IReadOnlyList<string> recent)
    {
        int[] candidates = [.. Enumerable.Range(0, mods.Count).Where(index => enabled(mods[index]))];
        if (candidates.Length == 0) candidates = [.. Enumerable.Range(0, mods.Count)];
        if (candidates.Length == 0) return (-1, false);
        int Find(string? mod) => mod is null ? -1 : Array.FindIndex(candidates, index => string.Equals(mods[index], mod, StringComparison.OrdinalIgnoreCase));
        int chosen = Find(preferred);
        for (int use = 0; chosen < 0 && use < recent.Count; use++) chosen = Find(recent[use]);
        return chosen >= 0 ? (candidates[chosen], false) : (candidates[0], candidates.Length > 1);
    }

    private string? Target(string? shown) => Locked || Recognized is null || Same(Recognized, shown) ? null : Recognized;

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
