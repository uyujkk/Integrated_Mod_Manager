namespace IntegratedModManager.Core.Deployment;

public sealed class ModInstallTransaction
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Description { get; set; } = string.Empty;

    public string RepositoryId { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// The target folder with every junction or symbolic link on its way followed, as it was when the backup was made.
    /// A rollback stops when the same path now leads elsewhere. Null in backups from earlier versions.
    /// </summary>
    public string? ResolvedTargetRoot { get; set; }

    public List<ModInstallBackupEntry> Entries { get; set; } = [];
}
