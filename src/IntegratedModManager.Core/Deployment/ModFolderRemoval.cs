using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Deployment;

/// <summary>What deleting a Mod folder left behind.</summary>
/// <param name="Leftover">The renamed folder whose files could not all be removed; null when everything went.</param>
/// <param name="LeftoverError">Why those files stayed.</param>
public sealed record ModFolderRemovalResult(string? Leftover, Exception? LeftoverError);

/// <summary>
/// Deletes a Mod folder and its deployment links so that a failure never leaves the Mod half gone (review finding 12).
/// The folder is first renamed aside, which Windows refuses while a file in it is open: then nothing has changed. Only
/// after that are the links removed, and a failure there puts the folder and the links back. What cannot be deleted
/// after that stays in the renamed folder, which <see cref="IsLeftover"/> keeps out of the library.
/// </summary>
public static class ModFolderRemoval
{
    public const string LeftoverPrefix = ".imm-deleting-";

    /// <summary>True for a folder a delete renamed aside; the library and the loader never treat it as a Mod.</summary>
    public static bool IsLeftover(string path)
        => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)).StartsWith(LeftoverPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Removes the folder and those of <paramref name="links"/> that still point at it. Throws when nothing was removed;
    /// the folder and every link are then as they were. Returns normally once the Mod is gone, even when some of its
    /// files stay behind in a renamed folder.
    /// </summary>
    public static ModFolderRemovalResult Remove(string modPath, IReadOnlyList<string> links)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modPath);
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modPath));
        string staged = Path.Combine(Path.GetDirectoryName(folder)!,
            LeftoverPrefix + Path.GetFileName(folder) + "-" + Guid.NewGuid().ToString("N")[..8]);

        // Refused while a file inside is open, before anything else changes.
        Directory.Move(folder, staged);

        var removed = new List<string>();
        try
        {
            foreach (string link in links)
            {
                if (!DirectoryLinkDeployment.PointsTo(link, folder)) continue;
                DirectoryLinkDeployment.RemoveLink(link);
                removed.Add(link);
            }
        }
        catch (Exception ex)
        {
            PutBack(folder, staged, removed, ex);
            throw;
        }

        try
        {
            SafeDirectoryTree.Delete(staged);
            return new ModFolderRemovalResult(null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ModFolderRemovalResult(Directory.Exists(staged) ? staged : null, ex);
        }
    }

    private static void PutBack(string folder, string staged, List<string> removed, Exception cause)
    {
        try
        {
            Directory.Move(staged, folder);
            foreach (string link in removed) DirectoryLinkDeployment.CreateJunction(link, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            throw new IOException(
                $"The delete stopped ({cause.Message}) and could not be undone ({ex.Message}). The Mod's files are in {(Directory.Exists(staged) ? staged : folder)}; "
                + "these links were removed: " + (removed.Count == 0 ? "none" : string.Join(", ", removed)), cause);
        }
    }
}
