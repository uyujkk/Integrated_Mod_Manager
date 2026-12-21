namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// What replacing a character's enabled Mod with another of its Mods takes away (OV-16): the character's other Mods
/// deployed by the manager (links into their repository folders, or copies the manager owns) are replaced; a folder of
/// one of their names that the manager did not put there, or a link to somewhere else, is left and named, and nothing
/// else in the loader folder is touched (another character's Mods, weapons and effects in their own folders).
/// </summary>
/// <param name="Replace">The deployed folders to remove in the same change, sorted.</param>
/// <param name="Unclear">Folders with a sibling Mod's name the manager cannot say are its own, sorted: kept as they are.</param>
public sealed record SameCharacterReplacement(IReadOnlyList<string> Replace, IReadOnlyList<string> Unclear)
{
    /// <summary>
    /// The replacement for deploying <paramref name="sourceModPath"/>. <paramref name="ownsCopy"/> says whether a real
    /// folder is the manager's copy of a sibling Mod (source, deployed folder); it is asked only for real folders.
    /// </summary>
    public static SameCharacterReplacement Find(string sourceModPath, string repositoryRoot, string loaderRoot, Func<string, string, bool> ownsCopy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceModPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(loaderRoot);
        ArgumentNullException.ThrowIfNull(ownsCopy);

        string source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceModPath));
        string characterDirectory = Path.GetDirectoryName(source)
            ?? throw new InvalidOperationException("The Mod source does not have a character folder.");
        return Collect(characterDirectory, repositoryRoot, loaderRoot, ownsCopy, source);
    }

    /// <summary>
    /// Every Mod of the character the manager deployed, for restoring its original look (OV-18): the same rules as
    /// <see cref="Find"/>, with no Mod left out.
    /// </summary>
    public static SameCharacterReplacement FindAll(string characterDirectory, string repositoryRoot, string loaderRoot, Func<string, string, bool> ownsCopy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(characterDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(loaderRoot);
        ArgumentNullException.ThrowIfNull(ownsCopy);
        return Collect(Path.TrimEndingDirectorySeparator(Path.GetFullPath(characterDirectory)), repositoryRoot, loaderRoot, ownsCopy, excluded: null);
    }

    private static SameCharacterReplacement Collect(string characterDirectory, string repositoryRoot, string loaderRoot,
        Func<string, string, bool> ownsCopy, string? excluded)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryRoot));
        // Only a first-level character folder is a group: a Mod directly in the repository has none, and the whole
        // repository is never one (a replace never empties the loader folder).
        if (!string.Equals(Path.GetDirectoryName(characterDirectory), root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The Mod source must be inside a first-level character folder.");

        var replace = new List<string>();
        var unclear = new List<string>();
        foreach (string sibling in Directory.EnumerateDirectories(characterDirectory))
        {
            string siblingSource = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sibling));
            if (string.Equals(siblingSource, excluded, StringComparison.OrdinalIgnoreCase)) continue;
            string deployed = Path.GetFullPath(ModDeploymentLayout.DeployedPath(loaderRoot, siblingSource));
            if (DirectoryLinkDeployment.IsDirectoryLink(deployed))
            {
                (DirectoryLinkDeployment.PointsTo(deployed, siblingSource) ? replace : unclear).Add(deployed);
            }
            else if (Directory.Exists(deployed))
            {
                (ownsCopy(siblingSource, deployed) ? replace : unclear).Add(deployed);
            }
        }
        replace.Sort(StringComparer.OrdinalIgnoreCase);
        unclear.Sort(StringComparer.OrdinalIgnoreCase);
        return new(replace, unclear);
    }
}
