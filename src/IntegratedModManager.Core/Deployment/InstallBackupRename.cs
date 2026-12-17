using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// A character rename (issue #108) moves every saved reference to the character, and the install backups of its
/// repository are such references too (external review P2-09): a backup of a link names the folder it led to, what the
/// change left names the links it made, and the copy records saved with a backup name the Mod's place in the
/// repository. Left under the old name, an undo would put a link back to a folder that is gone, or to another folder
/// given that name since, and put back records that name that other folder's Mod. Called once the rename is complete.
/// </summary>
public static class InstallBackupRename
{
    /// <summary>
    /// Rewrites the backups of <paramref name="repositoryId"/> under <paramref name="backupRoot"/> to the names after
    /// <paramref name="plan"/>. Each file is replaced whole or not at all. Returns the backups that could not be
    /// rewritten, with why; an undo of one of those still names the old folder.
    /// </summary>
    public static IReadOnlyList<string> Apply(string backupRoot, string repositoryId, CharacterRenamePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var failed = new List<string>();
        if (string.IsNullOrWhiteSpace(backupRoot) || !Directory.Exists(backupRoot)) return failed;
        foreach (string backup in Directory.EnumerateDirectories(backupRoot))
        {
            try
            {
                if (!File.Exists(Path.Combine(backup, ModInstallTransactions.ManifestFileName))) continue;
                ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(backup);
                if (!string.Equals(transaction.RepositoryId, repositoryId, StringComparison.Ordinal)) continue;
                RenameInManifest(backup, transaction, plan);
                RenameInCommitted(backup, plan);
                RenameInCopyRecords(backup, repositoryId, plan);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                or ArgumentException or NotSupportedException)
            {
                failed.Add(backup + " (" + ex.Message + ")");
            }
        }
        return failed;
    }

    private static void RenameInManifest(string backup, ModInstallTransaction transaction, CharacterRenamePlan plan)
    {
        bool changed = false;
        foreach (ModInstallBackupEntry entry in transaction.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.LinkTarget) || plan.MapFullPath(entry.LinkTarget) is not { } mapped) continue;
            entry.LinkTarget = mapped;
            changed = true;
        }
        if (changed)
            WriteAtomically(Path.Combine(backup, ModInstallTransactions.ManifestFileName),
                JsonSerializer.Serialize(transaction, new JsonSerializerOptions { WriteIndented = true }));
    }

    // What the change left: a link it made is noted as "link:" and where it led.
    private static void RenameInCommitted(string backup, CharacterRenamePlan plan)
    {
        string path = Path.Combine(backup, ModInstallTransactions.CommittedFileName);
        if (!File.Exists(path)) return;
        Dictionary<string, string> states = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path, Encoding.UTF8))
            ?? throw new InvalidDataException("The note of what the change left cannot be read: " + path);
        const string LinkPrefix = "link:";
        bool changed = false;
        foreach (string target in states.Keys.ToArray())
        {
            string state = states[target];
            if (!state.StartsWith(LinkPrefix, StringComparison.Ordinal) || plan.MapFullPath(state[LinkPrefix.Length..]) is not { } mapped) continue;
            states[target] = ModInstallTransactions.LinkState(mapped);
            changed = true;
        }
        if (changed) WriteAtomically(path, JsonSerializer.Serialize(states));
    }

    private static void RenameInCopyRecords(string backup, string repositoryId, CharacterRenamePlan plan)
    {
        string path = Path.Combine(backup, TransactionCopyRecords.FileName);
        if (!File.Exists(path)) return;
        List<CopyDeploymentRecord> records = JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(File.ReadAllText(path, Encoding.UTF8))
            ?? throw new InvalidDataException("The copy records of the backup cannot be read: " + path);
        var log = new ReferenceUndoLog();
        CopyDeploymentLedger.RenameCharacter(records, repositoryId, plan, log);
        if (log.Count > 0) WriteAtomically(path, JsonSerializer.Serialize(records));
    }

    private static void WriteAtomically(string path, string text)
    {
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, text, new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
