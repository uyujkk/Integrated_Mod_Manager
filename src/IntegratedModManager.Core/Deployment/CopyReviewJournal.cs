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

    /// <summary>Adds <paramref name="marks"/> to the file, keeping the marks already in it.</summary>
    public static void Write(string path, IEnumerable<CopyDeploymentRecord> marks)
    {
        List<CopyDeploymentRecord> all = File.Exists(path) ? Read(path) : [];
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

    private static bool Supersedes(CopyDeploymentRecord record, CopyDeploymentRecord mark)
        => record.Origin != CopyDeploymentOrigin.NeedsReview && record.RecordedAtUtc > mark.RecordedAtUtc;

    private static bool SameFolder(CopyDeploymentRecord first, CopyDeploymentRecord second)
        => string.Equals(first.RepositoryId, second.RepositoryId, StringComparison.Ordinal)
            && string.Equals(Normalize(first.DeployedPath), Normalize(second.DeployedPath), StringComparison.OrdinalIgnoreCase);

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
