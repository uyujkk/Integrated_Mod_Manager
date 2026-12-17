using System.Text.Json;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Tests;

public sealed class ModInstallTransactionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-install-tx-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _links = [];
    private string Source => Path.Combine(_root, "repository");
    private string Target => Path.Combine(_root, "loader", "Mods");
    private string Backups => Path.Combine(_root, "backups");

    public ModInstallTransactionsTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Target);
        Directory.CreateDirectory(Backups);
    }

    public void Dispose()
    {
        foreach (string link in _links.Where(DirectoryLinkDeployment.IsDirectoryLink))
        {
            DirectoryLinkDeployment.RemoveLink(link);
        }

        // Rollback recreates links; remove any left in the loader before deleting the tree.
        if (Directory.Exists(Target))
        {
            foreach (string directory in Directory.GetDirectories(Target).Where(DirectoryLinkDeployment.IsDirectoryLink))
            {
                DirectoryLinkDeployment.RemoveLink(directory);
            }
        }

        // Backups may hold read-only files; SafeDirectoryTree removes them.
        SafeDirectoryTree.Delete(_root);
    }

    [Fact]
    public void Create_BacksUpCopiesRecordsLinksAndMissingTargets()
    {
        string copied = WriteMod(Target, "Copied", ("mod.ini", "original"), ("tex/a.dds", "a"));
        string repositoryMod = WriteMod(Path.Combine(Source, "Char"), "Linked", ("mod.ini", "linked"));
        string linked = Link(Path.Combine(Target, "Linked"), repositoryMod);
        string missing = Path.Combine(Target, "New");

        string path = Create(copied, linked, missing, copied);
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);

        Assert.Equal("Install test", transaction.Description);
        Assert.Equal("repo-1", transaction.RepositoryId);
        Assert.Equal(3, transaction.Entries.Count);
        ModInstallBackupEntry copiedEntry = transaction.Entries.Single(entry => entry.TargetPath == copied);
        Assert.True(copiedEntry.ExistedBefore);
        Assert.Null(copiedEntry.LinkTarget);
        Assert.Equal("original", File.ReadAllText(Path.Combine(path, copiedEntry.BackupRelativePath, "mod.ini")));
        Assert.Equal("a", File.ReadAllText(Path.Combine(path, copiedEntry.BackupRelativePath, "tex", "a.dds")));
        ModInstallBackupEntry linkEntry = transaction.Entries.Single(entry => entry.TargetPath == linked);
        Assert.Equal(repositoryMod, linkEntry.LinkTarget);
        Assert.Equal(string.Empty, linkEntry.BackupRelativePath);
        ModInstallBackupEntry missingEntry = transaction.Entries.Single(entry => entry.TargetPath == missing);
        Assert.False(missingEntry.ExistedBefore);
    }

    [Fact]
    public void Create_KeepsTheManifestFormatOfEarlierVersions()
    {
        string path = Create(WriteMod(Target, "Copied", ("mod.ini", "x")));

        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(path, ModInstallTransactions.ManifestFileName)));
        JsonElement root = manifest.RootElement;
        foreach (string property in new[] { "Id", "Description", "RepositoryId", "CreatedAtUtc", "Entries" })
        {
            Assert.True(root.TryGetProperty(property, out _), property);
        }

        JsonElement entry = root.GetProperty("Entries")[0];
        foreach (string property in new[] { "TargetPath", "ExistedBefore", "BackupRelativePath", "LinkTarget" })
        {
            Assert.True(entry.TryGetProperty(property, out _), property);
        }
    }

    [Fact]
    public void ReadManifest_AcceptsAManifestWrittenByAnEarlierVersion()
    {
        string path = Path.Combine(Backups, "legacy");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, ModInstallTransactions.ManifestFileName), """
            {
              "Id": "abc",
              "Description": "Copy Mod",
              "RepositoryId": "repo-1",
              "CreatedAtUtc": "2026-10-01T00:00:00+00:00",
              "Entries": [ { "TargetPath": "C:\\Mods\\A", "ExistedBefore": false, "BackupRelativePath": "", "LinkTarget": null } ]
            }
            """);

        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);

        Assert.Equal("Copy Mod", transaction.Description);
        Assert.Equal(@"C:\Mods\A", Assert.Single(transaction.Entries).TargetPath);
    }

    [Fact]
    public void Create_RejectsTargetsOutsideTheLoaderFolderAndLeavesNoBackup()
    {
        string outside = WriteMod(_root, "Outside", ("mod.ini", "x"));

        var error = Assert.Throws<InvalidOperationException>(() => Create(outside));

        Assert.Equal(InstallTransactionErrorKind.TargetOutsideTargetRoot, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Backups));
    }

    [Fact]
    public void Create_RejectsAJunctionThatPointsOutsideTheRepository()
    {
        string foreign = WriteMod(_root, "Foreign", ("mod.ini", "x"));
        string linked = Link(Path.Combine(Target, "Foreign"), foreign);

        var error = Assert.Throws<InvalidOperationException>(() => Create(linked));

        Assert.Equal(InstallTransactionErrorKind.LinkOutsideRepository, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Backups));
    }

    [Fact]
    public void Rollback_RestoresCopiesLinksAndRemovesNewFolders()
    {
        string copied = WriteMod(Target, "Copied", ("mod.ini", "original"));
        string repositoryMod = WriteMod(Path.Combine(Source, "Char"), "Linked", ("mod.ini", "linked"));
        string linked = Link(Path.Combine(Target, "Linked"), repositoryMod);
        string added = Path.Combine(Target, "New");
        string path = Create(copied, linked, added);

        // Simulate the operation the transaction protects.
        File.WriteAllText(Path.Combine(copied, "mod.ini"), "changed");
        File.WriteAllText(Path.Combine(copied, "extra.ini"), "extra");
        DirectoryLinkDeployment.RemoveLink(linked);
        WriteMod(Target, "Linked", ("mod.ini", "replaced copy"));
        WriteMod(Target, "New", ("mod.ini", "new"));

        Rollback(path);

        Assert.Equal("original", File.ReadAllText(Path.Combine(copied, "mod.ini")));
        Assert.False(File.Exists(Path.Combine(copied, "extra.ini")));
        Assert.True(DirectoryLinkDeployment.IsDirectoryLink(linked));
        Assert.Equal(repositoryMod, DirectoryLinkDeployment.TryGetTarget(linked));
        Assert.False(Directory.Exists(added));
        Assert.Equal("linked", File.ReadAllText(Path.Combine(repositoryMod, "mod.ini")));
        Assert.Equal(new[] { "Copied", "Linked" }, Directory.GetDirectories(Target).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    // PR #190 review, R1: the target root reaches its folder through a junction. After the junction was pointed
    // elsewhere, undoing a backup removed a same-named folder in the new place and left the original deployment.
    [Fact]
    public void Rollback_StopsWhenAJunctionAboveTheTargetNowPointsElsewhere()
    {
        string first = Directory.CreateDirectory(Path.Combine(_root, "First", "Mods")).Parent!.FullName;
        string second = Directory.CreateDirectory(Path.Combine(_root, "Second", "Mods")).Parent!.FullName;
        string active = Link(Path.Combine(_root, "Active"), first);
        string root = Path.Combine(active, "Mods");
        string skin = Path.Combine(root, "Skin");
        string path = ModInstallTransactions.Create(Backups, "Install test", "repo-1", root, Source, [skin]);
        WriteMod(root, "Skin", ("deployed.ini", "deployed"));
        DirectoryLinkDeployment.RemoveLink(active);
        DirectoryLinkDeployment.CreateJunction(active, second);
        WriteMod(Path.Combine(root, "Skin"), "Unrelated", ("keep.txt", "keep"));

        var error = Assert.Throws<InvalidOperationException>(() =>
            ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), root, Source));

        Assert.Equal(InstallTransactionErrorKind.TargetRootChanged, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(second, "Mods", "Skin", "Unrelated", "keep.txt")));
        Assert.Equal("deployed", File.ReadAllText(Path.Combine(first, "Mods", "Skin", "deployed.ini")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(second, "Mods"), ".*"));
    }

    [Fact]
    public void Rollback_WorksThroughAJunctionThatStillPointsToTheSamePlace()
    {
        string first = Directory.CreateDirectory(Path.Combine(_root, "First", "Mods")).Parent!.FullName;
        string root = Path.Combine(Link(Path.Combine(_root, "Active"), first), "Mods");
        string skin = Path.Combine(root, "Skin");
        string path = ModInstallTransactions.Create(Backups, "Install test", "repo-1", root, Source, [skin]);
        WriteMod(root, "Skin", ("deployed.ini", "deployed"));

        ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), root, Source);

        Assert.False(Directory.Exists(Path.Combine(first, "Mods", "Skin")));
        Assert.Equal(DeploymentPathSeparation.ResolveLinks(root), ModInstallTransactions.ReadManifest(path).ResolvedTargetRoot);
    }

    [Fact]
    public void Rollback_ABackupFromAnEarlierVersionIsRefusedThroughALink()
    {
        string first = Directory.CreateDirectory(Path.Combine(_root, "First", "Mods")).Parent!.FullName;
        string root = Path.Combine(Link(Path.Combine(_root, "Active"), first), "Mods");
        string linked = WriteMod(root, "Skin", ("mod.ini", "current"));
        var throughLink = new ModInstallTransaction { Entries = [Entry(linked, existed: false)] };

        var error = Assert.Throws<InvalidOperationException>(() =>
            ModInstallTransactions.Rollback(WriteManifest(throughLink), throughLink, root, Source, keepReplacedFolders: true));

        Assert.Equal(InstallTransactionErrorKind.TargetRootChanged, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Equal("current", File.ReadAllText(Path.Combine(first, "Mods", "Skin", "mod.ini")));
    }

    // PR #193 re-check: the backup was made through a junction by an earlier version, which recorded no location.
    // The junction was then replaced by an ordinary folder with a same-named Mod folder in it. Nothing tells the two
    // apart, so undo stops until the caller agrees, and then keeps the folder instead of deleting it.
    [Fact]
    public void Rollback_AnEarlierBackupThatWouldRemoveAFolderStopsUntilConfirmedAndThenKeepsIt()
    {
        string first = Directory.CreateDirectory(Path.Combine(_root, "First", "Mods")).Parent!.FullName;
        string active = Link(Path.Combine(_root, "Active"), first);
        string root = Path.Combine(active, "Mods");
        string skin = Path.Combine(root, "Skin");
        string path = ModInstallTransactions.Create(Backups, "Install test", "repo-1", root, Source, [skin]);
        WriteMod(root, "Skin", ("deployed.ini", "deployed"));
        ModInstallTransaction earlier = ModInstallTransactions.ReadManifest(path);
        earlier.ResolvedTargetRoot = null;
        DirectoryLinkDeployment.RemoveLink(active);
        WriteMod(Path.Combine(root, "Skin"), "other", ("keep.txt", "keep"));

        Assert.Equal([skin], ModInstallTransactions.FoldersAnEarlierBackupWouldReplace(path, earlier, root, Source));
        var error = Assert.Throws<InvalidOperationException>(() => ModInstallTransactions.Rollback(path, earlier, root, Source));
        Assert.Equal(InstallTransactionErrorKind.UnverifiedEarlierBackup, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Equal(skin, ErrorTags.DetailOf(error));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(skin, "other", "keep.txt")));

        string kept = Assert.Single(ModInstallTransactions.Rollback(path, earlier, root, Source, keepReplacedFolders: true));

        Assert.False(Directory.Exists(skin));
        Assert.Equal(root, Path.GetDirectoryName(kept));
        Assert.StartsWith("DISABLED Skin (undo ", Path.GetFileName(kept), StringComparison.Ordinal);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(kept, "other", "keep.txt")));
        Assert.Equal("deployed", File.ReadAllText(Path.Combine(first, "Mods", "Skin", "deployed.ini")));
        Assert.Empty(Directory.GetFileSystemEntries(root, ".*"));
    }

    // PR #193 re-check: the folder an earlier backup replaces was renamed to its kept name only after the restore,
    // and a failed rename was only logged; the undo was reported done with the folder left at a hidden name. It is
    // now moved to the kept name during the swap, so a failure undoes the whole restore and is reported.
    [Fact]
    public void Rollback_AnEarlierBackupThatCannotKeepAFolderChangesNothingAndFails()
    {
        string a = WriteMod(Target, "A", ("keep.txt", "a"));
        string b = WriteMod(Target, "B", ("keep.txt", "b"));
        var earlier = new ModInstallTransaction { Entries = [Entry(a, existed: false), Entry(b, existed: false)] };
        string path = WriteManifest(earlier);
        var refused = new UnauthorizedAccessException("B cannot be renamed");

        void Move(string from, string to)
        {
            if (Path.GetFileName(to).StartsWith("DISABLED B ", StringComparison.Ordinal)) throw refused;
            Directory.Move(from, to);
        }

        Exception error = Assert.ThrowsAny<Exception>(() => ModInstallTransactions.Rollback(
            path, earlier, Target, Source, null, SafeDirectoryTree.Delete, Move, keepReplacedFolders: true));

        Assert.Same(refused, error);
        Assert.Equal("a", File.ReadAllText(Path.Combine(a, "keep.txt")));
        Assert.Equal("b", File.ReadAllText(Path.Combine(b, "keep.txt")));
        Assert.Empty(Directory.GetDirectories(Target, "DISABLED*"));
        Assert.Empty(Directory.GetFileSystemEntries(Target, ".*"));
    }

    // PR #193 re-check: planning created the target folder before the location check, so a refused rollback, or only
    // asking which folders it would replace, still wrote to the disk.
    [Fact]
    public void Rollback_ARefusedRollbackAndThePreviewCreateNoFolder()
    {
        string first = Directory.CreateDirectory(Path.Combine(_root, "First", "Mods")).Parent!.FullName;
        string active = Link(Path.Combine(_root, "Active"), first);
        string root = Path.Combine(active, "Mods");
        string path = ModInstallTransactions.Create(Backups, "Install test", "repo-1", root, Source, [Path.Combine(root, "Skin")]);
        DirectoryLinkDeployment.RemoveLink(active);

        var error = Assert.Throws<InvalidOperationException>(() =>
            ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), root, Source));
        Assert.Equal(InstallTransactionErrorKind.TargetRootChanged, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.False(Directory.Exists(active));

        string missingRoot = Path.Combine(_root, "elsewhere", "Mods");
        var earlier = new ModInstallTransaction { Entries = [Entry(Path.Combine(missingRoot, "Gone"), existed: true, backup: Path.Combine("files", "0000"))] };
        string earlierPath = WriteManifest(earlier);
        WriteMod(Path.Combine(earlierPath, "files"), "0000", ("mod.ini", "backup"));

        Assert.Empty(ModInstallTransactions.FoldersAnEarlierBackupWouldReplace(earlierPath, earlier, missingRoot, Source));
        Assert.False(Directory.Exists(Path.Combine(_root, "elsewhere")));

        ModInstallTransactions.Rollback(earlierPath, earlier, missingRoot, Source);
        Assert.Equal("backup", File.ReadAllText(Path.Combine(missingRoot, "Gone", "mod.ini")));
    }

    [Fact]
    public void Rollback_AnEarlierBackupThatChangesNothingThereNowNeedsNoConfirmation()
    {
        string target = Path.Combine(Target, "Gone");
        var earlier = new ModInstallTransaction { Entries = [Entry(target, existed: true, backup: Path.Combine("files", "0000"))] };
        string earlierPath = WriteManifest(earlier);
        WriteMod(Path.Combine(earlierPath, "files"), "0000", ("mod.ini", "backup"));

        Assert.Empty(ModInstallTransactions.FoldersAnEarlierBackupWouldReplace(earlierPath, earlier, Target, Source));
        Assert.Empty(ModInstallTransactions.Rollback(earlierPath, earlier, Target, Source));
        Assert.Equal("backup", File.ReadAllText(Path.Combine(target, "mod.ini")));
    }

    [Fact]
    public void Rollback_MissingOrEmptyManifestIsTagged()
    {
        string empty = Path.Combine(Backups, "empty");
        Directory.CreateDirectory(empty);

        var missing = Assert.Throws<FileNotFoundException>(() => ModInstallTransactions.ReadManifest(empty));
        File.WriteAllText(Path.Combine(empty, ModInstallTransactions.ManifestFileName), "null");
        var invalid = Assert.Throws<InvalidDataException>(() => ModInstallTransactions.ReadManifest(empty));

        Assert.Equal(InstallTransactionErrorKind.ManifestMissing, ErrorTags.KindOf<InstallTransactionErrorKind>(missing));
        Assert.Equal(InstallTransactionErrorKind.ManifestInvalid, ErrorTags.KindOf<InstallTransactionErrorKind>(invalid));
    }

    [Fact]
    public void Rollback_TargetOutsideTheLoaderStopsBeforeAnyChange()
    {
        string copied = WriteMod(Target, "Copied", ("mod.ini", "current"));
        var transaction = Manifest(
            Entry(copied, existed: false),
            Entry(Path.Combine(_root, "Elsewhere"), existed: false));

        AssertRollbackRejected<InvalidOperationException>(transaction, InstallTransactionErrorKind.RestoreTargetOutsideTargetRoot);

        Assert.Equal("current", File.ReadAllText(Path.Combine(copied, "mod.ini")));
    }

    // Core review of c11cd84, finding 01: the backup was taken while the target root was the parent folder, so it
    // records the current root as "did not exist". Undoing it after the target was moved into that folder must not
    // remove the root or anything the user put in it.
    [Fact]
    public void Rollback_EntryThatIsNowTheTargetRootIsRejectedAndNothingIsRemoved()
    {
        string oldRoot = Path.GetDirectoryName(Target)!;
        Directory.Delete(Target);
        string path = ModInstallTransactions.Create(Backups, "Install test", "repo-1", oldRoot, Source, [Target]);
        WriteMod(Target, "Unrelated", ("mod.ini", "keep"));
        File.WriteAllText(Path.Combine(Target, "loose.txt"), "keep");

        var error = Assert.Throws<InvalidOperationException>(() => Rollback(path));

        Assert.Equal(InstallTransactionErrorKind.RestoreTargetOutsideTargetRoot, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(Target, "Unrelated", "mod.ini")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(Target, "loose.txt")));
        Assert.Empty(Directory.GetFileSystemEntries(oldRoot, ".*"));
    }

    [Fact]
    public void Rollback_EntryDeeperThanAModFolderIsRejected()
    {
        string copied = WriteMod(Target, "Copied", ("mod.ini", "current"));
        var transaction = Manifest(Entry(Path.Combine(copied, "Nested"), existed: false));

        AssertRollbackRejected<InvalidOperationException>(transaction, InstallTransactionErrorKind.RestoreTargetOutsideTargetRoot);

        Assert.Equal("current", File.ReadAllText(Path.Combine(copied, "mod.ini")));
    }

    [Fact]
    public void Create_RejectsTheTargetRootItselfAndDeeperPaths()
    {
        string copied = WriteMod(Target, "Copied", ("mod.ini", "x"));

        foreach (string target in new[] { Target, Path.Combine(copied, "Nested") })
        {
            var error = Assert.Throws<InvalidOperationException>(() => Create(target));
            Assert.Equal(InstallTransactionErrorKind.TargetOutsideTargetRoot, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(Backups));
    }

    [Fact]
    public void Rollback_DuplicateTargetsAreRejected()
    {
        string target = Path.Combine(Target, "A");
        AssertRollbackRejected<InvalidDataException>(Manifest(Entry(target, existed: false), Entry(target, existed: false)), InstallTransactionErrorKind.DuplicateTargets);
    }

    [Fact]
    public void Rollback_AFileInPlaceOfATargetIsRejected()
    {
        string target = Path.Combine(Target, "A");
        File.WriteAllText(target, "file");

        AssertRollbackRejected<IOException>(Manifest(Entry(target, existed: false)), InstallTransactionErrorKind.TargetOccupiedByFile);

        Assert.Equal("file", File.ReadAllText(target));
    }

    [Fact]
    public void Rollback_MissingBackupCopyIsRejected()
    {
        AssertRollbackRejected<DirectoryNotFoundException>(
            Manifest(Entry(Path.Combine(Target, "A"), existed: true, backup: Path.Combine("files", "0000"))),
            InstallTransactionErrorKind.BackupIncomplete);
    }

    [Fact]
    public void Rollback_EntryWithoutBackupOrLinkIsInvalid()
    {
        AssertRollbackRejected<InvalidDataException>(
            Manifest(Entry(Path.Combine(Target, "A"), existed: true)),
            InstallTransactionErrorKind.ManifestInvalid);
    }

    [Fact]
    public void Rollback_LinkTargetOutsideTheRepositoryIsRejected()
    {
        string foreign = WriteMod(_root, "Foreign", ("mod.ini", "x"));
        AssertRollbackRejected<InvalidDataException>(
            Manifest(Entry(Path.Combine(Target, "A"), existed: true, linkTarget: foreign)),
            InstallTransactionErrorKind.InvalidLinkTarget);
    }

    [Fact]
    public void Rollback_LeavesNoStagingOrDisplacedFoldersBehind()
    {
        string copied = WriteMod(Target, "Copied", ("mod.ini", "original"));
        string path = Create(copied, Path.Combine(Target, "New"));
        File.WriteAllText(Path.Combine(copied, "mod.ini"), "changed");
        WriteMod(Target, "New", ("mod.ini", "new"));

        Rollback(path);

        Assert.Empty(Directory.GetFileSystemEntries(Target, ".*"));
    }

    // Core review of c11cd84, finding 08: staging the second backup failed on a locked file and left the first
    // staging folder (and a copied INI) in the loader folder.
    [Fact]
    public void Rollback_AStagingCopyThatFailsLeavesNoStagingFolders()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string path = Create(a, b);
        File.WriteAllText(Path.Combine(a, "mod.ini"), "current a");
        File.WriteAllText(Path.Combine(b, "mod.ini"), "current b");

        using (new FileStream(Path.Combine(path, "files", "0001", "mod.ini"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Rollback(path));
        }

        Assert.Empty(Directory.GetFileSystemEntries(Target, ".*"));
        Assert.Equal("current a", File.ReadAllText(Path.Combine(a, "mod.ini")));
        Assert.Equal("current b", File.ReadAllText(Path.Combine(b, "mod.ini")));
    }

    // Core review of c11cd84, finding 07, its own case: B's backup holds a read-only file and C is in use. Undoing the
    // swaps used to stop at B, leaving A and B in their backup state.
    [Fact]
    public void Rollback_AFailedSwapPutsEveryFolderBackEvenWithReadOnlyFiles()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string c = WriteMod(Target, "C", ("mod.ini", "old c"));
        File.SetAttributes(Path.Combine(b, "mod.ini"), FileAttributes.ReadOnly);
        string path = Create(a, b, c);
        File.SetAttributes(Path.Combine(b, "mod.ini"), FileAttributes.Normal);
        foreach (string mod in new[] { a, b, c }) File.WriteAllText(Path.Combine(mod, "mod.ini"), "current " + Path.GetFileName(mod));

        using (new FileStream(Path.Combine(c, "mod.ini"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception error = Assert.ThrowsAny<Exception>(() => Rollback(path));
            Assert.Null(ErrorTags.KindOf<InstallTransactionErrorKind>(error));
            Assert.Empty(ModInstallTransactions.UnrestoredTargets(error));
        }

        foreach (string mod in new[] { a, b, c })
            Assert.Equal("current " + Path.GetFileName(mod), File.ReadAllText(Path.Combine(mod, "mod.ini")));
        Assert.Empty(Directory.GetFileSystemEntries(Target, ".*"));
    }

    // Pre-release review (P1-3): when a rollback fails, what it already restored is taken away again. Another program
    // replaces the restored B right before that: the folder now at B is not deleted (it was checked where it stood,
    // then deleted by path before); it stays at B, and the error names B.
    [Fact]
    public void Rollback_TakingBackARestoredFolderNeverDeletesOneSwappedInMeanwhile()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string c = WriteMod(Target, "C", ("mod.ini", "old c"));
        string path = Create(a, b, c);
        foreach (string mod in new[] { a, b, c }) File.WriteAllText(Path.Combine(mod, "mod.ini"), "current " + Path.GetFileName(mod));
        void SwapB()
        {
            SafeDirectoryTree.Delete(b);
            WriteMod(Target, "B", ("swapped.ini", "another program's folder"));
        }

        IOException error;
        using (new FileStream(Path.Combine(c, "mod.ini"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            error = Assert.ThrowsAny<IOException>(() => ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source, null,
                folder =>
                {
                    // Where the old code deleted B by its path, right after checking it there.
                    if (string.Equals(folder, b, StringComparison.OrdinalIgnoreCase)) SwapB();
                    SafeDirectoryTree.Delete(folder);
                },
                (from, to) =>
                {
                    // Where the new code moves B aside to check it.
                    if (string.Equals(from, b, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(to).StartsWith("DISABLED .B.reverted-", StringComparison.Ordinal))
                        SwapB();
                    Directory.Move(from, to);
                }));
        }

        Assert.Equal("another program's folder", File.ReadAllText(Path.Combine(b, "swapped.ini")));
        Assert.Contains(Path.GetFullPath(b), ModInstallTransactions.UnrestoredTargets(error), StringComparer.OrdinalIgnoreCase);
        Assert.Equal("current A", File.ReadAllText(Path.Combine(a, "mod.ini")));
        Assert.Equal("current C", File.ReadAllText(Path.Combine(c, "mod.ini")));
    }

    [Fact]
    public void Rollback_WhenAFolderCannotBePutBackTheOthersStillAreAndTheErrorSaysWhereItsContentIs()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string c = WriteMod(Target, "C", ("mod.ini", "old c"));
        string path = Create(a, b, c);
        foreach (string mod in new[] { a, b, c }) File.WriteAllText(Path.Combine(mod, "mod.ini"), "current " + Path.GetFileName(mod));

        IOException error;
        using (new FileStream(Path.Combine(c, "mod.ini"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            // B is in use: the restored B cannot be moved aside to be taken away (pre-release review: the restored folder
            // is moved aside and checked before it is deleted, and a folder in use refuses the move).
            error = Assert.Throws<IOException>(() => ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source, null,
                SafeDirectoryTree.Delete,
                (from, to) =>
                {
                    if (string.Equals(from, b, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(to).StartsWith("DISABLED .B.reverted-", StringComparison.Ordinal))
                        throw new UnauthorizedAccessException("B is in use");
                    Directory.Move(from, to);
                }));
        }

        Assert.Equal(InstallTransactionErrorKind.RollbackIncomplete, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.NotNull(error.InnerException);
        string detail = Assert.IsType<string>(ErrorTags.DetailOf(error));
        string displaced = Assert.Single(Directory.GetDirectories(Target, "DISABLED .B.previous-*"));
        Assert.Contains(b, detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(displaced, detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("current B", File.ReadAllText(Path.Combine(displaced, "mod.ini")));
        Assert.Equal("old b", File.ReadAllText(Path.Combine(b, "mod.ini")));
        Assert.Equal("current A", File.ReadAllText(Path.Combine(a, "mod.ini")));
        Assert.Equal("current C", File.ReadAllText(Path.Combine(c, "mod.ini")));
        Assert.Empty(Directory.GetDirectories(Target, ".*.restore-*"));
        // PR #200 re-check: only B is in neither state, and the error names it for the copy records. PR #200 eighth
        // review: A and C are not named, yet they are where the failed change left them, not as before it. The error
        // never says which folders are as before the change, so a caller marks every folder it touched.
        Assert.Equal([b], ModInstallTransactions.UnrestoredTargets(error));
        Assert.Equal([b], ModInstallTransactions.UnrestoredTargets(new IOException("localized", error)));
    }

    // PR #192 re-check: B's current folder was set aside, then moving its backup in failed. B was not yet counted
    // as switched, so when putting it back failed too, or another folder had taken its place, nobody said where
    // B's content was, and the error of putting it back hid the original one.
    [Theory]
    [InlineData("put back")]
    [InlineData("cannot put back")]
    [InlineData("target taken")]
    public void Rollback_AFolderHalfwayThroughTheSwapIsPutBackOrReportedWithItsLocation(string scenario)
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string path = Create(a, b);
        foreach (string mod in new[] { a, b }) File.WriteAllText(Path.Combine(mod, "mod.ini"), "current " + Path.GetFileName(mod));
        var original = new IOException("backup of B cannot be moved in");

        void Move(string from, string to)
        {
            bool intoB = string.Equals(to, b, StringComparison.OrdinalIgnoreCase);
            if (intoB && Path.GetFileName(from).StartsWith(".B.restore-", StringComparison.Ordinal))
            {
                if (scenario == "target taken") WriteMod(Target, "B", ("other.ini", "someone else"));
                throw original;
            }
            if (intoB && scenario == "cannot put back") throw new UnauthorizedAccessException("B cannot be put back");
            Directory.Move(from, to);
        }

        Exception error = Assert.ThrowsAny<Exception>(() => ModInstallTransactions.Rollback(
            path, ModInstallTransactions.ReadManifest(path), Target, Source, null, SafeDirectoryTree.Delete, Move));

        Assert.Equal("current A", File.ReadAllText(Path.Combine(a, "mod.ini")));
        Assert.Empty(Directory.GetDirectories(Target, ".*.restore-*"));
        if (scenario == "put back")
        {
            Assert.Same(original, error);
            Assert.Empty(ModInstallTransactions.UnrestoredTargets(error));
            Assert.Equal("current B", File.ReadAllText(Path.Combine(b, "mod.ini")));
            Assert.Empty(Directory.GetFileSystemEntries(Target, ".*"));
            return;
        }

        Assert.Equal(InstallTransactionErrorKind.RollbackIncomplete, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Same(original, error.InnerException);
        string displaced = Assert.Single(Directory.GetDirectories(Target, "DISABLED .B.previous-*"));
        Assert.Equal("current B", File.ReadAllText(Path.Combine(displaced, "mod.ini")));
        string detail = Assert.IsType<string>(ErrorTags.DetailOf(error));
        Assert.Contains(b + " <- " + displaced, detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([b], ModInstallTransactions.UnrestoredTargets(error));
        if (scenario == "target taken") Assert.Equal("someone else", File.ReadAllText(Path.Combine(b, "other.ini")));
    }

    // PR #200 re-check: an undo the user asks for later removed whatever was at the target, also a folder put there
    // after the install. Such a folder is now found and kept beside it under a name the loader skips.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManualUndo_KeepsAFolderPutThereAfterTheInstallAndRemovesOnlyWhatTheInstallLeft(bool existedBefore)
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = Path.Combine(Target, "B");
        if (existedBefore) WriteMod(Target, "B", ("mod.ini", "old b"));
        string path = Create(a, b);
        File.WriteAllText(Path.Combine(a, "mod.ini"), "installed a");
        WriteMod(Target, "B", ("mod.ini", "installed b"));
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);
        ModInstallTransactions.RecordCommitted(path, transaction);
        Assert.Empty(ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));

        Directory.Delete(b, recursive: true);
        WriteMod(Target, "B", ("other.ini", "the user's own"));
        IReadOnlyList<string> changed = ModInstallTransactions.FoldersChangedSinceCommit(path, transaction);
        Assert.Equal([Path.GetFullPath(b)], changed);

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, transaction, Target, Source, keepFolders: changed);

        Assert.Equal("old a", File.ReadAllText(Path.Combine(a, "mod.ini")));
        if (existedBefore) Assert.Equal("old b", File.ReadAllText(Path.Combine(b, "mod.ini")));
        else Assert.False(Directory.Exists(b));
        string keptB = Assert.Single(kept);
        Assert.StartsWith("DISABLED B (undo ", Path.GetFileName(keptB), StringComparison.Ordinal);
        Assert.Equal("the user's own", File.ReadAllText(Path.Combine(keptB, "other.ini")));
        Assert.Empty(Directory.GetDirectories(Target, ".*"));
    }

    [Fact]
    public void FoldersChangedSinceCommit_AnEditAFileAndABackupWithoutTheNoteCountAsChanged()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string gone = Path.Combine(Target, "Gone");
        string path = Create(a, gone);
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);

        // A backup from before this version: what is there now cannot be told from what the install left.
        Assert.Equal([Path.GetFullPath(a)], ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));

        ModInstallTransactions.RecordCommitted(path, transaction);
        Assert.Empty(ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));
        File.WriteAllText(Path.Combine(a, "mod.ini"), "edited later");
        Assert.Equal([Path.GetFullPath(a)], ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));

        File.WriteAllText(Path.Combine(path, ModInstallTransactions.CommittedFileName), "not json");
        Assert.Equal([Path.GetFullPath(a)], ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));
        Assert.Equal(ModInstallTransactions.StateOf(gone), ModInstallTransactions.StateOf(Path.Combine(Target, "Other")));
        Assert.NotEqual(ModInstallTransactions.StateOf(a), ModInstallTransactions.StateOf(Path.Combine(Target, "Other")));
    }

    // PR #200 fourth review, item 2: the folders to keep were worked out once, before the confirmation, and a folder
    // was compared by names, sizes and times only. The undo now checks each folder by content right before it is moved
    // aside, and keeps one changed meanwhile, even with the same size and time.
    [Fact]
    public void ManualUndo_KeepsAFolderChangedAfterTheCheckEvenWithTheSameSizeAndTime()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string path = Create(a);
        File.WriteAllText(Path.Combine(a, "mod.ini"), "installed");
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);
        ModInstallTransactions.RecordCommitted(path, transaction);
        Assert.Empty(ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));

        // Changed after the check the confirmation showed: same length, same write time.
        string ini = Path.Combine(a, "mod.ini");
        DateTime written = File.GetLastWriteTimeUtc(ini);
        long length = new FileInfo(ini).Length;
        File.WriteAllText(ini, "user edit");
        File.SetLastWriteTimeUtc(ini, written);
        Assert.Equal(length, new FileInfo(ini).Length);
        Assert.Equal(written, File.GetLastWriteTimeUtc(ini));

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, transaction, Target, Source, keepFolders: [], keepUnlessAsCommitted: true);

        Assert.Equal("old a", File.ReadAllText(ini));
        string keptA = Assert.Single(kept);
        Assert.Equal("user edit", File.ReadAllText(Path.Combine(keptA, "mod.ini")));
    }

    [Fact]
    public void ManualUndo_WithoutTheNoteKeepsEveryFolderThere()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string path = Create(a);
        File.WriteAllText(Path.Combine(a, "mod.ini"), "installed");

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source, keepUnlessAsCommitted: true);

        Assert.Equal("old a", File.ReadAllText(Path.Combine(a, "mod.ini")));
        Assert.Equal("installed", File.ReadAllText(Path.Combine(Assert.Single(kept), "mod.ini")));
    }

    // PR #200 fifth review: a file written into the folder while it was read before the move is found once the folder
    // is aside, and the folder is kept rather than removed.
    [Fact]
    public void ManualUndo_AFileWrittenWhileTheFolderWasReadKeepsIt()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string path = Create(a);
        File.WriteAllText(Path.Combine(a, "mod.ini"), "installed");
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);
        ModInstallTransactions.RecordCommitted(path, transaction);

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, transaction, Target, Source, null, SafeDirectoryTree.Delete,
            (from, to) =>
            {
                Directory.Move(from, to);
                if (Path.GetFileName(to).Contains(".previous-", StringComparison.Ordinal)) File.WriteAllText(Path.Combine(to, "late.ini"), "late");
            },
            keepUnlessAsCommitted: true);

        Assert.Equal("old a", File.ReadAllText(Path.Combine(a, "mod.ini")));
        string keptA = Assert.Single(kept);
        Assert.StartsWith("DISABLED A (undo ", Path.GetFileName(keptA), StringComparison.Ordinal);
        Assert.Equal("late", File.ReadAllText(Path.Combine(keptA, "late.ini")));
        Assert.Empty(Directory.GetDirectories(Target, ".*"));
    }

    // PR #200 fifth review: a folder the stopped change never touched is not checked either, so one occupied by a file
    // now does not stop the touched folders being put back.
    [Fact]
    public void Rollback_AnUntouchedTargetDoesNotStopTheTouchedOnes()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string path = Create(a, b);
        File.WriteAllText(Path.Combine(a, "mod.ini"), "half written");
        Directory.Delete(b, recursive: true);
        File.WriteAllText(b, "a file the user put there");

        ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source, onlyTargets: [a]);

        Assert.Equal("old a", File.ReadAllText(Path.Combine(a, "mod.ini")));
        Assert.Equal("a file the user put there", File.ReadAllText(b));
    }

    // PR #200 sixth review: a combination restore removed A to put B under the same name; before B was put there, the
    // user put a folder of their own there, so B was refused. The rollback keeps the user's folder (under a name the
    // loader skips) and puts A back, since the change expected nothing there.
    [Fact]
    public void Rollback_AFolderPutWhereTheChangeLeftNothingIsKept()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "A"));
        string path = Create(x);
        Directory.Delete(x, recursive: true);
        WriteMod(Target, "X", ("user.ini", "the user's own"));

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source,
            onlyTargets: [x], expectedStates: new Dictionary<string, string> { [x] = ModInstallTransactions.AbsentState });

        Assert.Equal("A", File.ReadAllText(Path.Combine(x, "mod.ini")));
        string keptX = Assert.Single(kept);
        Assert.StartsWith("DISABLED X (undo ", Path.GetFileName(keptX), StringComparison.Ordinal);
        Assert.Equal("the user's own", File.ReadAllText(Path.Combine(keptX, "user.ini")));
        Assert.Empty(Directory.GetDirectories(Target, ".*"));
    }

    // The ordinary failure: the change removed A and placed B, then a later step failed. B is what it placed, so B goes
    // and A comes back; nothing is kept.
    [Fact]
    public void Rollback_WhatTheChangePlacedIsRemovedAndTheOldFolderPutBack()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "A"));
        string path = Create(x);
        Directory.Delete(x, recursive: true);
        WriteMod(Target, "X", ("mod.ini", "B"));
        string placed = ModInstallTransactions.StateOf(x);

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source,
            onlyTargets: [x], expectedStates: new Dictionary<string, string> { [x] = placed });

        Assert.Empty(kept);
        Assert.Equal("A", File.ReadAllText(Path.Combine(x, "mod.ini")));
        Assert.Equal(["X"], Directory.GetDirectories(Target).Select(Path.GetFileName));
    }

    // A touched folder the change left no state for (its removal failed partway) is kept too, not deleted.
    [Fact]
    public void Rollback_ATouchedFolderWithoutAnExpectedStateIsKept()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "A"), ("more.ini", "a"));
        string path = Create(x);
        File.Delete(Path.Combine(x, "mod.ini"));

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source,
            onlyTargets: [x], expectedStates: new Dictionary<string, string>());

        Assert.Equal("A", File.ReadAllText(Path.Combine(x, "mod.ini")));
        Assert.Equal("a", File.ReadAllText(Path.Combine(Assert.Single(kept), "more.ini")));
    }

    // PR #200 sixth review: an undo of two folders. A was absent before the install, so the undo moves the installed A
    // aside and leaves the place empty; then B fails. Meanwhile the user put a folder at A. Putting back must not remove
    // it: A's installed copy stays aside, and the error names it.
    [Fact]
    public void ManualUndo_PuttingBackLeavesAFolderPutWhereTheUndoLeftNothing()
    {
        string a = Path.Combine(Target, "A");
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string path = Create(a, b);
        WriteMod(Target, "A", ("mod.ini", "installed a"));
        File.WriteAllText(Path.Combine(b, "mod.ini"), "installed b");

        var error = Assert.ThrowsAny<IOException>(() => ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source,
            null, SafeDirectoryTree.Delete, (from, to) =>
            {
                if (Path.GetFileName(from).StartsWith(".B.restore-", StringComparison.Ordinal))
                {
                    WriteMod(Target, "A", ("user.ini", "the user's own"));
                    throw new IOException("locked");
                }
                Directory.Move(from, to);
            }));

        Assert.Equal(InstallTransactionErrorKind.RollbackIncomplete, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Equal([Path.GetFullPath(a)], ModInstallTransactions.UnrestoredTargets(error));
        Assert.Equal("the user's own", File.ReadAllText(Path.Combine(a, "user.ini")));
        string aside = Assert.Single(Directory.GetDirectories(Target, "DISABLED .A.previous-*"));
        Assert.Equal("installed a", File.ReadAllText(Path.Combine(aside, "mod.ini")));
        Assert.Equal("installed b", File.ReadAllText(Path.Combine(b, "mod.ini")));
    }

    // PR #200 seventh review (report P1-02): a restore removed X and committed; before the commit another program put a
    // folder at X. The note of what the change left now comes from what it did (X absent), not from reading X, so a
    // later undo keeps that folder instead of taking it for the change's own and removing it.
    [Fact]
    public void Commit_NotesWhatTheChangeDidNotWhatIsThere()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "A"));
        string path = Create(x);
        Directory.Delete(x, recursive: true);
        WriteMod(Target, "X", ("user.ini", "the user's own"));
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);

        ModInstallTransactions.RecordCommitted(path, transaction, new Dictionary<string, string> { [x] = ModInstallTransactions.AbsentState });

        Assert.Equal([Path.GetFullPath(x)], ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));
        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, transaction, Target, Source, keepUnlessAsCommitted: true);
        Assert.Equal("A", File.ReadAllText(Path.Combine(x, "mod.ini")));
        Assert.Equal("the user's own", File.ReadAllText(Path.Combine(Assert.Single(kept), "user.ini")));
    }

    // The ordinary case still works: the change placed a copy, noted by its staged content; the undo removes it and
    // puts the old folder back. A target the change did not touch is noted as its backup holds it.
    [Fact]
    public void Commit_ACopyNotedByItsStagedContentIsUndoneNormally()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "A"));
        string untouched = WriteMod(Target, "Y", ("mod.ini", "Y"));
        string path = Create(x, untouched);
        string staging = WriteMod(Target, ".X.install-test", ("mod.ini", "B"));
        string staged = ModInstallTransactions.StateOf(staging);
        Directory.Delete(x, recursive: true);
        Directory.Move(staging, x);
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);

        ModInstallTransactions.RecordCommitted(path, transaction, new Dictionary<string, string> { [x] = staged });

        Assert.Empty(ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));
        Assert.Empty(ModInstallTransactions.Rollback(path, transaction, Target, Source, keepUnlessAsCommitted: true));
        Assert.Equal("A", File.ReadAllText(Path.Combine(x, "mod.ini")));
        Assert.Equal("Y", File.ReadAllText(Path.Combine(untouched, "mod.ini")));
        Assert.Equal(["X", "Y"], Directory.GetDirectories(Target).Select(Path.GetFileName).Order());
    }

    // A link is noted by the target the change gave it, which is what reading the link gives.
    [Fact]
    public void LinkState_IsWhatTheLinkReadsAs()
    {
        string mod = WriteMod(Source, "Mod", ("mod.ini", "m"));
        string link = Path.Combine(Target, "Mod");
        DirectoryLinkDeployment.CreateJunction(link, mod);
        try { Assert.Equal(ModInstallTransactions.LinkState(mod), ModInstallTransactions.StateOf(link)); }
        finally { DirectoryLinkDeployment.RemoveLink(link); }
    }

    // Report P2-05: a Mod folder with a link inside cannot be read without following the link. It counts as unknown
    // (kept), and the undo of the other folders goes on instead of stopping.
    [Fact]
    public void ManualUndo_AFolderWithALinkInsideIsKeptAndTheOthersGoOn()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "old x"));
        string y = WriteMod(Target, "Y", ("mod.ini", "old y"));
        string path = Create(x, y);
        File.WriteAllText(Path.Combine(x, "mod.ini"), "installed x");
        File.WriteAllText(Path.Combine(y, "mod.ini"), "installed y");
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);
        ModInstallTransactions.RecordCommitted(path, transaction);
        string inner = Path.Combine(x, "inner");
        DirectoryLinkDeployment.CreateJunction(inner, WriteMod(Source, "Elsewhere", ("a.ini", "a")));
        try
        {
            Assert.StartsWith("unreadable:", ModInstallTransactions.StateOf(x), StringComparison.Ordinal);
            Assert.Equal([Path.GetFullPath(x)], ModInstallTransactions.FoldersChangedSinceCommit(path, transaction));

            IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, transaction, Target, Source, keepUnlessAsCommitted: true);

            Assert.Equal("old x", File.ReadAllText(Path.Combine(x, "mod.ini")));
            Assert.Equal("old y", File.ReadAllText(Path.Combine(y, "mod.ini")));
            string keptX = Assert.Single(kept);
            Assert.True(DirectoryLinkDeployment.IsDirectoryLink(Path.Combine(keptX, "inner")));
            DirectoryLinkDeployment.RemoveLink(Path.Combine(keptX, "inner"));
        }
        finally
        {
            if (Directory.Exists(inner)) DirectoryLinkDeployment.RemoveLink(inner);
        }
        Assert.Equal("a", File.ReadAllText(Path.Combine(Source, "Elsewhere", "a.ini")));
    }

    // Report P2-06: when the folder set aside cannot be renamed to its kept name, what is left already has a name the
    // loader skips, and the result names that place.
    [Fact]
    public void ManualUndo_AFolderThatCannotBeRenamedIsStillSkippedByTheLoader()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "old x"));
        string path = Create(x);
        File.WriteAllText(Path.Combine(x, "mod.ini"), "installed");
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(path);
        ModInstallTransactions.RecordCommitted(path, transaction);

        IReadOnlyList<string> kept = ModInstallTransactions.Rollback(path, transaction, Target, Source, null, SafeDirectoryTree.Delete,
            (from, to) =>
            {
                if (Path.GetFileName(to).StartsWith("DISABLED X (undo ", StringComparison.Ordinal)) throw new IOException("locked");
                Directory.Move(from, to);
                if (Path.GetFileName(to).Contains(".previous-", StringComparison.Ordinal)) File.WriteAllText(Path.Combine(to, "late.ini"), "late");
            },
            keepUnlessAsCommitted: true);

        string left = Assert.Single(kept);
        Assert.StartsWith("DISABLED ", Path.GetFileName(left), StringComparison.Ordinal);
        Assert.Equal("late", File.ReadAllText(Path.Combine(left, "late.ini")));
        Assert.Equal("old x", File.ReadAllText(Path.Combine(x, "mod.ini")));
    }

    // PR #200 fourth review, item 1: a change stopped partway puts back only the folders it touched; another one in the
    // backup, changed by the user since the backup was taken, stays as it is.
    [Fact]
    public void Rollback_OnlyTheTouchedFoldersArePutBack()
    {
        string a = WriteMod(Target, "A", ("mod.ini", "old a"));
        string b = WriteMod(Target, "B", ("mod.ini", "old b"));
        string path = Create(a, b);
        File.WriteAllText(Path.Combine(a, "mod.ini"), "half written");
        File.WriteAllText(Path.Combine(b, "mod.ini"), "the user's since");

        ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source, onlyTargets: [a]);

        Assert.Equal("old a", File.ReadAllText(Path.Combine(a, "mod.ini")));
        Assert.Equal("the user's since", File.ReadAllText(Path.Combine(b, "mod.ini")));
        Assert.Empty(Directory.GetDirectories(Target, ".*"));
    }

    private void AssertRollbackRejected<TException>(ModInstallTransaction transaction, InstallTransactionErrorKind kind)
        where TException : Exception
    {
        string path = WriteManifest(transaction);
        string[] before = Directory.GetFileSystemEntries(Target);

        var error = Assert.ThrowsAny<TException>(() => ModInstallTransactions.Rollback(path, transaction, Target, Source));

        Assert.Equal(kind, ErrorTags.KindOf<InstallTransactionErrorKind>(error));
        Assert.Equal(before, Directory.GetFileSystemEntries(Target));
    }

    // PR #200 ninth review: a removal deletes only what the backup holds. Unchanged since the backup: removed, and
    // nothing is left beside it.
    [Fact]
    public void RemoveAsBackedUp_AFolderAsBackedUpIsRemoved()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "backed up"));
        string path = Create(x);

        TargetRemoval removal = ModInstallTransactions.RemoveAsBackedUp(path, x);

        Assert.Equal(new TargetRemoval(true, null), removal);
        Assert.Empty(Directory.GetFileSystemEntries(Target));
    }

    // Changed after the backup (a file added the backup does not have): nothing is deleted, and the folder is at the
    // target again with what was added.
    [Fact]
    public void RemoveAsBackedUp_AFolderChangedAfterTheBackupIsPutBackNotDeleted()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "backed up"));
        string path = Create(x);
        File.WriteAllText(Path.Combine(x, "new.ini"), "in no backup");

        TargetRemoval removal = ModInstallTransactions.RemoveAsBackedUp(path, x);

        // PR #200 eleventh review: back at the target, yet not what the backup holds, and the result says so; the
        // caller marks it for review instead of keeping the record from before.
        Assert.Equal(new TargetRemoval(false, null, NotAsBackedUp: true), removal);
        Assert.False(removal.LeftAside);
        Assert.Equal("in no backup", File.ReadAllText(Path.Combine(x, "new.ini")));
        Assert.Equal(["X"], Directory.GetFileSystemEntries(Target).Select(Path.GetFileName));
    }

    // Changed, and it cannot be moved back: it stays under a name the loader skips, and the result says where.
    [Fact]
    public void RemoveAsBackedUp_AChangedFolderThatCannotBeMovedBackStaysSkippedAndSaysWhere()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "backed up"));
        string path = Create(x);
        File.WriteAllText(Path.Combine(x, "mod.ini"), "edited after the backup");

        TargetRemoval removal = ModInstallTransactions.RemoveAsBackedUp(path, x, null, (from, to) =>
        {
            if (string.Equals(to, Path.GetFullPath(x), StringComparison.OrdinalIgnoreCase)) throw new IOException("locked");
            Directory.Move(from, to);
        });

        Assert.False(removal.Removed);
        Assert.True(removal.NotAsBackedUp);
        Assert.True(removal.LeftAside);
        string left = Assert.IsType<string>(removal.LeftAt);
        Assert.StartsWith("DISABLED .X.removed-", Path.GetFileName(left), StringComparison.Ordinal);
        Assert.Equal("edited after the backup", File.ReadAllText(Path.Combine(left, "mod.ini")));
        Assert.False(Directory.Exists(x));
    }

    // A link holds no content: it is removed as it is, and what it points to stays.
    [Fact]
    public void RemoveAsBackedUp_ALinkIsRemovedAndItsModStays()
    {
        string mod = WriteMod(Source, "Mod", ("mod.ini", "m"));
        string link = Path.Combine(Target, "Mod");
        DirectoryLinkDeployment.CreateJunction(link, mod);
        string path = Create(link);

        // PR #200 tenth review: a link is removed as a link, never by the recursive delete.
        Assert.Equal(new TargetRemoval(true, null), ModInstallTransactions.RemoveAsBackedUp(path, link,
            folder => throw new InvalidOperationException("the recursive delete ran for " + folder)));
        Assert.False(Directory.Exists(link));
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Assert.Equal("m", File.ReadAllText(Path.Combine(mod, "mod.ini")));
    }

    // PR #200 tenth review: a link is checked against the backup too. The backup holds a link to one Mod; the target
    // is now a link to another, or a folder: neither is removed, and each is at the target again.
    [Theory]
    [InlineData("another link")]
    [InlineData("a folder")]
    public void RemoveAsBackedUp_ALinkIsRemovedOnlyAsTheBackupHoldsIt(string now)
    {
        string mod = WriteMod(Source, "Mod", ("mod.ini", "m"));
        string other = WriteMod(Source, "Other", ("mod.ini", "o"));
        string link = Path.Combine(Target, "Mod");
        DirectoryLinkDeployment.CreateJunction(link, mod);
        string path = Create(link);
        DirectoryLinkDeployment.RemoveLink(link);
        if (now == "another link") DirectoryLinkDeployment.CreateJunction(link, other);
        else WriteMod(Target, "Mod", ("user.ini", "the user's own"));
        try
        {
            Assert.Equal(new TargetRemoval(false, null, NotAsBackedUp: true), ModInstallTransactions.RemoveAsBackedUp(path, link));

            if (now == "another link") Assert.Equal(ModInstallTransactions.LinkState(other), ModInstallTransactions.StateOf(link));
            else Assert.Equal("the user's own", File.ReadAllText(Path.Combine(link, "user.ini")));
            Assert.Equal(["Mod"], Directory.GetFileSystemEntries(Target).Select(Path.GetFileName));
            Assert.Equal("o", File.ReadAllText(Path.Combine(other, "mod.ini")));
        }
        finally
        {
            if (DirectoryLinkDeployment.IsDirectoryLink(link)) DirectoryLinkDeployment.RemoveLink(link);
        }
    }

    // A folder the change did not back up is never removed by it.
    [Fact]
    public void RemoveAsBackedUp_AFolderOutsideTheBackupIsRefused()
    {
        string x = WriteMod(Target, "X", ("mod.ini", "x"));
        string y = WriteMod(Target, "Y", ("mod.ini", "y"));
        string path = Create(x);

        Assert.Throws<InvalidOperationException>(() => ModInstallTransactions.RemoveAsBackedUp(path, y));
        Assert.Equal("y", File.ReadAllText(Path.Combine(y, "mod.ini")));
    }

    private string Create(params string[] targets) =>
        ModInstallTransactions.Create(Backups, "Install test", "repo-1", Target, Source, targets);

    private void Rollback(string path) =>
        ModInstallTransactions.Rollback(path, ModInstallTransactions.ReadManifest(path), Target, Source);

    private ModInstallTransaction Manifest(params ModInstallBackupEntry[] entries) =>
        new() { Description = "test", RepositoryId = "repo-1", ResolvedTargetRoot = DeploymentPathSeparation.ResolveLinks(Target), Entries = [.. entries] };

    private static ModInstallBackupEntry Entry(string target, bool existed, string backup = "", string? linkTarget = null) =>
        new() { TargetPath = target, ExistedBefore = existed, BackupRelativePath = backup, LinkTarget = linkTarget };

    private string WriteManifest(ModInstallTransaction transaction)
    {
        string path = Path.Combine(Backups, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, ModInstallTransactions.ManifestFileName), JsonSerializer.Serialize(transaction));
        return path;
    }

    private string Link(string link, string target)
    {
        DirectoryLinkDeployment.CreateJunction(link, target);
        _links.Add(link);
        return link;
    }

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
}
