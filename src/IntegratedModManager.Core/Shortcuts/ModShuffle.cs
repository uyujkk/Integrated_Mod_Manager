namespace IntegratedModManager.Core.Shortcuts;

/// <summary>Why there is no Mod to pick at random.</summary>
public enum ShuffleEmpty
{
    None,
    NoMods,
    NoFavorites,
    AllExcluded,
    OnlyCurrent
}

/// <summary>
/// Picks one of a character's Mods at random (OV-24), and one of its outfits or a Mod's slots (OV-33). In a round each comes
/// once before any comes again. The one in use is never picked, and the one in use when the round began counts as having
/// come: going back to it at the second press would look like a repeat. Which Mods can come is worked out anew each time, so a change of the favourites or the
/// exclusions counts at once and a round goes on with what is left. A pick counts only once it was switched to
/// (<see cref="Count"/>): one that failed or was cancelled can come again. Rounds are kept while the app runs.
/// </summary>
public sealed class ModShuffle
{
    private readonly Dictionary<string, HashSet<string>> _rounds = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="round">Whose round this is: the repository and the character.</param>
    /// <param name="mods">The character's Mods that exist.</param>
    /// <param name="starred">The favourites, when only they may come; null for every Mod.</param>
    /// <param name="excluded">Mods that never come.</param>
    /// <param name="current">The Mods in use now.</param>
    /// <param name="random">A number from 0 up to and not including its argument.</param>
    public (string? Mod, ShuffleEmpty Reason) Pick(string round, IReadOnlyList<string> mods, IEnumerable<string>? starred,
        IEnumerable<string> excluded, IEnumerable<string> current, Func<int, int> random)
    {
        static HashSet<string> Set(IEnumerable<string> paths) => paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (mods.Count == 0) return (null, ShuffleEmpty.NoMods);
        HashSet<string>? favorites = starred is null ? null : Set(starred);
        string[] left = favorites is null ? [.. mods] : [.. mods.Where(favorites.Contains)];
        if (left.Length == 0) return (null, ShuffleEmpty.NoFavorites);
        HashSet<string> never = Set(excluded), now = Set(current);
        left = [.. left.Where(mod => !never.Contains(mod))];
        if (left.Length == 0) return (null, ShuffleEmpty.AllExcluded);
        left = [.. left.Where(mod => !now.Contains(mod))];
        if (left.Length == 0) return (null, ShuffleEmpty.OnlyCurrent);
        // Everything that can come has come: a new round, which begins when its first pick counts.
        string[] fresh = _rounds.TryGetValue(round, out HashSet<string>? used) ? [.. left.Where(mod => !used.Contains(mod))] : left;
        string[] pool = fresh.Length > 0 ? fresh : left;
        return (pool[random(pool.Length)], ShuffleEmpty.None);
    }

    /// <summary>The Mod was switched to. One that came before in this round is the first of the next.</summary>
    /// <param name="before">What was in use until then.</param>
    public void Count(string round, string mod, IEnumerable<string> before)
    {
        if (!_rounds.TryGetValue(round, out HashSet<string>? used)) _rounds[round] = used = new(StringComparer.OrdinalIgnoreCase);
        if (used.Contains(mod)) used.Clear();
        used.UnionWith(before);
        used.Add(mod);
    }
}
