using System.Globalization;
using System.Text;
using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Eff;

/// <summary>
/// New values for a loaded Mod by one key press. For a moment its mod.ini gets key sections that each set one saved variable;
/// EFF reads such a change without building the character again, as it does for every change to the controls alone. The key
/// then sets all of them at once, and stays without effect for a Mod whose character is not on the screen. EFF saves what it
/// has set to state.ini, with <see cref="Mark"/> among it, so there is no guessing.
/// </summary>
/// <param name="Ini">The Mod's mod.ini.</param>
/// <param name="State">Its state.ini.</param>
/// <param name="Text">The mod.ini with the added sections.</param>
/// <param name="Values">What every saved variable is to be.</param>
internal sealed record EffValueKeys(string Ini, string State, byte[] Text, IReadOnlyDictionary<string, double> Values)
{
    /// <summary>F24: no keyboard and no game has it, and EFF takes a key without modifiers also while one is held.</summary>
    public const ushort Key = 0x87;
    private const string KeyName = "F24", Word = "ImmSet", MarkVariable = "$imm_set", MarkSection = "[Parameter" + Word + "]";

    /// <summary>A mod.ini with the sections of this class: the Mod's own lies beside it under another name.</summary>
    public static bool IsIn(string ini) => File.ReadAllText(ini).Contains(MarkSection, StringComparison.Ordinal);

    /// <summary>Null when the Mod, or what is asked of it, needs the other way: EFF would refuse the file or the key.</summary>
    public static EffValueKeys? For(ModPersistentFileEdit edit, int mark)
    {
        string ini = Path.Combine(Path.GetDirectoryName(edit.Path)!, EffModManifest.FileName);
        byte[] own;
        try { own = File.ReadAllBytes(ini); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        string text = Encoding.UTF8.GetString(own), before = Encoding.UTF8.GetString(edit.OriginalBytes), after = Encoding.UTF8.GetString(edit.UpdatedBytes);
        if (EffModManifest.Parse(text) is not { NeedsConversion: false, DeclaresVariables: true, Variables.Count: > 0 } manifest) return null;
        // EFF reads what else is in state.ini, such as whether the Mod's keys work, only from a Mod it did not have.
        if (text.Contains(Word, StringComparison.Ordinal) || !Rest(before).SequenceEqual(Rest(after)) || Rest(after).Any(TurnsKeysOff)) return null;

        IReadOnlyDictionary<string, string> saved = EffStateEngine.ValuesIn(after, manifest.Id);
        Dictionary<string, double> values = manifest.Variables.ToDictionary(variable => variable.Variable, variable => Number(saved.GetValueOrDefault(variable.Variable) ?? variable.Default)!.Value, StringComparer.Ordinal);
        foreach ((string section, Dictionary<string, string> fields) in Sections(text))
        {
            if (section == "Mod" && fields.Any(field => TurnsKeysOff(field.Key + "=" + field.Value))) return null;
            if (section.StartsWith("Key", StringComparison.Ordinal))
            {
                if (fields.GetValueOrDefault("key", string.Empty).Split('+').Any(key => key.Trim().Equals(KeyName, StringComparison.OrdinalIgnoreCase))) return null;
                if (fields.GetValueOrDefault("type") == "cycle" && fields.Any(field => values.TryGetValue(field.Key, out double value) && !field.Value.Split(',').Any(step => Number(step) == value))) return null;
            }
            else if (section.StartsWith("Parameter", StringComparison.Ordinal) || section.StartsWith("Control", StringComparison.Ordinal) || section.StartsWith("ShapeControl", StringComparison.Ordinal))
            {
                if (!values.TryGetValue(fields.GetValueOrDefault("variable", string.Empty), out double value)) continue;
                string type = fields.GetValueOrDefault("type", string.Empty);
                if ((type is "int" or "bool" && value != Math.Truncate(value)) || (type == "bool" && value is not (0 or 1))
                    || (fields.TryGetValue("min", out string? least) && value < Number(least)) || (fields.TryGetValue("max", out string? most) && value > Number(most))) return null;
            }
        }

        var added = new StringBuilder($"\n\n{MarkSection}\nvariable={MarkVariable}\ntype=int\ndefault=0\npersist=true\n");
        int count = 0;
        foreach ((string variable, double value) in values.Append(new(MarkVariable, mark)))
            added.Append(CultureInfo.InvariantCulture, $"\n[Key{Word}{++count}]\nkey={KeyName}\ntype=press\n{variable}={EffModManifest.Number(value.ToString("R", CultureInfo.InvariantCulture))}\n");
        return new(ini, edit.Path, [.. own, .. Encoding.ASCII.GetBytes(added.ToString())], values);
    }

    /// <summary>What EFF has saved: null until the key was taken, then whether every value is the one asked for.</summary>
    public bool? Taken(int mark)
    {
        IReadOnlyDictionary<string, string> now;
        try { now = EffStateEngine.ReadValues(State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        return Is(MarkVariable, mark) ? Values.All(pair => Is(pair.Key, pair.Value)) : null;

        // EFF may write fewer digits than it keeps.
        bool Is(string variable, double wanted)
            => Number(now.GetValueOrDefault(variable, string.Empty)) is { } found && Math.Abs(found - wanted) <= 1e-5 * Math.Max(1, Math.Abs(wanted));
    }

    private static double? Number(string text) => EffModManifest.Number(text) is { } number ? double.Parse(number, CultureInfo.InvariantCulture) : null;

    private static bool TurnsKeysOff(string line)
        => line.Split('=') is [var name, var value] && name.Trim() == "key_switch_enabled" && EffModManifest.Number(value) == "0";

    // The lines of a state.ini that are no values.
    private static string[] Rest(string state)
    {
        bool values = false;
        var lines = new List<string>();
        foreach (string line in state.Split('\n').Select(line => line.Trim().TrimStart('\uFEFF')).Where(line => line.Length > 0 && line[0] is not (';' or '#')))
        {
            if (line[0] == '[') values = line == "[Values]";
            if (!values) lines.Add(line);
        }
        return [.. lines];
    }

    private static List<(string Section, Dictionary<string, string> Fields)> Sections(string text)
    {
        var sections = new List<(string Section, Dictionary<string, string> Fields)>();
        foreach (string raw in text.Split('\n'))
        {
            // An indented line goes on with the value before it.
            if (raw.Length == 0 || raw[0] is ' ' or '\t') continue;
            string line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']') sections.Add((line[1..^1].Trim(), new(StringComparer.Ordinal)));
            else if (sections.Count > 0 && line.IndexOf('=') is > 0 and var equals) sections[^1].Fields.TryAdd(line[..equals].Trim(), line[(equals + 1)..].Trim());
        }
        return sections;
    }
}
