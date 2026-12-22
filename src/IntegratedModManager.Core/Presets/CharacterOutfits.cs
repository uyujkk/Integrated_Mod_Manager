namespace IntegratedModManager.Core.Presets;

/// <summary>The Mods of one saved outfit, "Folder\Mod": the character's own and others that go with it, such as a weapon.</summary>
public sealed record CharacterOutfitMods(string Character, IReadOnlyList<string> Mods);

/// <summary>A Mod outside the character's folder that outfits of other characters use as well.</summary>
/// <param name="Kept">It is enabled, the outfit applied does not have it, and it stays enabled for the others.</param>
public sealed record SharedOutfitMod(string Mod, IReadOnlyList<string> Characters, bool Kept);

/// <summary>What applying an outfit changes (OV-30). Only computed; nothing is read or written here.</summary>
/// <param name="After">Every Mod enabled afterwards, of all characters: what the combination restore is given.</param>
/// <param name="Enable">The outfit's Mods that are not enabled now.</param>
/// <param name="Disable">The character's other enabled Mods.</param>
/// <param name="Keep">The outfit's Mods that are enabled already.</param>
/// <param name="Missing">The outfit's Mods the repository does not have now: removed or renamed since.</param>
/// <param name="Shared">Mods of other folders that other characters' outfits use too.</param>
public sealed record CharacterOutfitChange(IReadOnlyList<string> After, IReadOnlyList<string> Enable, IReadOnlyList<string> Disable,
    IReadOnlyList<string> Keep, IReadOnlyList<string> Missing, IReadOnlyList<SharedOutfitMod> Shared)
{
    /// <summary>The character wears it already, as far as Mods go.</summary>
    public bool IsCurrent => Enable.Count == 0 && Disable.Count == 0 && Missing.Count == 0;
}

/// <summary>
/// Outfits belong to one character (OV-30). A Mod is the character's when it is in the character's folder, or when it is
/// in another folder and one of the character's outfits has it: that is how a weapon or an effect is changed with the
/// clothes. Every other enabled Mod is left as it is, and so is a weapon another character's outfit uses too.
/// </summary>
public static class CharacterOutfits
{
    /// <param name="outfit">The outfit to apply.</param>
    /// <param name="all">Every outfit of the repository, this one included or not.</param>
    /// <param name="enabled">The Mods enabled now.</param>
    public static CharacterOutfitChange Change(CharacterOutfitMods outfit, IEnumerable<CharacterOutfitMods> all, IEnumerable<string> enabled, Func<string, bool> exists)
    {
        string character = outfit.Character;
        CharacterOutfitMods[] outfits = [.. all];
        string[] wanted = [.. outfit.Mods.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase)];
        HashSet<string> wantedSet = Set(wanted);
        string[] now = [.. enabled.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase)];
        HashSet<string> nowSet = Set(now);
        HashSet<string> companions = Set(outfits.Where(item => Same(item.Character, character)).SelectMany(item => item.Mods).Select(Normalize));

        // Which other characters' outfits use a Mod of another folder.
        string[] UsedBy(string mod) => Same(FolderOf(mod), character) ? []
            : [.. outfits.Where(item => !Same(item.Character, character) && item.Mods.Any(path => Same(Normalize(path), mod)))
                .Select(item => item.Character).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

        string[] others = [.. now.Where(mod => !wantedSet.Contains(mod) && (Same(FolderOf(mod), character) || companions.Contains(mod)))];
        string[] missing = [.. wanted.Where(mod => !exists(mod))];
        var shared = new List<SharedOutfitMod>();
        var disable = new List<string>();
        foreach (string mod in others)
        {
            if (UsedBy(mod) is { Length: > 0 } users) shared.Add(new(mod, users, Kept: true));
            else disable.Add(mod);
        }
        foreach (string mod in wanted)
            if (UsedBy(mod) is { Length: > 0 } users) shared.Add(new(mod, users, Kept: false));
        HashSet<string> gone = Set(disable);
        // A missing Mod stays in, so the restore's own preview blocks on it rather than leaving it out unnoticed.
        string[] after = [.. now.Where(mod => !gone.Contains(mod)), .. wanted.Where(mod => !nowSet.Contains(mod))];
        return new(after, [.. wanted.Where(mod => !nowSet.Contains(mod) && !missing.Contains(mod, StringComparer.OrdinalIgnoreCase))],
            disable, [.. wanted.Where(nowSet.Contains)], missing, shared);
    }

    /// <summary>The first folder of a Mod's path: its character, or a folder such as weapons.</summary>
    public static string FolderOf(string mod)
    {
        string path = Normalize(mod);
        int separator = path.IndexOf('\\');
        return separator < 0 ? string.Empty : path[..separator];
    }

    private static HashSet<string> Set(IEnumerable<string> paths) => paths.ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => path.Replace('/', '\\').Trim('\\');
}
