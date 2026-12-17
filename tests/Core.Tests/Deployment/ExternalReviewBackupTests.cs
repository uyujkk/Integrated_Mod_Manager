using System.Text.Json;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;
using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Tests;

// External review of PR #200 (8fb2e2a), P2 findings about install backups and their undo: P2-03, P2-07, P2-08, P2-09.
public sealed class ExternalReviewBackupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-backups-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "repository");
    private string Target => Path.Combine(_root, "loader", "Mods");
    private string Backups => Path.Combine(_root, "backups");
    private string Journal => Path.Combine(_root, CopyReviewJournal.FileName);

    public ExternalReviewBackupTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Target);
        Directory.CreateDirectory(Backups);
    }

    public void Dispose()
    {
        if (Directory.Exists(Target))
            foreach (string directory in Directory.GetDirectories(Target).Where(DirectoryLinkDeployment.IsDirectoryLink))
                DirectoryLinkDeployment.RemoveLink(directory);
        SafeDirectoryTree.Delete(_root);
    }

    // P2-08: a backup copy that lost a file since it was made replaced the folder and the undo reported success.
    [Fact]
    public void Rollback_RefusesABackupCopyThatLostFilesSinceItWasMade()
    {
        string mod = WriteMod(Target, "Skin", ("mod.ini", "[TextureOverride]"), ("tex/a.dds", "a"));
        string backup = ModInstallTransactions.Create(Backups, "Remove", "repo", Target, Source, [mod]);
        ModInstallBackupEntry entry = Assert.Single(ModInstallTransactions.ReadManifest(backup).Entries);
        Assert.NotNull(entry.BackupState);
        // The change removed the folder; later the backup copy lost one of its files.
        SafeDirectoryTree.Delete(mod);
        File.Delete(Path.Combine(backup, entry.BackupRelativePath, "tex", "a.dds"));

        Exception error = Assert.ThrowsAny<Exception>(() =>
            ModInstallTransactions.Rollback(backup, ModInstallTransactions.ReadManifest(backup), Target, Source));

        Assert.Equal(InstallTransactionErrorKind.BackupIncomplete, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.False(Directory.Exists(mod));
    }

    [Fact]
    public void Rollback_StillRestoresAWholeBackupCopy()
    {
        string mod = WriteMod(Target, "Skin", ("mod.ini", "[TextureOverride]"), ("tex/a.dds", "a"));
        string backup = ModInstallTransactions.Create(Backups, "Remove", "repo", Target, Source, [mod]);
        SafeDirectoryTree.Delete(mod);

        ModInstallTransactions.Rollback(backup, ModInstallTransactions.ReadManifest(backup), Target, Source);

        Assert.Equal("a", File.ReadAllText(Path.Combine(mod, "tex", "a.dds")));
    }

    // P2-08: a backup from an earlier version has no note of what its copy held; an undo must say so first.
    [Fact]
    public void UnverifiedBackupCopies_NamesCopiesWithoutANote()
    {
        string mod = WriteMod(Target, "Skin", ("mod.ini", "x"));
        string missing = Path.Combine(Target, "New");
        string backup = ModInstallTransactions.Create(Backups, "Install", "repo", Target, Source, [mod, missing]);
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(backup);
        Assert.Empty(ModInstallTransactions.UnverifiedBackupCopies(transaction));

        transaction.Entries.ForEach(entry => entry.BackupState = null);

        Assert.Equal([mod], ModInstallTransactions.UnverifiedBackupCopies(transaction));
    }

    // P2-03: the records an undo puts back keep their old time; a mark an earlier failed save kept aside for the same
    // folder is newer, and won over them at the next start, though the undo had settled the folder.
    [Fact]
    public void SettleAfterUndo_LetsTheRecordsAnUndoPutBackSurviveARestart()
    {
        string source = WriteMod(Path.Combine(Source, "Char"), "Skin", ("mod.ini", "a"));
        string folder = WriteMod(Target, "Skin", ("mod.ini", "a"));
        var restored = new CopyDeploymentRecord
        {
            RepositoryId = "repo", SourceRelativePath = @"Char\Skin", DeployedPath = folder,
            RecordedAtUtc = DateTimeOffset.UtcNow.AddDays(-1), Origin = CopyDeploymentOrigin.Copied
        };
        // A failed save of the change kept a review mark aside for the folder, after the record was made.
        var marking = new List<CopyDeploymentRecord>();
        new CopyDeploymentLedger("repo", Source, marking).MarkForReview(folder);
        CopyReviewJournal.Write(Journal, marking);
        DateTimeOffset undoStarted = DateTimeOffset.UtcNow.AddSeconds(1);

        // Without settling, the next start merges the mark over the record the undo put back and saved.
        List<CopyDeploymentRecord> withoutSettling = [Clone(restored)];
        Assert.False(CopyReviewJournal.DeleteIfHeldBy(Journal, withoutSettling));
        CopyReviewJournal.MergeInto(withoutSettling, CopyReviewJournal.Read(Journal));
        Assert.False(new CopyDeploymentLedger("repo", Source, withoutSettling).Owns(source, folder));

        Assert.True(CopyReviewJournal.SettleAfterUndo(Journal, [folder], undoStarted));

        Assert.False(File.Exists(Journal));
        List<CopyDeploymentRecord> restarted = [Clone(restored)];
        Assert.True(new CopyDeploymentLedger("repo", Source, restarted).Owns(source, folder));
    }

    [Fact]
    public void SettleAfterUndo_KeepsLaterMarksAndMarksForOtherFolders()
    {
        string folder = Path.Combine(Target, "Skin");
        string other = Path.Combine(Target, "Other");
        DateTimeOffset undoStarted = DateTimeOffset.UtcNow;
        CopyReviewJournal.Write(Journal,
        [
            Mark(folder, undoStarted.AddMinutes(-1)),
            Mark(other, undoStarted.AddMinutes(-1)),
        ]);
        CopyReviewJournal.Write(Journal, [Mark(Path.Combine(Target, "Later"), undoStarted.AddMinutes(1))]);

        Assert.True(CopyReviewJournal.SettleAfterUndo(Journal, [folder, Path.Combine(Target, "Later")], undoStarted));

        List<CopyDeploymentRecord> left = CopyReviewJournal.Read(Journal);
        Assert.Equal([Path.Combine(Target, "Later"), other], left.Select(mark => mark.DeployedPath).Order(StringComparer.Ordinal).ToArray());
    }

    // P2-07: the backup just made and the last one the user can undo are kept, and so is one of a change still running.
    [Fact]
    public void PruneKeeping_KeepsEveryPreservedBackup()
    {
        InstallBackupFolder Backup(string name, int day) => new(Path.Combine(Backups, name), new DateTime(2026, 1, day), 50);
        var deleted = new List<string>();

        InstallBackupPruning.PruneKeeping([Backup("last-undo", 1), Backup("running", 2), Backup("old", 3), Backup("new", 4)], 60, Backups,
            [Path.Combine(Backups, "new"), Path.Combine(Backups, "last-undo") + Path.DirectorySeparatorChar, Path.Combine(Backups, "running"), null],
            path => { deleted.Add(Path.GetFileName(path)); return true; });

        Assert.Equal(["old"], deleted);
    }

    // P2-07: pruning ran when the backup was made, before the change started; a cancelled change then lost the older
    // backup too. It now runs once the change is committed.
    [Fact]
    public void InstallService_PrunesOnlyAfterTheCommit()
    {
        string service = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "WinUI3", "Services", "Install", "InstallService.cs"));
        string create = Method(service, "public async Task<string> CreateInstallTransactionAsync(");
        string commit = Method(service, "public async Task CommitInstallTransactionAsync(");
        Assert.DoesNotContain("PruneInstallTransactionsByStorageLimit", create, StringComparison.Ordinal);
        Assert.Contains("PruneInstallTransactionsByStorageLimit(transactionPath)", commit, StringComparison.Ordinal);
        // #203 review: the settings are saved strictly first, and a failed save prunes nothing, so the backup the
        // settings still name after a restart is kept.
        int save = commit.IndexOf("services.Configuration.SaveShell(throwOnError: true);", StringComparison.Ordinal);
        int failed = commit.IndexOf("return;", save, StringComparison.Ordinal);
        int prune = commit.IndexOf("PruneInstallTransactionsByStorageLimit(transactionPath)", StringComparison.Ordinal);
        Assert.True(save > 0 && failed > save && prune > failed);
        Assert.DoesNotContain("_saveShellConfig();", commit, StringComparison.Ordinal);
        Assert.Contains("[preservePath, LastTransactionPath, .. open]", service, StringComparison.Ordinal);
        string rollback = Method(service, "public async Task<bool> RollbackInstallTransactionAsync(");
        Assert.Contains("SettleReviewMarksAfterUndo(restoredFolders, undoStarted)", rollback, StringComparison.Ordinal);
        Assert.Contains("UnverifiedBackupCopies(transaction)", rollback, StringComparison.Ordinal);
    }

    // P2-09: after a character rename, an undo of a backup made before it put the link back to the old path, which is
    // gone (the undo failed), or belongs to another character given that name since.
    [Fact]
    public void InstallBackupRename_LetsAnUndoAfterARenamePutTheLinkBackToTheNewFolder()
    {
        string character = Path.Combine(Source, "Old");
        string mod = WriteMod(character, "Skin", ("mod.ini", "x"));
        string link = Path.Combine(Target, "Skin");
        DirectoryLinkDeployment.CreateJunction(link, mod);
        string backup = ModInstallTransactions.Create(Backups, "Remove", "repo", Target, Source, [link]);
        File.WriteAllText(Path.Combine(backup, TransactionCopyRecords.FileName), JsonSerializer.Serialize(new[]
        {
            new CopyDeploymentRecord { RepositoryId = "repo", SourceRelativePath = @"Old\Skin", DeployedPath = Path.Combine(Target, "Copied") },
            new CopyDeploymentRecord { RepositoryId = "other", SourceRelativePath = @"Old\Skin", DeployedPath = Path.Combine(Target, "Copied") }
        }));
        DirectoryLinkDeployment.RemoveLink(link);
        CharacterRenamePlan plan = CharacterRename.Prepare(character, "New", Target);
        Directory.Move(character, plan.NewPath);

        Assert.Empty(InstallBackupRename.Apply(Backups, "repo", plan));
        ModInstallTransactions.Rollback(backup, ModInstallTransactions.ReadManifest(backup), Target, Source);

        Assert.Equal(Path.Combine(plan.NewPath, "Skin"), DirectoryLinkDeployment.TryGetStoredTarget(link));
        CopyDeploymentRecord[] records = JsonSerializer.Deserialize<CopyDeploymentRecord[]>(File.ReadAllText(Path.Combine(backup, TransactionCopyRecords.FileName)))!;
        Assert.Equal(@"New\Skin", records.Single(record => record.RepositoryId == "repo").SourceRelativePath);
        Assert.Equal(@"Old\Skin", records.Single(record => record.RepositoryId == "other").SourceRelativePath);
    }

    [Fact]
    public void InstallBackupRename_WithoutItTheUndoStillNamesTheOldFolder()
    {
        string character = Path.Combine(Source, "Old");
        string mod = WriteMod(character, "Skin", ("mod.ini", "x"));
        string link = Path.Combine(Target, "Skin");
        DirectoryLinkDeployment.CreateJunction(link, mod);
        string backup = ModInstallTransactions.Create(Backups, "Remove", "repo", Target, Source, [link]);
        DirectoryLinkDeployment.RemoveLink(link);
        Directory.Move(character, Path.Combine(Source, "New"));

        Exception error = Assert.ThrowsAny<Exception>(() =>
            ModInstallTransactions.Rollback(backup, ModInstallTransactions.ReadManifest(backup), Target, Source));

        Assert.Equal(InstallTransactionErrorKind.InvalidLinkTarget, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Contains("RenameCharacterInBackups(repository, plan)",
            File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace", "WorkspacePage.LocalLibrary.cs")), StringComparison.Ordinal);
    }

    private static CopyDeploymentRecord Mark(string folder, DateTimeOffset at) => new()
    {
        RepositoryId = "repo", SourceRelativePath = string.Empty, DeployedPath = folder, RecordedAtUtc = at, Origin = CopyDeploymentOrigin.NeedsReview
    };

    private static CopyDeploymentRecord Clone(CopyDeploymentRecord record)
        => JsonSerializer.Deserialize<CopyDeploymentRecord>(JsonSerializer.Serialize(record))!;

    private static string WriteMod(string parent, string name, params (string RelativePath, string Content)[] files)
    {
        string mod = Path.Combine(parent, name);
        Directory.CreateDirectory(mod);
        foreach ((string relativePath, string content) in files)
        {
            string file = Path.Combine(mod, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
        return mod;
    }

    internal static string Method(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        int next = source.IndexOf("\n    public ", start + signature.Length, StringComparison.Ordinal);
        int nextPrivate = source.IndexOf("\n    private ", start + signature.Length, StringComparison.Ordinal);
        int nextInternal = source.IndexOf("\n    internal ", start + signature.Length, StringComparison.Ordinal);
        int end = new[] { next, nextPrivate, nextInternal, source.Length }.Where(index => index > 0).Min();
        return source[start..end];
    }

    internal static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "test-all.ps1"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
