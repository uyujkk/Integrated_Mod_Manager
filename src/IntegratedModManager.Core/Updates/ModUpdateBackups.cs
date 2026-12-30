using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Updates;

/// <summary>The older versions that <see cref="ModUpdateReplacement"/> keeps beside a repository, and how they are cleaned up.</summary>
public static class ModUpdateBackups
{
    /// <summary>A younger one stays, whatever the limit: many Mods may be replaced at once.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(7);

    /// <summary>Beside the repository, so that moving a Mod there is quick; null for a repository that is a whole drive.</summary>
    public static string? FolderFor(string? repository)
        => !string.IsNullOrWhiteSpace(repository) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository))) is { } parent
            ? Path.Combine(parent, ".imm-mod-update-backups") : null;

    /// <summary>The backups in <paramref name="folder"/>. Whatever else is there is not the app's and is left out.</summary>
    public static IReadOnlyList<InstallBackupFolder> Read(string folder)
    {
        var root = new DirectoryInfo(folder);
        if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0) return [];
        return [.. root.EnumerateDirectories().Where(item => (item.Attributes & FileAttributes.ReparsePoint) == 0
                && Guid.TryParseExact(item.Name, "N", out _) && File.Exists(Path.Combine(item.FullName, "update.json")))
            .Select(item => new InstallBackupFolder(item.FullName, item.CreationTimeUtc, SizeOf(item)))];
    }

    /// <summary>Removes the oldest ones until the rest fit the limit, but none made after <paramref name="keepAfterUtc"/>.</summary>
    /// <returns>The ones removed.</returns>
    public static IReadOnlyList<InstallBackupFolder> Prune(string folder, long limitBytes, DateTime keepAfterUtc, Action<Exception>? failed = null)
    {
        IReadOnlyList<InstallBackupFolder> backups = Read(folder);
        return InstallBackupPruning.PruneKeeping(backups, limitBytes, folder, backups.Where(item => item.CreatedUtc > keepAfterUtc).Select(item => item.Path), path =>
        {
            try
            {
                SafeDirectoryTree.Delete(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                failed?.Invoke(ex);
                return false;
            }
        });
    }

    private static long SizeOf(DirectoryInfo folder)
        => folder.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(file => file.Length);
}
