namespace IntegratedModManager.Core.Deployment;

public sealed class ModInstallBackupEntry
{
    public string TargetPath { get; set; } = string.Empty;

    public bool ExistedBefore { get; set; }

    public string BackupRelativePath { get; set; } = string.Empty;

    public string? LinkTarget { get; set; }

    /// <summary>
    /// What the backup copy held when it was made (<see cref="ModInstallTransactions.StateOf"/>), so a copy that lost
    /// files since is not restored as if it were whole (external review P2-08). Null for a link, for a target that did
    /// not exist, and in backups from earlier versions, which cannot be verified.
    /// </summary>
    public string? BackupState { get; set; }
}
