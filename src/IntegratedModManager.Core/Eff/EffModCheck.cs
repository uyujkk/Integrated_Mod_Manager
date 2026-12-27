using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Eff;

public enum EffModIssue
{
    /// <summary>Its files are an EFMI Mod's.</summary>
    MadeForEfmi,

    /// <summary>An older format, which EFF Mod Manager converts. The detail is its number.</summary>
    OldFormat,

    /// <summary>It is enabled and needs Mods that are not. The detail is their ids.</summary>
    MissingRequirement,

    /// <summary>EFF Mod Manager turned it off by renaming its mod.ini, so EFF does not load it.</summary>
    TurnedOffElsewhere,

    /// <summary>EFF left it out when it last read the Mods. The detail is its reason.</summary>
    LeftOutByEff,

    /// <summary>It is enabled as a link, and EFF reads a linked Mod only from its top folder.</summary>
    CannotBeLinked,

    /// <summary>The author's own check refuses its mod.ini, or a file it names is missing. The detail is the reason.</summary>
    Refused
}

public sealed record EffModProblem(string Mod, EffModIssue Issue, string Detail);

/// <summary>What keeps the Mods of an EFF repository from working, from their files and EFF's own log. Reads only.</summary>
public static class EffModCheck
{
    /// <summary>The name EFF Mod Manager gives the mod.ini of a Mod it turned off.</summary>
    public const string TurnedOffName = "mod.ini.effmm-disabled";
    private const int LogTail = 2 * 1024 * 1024;

    /// <param name="mods">Each Mod of the library, and its copy at the loader when it is enabled.</param>
    public static IReadOnlyList<EffModProblem> Check(IEnumerable<(string Name, string Source, string? Deployed)> mods, string modsRoot, string logPath)
    {
        var problems = new List<EffModProblem>();
        HashSet<string> loaded = EffModManifest.FindLoaded(modsRoot).Select(EffModManifest.Read).OfType<EffModManifest>().Select(mod => mod.Id).ToHashSet(StringComparer.Ordinal);
        IReadOnlyDictionary<string, string> leftOut = LeftOut(logPath);
        foreach ((string name, string source, string? deployed) in mods)
        {
            if (ModLoaderDetection.OfFolder(source) == ModLoaderKind.Efmi)
            {
                problems.Add(new(name, EffModIssue.MadeForEfmi, string.Empty));
                continue;
            }
            EffModManifest[] parts = [.. EffModManifest.FindRoots(source).Select(EffModManifest.Read).OfType<EffModManifest>()];
            if (parts.FirstOrDefault(part => part.NeedsConversion) is { } old) problems.Add(new(name, EffModIssue.OldFormat, old.Format.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            if (deployed is null || !Directory.Exists(deployed)) continue;
            if (File.Exists(Path.Combine(deployed, TurnedOffName)) && !File.Exists(Path.Combine(deployed, EffModManifest.FileName)))
            {
                problems.Add(new(name, EffModIssue.TurnedOffElsewhere, string.Empty));
                continue;
            }
            if (DirectoryLinkDeployment.IsDirectoryLink(deployed) && !EffLinks.CanBeLinked(source)) problems.Add(new(name, EffModIssue.CannotBeLinked, string.Empty));
            string[] missing = [.. parts.SelectMany(part => part.Requires).Distinct(StringComparer.Ordinal).Where(id => !loaded.Contains(id))];
            if (missing.Length > 0) problems.Add(new(name, EffModIssue.MissingRequirement, string.Join(", ", missing)));
            if (leftOut.TryGetValue(Path.GetFileName(deployed), out string? reason)) problems.Add(new(name, EffModIssue.LeftOutByEff, reason));
        }
        return problems;
    }

    /// <summary>The folders the author's check can look at, with the Mod each belongs to: those of the format EFF reads.</summary>
    public static IReadOnlyDictionary<string, string> Checkable(IEnumerable<(string Name, string Source, string? Deployed)> mods)
    {
        var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string source, _) in mods)
            foreach (string root in EffModManifest.FindRoots(source))
                if (EffModManifest.Read(root) is { NeedsConversion: false }) roots.TryAdd(root, name);
        return roots;
    }

    // Since the reload before the last one: what that one said may be mended by now.
    private static Dictionary<string, string> LeftOut(string logPath)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = Math.Max(0, stream.Length - LogTail);
            using var reader = new StreamReader(stream);
            string text = reader.ReadToEnd();
            const string Done = "[DEMAND-F10-COMMIT]";
            int last = text.LastIndexOf(Done, StringComparison.Ordinal);
            int before = last > 0 ? text.LastIndexOf(Done, last - 1, StringComparison.Ordinal) : -1;
            foreach (string line in EffReload.SkippedIn(text[Math.Max(0, before)..]))
            {
                int colon = line.IndexOf(": ", StringComparison.Ordinal);
                if (colon > 0) found[line[..colon]] = line[(colon + 2)..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return found;
    }
}
