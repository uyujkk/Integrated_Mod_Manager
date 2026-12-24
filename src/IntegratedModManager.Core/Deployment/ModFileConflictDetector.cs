using System.Text.RegularExpressions;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// Finds installed Mods in the loader folder that ship a file at the same relative path as
/// the Mod being installed. Previews, readmes and licenses at the Mod root are ignored;
/// anything in a subfolder always counts. Disabled folders and broken links are skipped
/// (cleanup is offered separately). When both Mods are complete 3DMigoto INI Mods whose
/// overridden hashes do not overlap, matching relative filenames (such as <c>merged.ini</c>
/// or <c>help.ini</c> in separate Mod folders) are not reported as conflicts. At most 100
/// conflicts are reported.
/// </summary>
public static partial class ModFileConflictDetector
{
    private const int MaxConflicts = 100;

    /// <returns>Entries formatted as "InstalledModFolder  →  relative\path".</returns>
    public static List<string> Detect(string sourcePath, string targetRoot, IEnumerable<string> targetPathsToIgnore)
    {
        ArgumentNullException.ThrowIfNull(targetPathsToIgnore);
        HashSet<string> ignoredTargets = targetPathsToIgnore
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> sourceFiles = SafeDirectoryTree.Inspect(sourcePath).Files
            .Select(path => Path.GetRelativePath(sourcePath, path))
            .Where(IsConflictRelevantRelativePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<string>();
        bool sourceOverridesScanned = false;
        bool sourceHasCompleteOverrides = false;
        IReadOnlyList<ModIniHashOverride> sourceOverrides = [];
        foreach (string installedModPath in Directory.GetDirectories(targetRoot))
        {
            string installedModName = Path.GetFileName(installedModPath);
            if (ModIniConflictDetector.IsDisabledName(installedModName)
                || ignoredTargets.Contains(Path.GetFullPath(installedModPath)))
            {
                continue;
            }

            string inspectionRoot = installedModPath;
            if (DirectoryLinkDeployment.IsBrokenLink(installedModPath))
            {
                // Its source was deleted or renamed: nothing to compare, and it must not
                // stop every other installation. Cleanup is offered before deployment.
                continue;
            }

            if (DirectoryLinkDeployment.IsDirectoryLink(installedModPath))
            {
                inspectionRoot = DirectoryLinkDeployment.TryGetTarget(installedModPath)
                    ?? throw ErrorTags.Tag(
                        new IOException("Unable to resolve an installed directory junction."),
                        InstallTransactionErrorKind.UnresolvedInstalledLink,
                        installedModPath);
            }

            var matchedPaths = new List<string>();
            foreach (string file in SafeDirectoryTree.Inspect(inspectionRoot).Files)
            {
                string relativePath = Path.GetRelativePath(inspectionRoot, file);
                if (IsConflictRelevantRelativePath(relativePath) && sourceFiles.Contains(relativePath))
                {
                    matchedPaths.Add(relativePath);
                }
            }

            if (matchedPaths.Count == 0)
            {
                continue;
            }

            if (!sourceOverridesScanned)
            {
                sourceOverridesScanned = true;
                sourceHasCompleteOverrides = ModIniConflictDetector.TryScanCompleteHashOverrides(sourcePath, out sourceOverrides);
            }

            if (sourceHasCompleteOverrides
                && ModIniConflictDetector.TryScanCompleteHashOverrides(inspectionRoot, out IReadOnlyList<ModIniHashOverride> installedOverrides)
                && !ModIniConflictDetector.HasOverlappingHashOverride(sourceOverrides, installedOverrides))
            {
                // Both Mods live in separate loader folders and override disjoint 3DMigoto hashes,
                // so common filenames such as merged.ini or help.ini cannot override the same resource.
                continue;
            }

            foreach (string relativePath in matchedPaths)
            {
                conflicts.Add($"{installedModName}  →  {relativePath}");
                if (conflicts.Count >= MaxConflicts)
                {
                    return conflicts;
                }
            }
        }

        return conflicts;
    }

    /// <summary>
    /// The same check between the Mods one change installs together, which <see cref="Detect"/> cannot see: neither is in
    /// the loader folder yet (external review P2-13). Entries read "FirstMod ↔ SecondMod  →  relative\path"; each pair
    /// is reported once, and at most 100 entries.
    /// </summary>
    public static List<string> DetectAmong(IReadOnlyList<string> sourcePaths)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        string[] sources = sourcePaths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        HashSet<string>[] files = sources.Select(source => SafeDirectoryTree.Inspect(source).Files
            .Select(path => Path.GetRelativePath(source, path))
            .Where(IsConflictRelevantRelativePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)).ToArray();
        var overrides = new (bool Complete, IReadOnlyList<ModIniHashOverride> Overrides)?[sources.Length];
        (bool Complete, IReadOnlyList<ModIniHashOverride> Overrides) Overrides(int index)
            => overrides[index] ??= (ModIniConflictDetector.TryScanCompleteHashOverrides(sources[index], out IReadOnlyList<ModIniHashOverride> found), found);

        var conflicts = new List<string>();
        for (int first = 0; first < sources.Length; first++)
        {
            for (int second = first + 1; second < sources.Length; second++)
            {
                string[] shared = files[first].Where(files[second].Contains).Order(StringComparer.OrdinalIgnoreCase).ToArray();
                if (shared.Length == 0) continue;
                var a = Overrides(first);
                var b = Overrides(second);
                // As against an installed Mod: two complete INI Mods with disjoint hashes do not override each other.
                if (a.Complete && b.Complete && !ModIniConflictDetector.HasOverlappingHashOverride(a.Overrides, b.Overrides)) continue;
                foreach (string relativePath in shared)
                {
                    conflicts.Add($"{Path.GetFileName(sources[first])} ↔ {Path.GetFileName(sources[second])}  →  {relativePath}");
                    if (conflicts.Count >= MaxConflicts) return conflicts;
                }
            }
        }
        return conflicts;
    }

    public static bool IsConflictRelevantRelativePath(string relativePath)
    {
        // What the loader compiled from a shader (cache_shaders) follows from the shader beside it, which is compared itself.
        if (CompiledShader().IsMatch(relativePath)) return false;
        if (relativePath.Contains(Path.DirectorySeparatorChar) || relativePath.Contains(Path.AltDirectorySeparatorChar))
        {
            return true;
        }

        string fileName = Path.GetFileName(relativePath);
        string baseName = Path.GetFileNameWithoutExtension(fileName);
        if (baseName.Equals("preview", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("cover", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("thumbnail", StringComparison.OrdinalIgnoreCase)
            || baseName.Equals("image", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !fileName.StartsWith("readme", StringComparison.OrdinalIgnoreCase)
            && !fileName.StartsWith("read me", StringComparison.OrdinalIgnoreCase)
            && !fileName.StartsWith("license", StringComparison.OrdinalIgnoreCase)
            && !fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
    }

    // "Skin.cs_5_0.8000.bin" beside Skin.hlsl: the shader model and the compiler flags.
    [GeneratedRegex(@"\.[vhdgpc]s_\d_\d\.[0-9a-f]+\.bin$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CompiledShader();
}
