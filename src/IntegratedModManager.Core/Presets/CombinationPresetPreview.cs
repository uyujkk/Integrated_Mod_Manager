namespace IntegratedModManager.Core.Presets;

/// <summary>How a combination preset compares with the Mods the game has enabled now.</summary>
public enum CombinationMatch
{
    /// <summary>The game has exactly the preset's Mods enabled, and the preset has no values to check.</summary>
    Current,
    /// <summary>The same Mods, but the preset also has values, which cannot be checked here: not marked current.</summary>
    ModsMatchValuesUnchecked,
    /// <summary>Applying it would change Mods, or some of its Mods are missing.</summary>
    Different,
    /// <summary>Which Mods the game has enabled is not known yet.</summary>
    Unknown
}

/// <summary>
/// What a combination preset holds and what applying it would change (OV-26). Only compares; nothing is read from or
/// written to the game folder here. Paths are "Character\Mod", relative to the repository.
/// </summary>
/// <param name="ModCount">The Mods the preset enables.</param>
/// <param name="ValueCount">The saved values it restores (0 for a preset of Mods only).</param>
/// <param name="Missing">Its Mods the repository no longer has.</param>
/// <param name="ToEnable">Its Mods that are not enabled now.</param>
/// <param name="ToDisable">Mods enabled now that it does not have (a restore disables them).</param>
/// <param name="Match">Whether it is what the game has now.</param>
public sealed record CombinationPresetPreview(
    int ModCount, int ValueCount, IReadOnlyList<string> Missing, IReadOnlyList<string> ToEnable, IReadOnlyList<string> ToDisable,
    CombinationMatch Match)
{
    /// <summary>Compares a preset with the enabled Mods; <paramref name="enabled"/> is null while that is unknown.</summary>
    public static CombinationPresetPreview Compare(
        IEnumerable<string> presetMods, int valueCount, Func<string, bool> exists, IEnumerable<string>? enabled)
    {
        string[] mods = presetMods.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] missing = mods.Where(mod => !exists(mod)).ToArray();
        if (enabled is null) return new(mods.Length, valueCount, missing, [], [], CombinationMatch.Unknown);

        var now = new HashSet<string>(enabled.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<string>(mods, StringComparer.OrdinalIgnoreCase);
        string[] toEnable = mods.Where(mod => !now.Contains(mod) && !missing.Contains(mod, StringComparer.OrdinalIgnoreCase)).ToArray();
        string[] toDisable = now.Where(mod => !wanted.Contains(mod)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        // A missing Mod cannot be confirmed, so such a preset is never the current one.
        CombinationMatch match = missing.Length > 0 || toEnable.Length > 0 || toDisable.Length > 0 ? CombinationMatch.Different
            : valueCount > 0 ? CombinationMatch.ModsMatchValuesUnchecked
            : CombinationMatch.Current;
        return new(mods.Length, valueCount, missing, toEnable, toDisable, match);
    }

    private static string Normalize(string path) => path.Replace('/', '\\').Trim('\\');
}
