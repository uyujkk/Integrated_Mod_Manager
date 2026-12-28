using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Eff;

/// <summary>A switch of an EFF Mod: a key that goes through the values of one variable.</summary>
/// <param name="Id">The section that holds it.</param>
/// <param name="Default">The value it has at first.</param>
/// <param name="Values">In the order the key goes through them.</param>
public sealed record EffModSwitch(string Id, string Name, string Key, string Variable, string Default, IReadOnlyList<string> Values);

/// <summary>What to change about a switch; null stays as it is.</summary>
public sealed record EffSwitchChange(string Id, string? Name = null, string? Key = null, string? Default = null);

/// <summary>A file as it is and as it will be.</summary>
public sealed record EffTuningEdit(string Path, byte[] Before, byte[] After);

/// <param name="Changed">Each switch that changes, before and after.</param>
public sealed record EffTuningPlan(string Folder, IReadOnlyList<EffTuningEdit> Edits, IReadOnlyList<(EffModSwitch Before, EffModSwitch After)> Changed);

/// <summary>
/// Small changes to a converted Mod after the conversion: the name, the key and the first value of its switches. Only
/// those lines of mod.ini are touched, and the same words in the panel file beside it. Everything is checked before it is
/// written, and what was there is kept.
/// </summary>
public static class EffModTuning
{
    private const string PanelFile = "studio_panel.json";
    private const int MostName = 60, MostBackups = 50;
    private static readonly UTF8Encoding Strict = new(false, true);

    private sealed record Line(int Index, string Section, string Key, string Value);

    public static IReadOnlyList<EffModSwitch> Read(string folder) => Switches(Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder, EffModManifest.FileName))));

    public static IReadOnlyList<EffModSwitch> Switches(string text)
    {
        Line[] lines = Lines(text.Split('\n'));
        Dictionary<string, string> defaults = Defaults(lines).ToDictionary(line => line.Key, line => line.Value.Value, StringComparer.Ordinal);
        var found = new List<EffModSwitch>();
        foreach (IGrouping<string, Line> section in lines.Where(line => line.Section.StartsWith("Key", StringComparison.Ordinal)).GroupBy(line => line.Section, StringComparer.Ordinal))
        {
            string Value(string key) => section.FirstOrDefault(line => line.Key == key)?.Value ?? string.Empty;
            Line[] variables = [.. section.Where(line => line.Key.StartsWith('$'))];
            // One that turns several variables at once is the author's own work and stays as it is.
            if (Value("type") != "cycle" || variables.Length != 1 || Value("key").Length == 0) continue;
            string[] values = variables[0].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (values.Length < 2 || !defaults.TryGetValue(variables[0].Key, out string? first)) continue;
            found.Add(new(section.Key, Value("label") is { Length: > 0 } label ? label : section.Key, Value("key"), variables[0].Key, first, values));
        }
        return found;
    }

    /// <summary>Works the changes out without writing anything. Throws <see cref="ArgumentException"/> with the reason when one is not possible.</summary>
    public static EffTuningPlan Plan(string folder, IReadOnlyList<EffSwitchChange> changes)
    {
        string path = Path.Combine(folder, EffModManifest.FileName);
        byte[] bytes = File.ReadAllBytes(path);
        string text;
        try { text = Strict.GetString(bytes); }
        catch (DecoderFallbackException) { throw new ArgumentException("mod.ini is not UTF-8 text."); }
        string[] rows = text.Split('\n');
        Line[] lines = Lines(rows);
        Dictionary<string, EffModSwitch> before = Switches(text).ToDictionary(item => item.Id, StringComparer.Ordinal), after = new(before, StringComparer.Ordinal);
        if (changes.GroupBy(change => change.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice) throw new ArgumentException($"{twice.Key} is named twice.");

        void Write(Line line, string value)
        {
            string end = rows[line.Index].EndsWith('\r') ? "\r" : string.Empty;
            rows[line.Index] = rows[line.Index][..(rows[line.Index].IndexOf('=') + 1)] + value + end;
        }
        foreach (EffSwitchChange change in changes)
        {
            if (!before.TryGetValue(change.Id, out EffModSwitch? item)) throw new ArgumentException($"There is no switch {change.Id}.");
            Line? Of(string key) => lines.FirstOrDefault(line => line.Section == change.Id && line.Key == key);
            EffModSwitch now = item;
            if (change.Name?.Trim() is { } name && name != item.Name)
            {
                if (name.Length is 0 or > MostName || name.Any(letter => char.IsControl(letter) || letter is ';' or '[' or ']' or '=')) throw new ArgumentException($"{change.Id}: a name has 1 to {MostName} characters, without ; [ ] =");
                if (Of("label") is not { } label) throw new ArgumentException($"{change.Id} has no name that can be changed.");
                Write(label, name);
                now = now with { Name = name };
            }
            if (change.Key?.Trim().ToUpperInvariant() is { } key && !key.Equals(item.Key, StringComparison.OrdinalIgnoreCase))
            {
                if (key.Any(letter => !(char.IsAsciiLetterOrDigit(letter) || letter is '+' or '_')) || !ShortcutKeyPlan.TryCreate(key, out _)) throw new ArgumentException($"{change.Id}: {key} is not a key that can be used.");
                Write(Of("key")!, key);
                now = now with { Key = key };
            }
            if (change.Default?.Trim() is { } first && first != item.Default)
            {
                if (!item.Values.Contains(first)) throw new ArgumentException($"{change.Id}: the default must be one of {string.Join(", ", item.Values)}.");
                Write(Defaults(lines)[item.Variable], first);
                now = now with { Default = first };
            }
            after[change.Id] = now;
        }
        foreach (EffModSwitch item in after.Values.Where(item => item.Key != before[item.Id].Key))
            if (after.Values.FirstOrDefault(other => other.Id != item.Id && SameKey(other.Key, item.Key)) is { } other) throw new ArgumentException($"{item.Key} would be the key of both {item.Id} and {other.Id}.");

        (EffModSwitch, EffModSwitch)[] changed = [.. before.Values.Where(item => after[item.Id] != item).Select(item => (item, after[item.Id]))];
        if (changed.Length == 0) return new(folder, [], []);
        var edits = new List<EffTuningEdit> { new(path, bytes, Strict.GetBytes(string.Join('\n', rows))) };
        if (Panel(folder, after, changed) is { } panel) edits.Add(panel);
        return new(folder, edits, changed);
    }

    /// <summary>Writes a plan unless a file changed since, and keeps what was there in <paramref name="backups"/>.</summary>
    public static void Apply(EffTuningPlan plan, string backups)
    {
        if (plan.Edits.Count == 0) return;
        foreach (EffTuningEdit edit in plan.Edits)
            if (!File.ReadAllBytes(edit.Path).AsSpan().SequenceEqual(edit.Before)) throw new IOException("The Mod changed since the preview; nothing was written.");
        string backup = Path.Combine(backups, DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(backup);
        File.WriteAllText(Path.Combine(backup, "folder.txt"), Path.GetFullPath(plan.Folder));
        foreach (EffTuningEdit edit in plan.Edits)
        {
            File.WriteAllBytes(Path.Combine(backup, Path.GetFileName(edit.Path) + ".before"), edit.Before);
            File.WriteAllBytes(Path.Combine(backup, Path.GetFileName(edit.Path) + ".after"), edit.After);
        }
        int written = 0;
        try
        {
            for (; written < plan.Edits.Count; written++) WriteWhole(plan.Edits[written].Path, plan.Edits[written].After);
        }
        catch
        {
            for (int index = 0; index < written; index++) WriteWhole(plan.Edits[index].Path, plan.Edits[index].Before);
            throw;
        }
        foreach (string old in Directory.GetDirectories(backups).OrderDescending(StringComparer.Ordinal).Skip(MostBackups)) Directory.Delete(old, recursive: true);
    }

    /// <summary>The plan that undoes the last change to this Mod; null when there is none. Throws when it was changed otherwise since.</summary>
    public static (EffTuningPlan Plan, string Backup)? Undo(string folder, string backups)
    {
        string whole = Path.GetFullPath(folder);
        if (!Directory.Exists(backups)) return null;
        string? backup = Directory.GetDirectories(backups).OrderDescending(StringComparer.Ordinal)
            .FirstOrDefault(item => File.Exists(Path.Combine(item, "folder.txt")) && File.ReadAllText(Path.Combine(item, "folder.txt")).Equals(whole, StringComparison.OrdinalIgnoreCase));
        if (backup is null) return null;
        var edits = new List<EffTuningEdit>();
        foreach (string name in new[] { EffModManifest.FileName, PanelFile })
        {
            string before = Path.Combine(backup, name + ".before"), after = Path.Combine(backup, name + ".after"), path = Path.Combine(whole, name);
            if (!File.Exists(before)) continue;
            byte[] now = File.ReadAllBytes(path);
            if (!now.AsSpan().SequenceEqual(File.ReadAllBytes(after))) throw new ArgumentException("The Mod was changed since; the earlier settings are not put back over that.");
            edits.Add(new(path, now, File.ReadAllBytes(before)));
        }
        if (edits.Count == 0) return null;
        Dictionary<string, EffModSwitch> old = Switches(Encoding.UTF8.GetString(edits[0].After)).ToDictionary(item => item.Id, StringComparer.Ordinal);
        return (new(whole, edits, [.. Switches(Encoding.UTF8.GetString(edits[0].Before)).Where(item => old.TryGetValue(item.Id, out EffModSwitch? was) && was != item).Select(item => (item, old[item.Id]))]), backup);
    }

    /// <summary>Puts the settings of <see cref="Undo"/> back; the change before it can be undone next.</summary>
    public static void ApplyUndo(EffTuningPlan plan, string backup)
    {
        foreach (EffTuningEdit edit in plan.Edits)
            if (!File.ReadAllBytes(edit.Path).AsSpan().SequenceEqual(edit.Before)) throw new IOException("The Mod changed since the preview; nothing was written.");
        foreach (EffTuningEdit edit in plan.Edits) WriteWhole(edit.Path, edit.After);
        Directory.Delete(backup, recursive: true);
    }

    // The panel names the same switches; one that is not understood is left alone.
    private static EffTuningEdit? Panel(string folder, Dictionary<string, EffModSwitch> after, (EffModSwitch Before, EffModSwitch After)[] changed)
    {
        string path = Path.Combine(folder, PanelFile);
        if (!File.Exists(path)) return null;
        byte[] bytes = File.ReadAllBytes(path);
        JsonNode? root;
        try { root = JsonNode.Parse(bytes); }
        catch (JsonException) { return null; }
        bool any = false;
        void Visit(JsonNode? node)
        {
            if (node is JsonArray list)
            {
                foreach (JsonNode? item in list) Visit(item);
                return;
            }
            if (node is not JsonObject item2) return;
            if (item2["keySection"] is JsonValue section && section.TryGetValue(out string? id) && changed.FirstOrDefault(change => change.After.Id == id) is { After: { } now } found)
            {
                if (now.Name != found.Before.Name && item2.ContainsKey("label")) (item2["label"], any) = (now.Name, true);
                if (now.Default != found.Before.Default && item2.ContainsKey("default") && double.TryParse(now.Default, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) (item2["default"], any) = (number, true);
            }
            foreach (KeyValuePair<string, JsonNode?> child in item2.ToArray()) Visit(child.Value);
        }
        Visit(root);
        return any ? new(path, bytes, Encoding.UTF8.GetBytes(root!.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))) : null;
    }

    private static bool SameKey(string one, string other)
        => one.Split('+').Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(other.Split('+').Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

    // The line that holds the first value of each variable.
    private static Dictionary<string, Line> Defaults(Line[] lines)
    {
        var defaults = new Dictionary<string, Line>(StringComparer.Ordinal);
        foreach (IGrouping<string, Line> section in lines.Where(line => line.Section.StartsWith("Parameter", StringComparison.Ordinal)).GroupBy(line => line.Section, StringComparer.Ordinal))
            if (section.FirstOrDefault(line => line.Key == "variable") is { } variable && section.FirstOrDefault(line => line.Key == "default") is { } first) defaults.TryAdd(variable.Value, first);
        return defaults;
    }

    private static Line[] Lines(string[] rows)
    {
        var lines = new List<Line>();
        string section = string.Empty;
        for (int index = 0; index < rows.Length; index++)
        {
            string row = rows[index].TrimEnd('\r');
            // An indented line goes on with the value before it.
            if (row.Length == 0 || row[0] is ' ' or '\t') continue;
            row = row.TrimStart('\uFEFF').Trim();
            if (row.Length == 0 || row[0] is ';' or '#') continue;
            if (row[0] == '[' && row[^1] == ']') section = row[1..^1].Trim();
            else if (row.IndexOf('=') is > 0 and var equals) lines.Add(new(index, section, row[..equals].Trim(), row[(equals + 1)..].Trim()));
        }
        return [.. lines];
    }

    private static void WriteWhole(string path, byte[] bytes)
    {
        string partial = path + ".imm-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(partial, bytes);
            File.Move(partial, path, overwrite: true);
        }
        finally { File.Delete(partial); }
    }
}
