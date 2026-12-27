using System.Text;

namespace IntegratedModManager.Core.Eff;

public enum EffLinkState
{
    Ready,

    /// <summary>This EFF passes over links, or does not say which version it is.</summary>
    TooOld,

    /// <summary>EFF could follow links; its eff.ini does not allow it.</summary>
    SwitchedOff,

    /// <summary>The library is not on a disk of this PC.</summary>
    NotLocal
}

/// <summary>
/// Mods linked into plugin\mods instead of copied. EFF follows such links since 2.0.41 when its eff.ini allows it: only
/// directory junctions right in its mods folder, each to one Mod on a disk of this PC with its mod.ini at the top.
/// </summary>
public static class EffLinks
{
    public static readonly Version Since = new(2, 0, 41);
    private const string Section = "[Compatibility]", Key = "allow_mod_junctions";

    public static EffLinkState Look(EffInstallation found, string libraryFolder)
    {
        if (EffInstaller.InstalledVersion(found.GameFolder) is not { } version || version < Since) return EffLinkState.TooOld;
        if (!IsOnThisPc(libraryFolder)) return EffLinkState.NotLocal;
        return File.Exists(found.SettingsFile) && IsAllowed(File.ReadAllText(found.SettingsFile)) ? EffLinkState.Ready : EffLinkState.SwitchedOff;
    }

    /// <summary>EFF reads a linked Mod from its top folder only and looks for no others inside it.</summary>
    public static bool CanBeLinked(string modFolder)
        => EffModManifest.FindRoots(modFolder) is [var only] && string.Equals(only, Path.TrimEndingDirectorySeparator(Path.GetFullPath(modFolder)), StringComparison.OrdinalIgnoreCase);

    public static bool IsAllowed(string settings)
    {
        string[] lines = settings.Split('\n');
        int at = Find(lines, out _);
        return at >= 0 && string.Equals(ValueOf(lines[at]), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The settings with links allowed; every other line stays as it is.</summary>
    public static string Allow(string settings)
    {
        string newline = settings.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. settings.Split('\n').Select(line => line.TrimEnd('\r'))];
        int at = Find(lines, out int section);
        if (at >= 0) lines[at] = Key + "=true";
        else if (section >= 0) lines.Insert(section + 1, Key + "=true");
        else
        {
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            if (lines.Count > 0) lines.Add(string.Empty);
            lines.AddRange([Section, Key + "=true", string.Empty]);
        }
        return string.Join(newline, lines);
    }

    /// <summary>Allows links in EFF's settings file and keeps the file as it was in <paramref name="backupFolder"/>.</summary>
    public static void SwitchOn(string settingsFile, string backupFolder)
    {
        byte[] original = File.Exists(settingsFile) ? File.ReadAllBytes(settingsFile) : [];
        string text = Encoding.UTF8.GetString(original);
        if (IsAllowed(text)) return;
        // A file in another encoding would not come back the same.
        if (!Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(original)) throw new InvalidDataException("eff.ini is not UTF-8 text: " + settingsFile);
        if (original.Length > 0)
        {
            Directory.CreateDirectory(backupFolder);
            File.WriteAllBytes(Path.Combine(backupFolder, "eff-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + ".ini"), original);
        }
        string temporary = settingsFile + ".imm-new";
        try
        {
            File.WriteAllBytes(temporary, Encoding.UTF8.GetBytes(Allow(text)));
            File.Move(temporary, settingsFile, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    // The line of the key in its section, and the line of the section.
    private static int Find(IReadOnlyList<string> lines, out int section)
    {
        section = -1;
        bool inside = false;
        for (int index = 0; index < lines.Count; index++)
        {
            string line = lines[index].Trim().TrimStart('\uFEFF');
            if (line.StartsWith('['))
            {
                inside = string.Equals(line, Section, StringComparison.OrdinalIgnoreCase);
                if (inside && section < 0) section = index;
            }
            else if (inside && string.Equals(line.Split('=')[0].Trim(), Key, StringComparison.OrdinalIgnoreCase) && line.Contains('=')) return index;
        }
        return -1;
    }

    private static string ValueOf(string line) => line[(line.IndexOf('=') + 1)..].Split(';')[0].Trim();

    private static bool IsOnThisPc(string folder)
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root && !root.StartsWith(@"\\", StringComparison.Ordinal)
                && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return false; }
    }
}
