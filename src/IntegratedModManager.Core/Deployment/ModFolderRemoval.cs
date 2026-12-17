using System.Security.Cryptography;
using System.Text;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Deployment;

/// <summary>What deleting a Mod folder left behind.</summary>
/// <param name="Leftover">The renamed folder whose files could not all be removed; null when everything went.</param>
/// <param name="LeftoverError">Why those files stayed.</param>
public sealed record ModFolderRemovalResult(string? Leftover, Exception? LeftoverError);

/// <summary>
/// A Mod folder as the user saw it when they were asked to confirm its delete (main review P1-04): its full path and a
/// fingerprint of the folder's creation time and of every entry in it (name, size, last write time, link target).
/// Take it with <see cref="ModFolderRemoval.Capture"/> before the confirmation and hand it to
/// <see cref="ModFolderRemoval.Remove"/> after it.
/// </summary>
public sealed record ModFolderIdentity(string Path, string Fingerprint);

/// <summary>
/// The folder found at the confirmed path is not the one the user confirmed: nothing was deleted and no link was removed.
/// <see cref="Location"/> is where that folder is now, normally its own path again.
/// </summary>
public sealed class ModFolderChangedException(string location, string message) : IOException(message)
{
    public string Location { get; } = location;
}

/// <summary>
/// Deletes a Mod folder and its deployment links so that a failure never leaves the Mod half gone (review finding 12).
/// The folder is first renamed aside, which Windows refuses while a file in it is open: then nothing has changed. The
/// renamed folder is then checked against what the user confirmed, and put back untouched when it differs (main review
/// P1-04). Only after that are the links removed, and a failure there puts the folder and the links back. What cannot be
/// deleted after that stays in the renamed folder, which <see cref="IsLeftover"/> keeps out of the library.
/// </summary>
public static class ModFolderRemoval
{
    public const string LeftoverPrefix = ".imm-deleting-";

    /// <summary>True for a folder a delete renamed aside; the library and the loader never treat it as a Mod.</summary>
    public static bool IsLeftover(string path)
        => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)).StartsWith(LeftoverPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The Mod folder as it is now, to be confirmed for deletion. Throws when it cannot be read in full.</summary>
    public static ModFolderIdentity Capture(string modPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modPath);
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modPath));
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The Mod folder does not exist: " + folder);
        return new ModFolderIdentity(folder, Fingerprint(folder));
    }

    /// <summary>
    /// Removes the confirmed folder and those of <paramref name="links"/> that still point at it. Throws when nothing was
    /// removed; the folder and every link are then as they were. Throws <see cref="ModFolderChangedException"/> when the
    /// folder at that path is no longer the confirmed one. Returns normally once the Mod is gone, even when some of its
    /// files stay behind in a renamed folder.
    /// </summary>
    public static ModFolderRemovalResult Remove(ModFolderIdentity confirmed, IReadOnlyList<string> links)
    {
        ArgumentNullException.ThrowIfNull(confirmed);
        ArgumentException.ThrowIfNullOrWhiteSpace(confirmed.Path);
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(confirmed.Path));
        string staged = Path.Combine(Path.GetDirectoryName(folder)!,
            LeftoverPrefix + Path.GetFileName(folder) + "-" + Guid.NewGuid().ToString("N")[..8]);

        // Refused while a file inside is open, before anything else changes.
        Directory.Move(folder, staged);

        // Checked once the folder is aside, where nothing else writes into it: what is deleted is what was confirmed.
        string? found;
        try { found = Fingerprint(staged); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { found = null; }
        if (!string.Equals(found, confirmed.Fingerprint, StringComparison.Ordinal))
        {
            string location = MoveBackUnchanged(folder, staged);
            throw new ModFolderChangedException(location,
                $"The folder at {folder} changed after the delete was confirmed, so nothing was deleted. It is now at {location}.");
        }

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

    // A folder that is not the confirmed one goes back to its path; when that fails it stays where it was set aside.
    private static string MoveBackUnchanged(string folder, string staged)
    {
        try
        {
            Directory.Move(staged, folder);
            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return staged;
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

    // The folder's creation time and every entry below it, links not followed: a folder swapped in at the same path
    // differs in at least one of them. Moving the folder aside changes none of them.
    private static string Fingerprint(string root)
    {
        var entries = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        var options = new EnumerationOptions { RecurseSubdirectories = false, ReturnSpecialDirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0 };
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            foreach (FileSystemInfo entry in new DirectoryInfo(current).EnumerateFileSystemInfos("*", options))
            {
                string relative = Path.GetRelativePath(root, entry.FullName);
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    entries.Add("L|" + relative + "|" + entry.LinkTarget);
                }
                else if (entry is DirectoryInfo)
                {
                    entries.Add("D|" + relative);
                    pending.Push(entry.FullName);
                }
                else
                {
                    var file = (FileInfo)entry;
                    entries.Add("F|" + relative + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks);
                }
            }
        }
        entries.Sort(StringComparer.Ordinal);
        var text = new StringBuilder().Append(Directory.GetCreationTimeUtc(root).Ticks).Append('\n');
        foreach (string entry in entries) text.Append(entry).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
