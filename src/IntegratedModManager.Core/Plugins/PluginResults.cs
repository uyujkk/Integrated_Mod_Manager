namespace IntegratedModManager.Core.Plugins;

/// <summary>
/// Where the Mods a plugin makes go in the other repository, and whether they are there: under the name of the Mod they
/// were made of, or, when that folder held several Mods, one beside the other as "folder - Mod".
/// </summary>
public static class PluginResults
{
    private const string Between = " - ";

    /// <summary>The place for a new one; nothing that is there is replaced.</summary>
    /// <param name="part">The Mod's own name when the folder held several; empty otherwise.</param>
    public static string Place(string characterFolder, string modName, string part)
    {
        string name = part.Length > 0 ? modName + Between + part : modName, target = Path.Combine(characterFolder, name);
        for (int number = 2; Directory.Exists(target) || File.Exists(target); number++) target = Path.Combine(characterFolder, $"{name} ({number})");
        return target;
    }

    /// <summary>Whether something was made of this Mod already.</summary>
    public static bool Exists(string library, string character, string modPath)
    {
        string folder = Path.Combine(library, character), name = Path.GetFileName(Path.TrimEndingDirectorySeparator(modPath));
        if (Directory.Exists(Path.Combine(folder, name))) return true;
        if (!Directory.Exists(folder)) return false;
        try
        {
            string[] parts = [.. Directory.EnumerateDirectories(folder).Select(path => Path.GetFileName(path)).Where(other => other.StartsWith(name + Between, StringComparison.OrdinalIgnoreCase)).Select(other => other[(name.Length + Between.Length)..])];
            // "Coat - Red" may as well be a Mod of its own beside "Coat": it counts only when Coat has a Mod named Red inside.
            return parts.Length > 0 && Directory.EnumerateDirectories(modPath, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Any(path => parts.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
