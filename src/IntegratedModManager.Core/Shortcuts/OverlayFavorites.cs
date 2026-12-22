namespace IntegratedModManager.Core.Shortcuts;

/// <summary>A Mod starred on the overlay's Mods page: its repository and its path in it, "Character\Mod" (OV-05).</summary>
public sealed record OverlayFavorite(string RepositoryId, string RelativePath);

/// <summary>
/// The overlay's favourite Mods (OV-05). A favourite belongs to one repository, so a Mod of the same name in another
/// repository is not starred with it; one whose folder is gone stays listed until it is removed.
/// </summary>
public static class OverlayFavorites
{
    /// <summary>The paths starred in <paramref name="repositoryId"/>, in the order they were starred.</summary>
    public static IReadOnlyList<string> Of(IEnumerable<OverlayFavorite> favorites, string? repositoryId)
        => repositoryId is null ? [] : favorites.Where(favorite => SameRepository(favorite, repositoryId))
            .Select(favorite => Normalize(favorite.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static bool Contains(IEnumerable<OverlayFavorite> favorites, string? repositoryId, string relativePath)
        => repositoryId is not null && favorites.Any(favorite => Same(favorite, repositoryId, relativePath));

    /// <summary>Stars the Mod, or takes its star away; the other favourites keep their order.</summary>
    public static IReadOnlyList<OverlayFavorite> Toggle(IReadOnlyList<OverlayFavorite> favorites, string repositoryId, string relativePath)
        => Contains(favorites, repositoryId, relativePath)
            ? Remove(favorites, repositoryId, relativePath)
            : [.. favorites, new OverlayFavorite(repositoryId, Normalize(relativePath))];

    public static IReadOnlyList<OverlayFavorite> Remove(IReadOnlyList<OverlayFavorite> favorites, string repositoryId, string relativePath)
        => favorites.Where(favorite => !Same(favorite, repositoryId, relativePath)).ToList();

    /// <summary>The list after a character of <paramref name="repositoryId"/> was renamed; <paramref name="map"/> is null for other paths.</summary>
    public static IReadOnlyList<OverlayFavorite> Rename(IEnumerable<OverlayFavorite> favorites, string repositoryId, Func<string, string?> map)
        => favorites.Select(favorite => SameRepository(favorite, repositoryId) && map(favorite.RelativePath) is { } renamed
            ? favorite with { RelativePath = renamed } : favorite).ToList();

    /// <summary>The favourites of <paramref name="repositoryId"/> that are not among <paramref name="existing"/> any more.</summary>
    public static IReadOnlyList<string> Missing(IEnumerable<OverlayFavorite> favorites, string? repositoryId, IEnumerable<string> existing)
    {
        var present = existing.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Of(favorites, repositoryId).Where(path => !present.Contains(path)).ToList();
    }

    /// <summary>The list with its favourites first, each part in its own order, so a starred Mod is found at the top.</summary>
    public static IReadOnlyList<T> FavoritesFirst<T>(IEnumerable<T> mods, Func<T, string> relativePath, IReadOnlyCollection<string> starred)
    {
        var set = starred.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = mods.ToList();
        return [.. list.Where(mod => set.Contains(Normalize(relativePath(mod)))), .. list.Where(mod => !set.Contains(Normalize(relativePath(mod))))];
    }

    private static bool Same(OverlayFavorite favorite, string repositoryId, string relativePath)
        => SameRepository(favorite, repositoryId)
            && string.Equals(Normalize(favorite.RelativePath), Normalize(relativePath), StringComparison.OrdinalIgnoreCase);

    private static bool SameRepository(OverlayFavorite favorite, string repositoryId)
        => string.Equals(favorite.RepositoryId, repositoryId, StringComparison.Ordinal);

    private static string Normalize(string relativePath) => (relativePath ?? string.Empty).Replace('/', '\\').Trim('\\');
}
