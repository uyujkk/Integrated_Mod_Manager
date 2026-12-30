using System.Text;
using IntegratedModManager.Core.Infrastructure;
using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Eff;

/// <summary>
/// The saved values of EFF Mods, for the same slots and presets EFMI Mods have. EFMI keeps every Mod's values in one
/// d3dx_user.ini; EFF keeps each Mod's in a state.ini inside the copy it loads, and writes it a moment after a value
/// changes. An EFF repository therefore names plugin\eff.ini where an EFMI one names its d3dx_user.ini, and
/// <see cref="ModPersistentPresetEngine"/> hands every request with that file here. Nothing of EFMI's is read or written.
/// </summary>
public static class EffStateEngine
{
    /// <summary>EFF's settings file, beside its mods folder.</summary>
    public const string AnchorFileName = "eff.ini";
    public const string StateFileName = "state.ini";
    private const string OwnerTag = "; EFF Mod ID: ";
    private const string KeyRoot = @"$\eff\";
    private const long MaxStateBytes = 1024 * 1024;
    // A slot is part of the app's settings, which stay small; a larger file is saved as its values alone.
    private const int MaxKeptBytes = 256 * 1024;

    /// <summary>Where the files a restore replaced are kept; the app sets its own folder.</summary>
    public static string BackupRoot { get; set; } = Path.Combine(Path.GetTempPath(), "IMM-EFF-state");

    public static bool Handles(string? loaderStatePath)
        => string.Equals(Path.GetFileName(loaderStatePath), AnchorFileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>A state.ini in the folder of an EFF Mod.</summary>
    public static bool IsStateOfAMod(string file)
        => string.Equals(Path.GetFileName(file), StateFileName, StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(file) is { } folder && EffModManifest.Read(folder) is not null;

    public static string ModsRoot(string anchor) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(anchor))!, "mods");

    public static bool IsEffMod(string modDirectory) => EffModManifest.FindRoots(modDirectory).Count > 0;

    /// <summary>The author's defaults as slot values, of the Mod and of every Mod inside it.</summary>
    public static IReadOnlyList<ModPersistentValue> DeclaredDefaults(string modDirectory, string deployedRelativePath)
        => [.. Packages(modDirectory, deployedRelativePath).SelectMany(package => package.Declared())];

    /// <summary>
    /// The values EFF has saved for these Mods, in the order asked. One without a state.ini has never been changed in the
    /// game, so its author's defaults are its values.
    /// </summary>
    public static IReadOnlyList<ModPersistentSourceState> Capture(IReadOnlyList<(string ModDirectory, string DeployedRelativePath)> mods, string anchor)
    {
        string modsRoot = CheckedRoot(anchor);
        var result = new List<ModPersistentSourceState>();
        foreach ((string directory, string deployed) in mods)
        {
            string folder = DeployedFolder(modsRoot, deployed);
            var values = new List<ModPersistentValue>();
            foreach (Package package in Packages(folder, deployed))
            {
                byte[] file = Current(package.StateFile);
                IReadOnlyDictionary<string, string> saved = ValuesIn(Encoding.UTF8.GetString(file), package.Manifest.Id);
                ModPersistentValue[] found = [.. package.Declared().Select(value => saved.TryGetValue(value.Variable, out string? now) ? value with { Value = now } : value)];
                if (found.Length > 0 && Whole(file, package.Manifest.Id) is { } whole)
                {
                    // On a value the user is not asked to leave out.
                    int at = Math.Max(0, Array.FindIndex(found, value => !TransientVariablePolicy.IsTransient(value.Variable)));
                    found[at] = found[at] with { StateFile = whole };
                }
                values.AddRange(found);
            }
            result.Add(new(directory, deployed, values));
        }
        return result;
    }

    public static void Validate(ModPersistentSourceState source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var declared = DeclaredDefaults(source.ModDirectory, source.DeployedRelativePath).Select(value => value.RuntimeKey).ToHashSet(StringComparer.Ordinal);
        var asked = new HashSet<string>(StringComparer.Ordinal);
        foreach (ModPersistentValue value in source.Values)
        {
            if (!EffModManifest.IsVariable(value.Variable) || EffModManifest.Number(value.Value) is null)
                throw new InvalidDataException("The preset contains an unsupported variable or value.");
            if (!asked.Add(value.RuntimeKey)) throw new InvalidDataException("The slot contains duplicate variable declarations.");
            if (!declared.Contains(value.RuntimeKey)) throw new InvalidDataException("The preset refers to declarations that no longer exist: " + value.Variable);
        }
    }

    /// <summary>
    /// What restoring these values changes, one state.ini per Mod. A slot saved with the whole file puts that back as it
    /// was, except for a value the user left out of the slot, which stays as it is now. One without it (a Mod's defaults,
    /// an imported preset) changes the named variables only. A Mod that is not copied in yet is planned as new; the plan is
    /// made again once it is.
    /// </summary>
    public static ModPersistentRuntimeRestorePlan Plan(IReadOnlyList<ModPersistentSourceState> sources, string anchor)
    {
        ArgumentNullException.ThrowIfNull(sources);
        string modsRoot = CheckedRoot(anchor);
        ModPersistentValue[] values = [.. sources.SelectMany(source => source.Values)];
        if (values.Length == 0) throw new InvalidDataException("The combination has no persistent parameters to restore.");
        var edits = new List<ModPersistentFileEdit>();
        var changes = new List<ModPersistentValueChange>();
        foreach (ModPersistentSourceState source in sources)
        {
            Validate(source);
            if (source.Values.Count == 0) continue;
            string folder = DeployedFolder(modsRoot, source.DeployedRelativePath);
            bool deployed = Directory.Exists(folder);
            Dictionary<string, Package> packages = Packages(deployed ? folder : source.ModDirectory, source.DeployedRelativePath)
                .ToDictionary(package => package.RelativeIni, StringComparer.OrdinalIgnoreCase);
            foreach (IGrouping<string, ModPersistentValue> group in source.Values.GroupBy(value => value.RelativeIniPath, StringComparer.OrdinalIgnoreCase))
            {
                if (!packages.TryGetValue(group.Key, out Package? package)) throw new InvalidDataException("A preset INI is missing: " + group.Key);
                IReadOnlyDictionary<string, string> saved = deployed ? ReadSaved(package) : new Dictionary<string, string>();
                Dictionary<string, string> defaults = package.Declared().ToDictionary(value => value.Variable, value => value.Value, StringComparer.Ordinal);
                foreach (ModPersistentValue value in group)
                {
                    string? before = !deployed ? null : saved.GetValueOrDefault(value.Variable) ?? defaults.GetValueOrDefault(value.Variable);
                    changes.Add(new(value, before, before is null ? ModPersistentChangeKind.Added
                        : before == EffModManifest.Number(value.Value) ? ModPersistentChangeKind.Unchanged : ModPersistentChangeKind.Changed));
                }
                byte[] original = deployed && File.Exists(package.StateFile) ? ReadShared(package.StateFile) : [];
                string path = Path.Combine(folder, Path.GetDirectoryName(package.RelativeIni) ?? string.Empty, StateFileName);
                byte[] wanted;
                if (group.Select(value => value.StateFile).FirstOrDefault(file => file is not null) is { } whole
                    && Whole(Encoding.UTF8.GetBytes(whole), package.Manifest.Id) is not null)
                {
                    IReadOnlyDictionary<string, string> kept = ValuesIn(whole, package.Manifest.Id);
                    var named = group.Select(value => value.Variable).ToHashSet(StringComparer.Ordinal);
                    IEnumerable<ModPersistentValue> leftOut = package.Declared().Where(value => !named.Contains(value.Variable))
                        .Select(value => value with { Value = saved.GetValueOrDefault(value.Variable) ?? value.Value })
                        .Where(value => (kept.GetValueOrDefault(value.Variable) ?? defaults.GetValueOrDefault(value.Variable)) != value.Value);
                    // A slot's values can have been changed since; one the file does not name has its default.
                    IEnumerable<ModPersistentValue> changed = group.Where(value =>
                        (kept.GetValueOrDefault(value.Variable) ?? defaults.GetValueOrDefault(value.Variable)) != EffModManifest.Number(value.Value));
                    wanted = WithValues(Encoding.UTF8.GetBytes(whole), package.Manifest.Id, [.. changed, .. leftOut]);
                }
                else wanted = WithValues(original, package.Manifest.Id, [.. group]);
                edits.Add(new(path, original, wanted));
            }
        }
        byte[] settings = File.ReadAllBytes(anchor);
        return new(new ModPersistentFileEdit(Path.GetFullPath(anchor), settings, settings), values,
            changes.Count(change => change.Kind == ModPersistentChangeKind.Changed), changes.Count(change => change.Kind == ModPersistentChangeKind.Added),
            changes.Count(change => change.Kind == ModPersistentChangeKind.Unchanged), string.Empty, string.Empty)
        { Sources = [.. sources], Changes = changes, Files = edits };
    }

    /// <summary>
    /// Writes the plan's files, each as a whole, and returns the folder with what they replaced, or null when every value
    /// was already so. When one cannot be written, the ones before it are put back.
    /// </summary>
    public static string? Apply(ModPersistentRuntimeRestorePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        foreach (ModPersistentFileEdit edit in plan.Files)
        {
            if (!Directory.Exists(Path.GetDirectoryName(edit.Path))) throw new DirectoryNotFoundException("The Mod is not in EFF's folder: " + edit.Path);
            if (!Current(edit.Path).AsSpan().SequenceEqual(edit.OriginalBytes))
                throw new IOException("state.ini changed after the preview. No values were restored; prepare a new preview.");
        }
        ModPersistentFileEdit[] writes = [.. plan.Files.Where(edit => !edit.OriginalBytes.AsSpan().SequenceEqual(edit.UpdatedBytes))];
        if (writes.Length == 0) return null;
        string backup = Path.Combine(BackupRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(backup);
        for (int index = 0; index < writes.Length; index++) File.WriteAllBytes(Path.Combine(backup, $"{index:000}.ini"), writes[index].OriginalBytes);
        File.WriteAllLines(Path.Combine(backup, "files.txt"), writes.Select((edit, index) => $"{index:000}.ini\t{edit.Path}"));
        int written = 0;
        try
        {
            for (; written < writes.Length; written++) WriteWhole(writes[written].Path, writes[written].UpdatedBytes);
        }
        catch
        {
            for (int index = 0; index < written; index++) PutBack(writes[index]);
            throw;
        }
        PruneBackups();
        return backup;
    }

    /// <summary>Puts back only what this plan wrote; a file EFF or the user changed since is left and named.</summary>
    public static void Rollback(ModPersistentRuntimeRestorePlan plan)
    {
        List<string> kept = [];
        foreach (ModPersistentFileEdit edit in plan.Files.Where(edit => !edit.OriginalBytes.AsSpan().SequenceEqual(edit.UpdatedBytes)))
        {
            // Gone with the folder it was in: the folder's own rollback has put that back.
            if (!File.Exists(edit.Path)) continue;
            byte[] now = Current(edit.Path);
            if (now.AsSpan().SequenceEqual(edit.UpdatedBytes)) PutBack(edit);
            else if (!now.AsSpan().SequenceEqual(edit.OriginalBytes)) kept.Add(edit.Path);
        }
        if (kept.Count > 0) throw new IOException("Changed after the restore and left as they are: " + string.Join(", ", kept));
    }

    /// <summary>The saved values in one state.ini; empty when there is none or it is another Mod's.</summary>
    public static IReadOnlyDictionary<string, string> ReadValues(string stateFile, string? ownerId = null)
    {
        return File.Exists(stateFile) ? ValuesIn(Encoding.UTF8.GetString(ReadShared(stateFile)), ownerId) : new Dictionary<string, string>(StringComparer.Ordinal);
    }

    // The file as text, when it is this Mod's and comes back from the text byte by byte.
    private static string? Whole(byte[] file, string id)
    {
        if (file.Length is 0 or > MaxKeptBytes) return null;
        string text = Encoding.UTF8.GetString(file);
        return (Owner(text) is not { } owner || SameOwner(owner, id)) && Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(file) ? text : null;
    }

    internal static Dictionary<string, string> ValuesIn(string text, string? ownerId)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ownerId is not null && Owner(text) is { } owner && !SameOwner(owner, ownerId)) return values;
        bool inValues = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[') { inValues = line == "[Values]"; continue; }
            int equals = line.IndexOf('=');
            if (!inValues || equals <= 0) continue;
            string variable = line[..equals].Trim();
            if (EffModManifest.IsVariable(variable) && EffModManifest.Number(line[(equals + 1)..]) is { } number) values[variable] = number;
        }
        return values;
    }

    /// <summary>Whether a state.ini belongs to the Mod with this id; one without a mark does, as in EFF.</summary>
    public static bool BelongsTo(string stateFile, string id)
    {
        try { return Owner(Encoding.UTF8.GetString(ReadShared(stateFile))) is not { } owner || SameOwner(owner, id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private sealed record Package(string Folder, string RelativeIni, string Deployed, EffModManifest Manifest)
    {
        public string StateFile => Path.Combine(Folder, StateFileName);

        public IEnumerable<ModPersistentValue> Declared()
        {
            // Controls in a binary resource name their variables only in the state.ini EFF, or the author, has saved.
            IEnumerable<EffSavedVariable> variables = Manifest.DeclaresVariables ? Manifest.Variables
                : ReadValues(StateFile, Manifest.Id).Select(pair => new EffSavedVariable(pair.Key, pair.Value));
            string inside = Path.GetDirectoryName(RelativeIni) is { Length: > 0 } folder ? folder + "\\" : string.Empty;
            return variables.Select(variable => new ModPersistentValue(RelativeIni, variable.Variable,
                KeyRoot + (Deployed + "\\" + inside).ToLowerInvariant() + variable.Variable[1..], variable.Default));
        }
    }

    private static IEnumerable<Package> Packages(string modDirectory, string deployedRelativePath)
    {
        if (!Directory.Exists(modDirectory)) throw new DirectoryNotFoundException("Select an existing Mod folder: " + modDirectory);
        string deployed = CheckedRelative(deployedRelativePath);
        foreach (string root in EffModManifest.FindRoots(modDirectory))
        {
            if (EffModManifest.Read(root) is { } manifest)
                yield return new(root, Path.GetRelativePath(modDirectory, Path.Combine(root, EffModManifest.FileName)), deployed, manifest);
        }
    }

    private static IReadOnlyDictionary<string, string> ReadSaved(Package package) => ReadValues(package.StateFile, package.Manifest.Id);

    private static byte[] WithValues(byte[] original, string id, IReadOnlyList<ModPersistentValue> values)
    {
        if (original.Length > 0 && values.Count == 0) return original;
        string text = Encoding.UTF8.GetString(original).TrimStart('\uFEFF');
        // EFF refuses a state.ini that names another Mod, so such a file is not built upon.
        if (Owner(text) is { } owner && !SameOwner(owner, id)) text = string.Empty;
        if (text.Trim().Length == 0) text = "; EFF runtime preferences, not Mod actions\n" + OwnerTag + id + "\n[Values]\n";
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Split('\n').Select(line => line.TrimEnd('\r'))];
        int start = lines.FindIndex(line => line.Trim() == "[Values]");
        if (start < 0)
        {
            while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
            lines.AddRange([string.Empty, "[Values]", string.Empty]);
            start = lines.Count - 2;
        }
        int end = lines.FindIndex(start + 1, line => line.TrimStart().StartsWith('['));
        if (end < 0) end = lines.Count;
        foreach (ModPersistentValue value in values)
        {
            string number = EffModManifest.Number(value.Value)!;
            int at = lines.FindIndex(start + 1, end - start - 1, line => line.Split('=')[0].Trim() == value.Variable);
            // An equal number keeps the text EFF wrote.
            if (at >= 0)
            {
                if (EffModManifest.Number(lines[at][(lines[at].IndexOf('=') + 1)..]) != number) lines[at] = value.Variable + "=" + number;
                continue;
            }
            int insert = end;
            while (insert > start + 1 && lines[insert - 1].Trim().Length == 0) insert--;
            lines.Insert(insert, value.Variable + "=" + number);
            end++;
        }
        return new UTF8Encoding(false).GetBytes(string.Join(newline, lines));
    }

    private static string? Owner(string text) => text.Split('\n').Select(line => line.Trim())
        .FirstOrDefault(line => line.StartsWith(OwnerTag, StringComparison.Ordinal))?[OwnerTag.Length..].Trim();

    // Older versions of EFF wrote the id with the installed copy's hash after it.
    private static bool SameOwner(string owner, string id) => owner == id || owner.StartsWith(id + "_INSTANCE_", StringComparison.Ordinal);

    private static string CheckedRoot(string anchor)
    {
        if (!Handles(anchor) || !File.Exists(anchor)) throw new InvalidDataException("Choose EFF's own settings file, plugin\\eff.ini.");
        return ModsRoot(anchor);
    }

    private static string CheckedRelative(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)
            || relative.Replace('/', '\\').Split('\\').Any(part => part.Length == 0 || part is "." or ".." || part.Contains(':')))
            throw new InvalidDataException("Invalid relative Mod path.");
        return relative.Replace('/', '\\');
    }

    private static string DeployedFolder(string modsRoot, string deployed) => PathSafety.ResolveInsideDirectory(modsRoot, CheckedRelative(deployed));

    private static byte[] Current(string path) => File.Exists(path) ? ReadShared(path) : [];

    private static void PutBack(ModPersistentFileEdit edit)
    {
        if (edit.OriginalBytes.Length == 0) File.Delete(edit.Path);
        else WriteWhole(edit.Path, edit.OriginalBytes);
    }

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxStateBytes) throw new InvalidDataException("state.ini is too large.");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // The name EFF itself uses for an unfinished save: it leaves such a file out of the Mod.
    internal static void WriteWhole(string path, byte[] bytes)
    {
        string temporary = path + ".tmp-" + Environment.ProcessId;
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void PruneBackups()
    {
        try
        {
            foreach (string old in Directory.GetDirectories(BackupRoot).OrderByDescending(path => path, StringComparer.Ordinal).Skip(20)) Directory.Delete(old, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
