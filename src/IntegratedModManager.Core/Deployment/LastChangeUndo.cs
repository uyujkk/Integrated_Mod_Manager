namespace IntegratedModManager.Core.Deployment;

/// <summary>
/// Why undoing a committed change without asking anything would not be safe (OV-19): folders changed since the change
/// (the user's edits would be replaced), backup copies an earlier version made that cannot be checked first, or an
/// earlier backup that cannot tell its own folders from others of the same name. The main window's undo asks about
/// each and keeps such folders under another name; an undo that cannot ask refuses instead.
/// </summary>
public sealed record UndoBlockers(IReadOnlyList<string> ChangedSince, IReadOnlyList<string> Unverified, IReadOnlyList<string> EarlierBackupReplaces)
{
    /// <summary>Nothing stands in the way.</summary>
    public bool None => ChangedSince.Count == 0 && Unverified.Count == 0 && EarlierBackupReplaces.Count == 0;
}

/// <summary>Checks before undoing the last change from a place that cannot ask questions (OV-19).</summary>
public static class LastChangeUndo
{
    /// <summary>What would stop an undo of <paramref name="transaction"/> into <paramref name="targetRoot"/>.</summary>
    public static UndoBlockers Check(string transactionPath, ModInstallTransaction transaction, string targetRoot, string sourceRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transactionPath);
        ArgumentNullException.ThrowIfNull(transaction);
        IReadOnlyList<string> earlier = ModInstallTransactions.FoldersAnEarlierBackupWouldReplace(transactionPath, transaction, targetRoot, sourceRoot);
        return new(
            earlier.Count > 0 ? [] : ModInstallTransactions.FoldersChangedSinceCommit(transactionPath, transaction),
            ModInstallTransactions.UnverifiedBackupCopies(transaction),
            earlier);
    }

    /// <summary>
    /// Whether every folder the change touched is directly in <paramref name="targetRoot"/>: an undo belongs to the
    /// loader folder it was made in, never to another one selected since.
    /// </summary>
    public static bool BelongsTo(ModInstallTransaction transaction, string targetRoot)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (string.IsNullOrWhiteSpace(targetRoot) || transaction.Entries.Count == 0) return false;
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetRoot));
        return transaction.Entries.All(entry => string.Equals(
            Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry.TargetPath))), root, StringComparison.OrdinalIgnoreCase));
    }
}
