using System.Text;
using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Online;

/// <summary>A character whose name the recognised text shows, and the name it was found by.</summary>
public sealed record CharacterNameMatch(string Role, string Name, bool Exact);

/// <summary>
/// Finds which character a piece of recognised HUD text names, so recognition works without saved references.
/// Text recognition puts spaces between Chinese characters and misreads a glyph now and then: names are compared
/// without spaces or punctuation, and a name of three or more letters may differ in one of them (one in four for longer
/// ones). A name of a single Chinese character counts only as a line of its own, as it is part of many other words. Two
/// characters named in the same text is ambiguous: no match.
/// </summary>
public static class CharacterNameReader
{
    /// <summary>
    /// The names a character folder can show as: the folder's own name, and the catalog's names and aliases. A single
    /// Chinese character is a name, but as an alias it is only a part of one.
    /// </summary>
    public static IReadOnlyList<string> NamesOf(string folderName, OnlineCharacterOption? character)
    {
        IEnumerable<string> names = [folderName];
        if (character is not null)
            names = names.Concat([character.Key, character.DisplayNameZh, character.DisplayNameEn])
                .Concat((character.Aliases ?? []).Where(alias => CharacterFolderAvatars.Normalize(alias ?? string.Empty).Length > 1));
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
        // Exact readings first, then the longest name: "Kaya" read in full is not also "Kay". Two characters found by
        // the same name (a shared alias) are ambiguous too, whichever is listed first (review finding 19).
        var ordered = found.OrderByDescending(item => item.Match.Exact).ThenByDescending(item => item.Normalized.Length).ToArray();
        var winner = ordered[0];
        bool ambiguous = ordered.Skip(1).Any(other => other.Match.Exact == winner.Match.Exact
            && (other.Normalized.Length == winner.Normalized.Length
                || !winner.Normalized.Contains(other.Normalized, StringComparison.Ordinal)));
        return ambiguous ? null : winner.Match;
    }

    // A Latin name needs three letters (two-letter words turn up everywhere); others two, or one Chinese character.
    private static bool Usable(string key) => key.Length switch
    {
        0 => false,
        1 => key[0] is >= '\u3400' and <= '\u9FFF',
        2 => key.Any(character => character > 127),
        _ => true
    };

    // True when the text shows the name exactly, false when nearly, null when not.
    private static bool? Score(string text, string normalizedText, string name, string key)
    {
        // One character: a line with nothing else in it, however often it is there (HudTextFinder draws it twice).
        if (key.Length == 1)
            return text.Split('\n').Select(CharacterFolderAvatars.Normalize).Any(line => line.Length > 0 && line.All(character => character == key[0])) ? true : null;
        bool latin = key.All(character => character < 128);
        // A Latin name must stand as a word ("Kay" is not in "okay"); other names are compared without spaces.
        if (latin ? OnlineCharacterCatalogMatcher.ContainsAlias(Fold(text), Fold(name)) : normalizedText.Contains(key, StringComparison.Ordinal))
            return true;
        if (latin ? key.Length < 5 : key.Length < 3) return null;
        int allowed = Math.Max(1, key.Length / 4);
        // A Latin name is compared with whole words of the text, letter for letter, so "Alice" is not read in "malice"
        // (review finding 19); a misread may split or join a word, so runs of one word more or fewer are tried too.
        if (latin) return LatinWordDistance(Fold(text), name, key) <= allowed ? false : null;
        return NearestDistance(normalizedText, key) <= allowed ? false : null;
    }

    private static int LatinWordDistance(string text, string name, string key)
    {
        string[] words = Words(text);
        int nameWords = Math.Max(1, Words(name).Length);
        int best = int.MaxValue;
        for (int count = Math.Max(1, nameWords - 1); count <= nameWords + 1; count++)
        {
            for (int start = 0; start + count <= words.Length; start++)
            {
                // Misread letters only: a letter more or fewer makes another word ("malice" is not "Alice").
                string run = CharacterFolderAvatars.Normalize(string.Concat(words.Skip(start).Take(count)));
                if (run.Length == key.Length) best = Math.Min(best, Distance(run, key));
            }
        }
        return best;
    }

    private static string[] Words(string value)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (char character in value)
        {
            if (char.IsLetterOrDigit(character)) { word.Append(character); continue; }
            if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
        }
        if (word.Length > 0) words.Add(word.ToString());
        return [.. words];
    }

    // The fewest edits that turn the whole of one into the other.
    private static int Distance(string first, string second)
    {
        var previous = new int[second.Length + 1];
        var current = new int[second.Length + 1];
        for (int j = 0; j <= second.Length; j++) previous[j] = j;
        for (int i = 1; i <= first.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= second.Length; j++)
                current[j] = Math.Min(previous[j - 1] + (first[i - 1] == second[j - 1] ? 0 : 1), Math.Min(previous[j] + 1, current[j - 1] + 1));
            (previous, current) = (current, previous);
        }
        return previous[second.Length];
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

    /// <summary>One was seen, but not often enough yet.</summary>
    public bool Waiting => candidate is not null && streak < Needed;

    public string? Observe(string? role)
    {
        if (role is null) { Reset(); return null; }
        if (string.Equals(candidate, role, StringComparison.OrdinalIgnoreCase)) streak++;
        else { candidate = role; streak = 1; }
        return streak >= Needed ? candidate : null;
    }
}
