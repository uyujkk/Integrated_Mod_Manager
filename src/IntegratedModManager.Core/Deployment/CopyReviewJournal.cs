using System.Text;
using System.Text.Json;

namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// Review marks (<see cref="CopyDeploymentOrigin.NeedsReview"/>) that could not be saved with the settings, kept in a
/// file of their own beside them so the next start still protects those folders (PR #197 re-check). The next start
/// merges them into the records; a folder decided again later (taken over, or deployed by the manager) keeps that newer
/// record. The file is removed only when every mark in it is in records that were saved.
/// </summary>
public static class CopyReviewJournal
{
    public const string FileName = "copy-review-pending.json";

    /// <summary>
    /// Adds <paramref name="marks"/> to the file, keeping the marks already in it except those in
    /// <paramref name="replacing"/>.
    /// </summary>
    public static void Write(string path, IEnumerable<CopyDeploymentRecord> marks, IEnumerable<CopyDeploymentRecord>? replacing = null)
    {
        List<CopyDeploymentRecord> all = File.Exists(path) ? Read(path) : [];
        foreach (CopyDeploymentRecord old in replacing ?? []) all.RemoveAll(existing => SameFolder(existing, old));
        foreach (CopyDeploymentRecord mark in marks)
        {
            all.RemoveAll(existing => SameFolder(existing, mark));
            all.Add(mark);
        }

        string directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(directory);
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(all), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>
    /// The marks in the file; throws when it cannot be read, so it is never taken for empty. Every mark must name a
    /// repository and a full folder path that can be used as one: a path that fails only when it is merged would stop
    /// the start instead of the file being kept (PR #197 re-check).
    /// </summary>
    public static List<CopyDeploymentRecord> Read(string path)
    {
        List<CopyDeploymentRecord>? marks = JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(File.ReadAllText(path, Encoding.UTF8));
        if (marks is null || marks.Any(mark => mark is null || mark.Origin != CopyDeploymentOrigin.NeedsReview
                || string.IsNullOrWhiteSpace(mark.RepositoryId) || !IsUsableFolderPath(mark.DeployedPath)))
            throw new InvalidDataException("The pending review marks cannot be read: " + path);
        return marks;
    }

    private static bool IsUsableFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathFullyQualified(path)) return false;
        try
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return Path.GetFileName(full).Length > 0;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>
    /// Puts the marks into <paramref name="records"/>, each in place of an older record for the same folder. A record
    /// newer than the mark (the user took the folder over, or the manager deployed there, after the mark was made) is
    /// left as it is (PR #197 re-check).
    /// </summary>
    public static int MergeInto(IList<CopyDeploymentRecord> records, IEnumerable<CopyDeploymentRecord> marks)
    {
        int merged = 0;
        lock (records)
        {
            foreach (CopyDeploymentRecord mark in marks)
            {
                CopyDeploymentRecord[] same = records.Where(record => SameFolder(record, mark)).ToArray();
                if (same.Any(record => Supersedes(record, mark))) continue;
                foreach (CopyDeploymentRecord old in same) records.Remove(old);
                records.Add(new CopyDeploymentRecord
                {
                    RepositoryId = mark.RepositoryId,
                    SourceRelativePath = string.Empty,
                    DeployedPath = mark.DeployedPath,
                    RecordedAtUtc = mark.RecordedAtUtc,
                    Origin = CopyDeploymentOrigin.NeedsReview
                });
                merged++;
            }
        }

        return merged;
    }

    /// <summary>
    /// When the settings were not loaded from their file, the repositories are new and none has the id a mark names, so
    /// the mark would protect nothing while no record holds the folder (PR #200 re-check). A mark whose repository is
    /// not among <paramref name="repositories"/> is given to the one repository whose target folder holds its folder;
    /// with none or more than one it stays as it is. Returns the marks, changed ones as new records.
    /// </summary>
    public static List<CopyDeploymentRecord> Rehome(IEnumerable<CopyDeploymentRecord> marks, IEnumerable<(string Id, string? TargetPath)> repositories)
    {
        (string Id, string? TargetPath)[] known = repositories.ToArray();
        var result = new List<CopyDeploymentRecord>();
        foreach (CopyDeploymentRecord mark in marks)
        {
            if (known.Any(repository => string.Equals(repository.Id, mark.RepositoryId, StringComparison.Ordinal)))
            {
                result.Add(mark);
                continue;
            }
            string[] holders = known.Where(repository => Holds(repository.TargetPath, mark.DeployedPath))
                .Select(repository => repository.Id).Distinct(StringComparer.Ordinal).ToArray();
            result.Add(holders.Length != 1 ? mark : new CopyDeploymentRecord
            {
                RepositoryId = holders[0],
                SourceRelativePath = string.Empty,
                DeployedPath = mark.DeployedPath,
                RecordedAtUtc = mark.RecordedAtUtc,
                Origin = CopyDeploymentOrigin.NeedsReview
            });
        }
        return result;
    }

    private static bool Holds(string? root, string folder)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return false;
        string relative = Path.GetRelativePath(Normalize(root), Normalize(folder));
        return relative != "." && !Path.IsPathRooted(relative)
            && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether every mark is held by <paramref name="records"/>: as a review mark for its folder, or decided since by a
    /// newer record. Only then may a file of marks go once those records were saved.
    /// </summary>
    public static bool IsHeldBy(IEnumerable<CopyDeploymentRecord> records, IEnumerable<CopyDeploymentRecord> marks)
    {
        CopyDeploymentRecord[] all = records.ToArray();
        return marks.All(mark => all.Any(record => SameFolder(record, mark)
            && (record.Origin == CopyDeploymentOrigin.NeedsReview || Supersedes(record, mark))));
    }

    /// <summary>
    /// Removes the file when its marks are held by <paramref name="savedRecords"/> and it did not change since it was
    /// read. Throws when it cannot be read: such a file is kept. Returns whether it was removed.
    /// </summary>
    public static bool DeleteIfHeldBy(string path, IEnumerable<CopyDeploymentRecord> savedRecords)
    {
        if (!File.Exists(path)) return true;
        string text = File.ReadAllText(path, Encoding.UTF8);
        if (!IsHeldBy(savedRecords, Read(path))) return false;
        if (!string.Equals(File.ReadAllText(path, Encoding.UTF8), text, StringComparison.Ordinal)) return false;
        File.Delete(path);
        return true;
    }

    /// <summary>
    /// After an undo put <paramref name="folders"/> back and the records it put back with them were saved: the marks
    /// for those folders made before the undo began (<paramref name="undoStartedUtc"/>) are settled by it and go, in any
    /// repository's name. The records an undo puts back keep their old times, so such a mark would otherwise win over
    /// them at the next start (external review P2-03). Later marks, and marks for other folders, stay; the file goes
    /// once it holds none. Throws when it cannot be read: such a file is kept. Returns whether any mark went.
    /// </summary>
    public static bool SettleAfterUndo(string path, IEnumerable<string> folders, DateTimeOffset undoStartedUtc)
    {
        if (!File.Exists(path)) return false;
        string text = File.ReadAllText(path, Encoding.UTF8);
        List<CopyDeploymentRecord> marks = Read(path);
        HashSet<string> undone = folders.Select(Identity).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int before = marks.Count;
        marks.RemoveAll(mark => mark.RecordedAtUtc <= undoStartedUtc && undone.Contains(Identity(mark.DeployedPath)));
        if (marks.Count == before) return false;
        // Not when another write changed it since it was read: that write's marks are newer than this undo.
        if (!string.Equals(File.ReadAllText(path, Encoding.UTF8), text, StringComparison.Ordinal)) return false;
        if (marks.Count == 0)
        {
            File.Delete(path);
            return true;
        }
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(marks), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return true;
    }

    private static bool Supersedes(CopyDeploymentRecord record, CopyDeploymentRecord mark)
        => record.Origin != CopyDeploymentOrigin.NeedsReview && record.RecordedAtUtc > mark.RecordedAtUtc;

    private static bool SameFolder(CopyDeploymentRecord first, CopyDeploymentRecord second)
        => string.Equals(first.RepositoryId, second.RepositoryId, StringComparison.Ordinal)
            && string.Equals(Identity(first.DeployedPath), Identity(second.DeployedPath), StringComparison.OrdinalIgnoreCase);

    // The folder, not the path to it: the loader folder may have been reached through a link when one of them was made,
    // as the ledger matches them (CopyDeploymentLedger.FolderIdentity).
    private static string Identity(string path)
    {
        try
        {
            return CopyDeploymentLedger.FolderIdentity(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path ?? string.Empty;
        }
    }

    // A record from the settings with an odd path is compared as written rather than stopping the merge.
    private static string Normalize(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path ?? string.Empty;
        }
    }
}
