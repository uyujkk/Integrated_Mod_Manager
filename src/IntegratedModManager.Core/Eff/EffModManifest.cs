using System.Globalization;
using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Eff;

/// <param name="Variable">With its dollar sign, as in the file.</param>
/// <param name="Default">The author's value as the number EFF keeps: true is 1, false is 0.</param>
public sealed record EffSavedVariable(string Variable, string Default);

/// <summary>
/// The part of an EFF Mod's mod.ini the manager reads: who it is, what it saves and what it replaces. EFF (Endfield
/// Framework, github.com/ssice-a/EFF) loads every folder with a mod.ini whose [Mod] section names a format and an id.
/// </summary>
/// <param name="Format">3 for what EFF loads now; older ones are converted by EFF's own manager first.</param>
/// <param name="Type">Empty for a character's Mod; "effect" or "logic" for one that belongs to no character.</param>
/// <param name="Requires">Ids of other EFF Mods it needs.</param>
/// <param name="Variables">What EFF keeps in the Mod's state.ini, with the author's defaults.</param>
/// <param name="DeclaresVariables">False when the controls are in a binary resource: then state.ini alone names the variables.</param>
/// <param name="Targets">The game parts it replaces, as [Replace…] names them.</param>
public sealed partial record EffModManifest(string Id, int Format, string Type, IReadOnlyList<string> Requires,
    IReadOnlyList<EffSavedVariable> Variables, bool DeclaresVariables, IReadOnlyList<(string Section, string Target)> Targets)
{
    public const string FileName = "mod.ini";
    public const int SupportedFormat = 3;
    private const long MaxBytes = 4 * 1024 * 1024;

    public bool NeedsConversion => Format != SupportedFormat;

    /// <summary>Null when the text is not an EFF Mod's: an EFMI Mod may have a mod.ini too, without [Mod] format.</summary>
    public static EffModManifest? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string section = string.Empty, id = string.Empty, type = string.Empty, controls = string.Empty;
        int format = 0;
        string[] requires = [];
        var constants = new Dictionary<string, (string Value, bool Saved)>(StringComparer.Ordinal);
        var order = new List<string>();
        var parameters = new List<Dictionary<string, string>>();
        var targets = new List<(string, string)>();
        Dictionary<string, string>? parameter = null;
        string? targetPath = null, targetAsset = null;

        void EndSection()
        {
            if (targetPath is not null) targets.Add((section, targetPath + "#" + targetAsset));
            targetPath = targetAsset = null;
            parameter = null;
        }

        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            // An indented line goes on with the value before it (rules and actions).
            if (line.Length == 0 || line[0] is ' ' or '\t') continue;
            string trimmed = line.Trim().TrimStart('\uFEFF');
            if (trimmed.Length == 0 || trimmed[0] is ';' or '#') continue;
            if (trimmed[0] == '[' && trimmed[^1] == ']')
            {
                EndSection();
                section = trimmed[1..^1].Trim();
                if (section.StartsWith("Parameter", StringComparison.Ordinal)) parameters.Add(parameter = new(StringComparer.Ordinal));
                continue;
            }
            int equals = trimmed.IndexOf('=');
            if (equals <= 0) continue;
            string key = trimmed[..equals].Trim(), value = trimmed[(equals + 1)..].Trim();
            if (section == "Mod")
            {
                switch (key)
                {
                    case "id": id = value; break;
                    case "type": type = value; break;
                    case "controls": controls = value; break;
                    case "format": _ = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out format); break;
                    case "requires": requires = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); break;
                }
            }
            else if (section == "Constants")
            {
                bool saved = key.StartsWith("persist ", StringComparison.Ordinal);
                string variable = saved ? key[8..].Trim() : key;
                if (IsVariable(variable) && Number(value) is { } number && constants.TryAdd(variable, (number, saved))) order.Add(variable);
            }
            else if (parameter is not null) parameter.TryAdd(key, value);
            else if (section.StartsWith("Replace", StringComparison.Ordinal))
            {
                if (key == "target.path") targetPath = value;
                else if (key == "target.asset") targetAsset = value;
            }
        }
        EndSection();
        if (id.Length == 0 || format <= 0) return null;

        foreach (Dictionary<string, string> declared in parameters)
        {
            if (!declared.TryGetValue("variable", out string? variable) || !IsVariable(variable)) continue;
            bool known = constants.TryGetValue(variable, out (string Value, bool Saved) before);
            string? value = declared.TryGetValue("default", out string? given) ? Number(given) : known ? before.Value : "0";
            bool saved = declared.TryGetValue("persist", out string? persist) ? IsTrue(persist) : known && before.Saved;
            // One computed from others is never saved.
            if (declared.ContainsKey("value")) saved = false;
            if (!known) order.Add(variable);
            constants[variable] = (value ?? "0", saved);
        }
        return new(id, format, type, requires,
            [.. order.Where(variable => constants[variable].Saved).Select(variable => new EffSavedVariable(variable, constants[variable].Value))],
            !controls.Equals("resource", StringComparison.OrdinalIgnoreCase), targets);
    }

    /// <summary>Reads the mod.ini of one folder; null when it has none, cannot be read or is no EFF Mod's.</summary>
    public static EffModManifest? Read(string folder)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxBytes) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every folder EFF would load as a Mod of its own in <paramref name="folder"/>, itself included: a Mod may hold more
    /// Mods below it. As in EFF, names that begin with a dot and links are not looked into.
    /// </summary>
    public static IReadOnlyList<string> FindRoots(string folder, int maximumFolders = 4000)
    {
        var roots = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return roots;
        var pending = new Stack<string>([Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))]);
        for (int seen = 0; pending.Count > 0 && seen < maximumFolders; seen++)
        {
            string current = pending.Pop();
            if (Read(current) is not null) roots.Add(current);
            try
            {
                foreach (string child in Directory.EnumerateDirectories(current, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }))
                    if (!Path.GetFileName(child).StartsWith('.')) pending.Push(child);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        roots.Sort(StringComparer.OrdinalIgnoreCase);
        return roots;
    }

    /// <summary>The Mods in EFF's mods folder: those lying there, and those linked right into it when links are allowed.</summary>
    public static IReadOnlyList<string> FindLoaded(string modsFolder)
    {
        var roots = new List<string>(FindRoots(modsFolder));
        if (!Directory.Exists(modsFolder)) return roots;
        roots.AddRange(Directory.EnumerateDirectories(modsFolder).Where(folder => !Path.GetFileName(folder).StartsWith('.')
            && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 && Read(folder) is not null));
        return roots;
    }

    /// <summary>A number as EFF reads it, in the shortest form that gives the same number; null when it is none.</summary>
    public static string? Number(string text)
    {
        text = text.Trim();
        if (text.Equals("true", StringComparison.OrdinalIgnoreCase)) return "1";
        if (text.Equals("false", StringComparison.OrdinalIgnoreCase)) return "0";
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number)) return null;
        string plain = number.ToString("0.#################", CultureInfo.InvariantCulture);
        string exact = number.ToString("R", CultureInfo.InvariantCulture);
        return double.Parse(plain, CultureInfo.InvariantCulture) == number ? plain == "-0" ? "0" : plain : exact;
    }

    public static bool IsVariable(string text) => VariablePattern().IsMatch(text);

    private static bool IsTrue(string text) => text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1";

    [GeneratedRegex(@"^\$[A-Za-z_][A-Za-z_0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex VariablePattern();
}
