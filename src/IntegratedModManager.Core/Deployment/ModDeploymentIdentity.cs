namespace IntegratedModManager.Core.Deployment;

/// <summary>What the folder in the loader folder named like a repository Mod is, seen from that Mod.</summary>
public enum ModDeploymentKind
{
    NotDeployed,

    /// <summary>A link to this Mod.</summary>
    Linked,

    /// <summary>A copy the manager made, or took over, of this Mod.</summary>
    OwnedCopy,

    /// <summary>A link to another folder.</summary>
    ForeignLink,

    /// <summary>A folder that is not this Mod's copy: another Mod's, or one the manager did not make.</summary>
    ExternalCopy,

    /// <summary>A file in the folder's place.</summary>
    File
}

/// <summary>
/// One check of whether a Mod is deployed, for every place that writes a Mod's slot values (core review of c11cd84,
/// finding 03). Only checking that a same-named folder exists let an external copy be written as this Mod: a link must
/// point at this Mod, and a copy must be owned by it.
/// </summary>
public static class ModDeploymentIdentity
{
    public static ModDeploymentKind Of(string sourcePath, string deployedPath, Func<string, string, bool> ownsCopy)
    {
        ArgumentNullException.ThrowIfNull(ownsCopy);
        if (DirectoryLinkDeployment.IsDirectoryLink(deployedPath))
            return DirectoryLinkDeployment.PointsTo(deployedPath, sourcePath) ? ModDeploymentKind.Linked : ModDeploymentKind.ForeignLink;
        if (System.IO.File.Exists(deployedPath)) return ModDeploymentKind.File;
        if (!Directory.Exists(deployedPath)) return ModDeploymentKind.NotDeployed;
        return ownsCopy(sourcePath, deployedPath) ? ModDeploymentKind.OwnedCopy : ModDeploymentKind.ExternalCopy;
    }

    /// <summary>The folder is this Mod: a link to it or its own copy.</summary>
    public static bool IsThisMod(ModDeploymentKind kind) => kind is ModDeploymentKind.Linked or ModDeploymentKind.OwnedCopy;
}
