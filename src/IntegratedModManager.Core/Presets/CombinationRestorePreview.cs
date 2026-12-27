using System.Security;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Presets;

public sealed record CombinationPresetState(string ModRelativePath, IReadOnlyList<ModPersistentValue> Values);

/// <summary>
/// What a combination restore changes: the Mods and their values (<see cref="Full"/>), only the Mods, leaving every
/// value as it is (<see cref="ModsOnly"/>, OV-28), or only the values of the preset's Mods that are deployed now, leaving
/// the Mods as they are (<see cref="ValuesOnly"/>, OV-27).
/// </summary>
public enum CombinationRestoreMode { Full, ModsOnly, ValuesOnly }

/// <param name="OwnsCopy">Whether a copied folder is the manager's copy of a source Mod (CopyDeploymentLedger.Owns).</param>
public sealed record CombinationRestoreRequest(
    string SourceRoot, string TargetRoot, IReadOnlyList<string> ModRelativePaths,
    bool UseLinks, bool IncludeState, IReadOnlyList<CombinationPresetState> States, string UserIniPath,
    Func<string, string, bool>? OwnsCopy = null, CombinationRestoreMode Mode = CombinationRestoreMode.Full);

public enum CombinationPreviewIssueCode
{
    SourceUnavailable, TargetUnavailable, UnsafeRoots, UnsafeModPath, MissingMod,
    DisabledMod, LinkedSource, DuplicateMod, AmbiguousTargetName, SnapshotMismatch,
    ParameterMismatch, LoaderStateInvalid, DeploymentBlocked, ReadFailure,

    /// <summary>A copied folder the manager does not recognise has the name a wanted Mod needs (issue #107).</summary>
    UnownedCopyInTheWay,

    /// <summary>Restoring only the values, none of the preset's deployed Mods has a saved value (OV-27).</summary>
    NoValuesToRestore
}
public sealed record CombinationPreviewIssue(CombinationPreviewIssueCode Code, string Subject, Exception? Error = null);
/// <summary>
/// <see cref="UnownedCopy"/>: a folder named like a repository Mod but not recognised as its copy; kept.
/// <see cref="NotDeployed"/>: restoring only the values, a preset Mod that is not deployed as this repository's Mod now;
/// its values are skipped (OV-27).
/// </summary>
public enum CombinationModAction { Install, Keep, Remove, PreserveExternal, Unavailable, Pending, UnownedCopy, NotDeployed }
public sealed record CombinationModPreview(string ModRelativePath, string Path, CombinationModAction Action);
public sealed record CombinationParameterPreview(string ModRelativePath, ModPersistentValueChange Change);
public sealed record CombinationRestorePreview(
    ModCombinationDeploymentPlan? Deployment, ModPersistentRuntimeRestorePlan? Runtime,
    IReadOnlyList<CombinationModPreview> Mods, IReadOnlyList<CombinationParameterPreview> Parameters,
    IReadOnlyList<CombinationPreviewIssue> Issues)
{
    public bool CanRestore => Deployment is not null && Issues.Count == 0;
}

/// <summary>
/// Read-only preparation. Existing strict planners remain the final authority.
/// Missing/ambiguous items block the whole restore: never guess a replacement,
/// omit saved state, rename a Mod, repair an INI or mutate deployment here.
/// </summary>
public static class CombinationRestorePreviewService
{
    /// <summary>
    /// The Mods of a preset that would be deployed under one folder name: a restore refuses such a preset. A preset is
    /// checked with this before it is saved, so it is never saved in a state it cannot be restored from (external
    /// review P2-12). Each group lists every Mod that uses the name.
    /// </summary>
    public static IReadOnlyList<string[]> DeployedNameClashes(IEnumerable<string> modRelativePaths)
        => modRelativePaths.Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(relative => Path.GetFileName(Path.TrimEndingDirectorySeparator(relative.Replace('/', Path.DirectorySeparatorChar))),
                StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.ToArray())
            .ToList();

    public static CombinationRestorePreview Prepare(CombinationRestoreRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Mode == CombinationRestoreMode.ValuesOnly) return PrepareValuesOnly(request);
        // Restoring only the Mods leaves every value as it is: no state is checked or planned (OV-28).
        bool includeState = request.IncludeState && request.Mode == CombinationRestoreMode.Full;
        List<CombinationPreviewIssue> issues = [];
        List<CombinationModPreview> mods = [];
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stateSources = new List<(string Relative, ModPersistentSourceState Source)>();
        ModCombinationDeploymentPlan? deployment = null;
        ModPersistentRuntimeRestorePlan? runtime = null;
        List<CombinationParameterPreview> parameters = [];

        CombinationRestorePreview Result() => new(deployment, runtime, mods.ToArray(), parameters.ToArray(), issues.ToArray());
        if (request.ModRelativePaths is null || request.States is null)
        {
            issues.Add(new(CombinationPreviewIssueCode.SnapshotMismatch, string.Empty));
            return Result();
        }
        if (!TryRoots(request, issues, out string sourceRoot, out string targetRoot)) return Result();

        foreach (string relative in request.ModRelativePaths)
        {
            string? normalized = NormalizeModPath(relative);
            if (normalized is null)
            {
                issues.Add(new(CombinationPreviewIssueCode.UnsafeModPath, relative ?? string.Empty));
                mods.Add(new(relative ?? string.Empty, string.Empty, CombinationModAction.Unavailable));
                continue;
            }
            string path = Path.Combine(sourceRoot, normalized);
            if (!sources.TryAdd(normalized, path))
            {
                issues.Add(new(CombinationPreviewIssueCode.DuplicateMod, normalized));
                continue;
            }
            var code = InspectMod(sourceRoot, path, normalized);
            if (code.HasValue) issues.Add(new(code.Value, normalized));
            mods.Add(new(normalized, path, code.HasValue ? CombinationModAction.Unavailable : CombinationModAction.Pending));
        }
        foreach (string[] group in DeployedNameClashes(sources.Keys))
            issues.Add(new(CombinationPreviewIssueCode.AmbiguousTargetName, string.Join(" · ", group)));

        if (includeState)
        {
            var statePaths = request.States.Select(state => state is null ? null : NormalizeModPath(state.ModRelativePath)).ToArray();
            if (statePaths.Any(path => path is null) || statePaths.Length != sources.Count
                || statePaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != statePaths.Length
                || !sources.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(statePaths.Select(path => path!)))
                issues.Add(new(CombinationPreviewIssueCode.SnapshotMismatch, string.Empty));
            else
            {
                for (int i = 0; i < request.States.Count; i++)
                {
                    string relative = statePaths[i]!;
                    if (mods.Any(mod => mod.ModRelativePath.Equals(relative, StringComparison.OrdinalIgnoreCase) && mod.Action == CombinationModAction.Unavailable)) continue;
                    var source = new ModPersistentSourceState(sources[relative], Path.GetFileName(relative), request.States[i].Values);
                    try
                    {
                        ModPersistentPresetEngine.ValidateSourceState(source);
                        stateSources.Add((relative, source));
                    }
                    catch (Exception ex) when (IsPreflightError(ex))
                    {
                        issues.Add(new(CombinationPreviewIssueCode.ParameterMismatch, relative, ex));
                    }
                }
            }
        }

        // Only strict valid preflight may produce an executable plan.
        if (issues.Count > 0) return Result();
        try
        {
            deployment = ModCombinationDeploymentPolicy.Plan(sourceRoot, targetRoot, sources.Keys.ToArray(), request.UseLinks, request.OwnsCopy);
            var install = deployment.InstallSources.ToHashSet(StringComparer.OrdinalIgnoreCase);
            mods = deployment.DesiredSources.Select(path => new CombinationModPreview(
                Path.GetRelativePath(sourceRoot, path), path,
                install.Contains(path) ? CombinationModAction.Install : CombinationModAction.Keep)).ToList();
            mods.AddRange(deployment.RemoveTargets.Select(path => new CombinationModPreview(
                Path.GetFileName(path), path, CombinationModAction.Remove)));
            var enabledTargets = ModCombinationDeploymentPolicy.Capture(sourceRoot, targetRoot, request.OwnsCopy)
                .Select(relative => Path.GetFileName(relative)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unowned = deployment.Unowned.ToHashSet(StringComparer.OrdinalIgnoreCase);
            mods.AddRange(deployment.Unowned.Select(path => new CombinationModPreview(Path.GetFileName(path), path, CombinationModAction.UnownedCopy)));
            foreach (string source in deployment.DesiredSources)
            {
                string target = ModDeploymentLayout.DeployedPath(targetRoot, source);
                if (unowned.Contains(target)) issues.Add(new(CombinationPreviewIssueCode.UnownedCopyInTheWay, target));
            }
            mods.AddRange(Directory.GetDirectories(targetRoot)
                .Where(path => !enabledTargets.Contains(Path.GetFileName(path)) && !unowned.Contains(path))
                .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase)
                .Select(path => new CombinationModPreview(Path.GetFileName(path), path, CombinationModAction.PreserveExternal)));
            // Copies may have different declarations from their repository source.
            // Check already deployed copies before any deployment transaction.
            if (!request.UseLinks)
                foreach (var item in stateSources.Where(item => !install.Contains(item.Source.ModDirectory)))
                {
                    try
                    {
                        ModPersistentPresetEngine.ValidateSourceState(item.Source with
                        { ModDirectory = Path.Combine(targetRoot, item.Source.DeployedRelativePath) });
                    }
                    catch (Exception ex) when (IsPreflightError(ex))
                    { issues.Add(new(CombinationPreviewIssueCode.ParameterMismatch, item.Relative, ex)); }
                }
        }
        catch (Exception ex) when (IsPreflightError(ex))
        {
            deployment = null;
            issues.Add(new(CombinationPreviewIssueCode.DeploymentBlocked, string.Empty, ex));
        }
        if (includeState && stateSources.Any(item => item.Source.Values.Count > 0))
        {
            try
            {
                runtime = ModPersistentPresetEngine.PlanCombinationRuntimeRestore(stateSources.Select(item => item.Source).ToArray(), request.UserIniPath);
                var owners = stateSources.SelectMany(item => item.Source.Values.Select(value =>
                    (Key: NormalizeKey(value.RuntimeKey), item.Relative)))
                    .ToDictionary(item => item.Key, item => item.Relative, StringComparer.OrdinalIgnoreCase);
                parameters.AddRange(runtime.Changes.Select(change => new CombinationParameterPreview(owners[NormalizeKey(change.Saved.RuntimeKey)], change)));
            }
            catch (Exception ex) when (IsPreflightError(ex))
            {
                runtime = null;
                issues.Add(new(CombinationPreviewIssueCode.LoaderStateInvalid, string.Empty, ex));
            }
        }
        return Result();
    }

    /// <summary>
    /// Restoring only the values (OV-27): the saved values of the preset's Mods that are deployed now as this
    /// repository's Mods (a link to the source, or the manager's copy), and nothing else. A preset Mod that is not
    /// deployed, or is deployed as something else, is listed as skipped; nothing is installed, removed or relinked. The
    /// plan's deployment is the folder as it is, so the restore's own checks find any change made after the preview.
    /// </summary>
    private static CombinationRestorePreview PrepareValuesOnly(CombinationRestoreRequest request)
    {
        List<CombinationPreviewIssue> issues = [];
        List<CombinationModPreview> mods = [];
        ModCombinationDeploymentPlan? deployment = null;
        ModPersistentRuntimeRestorePlan? runtime = null;
        List<CombinationParameterPreview> parameters = [];
        CombinationRestorePreview Result() => new(deployment, runtime, mods.ToArray(), parameters.ToArray(), issues.ToArray());
        if (request.ModRelativePaths is null || request.States is null)
        {
            issues.Add(new(CombinationPreviewIssueCode.SnapshotMismatch, string.Empty));
            return Result();
        }
        if (!TryRoots(request, issues, out string sourceRoot, out string targetRoot)) return Result();
        string?[] modPaths = request.ModRelativePaths.Select(NormalizeModPath).ToArray();
        string?[] statePaths = request.States.Select(state => state is null ? null : NormalizeModPath(state.ModRelativePath)).ToArray();
        if (modPaths.Any(path => path is null) || statePaths.Any(path => path is null))
        {
            issues.Add(new(CombinationPreviewIssueCode.UnsafeModPath, string.Empty));
            return Result();
        }
        if (!request.IncludeState || statePaths.Length != modPaths.Length
            || statePaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != statePaths.Length
            || !modPaths.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(statePaths!))
        {
            issues.Add(new(CombinationPreviewIssueCode.SnapshotMismatch, string.Empty));
            return Result();
        }
        IReadOnlyList<string> enabled;
        try { enabled = ModCombinationDeploymentPolicy.Capture(sourceRoot, targetRoot, request.OwnsCopy); }
        catch (Exception ex) when (IsPreflightError(ex))
        {
            issues.Add(new(CombinationPreviewIssueCode.DeploymentBlocked, string.Empty, ex));
            return Result();
        }
        var deployedNow = enabled.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stateSources = new List<(string Relative, ModPersistentSourceState Source)>();
        for (int i = 0; i < request.States.Count; i++)
        {
            string relative = statePaths[i]!;
            string path = Path.Combine(sourceRoot, relative);
            if (!deployedNow.Contains(relative))
            {
                mods.Add(new(relative, path, CombinationModAction.NotDeployed));
                continue;
            }
            if (InspectMod(sourceRoot, path, relative) is { } code)
            {
                issues.Add(new(code, relative));
                mods.Add(new(relative, path, CombinationModAction.Unavailable));
                continue;
            }
            mods.Add(new(relative, path, CombinationModAction.Keep));
            // A copy's own declarations count: the values go to the folder the loader reads.
            var source = new ModPersistentSourceState(path, Path.GetFileName(relative), request.States[i].Values);
            if (!request.UseLinks) source = source with { ModDirectory = Path.Combine(targetRoot, source.DeployedRelativePath) };
            try
            {
                ModPersistentPresetEngine.ValidateSourceState(source);
                stateSources.Add((relative, source));
            }
            catch (Exception ex) when (IsPreflightError(ex))
            {
                issues.Add(new(CombinationPreviewIssueCode.ParameterMismatch, relative, ex));
            }
        }
        if (issues.Count > 0) return Result();
        deployment = new(enabled.Select(relative => Path.Combine(sourceRoot, relative)).ToArray(), [], []);
        if (!stateSources.Any(item => item.Source.Values.Count > 0))
        {
            issues.Add(new(CombinationPreviewIssueCode.NoValuesToRestore, string.Empty));
            return Result();
        }
        try
        {
            runtime = ModPersistentPresetEngine.PlanCombinationRuntimeRestore(stateSources.Select(item => item.Source).ToArray(), request.UserIniPath);
            var owners = stateSources.SelectMany(item => item.Source.Values.Select(value =>
                (Key: NormalizeKey(value.RuntimeKey), item.Relative)))
                .ToDictionary(item => item.Key, item => item.Relative, StringComparer.OrdinalIgnoreCase);
            parameters.AddRange(runtime.Changes.Select(change => new CombinationParameterPreview(owners[NormalizeKey(change.Saved.RuntimeKey)], change)));
        }
        catch (Exception ex) when (IsPreflightError(ex))
        {
            runtime = null;
            issues.Add(new(CombinationPreviewIssueCode.LoaderStateInvalid, string.Empty, ex));
        }
        return Result();
    }

    private static bool TryRoots(CombinationRestoreRequest request, List<CombinationPreviewIssue> issues, out string sourceRoot, out string targetRoot)
    {
        sourceRoot = targetRoot = string.Empty;
        try
        {
            sourceRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.SourceRoot));
            targetRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.TargetRoot));
            if (sourceRoot.Equals(targetRoot, StringComparison.OrdinalIgnoreCase)
                || IsInside(sourceRoot, targetRoot) || IsInside(targetRoot, sourceRoot))
                issues.Add(new(CombinationPreviewIssueCode.UnsafeRoots, string.Empty));
            CheckRoot(sourceRoot, CombinationPreviewIssueCode.SourceUnavailable);
            CheckRoot(targetRoot, CombinationPreviewIssueCode.TargetUnavailable);
        }
        catch (Exception ex) when (IsPreflightError(ex))
        {
            issues.Add(new(CombinationPreviewIssueCode.UnsafeRoots, string.Empty, ex));
            return false;
        }
        return issues.Count == 0;

        void CheckRoot(string root, CombinationPreviewIssueCode code)
        {
            if (!Directory.Exists(root)) issues.Add(new(code, root));
            else if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                issues.Add(new(CombinationPreviewIssueCode.UnsafeRoots, root));
        }
    }

    // Called after all confirmation dialogs and immediately before backups.
    // Declaration validation happens again in Prepare; apply still checks file
    // bytes and validates declarations. This is not an OS/game process lock.
    public static bool IsStillApproved(CombinationRestorePreview approved, CombinationRestorePreview fresh)
    {
        if (!approved.CanRestore || !fresh.CanRestore) return false;
        var left = approved.Deployment!;
        var right = fresh.Deployment!;
        if (!left.DesiredSources.SequenceEqual(right.DesiredSources, StringComparer.OrdinalIgnoreCase)
            || !left.InstallSources.SequenceEqual(right.InstallSources, StringComparer.OrdinalIgnoreCase)
            || !left.RemoveTargets.SequenceEqual(right.RemoveTargets, StringComparer.OrdinalIgnoreCase)) return false;
        if (!approved.Mods.SequenceEqual(fresh.Mods)) return false;
        if (approved.Runtime is null || fresh.Runtime is null) return approved.Runtime is null && fresh.Runtime is null;
        return approved.Runtime.Edit.Path.Equals(fresh.Runtime.Edit.Path, StringComparison.OrdinalIgnoreCase)
            && approved.Runtime.Edit.OriginalBytes.SequenceEqual(fresh.Runtime.Edit.OriginalBytes)
            && approved.Runtime.Edit.UpdatedBytes.SequenceEqual(fresh.Runtime.Edit.UpdatedBytes)
            && approved.Runtime.Files.Count == fresh.Runtime.Files.Count
            && approved.Runtime.Files.Zip(fresh.Runtime.Files).All(pair => pair.First.Path.Equals(pair.Second.Path, StringComparison.OrdinalIgnoreCase)
                && pair.First.OriginalBytes.SequenceEqual(pair.Second.OriginalBytes) && pair.First.UpdatedBytes.SequenceEqual(pair.Second.UpdatedBytes));
    }

    private static CombinationPreviewIssueCode? InspectMod(string sourceRoot, string path, string relative)
    {
        if (relative.Split('\\').Any(part => part.StartsWith("DISABLED", StringComparison.OrdinalIgnoreCase)))
            return CombinationPreviewIssueCode.DisabledMod;
        try
        {
            string category = Path.GetDirectoryName(path)!;
            if ((Directory.Exists(category) && (File.GetAttributes(category) & FileAttributes.ReparsePoint) != 0)
                || (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                return CombinationPreviewIssueCode.LinkedSource;
            if (!IsInside(sourceRoot, path) || !Directory.Exists(path)) return CombinationPreviewIssueCode.MissingMod;
            return null;
        }
        catch (Exception ex) when (IsPreflightError(ex)) { return CombinationPreviewIssueCode.ReadFailure; }
    }

    private static string? NormalizeModPath(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
        string[] parts = relative.Replace('/', '\\').Split('\\');
        return parts.Length == 2 && parts.All(part => !string.IsNullOrWhiteSpace(part)
            && part is not "." and not ".." && !part.EndsWith('.') && !part.EndsWith(' ')
            && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) ? string.Join('\\', parts) : null;
    }
    private static bool IsInside(string root, string path) => PathSafety.IsStrictlyInside(path, root);
    private static string NormalizeKey(string key) => key.Trim().Replace('/', '\\').ToLowerInvariant();
    private static bool IsPreflightError(Exception ex)
        => ex is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or ArgumentException;
}
