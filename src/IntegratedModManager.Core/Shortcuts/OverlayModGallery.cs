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
    /// The Mod after (<paramref name="step"/> 1) or before (-1) <paramref name="current"/> in the shown list, going round
    /// from the last to the first and back (OV-17), skipping Mods that are not <paramref name="usable"/> (their folder
    /// is gone). -1 when there is nowhere else to go: an empty list, a single Mod, or no other usable one, so stepping
    /// never deploys the same Mod again. With no current Mod (-1) it starts at the first or the last usable one.
    /// </summary>
    public static int Step<T>(IReadOnlyList<T> shown, int current, int step, Func<T, bool> usable)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(usable);
        if (step is not (1 or -1)) throw new ArgumentOutOfRangeException(nameof(step));
        int count = shown.Count;
        if (count < 2 && current >= 0 || count == 0) return -1;
        int start = current >= 0 && current < count ? current : step > 0 ? -1 : count;
        for (int moved = 1; moved <= count; moved++)
        {
            int index = ((start + step * moved) % count + count) % count;
            if (index == current) return -1;
            if (usable(shown[index])) return index;
        }
        return -1;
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
