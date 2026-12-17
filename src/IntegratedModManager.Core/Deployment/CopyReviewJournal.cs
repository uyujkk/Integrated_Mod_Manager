using System.Text;
using System.Text.Json;

namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// Review marks (<see cref="CopyDeploymentOrigin.NeedsReview"/>) that could not be saved with the settings, kept in a
/// file of their own beside them so the next start still protects those folders (PR #197 re-check). The next start
/// merges them into the records and removes the file only once the settings holding them were saved.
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

    /// <summary>The marks in the file; throws when it cannot be read, so it is never taken for empty.</summary>
    public static List<CopyDeploymentRecord> Read(string path)
    {
        List<CopyDeploymentRecord>? marks = JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(File.ReadAllText(path, Encoding.UTF8));
        if (marks is null || marks.Any(mark => mark is null || mark.Origin != CopyDeploymentOrigin.NeedsReview || string.IsNullOrWhiteSpace(mark.DeployedPath)))
            throw new InvalidDataException("The pending review marks cannot be read: " + path);
        return marks;
    }

    /// <summary>Puts the marks into <paramref name="records"/>, each in place of any record for the same folder.</summary>
    public static int MergeInto(IList<CopyDeploymentRecord> records, IEnumerable<CopyDeploymentRecord> marks)
    {
        int merged = 0;
        lock (records)
        {
            foreach (CopyDeploymentRecord mark in marks)
            {
                foreach (CopyDeploymentRecord same in records.Where(record => SameFolder(record, mark)).ToArray()) records.Remove(same);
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

    private static bool SameFolder(CopyDeploymentRecord first, CopyDeploymentRecord second)
        => string.Equals(first.RepositoryId, second.RepositoryId, StringComparison.Ordinal)
            && string.Equals(Normalize(first.DeployedPath), Normalize(second.DeployedPath), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
