using System.Globalization;

namespace IntegratedModManager.Core.Presets;

public sealed record UserIniSnapshot(string Path, string Name, DateTimeOffset SavedAt, long Bytes);

/// <summary>A restored snapshot: where the file from before was kept, and the bytes written.</summary>
public sealed record UserIniSnapshotRestore(string BackupPath, byte[] Written);

/// <summary>
/// d3dx_user.ini was written again right after a snapshot replaced it. It was left as it is; the file from before the
/// restore is at <see cref="BackupPath"/>.
/// </summary>
public sealed class UserIniChangedAfterRestoreException(string backupPath)
    : IOException("d3dx_user.ini changed right after the snapshot was restored; it was left as it is. The file from before is at " + backupPath + ".")
{
    public string BackupPath { get; } = backupPath;
}

// Whole-file copies of d3dx_user.ini kept as manual restore points. Unlike state slots (which
// write only one Mod's keys), restoring a snapshot replaces every value in the file, so it is a
// fallback rather than a way to switch presets. Files are named "<yyyyMMdd-HHmmss>-<name>.ini".
public static class UserIniSnapshots
{
    private const long MaxBytes = 16 * 1024 * 1024;

    public static UserIniSnapshot Save(string userIniPath, string snapshotDirectory, string name, DateTimeOffset now)
    {
        ValidateUserIni(userIniPath);
        string safeName = SafeName(name);
        Directory.CreateDirectory(snapshotDirectory);
        string stamp = now.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string path = Path.Combine(snapshotDirectory, $"{stamp}-{safeName}.ini");
        for (int suffix = 2; File.Exists(path); suffix++)
        {
            path = Path.Combine(snapshotDirectory, $"{stamp}-{safeName}-{suffix}.ini");
        }

        File.Copy(userIniPath, path);
        return Describe(path)!;
    }

    public static IReadOnlyList<UserIniSnapshot> List(string snapshotDirectory)
    {
        if (!Directory.Exists(snapshotDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(snapshotDirectory, "*.ini")
            .Select(Describe)
            .OfType<UserIniSnapshot>()
            .OrderByDescending(snapshot => snapshot.SavedAt)
            .ThenBy(snapshot => snapshot.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    // Replaces d3dx_user.ini with the snapshot. The current file is kept beside it as
    // d3dx_user.ini.imm-snapshot-<time>.bak. The caller must close the loader first, since a
    // running loader rewrites the file on exit. Returns the backup and the bytes written, which a
    // hot reload compares the file with.
    public static UserIniSnapshotRestore Restore(UserIniSnapshot snapshot, string userIniPath, DateTimeOffset now)
        => Restore(snapshot, userIniPath, now, afterReplace: null);

    // afterReplace stands for a loader writing the file right after it was replaced; tests use it.
    internal static UserIniSnapshotRestore Restore(UserIniSnapshot snapshot, string userIniPath, DateTimeOffset now, Action? afterReplace)
    {
        ValidateUserIni(userIniPath);
        if (!File.Exists(snapshot.Path) || new FileInfo(snapshot.Path).Length > MaxBytes)
        {
            throw new InvalidDataException("The snapshot is missing or exceeds the 16 MB safety limit.");
        }

        // Read once: what is written and what is compared afterwards are the same bytes.
        byte[] written = File.ReadAllBytes(snapshot.Path);
        string stamp = now.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string backup = userIniPath + ".imm-snapshot-" + stamp + ".bak";
        for (int suffix = 2; File.Exists(backup); suffix++)
        {
            backup = userIniPath + ".imm-snapshot-" + stamp + "-" + suffix + ".bak";
        }

        string temporary = userIniPath + ".imm-snapshot-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, written);
            File.Replace(temporary, userIniPath, backup);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }

        afterReplace?.Invoke();
        // Something wrote the file right after (a loader still running): what it wrote is newer than both the snapshot
        // and the backup, so it stays, and so does the backup (PR #200 re-check).
        if (!File.ReadAllBytes(userIniPath).SequenceEqual(written))
        {
            throw new UserIniChangedAfterRestoreException(backup);
        }

        return new UserIniSnapshotRestore(backup, written);
    }

    public static void Delete(UserIniSnapshot snapshot)
    {
        if (File.Exists(snapshot.Path)) File.Delete(snapshot.Path);
    }

    private static UserIniSnapshot? Describe(string path)
    {
        string fileName = Path.GetFileNameWithoutExtension(path);
        if (fileName.Length < 17 || fileName[15] != '-'
            || !DateTime.TryParseExact(fileName[..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime saved))
        {
            return null;
        }

        return new UserIniSnapshot(path, fileName[16..], new DateTimeOffset(saved), new FileInfo(path).Length);
    }

    private static string SafeName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string cleaned = new string((name ?? string.Empty).Trim().Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim('.', ' ');
        if (cleaned.Length == 0)
        {
            throw new ArgumentException("Enter a name for the snapshot.", nameof(name));
        }
        return cleaned.Length > 60 ? cleaned[..60] : cleaned;
    }

    private static void ValidateUserIni(string userIniPath)
    {
        if (!string.Equals(Path.GetFileName(userIniPath), "d3dx_user.ini", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(userIniPath)
            || (File.GetAttributes(userIniPath) & FileAttributes.ReparsePoint) != 0
            || new FileInfo(userIniPath).Length > MaxBytes)
        {
            throw new InvalidDataException("Choose a real d3dx_user.ini within the 16 MB safety limit.");
        }
    }
}
