using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// What the overlay's Mods page shows (OV-04): the Mods of one character, or every Mod whose name matches a search,
/// and the picture of each. Paths are relative to the repository, "Character\Mod".
/// </summary>
public static class OverlayModGallery
{
    /// <summary>The character folder of a Mod; empty for a Mod straight in the repository.</summary>
    public static string CharacterOf(string relativePath)
    {
        string path = Normalize(relativePath);
        int separator = path.IndexOf('\\');
        return separator < 0 ? string.Empty : path[..separator];
    }

    /// <summary>The Mod's own folder name.</summary>
    public static string NameOf(string relativePath)
    {
        string path = Normalize(relativePath);
        int separator = path.LastIndexOf('\\');
        return separator < 0 ? path : path[(separator + 1)..];
    }

    /// <summary>The characters that have Mods, each once, in name order.</summary>
    public static IReadOnlyList<string> Characters(IEnumerable<string> relativePaths)
        => relativePaths.Select(CharacterOf).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// The Mods of <paramref name="character"/>; with a search, every Mod of any character whose name contains it,
    /// so a Mod is found without first knowing its character.
    /// </summary>
    public static IReadOnlyList<T> Select<T>(IEnumerable<T> mods, Func<T, string> relativePath, string? character, string? search)
    {
        string text = search?.Trim() ?? string.Empty;
        return text.Length > 0
            ? mods.Where(mod => NameOf(relativePath(mod)).Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList()
            : mods.Where(mod => string.Equals(CharacterOf(relativePath(mod)), character ?? string.Empty, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// The picture of a Mod folder, as the repository page finds it (a preview or cover in the folder itself, never a
    /// texture its INI files use), or null when there is none or the folder is gone.
    /// </summary>
    public static string? FindPicture(string modFolder, IReadOnlyCollection<string> imageExtensions)
    {
        try { return Directory.Exists(modFolder) ? ModPreviewImagePolicy.FindExistingPreview(modFolder, imageExtensions) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static string Normalize(string relativePath) => relativePath.Replace('/', '\\').Trim('\\');
}
