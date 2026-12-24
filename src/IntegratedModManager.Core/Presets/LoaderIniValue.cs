namespace IntegratedModManager.Core.Presets;

/// <summary>A number in d3dx.ini as it stands in the text, so that exactly it can be replaced.</summary>
/// <param name="Index">Where it begins in the whole text.</param>
internal readonly record struct LoaderIniValue(int Index, string Text)
{
    /// <summary>The first "key = number" of a section; null without one. Commented lines do not count.</summary>
    public static LoaderIniValue? Find(string text, string section, string key)
    {
        bool inSection = false;
        int offset = 0;
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('[')) inSection = trimmed.StartsWith($"[{section}]", StringComparison.OrdinalIgnoreCase);
            else if (inSection && line.IndexOf('=') is > 0 and var equals && line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                int start = equals + 1;
                while (start < line.Length && line[start] is ' ' or '\t') start++;
                int end = start;
                if (end < line.Length && line[end] == '-') end++;
                while (end < line.Length && char.IsAsciiDigit(line[end])) end++;
                if (end > start && char.IsAsciiDigit(line[end - 1])) return new(offset + start, line[start..end]);
            }
            offset += line.Length + 1;
        }
        return null;
    }
}
