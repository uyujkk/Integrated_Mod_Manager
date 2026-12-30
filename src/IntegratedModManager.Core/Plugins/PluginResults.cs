using System.Text.Json;

namespace IntegratedModManager.Core.Plugins;

/// <summary>Which plugin made a Mod, and with which choices ("option=value").</summary>
public sealed record PluginStamp(string Plugin, string Version, IReadOnlyList<string> Options);

/// <summary>
/// Where the Mods a plugin makes go in the other repository, and whether they are there: under the name of the Mod they
/// were made of, or, when that folder held several Mods, one beside the other as "folder - Mod".
/// </summary>
public static class PluginResults
{
    /// <summary>In each Mod a plugin made, since 5.2.</summary>
    public const string StampFile = ".imm-plugin.json";

    private const string Between = " - ";

    /// <summary>The place for a new one; nothing that is there is replaced.</summary>
    /// <param name="part">The Mod's own name when the folder held several; empty otherwise.</param>
    public static string Place(string characterFolder, string modName, string part)
    {
        string name = NameOf(modName, part), target = Path.Combine(characterFolder, name);
        for (int number = 2; Directory.Exists(target) || File.Exists(target); number++) target = Path.Combine(characterFolder, $"{name} ({number})");
        return target;
    }

    private static string NameOf(string modName, string part) => part.Length > 0 ? modName + Between + part : modName;

    /// <summary>Whether something was made of this Mod already.</summary>
    public static bool Exists(string library, string character, string modPath) => Find(library, character, modPath).Count > 0;

    /// <summary>What was made of this Mod, or has its name.</summary>
    public static IReadOnlyList<string> Find(string library, string character, string modPath)
    {
        string folder = Path.Combine(library, character), name = Path.GetFileName(Path.TrimEndingDirectorySeparator(modPath));
        if (Directory.Exists(Path.Combine(folder, name))) return [Path.Combine(folder, name)];
        if (!Directory.Exists(folder)) return [];
        try
        {
            string[] parts = [.. Directory.EnumerateDirectories(folder).Where(path => Path.GetFileName(path).StartsWith(name + Between, StringComparison.OrdinalIgnoreCase))];
            if (parts.Length == 0) return [];
            // "Coat - Red" may as well be a Mod of its own beside "Coat": it counts only when Coat has a Mod named Red inside.
            HashSet<string> inside = new(Directory.EnumerateDirectories(modPath, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Select(path => Path.GetFileName(path)), StringComparer.OrdinalIgnoreCase);
            return [.. parts.Where(path => inside.Contains(Path.GetFileName(path)[(name.Length + Between.Length)..]))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The Mod a new one takes the place of: of the same name, and made by this action, not one the user got elsewhere.</summary>
    public static string? Replaceable(string characterFolder, string modName, string part, PluginAction action)
        => Path.Combine(characterFolder, NameOf(modName, part)) is var folder && IsMadeBy(folder, action) ? folder : null;

    public static bool IsMadeBy(string folder, PluginAction action) => action.Mark.Length > 0 && File.Exists(Path.Combine(folder, action.Mark));

    /// <summary>Whether a Mod this action made would gain from being made again: by a version before the one that says so.</summary>
    public static bool IsOutdated(string folder, PluginAction action)
        => action.Renew is { } renew && IsMadeBy(folder, action) && !(ReadStamp(folder) is { } stamp && Version.TryParse(stamp.Version, out Version? version) && version >= renew);

    public static void WriteStamp(string folder, PluginStamp stamp) => File.WriteAllText(Path.Combine(folder, StampFile), JsonSerializer.Serialize(stamp));

    /// <summary>Null when there is none that can be read.</summary>
    public static PluginStamp? ReadStamp(string folder)
    {
        try
        {
            return File.Exists(Path.Combine(folder, StampFile)) && JsonSerializer.Deserialize<PluginStamp>(File.ReadAllText(Path.Combine(folder, StampFile))) is { Version: not null } stamp ? stamp : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
