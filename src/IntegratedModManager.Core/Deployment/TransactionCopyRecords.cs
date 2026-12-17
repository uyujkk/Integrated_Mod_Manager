using System.Text;
using System.Text.Json;

namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// The copy records of the folders an install backup covers, kept beside its manifest (review finding 06). Undoing the
/// backup puts the folders back as they were, so their records go back too: a folder the undo removed or restored is
/// then owned exactly as before the install, and a new folder placed there later is not taken for the manager's copy.
/// </summary>
public static class TransactionCopyRecords
{
    public const string FileName = "copy-records.json";

    /// <summary>Saves the records of <paramref name="targets"/> as they are now, before the install changes them.</summary>
    // Folders are matched as the ledger matches them across repositories (CopyDeploymentLedger.FolderIdentity): a
    // record made through another path to the same folder is saved and put back too (PR #200 re-check).
    public static void Save(string transactionPath, IEnumerable<CopyDeploymentRecord> records, IEnumerable<string> targets)
    {
        var cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> folders = targets.Select(target => Identity(target, cache)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        CopyDeploymentRecord[] covered = records.Where(record => folders.Contains(Identity(record.DeployedPath, cache))).ToArray();
        File.WriteAllText(Path.Combine(transactionPath, FileName), JsonSerializer.Serialize(covered), new UTF8Encoding(false));
    }

    /// <summary>
    /// After an undo that put every folder back: the records of <paramref name="restoredFolders"/> become the ones saved
    /// with the backup. Without a readable file (a backup from an earlier version) they are dropped, so a folder there
    /// counts as external until its content proves it the manager's copy or the user takes it over.
    /// Returns whether any record changed. The caller holds the records' lock.
    /// </summary>
    public static bool ApplyAfterUndo(IList<CopyDeploymentRecord> records, string transactionPath, IEnumerable<string> restoredFolders)
    {
        var cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> folders = restoredFolders.Select(folder => Identity(folder, cache)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<CopyDeploymentRecord> saved = [];
        try
        {
            string file = Path.Combine(transactionPath, FileName);
            if (File.Exists(file))
                saved = JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(File.ReadAllText(file, Encoding.UTF8))?
                    .Where(record => record is not null && folders.Contains(Identity(record.DeployedPath, cache))).ToList() ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            saved = [];
        }

        bool changed = false;
        for (int i = records.Count - 1; i >= 0; i--)
        {
            if (!folders.Contains(Identity(records[i].DeployedPath, cache))) continue;
            records.RemoveAt(i);
            changed = true;
        }
        foreach (CopyDeploymentRecord record in saved)
        {
            records.Add(record);
            changed = true;
        }
        return changed;
    }

    private static string Identity(string? path, Dictionary<string, string> cache)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try { return CopyDeploymentLedger.FolderIdentity(path, cache); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
}
