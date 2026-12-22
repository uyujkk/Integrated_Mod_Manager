namespace IntegratedModManager.Core.Shortcuts;

/// <summary>What was switched to: a Mod that was enabled, a state slot, a combination preset, or a character's outfit.</summary>
public enum RecentUseKind
{
    Mod,
    Slot,
    Combination,
    Outfit
}

/// <summary>One successful switch in a repository (OV-06). It only points at the Mod or preset and holds none of it.</summary>
/// <param name="ModPath">The Mod, "Character\Mod"; a slot's Mod; an outfit's character; empty for a combination.</param>
/// <param name="PresetId">The slot, the combination preset or the outfit; empty for a Mod.</param>
/// <param name="Name">The name when it was used, shown when what it points at is gone.</param>
public sealed record RecentUse(string RepositoryId, RecentUseKind Kind, string ModPath, string PresetId, string Name, DateTimeOffset UsedAtUtc);

/// <summary>
/// The Mods and presets used last (OV-06), newest first, each once, a limited number per repository. Only switches that
/// succeeded are added, by the code that ran them; clearing forgets the list and touches no Mod, preset or file.
/// </summary>
public static class OverlayRecents
{
    /// <summary>How many are kept for one repository.</summary>
    public const int Limit = 20;

    /// <summary>The list with <paramref name="use"/> first; an earlier use of the same Mod or preset gives way to it.</summary>
    public static IReadOnlyList<RecentUse> Add(IReadOnlyList<RecentUse> recents, RecentUse use)
    {
        var result = new List<RecentUse> { use with { ModPath = Normalize(use.ModPath) } };
        int kept = 1;
        foreach (RecentUse item in recents)
        {
            if (Same(item, use)) continue;
            if (InRepository(item, use.RepositoryId) && ++kept > Limit) continue;
            result.Add(item);
        }
        return result;
    }

    /// <summary>The uses in <paramref name="repositoryId"/>, newest first.</summary>
    public static IReadOnlyList<RecentUse> Of(IEnumerable<RecentUse> recents, string? repositoryId)
        => repositoryId is null ? [] : recents.Where(item => InRepository(item, repositoryId)).ToList();

    /// <summary>Forgets the uses in <paramref name="repositoryId"/>; the other repositories keep theirs.</summary>
    public static IReadOnlyList<RecentUse> Clear(IEnumerable<RecentUse> recents, string repositoryId)
        => recents.Where(item => !InRepository(item, repositoryId)).ToList();

    /// <summary>The list after a character of <paramref name="repositoryId"/> was renamed; <paramref name="map"/> is null for other paths.</summary>
    public static IReadOnlyList<RecentUse> Rename(IEnumerable<RecentUse> recents, string repositoryId, Func<string, string?> map)
        => recents.Select(item => InRepository(item, repositoryId) && map(item.ModPath) is { } renamed ? item with { ModPath = renamed } : item).ToList();

    /// <summary>The entries of a settings file that can be used: a damaged one, or one of a newer version, is left out.</summary>
    public static IReadOnlyList<RecentUse> Valid(IEnumerable<RecentUse?>? recents)
        => recents?.OfType<RecentUse>().Where(item => item.RepositoryId is { Length: > 0 } && item.ModPath is not null && item.PresetId is not null
                && item.Name is not null && Enum.IsDefined(item.Kind)
                && (item.Kind == RecentUseKind.Mod ? item.ModPath.Length > 0 : item.PresetId.Length > 0)).ToList() ?? [];

    private static bool Same(RecentUse item, RecentUse other)
        => InRepository(item, other.RepositoryId) && item.Kind == other.Kind && (item.Kind == RecentUseKind.Mod
            ? string.Equals(Normalize(item.ModPath), Normalize(other.ModPath), StringComparison.OrdinalIgnoreCase)
            : string.Equals(item.PresetId, other.PresetId, StringComparison.Ordinal));

    private static bool InRepository(RecentUse item, string repositoryId) => string.Equals(item.RepositoryId, repositoryId, StringComparison.Ordinal);

    private static string Normalize(string relativePath) => relativePath.Replace('/', '\\').Trim('\\');
}
