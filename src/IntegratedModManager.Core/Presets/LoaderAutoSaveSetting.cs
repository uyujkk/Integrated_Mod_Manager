using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Presets;

/// <summary>
/// The loader's settings_auto_save_interval in d3dx.ini [System]: seconds between writes of persist
/// values to d3dx_user.ini. Only that number changes; comments, spacing and line endings stay.
/// </summary>
public static partial class LoaderAutoSaveSetting
{
    public static readonly IReadOnlyList<int> Choices = [5, 10, 30, 60];

    public static int? Read(string d3dxIni) => Find(d3dxIni) is { } match ? int.Parse(match.Groups["value"].Value) : null;

    /// <summary>The file with the new interval, or null when [System] has no such line to change.</summary>
    public static string? Write(string d3dxIni, int seconds)
    {
        if (seconds is < -1 or > 86400) throw new ArgumentOutOfRangeException(nameof(seconds));
        return Find(d3dxIni) is { } match
            ? d3dxIni[..match.Groups["value"].Index] + seconds + d3dxIni[(match.Groups["value"].Index + match.Groups["value"].Length)..]
            : null;
    }

    /// <summary>
    /// Writes <paramref name="updated"/> over d3dx.ini only while it still holds <paramref name="seen"/>, what the
    /// change was made from and the user agreed to: a file the loader or the user changed while the question was open is
    /// left as it is, and false comes back (external review P2-18). The old file is copied to <paramref name="backupPath"/>
    /// first; the new one is written beside it and moved in whole.
    /// </summary>
    public static bool ReplaceIfUnchanged(string path, string seen, string updated, string backupPath)
    {
        if (!string.Equals(File.ReadAllText(path), seen, StringComparison.Ordinal)) return false;
        string temporary = path + ".imm-tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, updated, new System.Text.UTF8Encoding(false));
            File.Copy(path, backupPath);
            // Checked once more right before the move, after the slower writes.
            if (!string.Equals(File.ReadAllText(path), seen, StringComparison.Ordinal))
            {
                File.Delete(backupPath);
                return false;
            }
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static Match? Find(string text)
    {
        bool inSystem = false;
        int offset = 0;
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('[')) inSystem = trimmed.StartsWith("[System]", StringComparison.OrdinalIgnoreCase);
            else if (inSystem && Setting().Match(line) is { Success: true } match)
            {
                // Re-match on the whole text so the group index is a position in it.
                return Setting().Match(text, offset, line.Length);
            }
            offset += line.Length + 1;
        }
        return null;
    }

    [GeneratedRegex(@"^[ \t]*settings_auto_save_interval[ \t]*=[ \t]*(?<value>-?\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Setting();
}
