namespace IntegratedModManager.Core.Presets;

/// <summary>
/// The loader's settings_auto_save_interval in d3dx.ini [System]: seconds between writes of persist
/// values to d3dx_user.ini. Only that number changes; comments, spacing and line endings stay.
/// </summary>
public static class LoaderAutoSaveSetting
{
    public static readonly IReadOnlyList<int> Choices = [5, 10, 30, 60];

    public static int? Read(string d3dxIni) => Find(d3dxIni) is { } value ? int.Parse(value.Text, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>The file with the new interval, or null when [System] has no such line to change.</summary>
    public static string? Write(string d3dxIni, int seconds)
    {
        if (seconds is < -1 or > 86400) throw new ArgumentOutOfRangeException(nameof(seconds));
        return Find(d3dxIni) is { } value ? d3dxIni[..value.Index] + seconds + d3dxIni[(value.Index + value.Text.Length)..] : null;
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

    private static LoaderIniValue? Find(string text) => LoaderIniValue.Find(text, "System", "settings_auto_save_interval");
}
