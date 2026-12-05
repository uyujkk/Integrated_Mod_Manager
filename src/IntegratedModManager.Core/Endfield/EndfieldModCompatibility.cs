using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Endfield;

public enum EndfieldIssueKind
{
    /// <summary>The Mod asks for a newer EFMI than the one installed; EFMI refuses to load it.</summary>
    NeedsNewerEfmi,

    /// <summary>The Mod matches textures by dHash, which needs XXMI DLL 1.3.2 or later.</summary>
    NeedsNewerXxmiDll,

    /// <summary>A section matches by first index without an index count, the format before XXMI DLL 0.8.5.</summary>
    LegacyMatching,

    /// <summary>The Mod uses RabbitFX, but no RabbitFX is loaded from the loader's Mods folder.</summary>
    MissingRabbitFx,

    /// <summary>The merged skeleton is declared as RWBuffer, which Intel GPUs do not draw (EFMI-Tools before ALPHA-13).</summary>
    IntelMergedSkeleton
}

public enum EndfieldModStatus
{
    /// <summary>None of the checks found anything. This does not prove the Mod looks right in the game.</summary>
    NoIssues,

    /// <summary>At least one check found something that stops the Mod from loading or drawing.</summary>
    Problem,

    /// <summary>Only something that matters on some PCs, such as Intel GPUs.</summary>
    Note,

    /// <summary>No INI the loader would read, or no use of the EFMI interface to judge by.</summary>
    Unrecognized
}

/// <summary>What the loader folder offers. Null means it could not be read, and the checks that need it are skipped.</summary>
public sealed record EndfieldLoaderState(
    string? EfmiRoot,
    decimal? EfmiVersion,
    Version? XxmiDllVersion,
    bool? RabbitFxLoaded,
    string? RabbitFxVersion,
    bool HasIntelGpu)
{
    public static EndfieldLoaderState Unknown { get; } = new(null, null, null, null, null, false);
}

/// <summary>What one Mod's INI files declare, as far as the checks need.</summary>
public sealed record EndfieldModFacts(
    int IniFiles,
    decimal? RequiredEfmiVersion,
    bool UsesEfmi,
    bool UsesDHash,
    bool UsesRabbitFx,
    bool ProvidesRabbitFx,
    int LegacySections,
    string? LegacyExample,
    bool MergedSkeletonRwBuffer)
{
    public static EndfieldModFacts Empty { get; } = new(0, null, false, false, false, false, 0, null, false);

    public EndfieldModFacts Merge(EndfieldModFacts other) => new(
        IniFiles + other.IniFiles,
        Max(RequiredEfmiVersion, other.RequiredEfmiVersion),
        UsesEfmi || other.UsesEfmi,
        UsesDHash || other.UsesDHash,
        UsesRabbitFx || other.UsesRabbitFx,
        ProvidesRabbitFx || other.ProvidesRabbitFx,
        LegacySections + other.LegacySections,
        LegacyExample ?? other.LegacyExample,
        MergedSkeletonRwBuffer || other.MergedSkeletonRwBuffer);

    private static decimal? Max(decimal? left, decimal? right) =>
        left is null ? right : right is null ? left : Math.Max(left.Value, right.Value);
}

/// <param name="Detail">The value the message shows: a version or a section name; empty when there is none.</param>
public sealed record EndfieldIssue(EndfieldIssueKind Kind, string Detail)
{
    public bool IsNote => Kind == EndfieldIssueKind.IntelMergedSkeleton;
}

public sealed record EndfieldModReport(
    string ModPath,
    string ModName,
    string Character,
    EndfieldModFacts Facts,
    IReadOnlyList<EndfieldIssue> Issues)
{
    public EndfieldModStatus Status =>
        Issues.Any(issue => !issue.IsNote) ? EndfieldModStatus.Problem
        : Issues.Count > 0 ? EndfieldModStatus.Note
        : Facts.IniFiles == 0 || !(Facts.UsesEfmi || Facts.ProvidesRabbitFx) ? EndfieldModStatus.Unrecognized
        : EndfieldModStatus.NoIssues;
}

/// <summary>
/// Read-only checks for Endfield (EFMI) Mods after a game or loader update. They read the
/// Mod's INI files and the loader folder, never write, and only report what the files
/// declare: a Mod with no findings can still look wrong in the game.
/// </summary>
public static class EndfieldModCompatibility
{
    public static readonly Version MinimumDHashDllVersion = new(1, 3, 2);

    private const int MaximumIniFiles = 200;
    private const long MaximumIniBytes = 2L * 1024 * 1024;
    private const int MaximumLoaderIniFiles = 4000;
    private const int LoaderHeaderChars = 4096;

    private static readonly Regex SectionPattern = new(@"^\s*\[(?<name>[^\]]+)\]", RegexOptions.CultureInvariant);
    private static readonly Regex NumberAssignmentPattern = new(
        @"^\s*(?:(?:global|persist)\s+)*\$(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?<value>-?\d+(?:\.\d+)?)\s*$",
        RegexOptions.CultureInvariant);
    private static readonly Regex RequiredVersionPattern = new(
        @"^\s*\$\\EFMI[^\\\s]*\\required_version\s*=\s*(?<value>\S+)\s*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // Any use of the EFMI interface ($\EFMIv1\..., CommandList\EFMI\..., Pool\EFMIv1\...): some
    // merged-skeleton Mods use it without registering or naming a required version.
    private static readonly Regex EfmiInterfacePattern = new(
        @"\\EFMI(?:v\d+)?\\", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex KeyPattern = new(@"^\s*(?<key>[^=\s]+)\s*=\s*(?<value>.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex RabbitFxReference = new(@"\\RabbitFX\\", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex RabbitFxNamespace = new(
        @"^\s*namespace\s*=\s*RabbitFX\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex RabbitFxVersionPattern = new(
        @"^\s*;.*RabbitFX.*?Version\s+(?<version>[^\r\n]+?)\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex EfmiVersionPattern = new(
        @"^\s*global\s+\$version\s*=\s*(?<value>\d+(?:\.\d+)?)\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <summary>Shows an EFMI version number the way its releases are named: 1.48 is "1.4.8".</summary>
    public static string FormatEfmiVersion(decimal version)
    {
        string text = version.ToString(CultureInfo.InvariantCulture);
        int dot = text.IndexOf('.');
        return dot > 0 && text.Length - dot - 1 == 2
            ? $"{text[..dot]}.{text[dot + 1]}.{text[dot + 2]}"
            : text;
    }

    /// <summary>Reads one INI file's text. <paramref name="sourceFile"/> names it in the legacy example.</summary>
    public static EndfieldModFacts ParseText(string text, string sourceFile = "mod.ini")
    {
        ArgumentNullException.ThrowIfNull(text);
        var numbers = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var requiredValues = new List<string>();
        bool usesEfmi = false, dHash = false, usesRabbit = false, mergedRwBuffer = false;
        int legacy = 0;
        string? legacyExample = null;

        string? section = null;
        bool sectionHasFirstIndex = false, sectionHasIndexCount = false;

        void CloseSection()
        {
            if (section is not null && section.StartsWith("TextureOverride", StringComparison.OrdinalIgnoreCase)
                && sectionHasFirstIndex && !sectionHasIndexCount)
            {
                legacy++;
                legacyExample ??= sourceFile + " [" + section + "]";
            }
        }

        foreach (string rawLine in text.Split('\n'))
        {
            string line = StripComment(rawLine);
            if (line.Length == 0) continue;

            Match sectionMatch = SectionPattern.Match(line);
            if (sectionMatch.Success)
            {
                CloseSection();
                section = sectionMatch.Groups["name"].Value.Trim();
                sectionHasFirstIndex = sectionHasIndexCount = false;
                continue;
            }

            Match number = NumberAssignmentPattern.Match(line);
            if (number.Success && decimal.TryParse(number.Groups["value"].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
            {
                numbers.TryAdd(number.Groups["name"].Value, parsed);
            }

            Match required = RequiredVersionPattern.Match(line);
            if (required.Success)
            {
                usesEfmi = true;
                requiredValues.Add(required.Groups["value"].Value);
            }

            if (EfmiInterfacePattern.IsMatch(line)) usesEfmi = true;
            if (RabbitFxReference.IsMatch(line)) usesRabbit = true;

            Match key = KeyPattern.Match(line);
            if (!key.Success) continue;
            string name = key.Groups["key"].Value;
            string value = key.Groups["value"].Value.Trim();
            if (name.Equals("match_dhash", StringComparison.OrdinalIgnoreCase)) dHash = true;
            if (name.Equals("match_first_index", StringComparison.OrdinalIgnoreCase)) sectionHasFirstIndex = true;
            if (name.Equals("match_index_count", StringComparison.OrdinalIgnoreCase)) sectionHasIndexCount = true;
            if (name.Equals("type", StringComparison.OrdinalIgnoreCase)
                && value.Equals("RWBuffer", StringComparison.OrdinalIgnoreCase)
                && section is not null
                && section.StartsWith("Resource", StringComparison.OrdinalIgnoreCase)
                && section.Contains("MergedSkeleton", StringComparison.OrdinalIgnoreCase))
            {
                mergedRwBuffer = true;
            }
        }

        CloseSection();

        decimal? requiredVersion = null;
        foreach (string value in requiredValues)
        {
            decimal? resolved = value.StartsWith('$')
                ? numbers.TryGetValue(value[1..], out decimal variable) ? variable : null
                : decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal literal) ? literal : null;
            if (resolved is { } version && (requiredVersion is null || version > requiredVersion)) requiredVersion = version;
        }

        bool provides = RabbitFxNamespace.IsMatch(text);
        return new EndfieldModFacts(1, requiredVersion, usesEfmi, dHash, usesRabbit && !provides, provides,
            legacy, legacyExample, mergedRwBuffer);
    }

    /// <summary>Reads every INI the loader would read in <paramref name="modDirectory"/> (DISABLED names are skipped).</summary>
    public static EndfieldModFacts ReadMod(string modDirectory, CancellationToken cancellationToken = default)
    {
        EndfieldModFacts facts = EndfieldModFacts.Empty;
        if (string.IsNullOrWhiteSpace(modDirectory) || !Directory.Exists(modDirectory)) return facts;
        int read = 0;
        foreach (string path in EnumerateLoadedIni(modDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (read++ >= MaximumIniFiles) break;
            if (TryReadText(path, MaximumIniBytes) is { } text)
                facts = facts.Merge(ParseText(text, Path.GetRelativePath(modDirectory, path)));
        }

        // A Mod that bundles its own RabbitFX does not depend on another one.
        return facts.ProvidesRabbitFx && facts.UsesRabbitFx ? facts with { UsesRabbitFx = false } : facts;
    }

    /// <summary>
    /// Reads the EFMI folder that holds <paramref name="loaderModsPath"/>: the EFMI version
    /// (Core\EFMI\main.ini), the XXMI DLL beside it and a RabbitFX among the loaded Mods.
    /// </summary>
    public static EndfieldLoaderState ReadLoader(string? loaderModsPath, bool hasIntelGpu, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(loaderModsPath) || !Directory.Exists(loaderModsPath))
            return EndfieldLoaderState.Unknown with { HasIntelGpu = hasIntelGpu };

        string modsPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(loaderModsPath));
        string? root = Path.GetDirectoryName(modsPath);
        decimal? efmiVersion = null;
        Version? dllVersion = null;
        if (root is not null)
        {
            string mainIni = Path.Combine(root, "Core", "EFMI", "main.ini");
            if (TryReadText(mainIni, MaximumIniBytes) is { } main)
            {
                Match version = EfmiVersionPattern.Match(main);
                if (version.Success && decimal.TryParse(version.Groups["value"].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
                    efmiVersion = parsed;
            }

            dllVersion = ReadFileVersion(Path.Combine(root, "d3d11.dll"));
        }

        (bool? rabbitLoaded, string? rabbitVersion) = FindRabbitFx(modsPath, cancellationToken);
        return new EndfieldLoaderState(efmiVersion is null ? null : root, efmiVersion, dllVersion, rabbitLoaded, rabbitVersion, hasIntelGpu);
    }

    public static IReadOnlyList<EndfieldIssue> Evaluate(EndfieldModFacts facts, EndfieldLoaderState loader)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(loader);
        var issues = new List<EndfieldIssue>();
        if (facts.RequiredEfmiVersion is { } required && loader.EfmiVersion is { } installed && installed < required)
            issues.Add(new EndfieldIssue(EndfieldIssueKind.NeedsNewerEfmi, FormatEfmiVersion(required)));
        if (facts.UsesDHash && loader.XxmiDllVersion is { } dll && Normalize(dll) < MinimumDHashDllVersion)
            issues.Add(new EndfieldIssue(EndfieldIssueKind.NeedsNewerXxmiDll, MinimumDHashDllVersion.ToString(3)));
        if (facts.LegacySections > 0)
            issues.Add(new EndfieldIssue(EndfieldIssueKind.LegacyMatching, facts.LegacyExample ?? string.Empty));
        if (facts.UsesRabbitFx && loader.RabbitFxLoaded == false)
            issues.Add(new EndfieldIssue(EndfieldIssueKind.MissingRabbitFx, string.Empty));
        if (facts.MergedSkeletonRwBuffer && loader.HasIntelGpu)
            issues.Add(new EndfieldIssue(EndfieldIssueKind.IntelMergedSkeleton, string.Empty));
        return issues;
    }

    public static EndfieldModReport Check(string modDirectory, string character, EndfieldLoaderState loader, CancellationToken cancellationToken = default)
    {
        EndfieldModFacts facts = ReadMod(modDirectory, cancellationToken);
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(modDirectory));
        return new EndfieldModReport(modDirectory, name, character, facts, Evaluate(facts, loader));
    }

    /// <summary>Problems first, then notes, unrecognized and clean Mods; by character and name within each.</summary>
    public static IReadOnlyList<EndfieldModReport> Order(IEnumerable<EndfieldModReport> reports) =>
        reports
            .OrderBy(report => report.Status switch
            {
                EndfieldModStatus.Problem => 0,
                EndfieldModStatus.Note => 1,
                EndfieldModStatus.Unrecognized => 2,
                _ => 3
            })
            .ThenBy(report => report.Character, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(report => report.ModName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private static (bool? Loaded, string? Version) FindRabbitFx(string modsPath, CancellationToken cancellationToken)
    {
        int read = 0;
        try
        {
            foreach (string folder in Directory.EnumerateDirectories(modsPath).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                if (ModIniConflictDetector.IsDisabledName(Path.GetFileName(folder))) continue;
                foreach (string path in EnumerateLoadedIni(folder))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (read++ >= MaximumLoaderIniFiles) return (null, null);
                    if (ReadHeader(path) is not { } header || !RabbitFxNamespace.IsMatch(header)) continue;
                    Match version = RabbitFxVersionPattern.Match(header);
                    return (true, version.Success ? version.Groups["version"].Value : null);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An unreadable loader folder leaves the dependency unknown rather than missing.
            return (null, null);
        }

        return (false, null);
    }

    private static IEnumerable<string> EnumerateLoadedIni(string directory)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseInsensitive
        };
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(directory, "*.ini", options).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (string path in files)
        {
            string relative = Path.GetRelativePath(directory, path);
            if (relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
                .Any(ModIniConflictDetector.IsDisabledName)) continue;
            yield return path;
        }
    }

    private static string? TryReadText(string path, long maximumBytes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > maximumBytes) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ReadHeader(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[LoaderHeaderChars];
            int count = reader.ReadBlock(buffer, 0, buffer.Length);
            return new string(buffer, 0, count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Version? ReadFileVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
            return info.FileMajorPart == 0 && info.FileMinorPart == 0 && info.FileBuildPart == 0
                ? null
                : new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            return null;
        }
    }

    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    private static string StripComment(string line)
    {
        string trimmed = line.Trim();
        return trimmed.StartsWith(';') ? string.Empty : trimmed;
    }
}
