using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using IntegratedModManager.Core.Infrastructure;
using Microsoft.Win32.SafeHandles;

namespace IntegratedModManager.Core.Deployment;

/// <summary>What deleting a Mod folder left behind.</summary>
/// <param name="Leftover">The renamed folder whose files could not all be removed; null when everything went.</param>
/// <param name="LeftoverError">Why those files stayed.</param>
public sealed record ModFolderRemovalResult(string? Leftover, Exception? LeftoverError);

/// <summary>
/// A Mod folder as the user saw it when they were asked to confirm its delete (main review P1-04): its full path, the
/// folder's Windows file ID (volume serial number and file index, kept by a rename on the same volume, new for any other
/// folder put at that path) and a fingerprint of every entry in it (name, size, last write time, link target and the
/// SHA-256 of each file's content). Take it with <see cref="ModFolderRemoval.Capture"/> before the confirmation and
/// hand it to <see cref="ModFolderRemoval.Remove"/> after it.
/// </summary>
/// <param name="RepositoryRoot">The repository the folder was confirmed in; the delete acts only inside it.</param>
public sealed record ModFolderIdentity(string Path, string FolderId, string Fingerprint, string RepositoryRoot);

/// <summary>
/// The Mod folder is not, or cannot be shown to be, inside its repository once links on the way are followed: a
/// character folder that is a junction to somewhere else, for one (pre-release review). Nothing was deleted.
/// </summary>
public sealed class ModFolderOutsideRepositoryException(string message) : IOException(message);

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

    /// <summary>What every folder the manager works in starts with: imports, updates, bundles and deletes.</summary>
    public const string WorkFolderPrefix = ".imm-";

    /// <summary>
    /// True for a folder the manager works in inside the repository: an import or update staged there, a bundle being
    /// unpacked, or what a delete left. Its content is not a Mod while it is there, and one left by a stopped import or
    /// update must not be listed or deployed as one (external review P2-24). It is kept, not removed: what it holds may
    /// be all that is left of the user's files.
    /// </summary>
    public static bool IsManagerWorkFolder(string path)
        => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)).StartsWith(WorkFolderPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Mod folder as it is now, to be confirmed for deletion. Throws when it cannot be read in full, and
    /// <see cref="ModFolderOutsideRepositoryException"/> when it is not inside <paramref name="repositoryRoot"/>.
    /// </summary>
    public static ModFolderIdentity Capture(string modPath, string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modPath));
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryRoot));
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The Mod folder does not exist: " + folder);
        EnsureInsideRepository(folder, root);
        return new ModFolderIdentity(folder, FolderId(folder), Fingerprint(folder), root);
    }

    /// <summary>
    /// Throws <see cref="ModFolderOutsideRepositoryException"/> unless <paramref name="folder"/> is inside
    /// <paramref name="repositoryRoot"/> where it really is: every folder on the way that is a junction or symbolic link
    /// is followed, for the folder and for the root alike, and one that cannot be followed means it cannot be shown,
    /// so the delete is refused (pre-release review). The Mod folder itself is not followed: when it is a link, only
    /// the link is removed.
    /// </summary>
    public static void EnsureInsideRepository(string folder, string repositoryRoot)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string parent = Path.GetDirectoryName(full)
            ?? throw new ModFolderOutsideRepositoryException("A Mod folder cannot be a drive root: " + full);
        string real = Path.Combine(StrictlyResolved(parent), Path.GetFileName(full));
        string root = StrictlyResolved(repositoryRoot);
        if (!PathSafety.IsSameOrInside(real, root) || string.Equals(Path.TrimEndingDirectorySeparator(real), root, StringComparison.OrdinalIgnoreCase))
            throw new ModFolderOutsideRepositoryException(
                $"The Mod folder {full} is not inside its repository {repositoryRoot} (it is really at {real}), so nothing was deleted.");
    }

    // The path with every junction or symbolic link on the way replaced by its final target; one that cannot be read
    // or followed throws, unlike DeploymentPathSeparation.ResolveLinks, which compares it as written.
    private static string StrictlyResolved(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string driveRoot = Path.GetPathRoot(full) ?? string.Empty;
        string current = driveRoot;
        foreach (string part in full[driveRoot.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            try
            {
                var info = new DirectoryInfo(current);
                if (!info.Exists || info.LinkTarget is null) continue;
                current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                    info.ResolveLinkTarget(returnFinalTarget: true)?.FullName
                    ?? throw new ModFolderOutsideRepositoryException("A link on the way to the Mod folder leads nowhere: " + current)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not ModFolderOutsideRepositoryException)
            {
                throw new ModFolderOutsideRepositoryException(
                    $"Where {current} really is cannot be read ({ex.Message}), so it cannot be shown to be inside the repository; nothing was deleted.");
            }
        }
        return Path.TrimEndingDirectorySeparator(current);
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
        // Checked again right before anything moves: a folder on the way may have become a link since the confirmation.
        EnsureInsideRepository(folder, confirmed.RepositoryRoot);
        string staged = Path.Combine(Path.GetDirectoryName(folder)!,
            LeftoverPrefix + Path.GetFileName(folder) + "-" + Guid.NewGuid().ToString("N")[..8]);

        // Refused while a file inside is open, before anything else changes.
        Directory.Move(folder, staged);

        // Checked once the folder is aside, where nothing else writes into it: what is deleted is what was confirmed.
        bool same;
        try
        {
            same = string.Equals(FolderId(staged), confirmed.FolderId, StringComparison.Ordinal)
                && string.Equals(Fingerprint(staged), confirmed.Fingerprint, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { same = false; }
        if (!same)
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

    // Every entry below the folder, links not followed, with each file's content: a file changed in place differs here
    // even when its size and write time were kept. Moving the folder aside changes none of it.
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
                    entries.Add("F|" + relative + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|" + ContentHash(file.FullName));
                }
            }
        }
        entries.Sort(StringComparer.Ordinal);
        var text = new StringBuilder();
        foreach (string entry in entries) text.Append(entry).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static string ContentHash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    // The folder itself, not what is at its path: the same folder keeps this ID when renamed on its volume.
    private static string FolderId(string folder)
    {
        if (!OperatingSystem.IsWindows()) return string.Empty;
        using SafeFileHandle handle = CreateFileW(folder, FileReadAttributes, FileShareAll, IntPtr.Zero, OpenExisting,
            FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw new IOException("Could not open the folder " + folder + ": " + Marshal.GetLastPInvokeErrorMessage());
        if (!GetFileInformationByHandle(handle, out ByHandleFileInformation information))
            throw new IOException("Could not read the folder ID of " + folder + ": " + Marshal.GetLastPInvokeErrorMessage());
        return $"{information.VolumeSerialNumber:X8}-{information.FileIndexHigh:X8}{information.FileIndexLow:X8}";
    }

    private const uint FileReadAttributes = 0x80;
    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;

    // BY_HANDLE_FILE_INFORMATION: its FILETIME fields are two DWORDs, so 4-byte packing keeps the layout.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);
}
