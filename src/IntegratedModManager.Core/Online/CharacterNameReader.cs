using System.Text;
using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Online;

/// <summary>A character whose name the recognised text shows, and the name it was found by.</summary>
public sealed record CharacterNameMatch(string Role, string Name, bool Exact);

/// <summary>
/// Finds which character a piece of recognised HUD text names, so recognition works without saved references.
/// Text recognition puts spaces between Chinese characters and misreads a glyph now and then: names are compared
/// without spaces or punctuation, and a name of three or more letters may differ in one of them (one in four for longer
/// ones). Two characters named in the same text is ambiguous: no match.
/// </summary>
public static class CharacterNameReader
{
    /// <summary>The names a character folder can show as: the folder's own name, and the catalog's names and aliases.</summary>
    public static IReadOnlyList<string> NamesOf(string folderName, OnlineCharacterOption? character)
    {
        IEnumerable<string> names = [folderName];
        if (character is not null)
            names = names.Concat([character.Key, character.DisplayNameZh, character.DisplayNameEn]).Concat(character.Aliases ?? []);
        return names.Where(name => Usable(CharacterFolderAvatars.Normalize(name ?? string.Empty)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static CharacterNameMatch? Find(string? text, IReadOnlyDictionary<string, IReadOnlyList<string>> names)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string normalized = CharacterFolderAvatars.Normalize(text);
        if (normalized.Length == 0) return null;
        var found = new List<(CharacterNameMatch Match, string Normalized)>();
        foreach (var (role, roleNames) in names)
        {
            (CharacterNameMatch Match, string Normalized)? best = null;
            foreach (string name in roleNames)
            {
                string key = CharacterFolderAvatars.Normalize(name);
                if (!Usable(key) || Score(text, normalized, name, key) is not bool exact) continue;
                if (best is not { } current || (exact && !current.Match.Exact)
                    || (exact == current.Match.Exact && key.Length > current.Normalized.Length))
                    best = (new CharacterNameMatch(role, name, exact), key);
            }
            if (best is { } chosen) found.Add(chosen);
        }
        if (found.Count == 0) return null;
        // Exact readings first, then the longest name: "Kaya" read in full is not also "Kay".
        var ordered = found.OrderByDescending(item => item.Match.Exact).ThenByDescending(item => item.Normalized.Length).ToArray();
        var winner = ordered[0];
        bool ambiguous = ordered.Skip(1).Any(other => other.Match.Exact == winner.Match.Exact
            && !winner.Normalized.Contains(other.Normalized, StringComparison.Ordinal));
        return ambiguous ? null : winner.Match;
    }

    // Two letters at least; a Latin name needs three (two-letter words turn up everywhere).
    private static bool Usable(string key) => key.Length >= 2 && (key.Length >= 3 || key.Any(character => character > 127));

    // True when the text shows the name exactly, false when nearly, null when not.
    private static bool? Score(string text, string normalizedText, string name, string key)
    {
        bool latin = key.All(character => character < 128);
        // A Latin name must stand as a word ("Kay" is not in "okay"); other names are compared without spaces.
        if (latin ? OnlineCharacterCatalogMatcher.ContainsAlias(Fold(text), Fold(name)) : normalizedText.Contains(key, StringComparison.Ordinal))
            return true;
        if (latin ? key.Length < 5 : key.Length < 3) return null;
        int allowed = Math.Max(1, key.Length / 4);
        return NearestDistance(normalizedText, key) <= allowed ? false : null;
    }

    private static string Fold(string value) => value.Normalize(NormalizationForm.FormKC);

    // The fewest edits that turn some part of the text into the name.
    private static int NearestDistance(string text, string name)
    {
        // Approximate substring matching: the first row is all zeros so the name may start anywhere in the text.
        var previous = new int[text.Length + 1];
        var current = new int[text.Length + 1];
        for (int i = 1; i <= name.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= text.Length; j++)
            {
                int substitution = previous[j - 1] + (name[i - 1] == text[j - 1] ? 0 : 1);
                current[j] = Math.Min(substitution, Math.Min(previous[j] + 1, current[j - 1] + 1));
            }
            (previous, current) = (current, previous);
        }
        return previous.Min();
    }
}

/// <summary>The same answer three times in a row before it counts, like the picture matcher's confirmation.</summary>
public sealed class CharacterConfirmation
{
    public const int Needed = 3;
    private string? candidate;
    private int streak;

    public void Reset() { candidate = null; streak = 0; }

    public string? Observe(string? role)
    {
        if (role is null) { Reset(); return null; }
        if (string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase)) streak++;
        else { candidate = role; streak = 1; }
        return streak >= Needed ? candidate : null;
    }
}
