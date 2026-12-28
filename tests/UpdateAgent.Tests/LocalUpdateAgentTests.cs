using System.Diagnostics;
using System.IO.Compression;
using Xunit;

public sealed class LocalUpdateAgentTests
{
    [Fact]
    public void ParseArguments_UsesCaseInsensitiveKeysAndLastValue()
    {
        Dictionary<string, string> result = LocalUpdateAgent.ParseArguments(
            ["--package", "old.zip", "--PACKAGE", "new.zip", "ignored"]);

        Assert.Equal("new.zip", result["package"]);
        Assert.Single(result);
    }

    // Core review of 4.9.0, P2: once the new version had started, a success log that could not be written threw into
    // the rollback, which put the old files back under the running version.
    [Fact]
    public void RecordUpdateSuccess_AFailedLogDoesNotThrowAndOldBackupsAreStillPruned()
    {
        using var directory = new TemporaryDirectory();
        string installRoot = Directory.CreateDirectory(Path.Combine(directory.Path, "install")).FullName;
        Directory.CreateDirectory(Path.Combine(installRoot, "update-success.log"));
        string backupsRoot = Path.Combine(directory.Path, "backups");
        string[] backups = Enumerable.Range(1, 5).Select(index => Directory.CreateDirectory(Path.Combine(backupsRoot, "b" + index)).FullName).ToArray();
        for (int index = 0; index < backups.Length; index++)
            Directory.SetLastWriteTimeUtc(backups[index], new DateTime(2026, 12, 1 + index, 0, 0, 0, DateTimeKind.Utc));

        LocalUpdateAgent.RecordUpdateSuccess(installRoot, Path.Combine(directory.Path, "update.zip"), backupsRoot, backups[0]);

        Assert.True(Directory.Exists(Path.Combine(installRoot, "update-success.log")));
        Assert.Equal(["b1", "b4", "b5"], Directory.GetDirectories(backupsRoot).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void RecordUpdateSuccess_WritesTheLog()
    {
        using var directory = new TemporaryDirectory();
        string installRoot = Directory.CreateDirectory(Path.Combine(directory.Path, "install")).FullName;

        LocalUpdateAgent.RecordUpdateSuccess(installRoot, Path.Combine(directory.Path, "update-4.9.1.zip"), Path.Combine(directory.Path, "none"), "x");

        Assert.EndsWith("update-4.9.1.zip", File.ReadAllText(Path.Combine(installRoot, "update-success.log")));
    }

    [Fact]
    public void NormalizeVersionLabel_ReplacesInvalidFileNameCharacters()
    {
        string result = LocalUpdateAgent.NormalizeVersionLabel(" 3.8:preview ");

        Assert.DoesNotContain(':', result);
        Assert.Equal("3.8-preview", result);
    }

    [Fact]
    public void ExtractZipSafely_ExtractsRegularFiles()
    {
        using var directory = new TemporaryDirectory();
        string archivePath = Path.Combine(directory.Path, "update.zip");
        string destination = Path.Combine(directory.Path, "payload");
        CreateArchive(archivePath, archive => WriteEntry(archive, "WinUI3/app.dll", "payload"));

        LocalUpdateAgent.ExtractZipSafely(archivePath, destination);

        Assert.Equal("payload", File.ReadAllText(Path.Combine(destination, "WinUI3", "app.dll")));
    }

    [Fact]
    public void ExtractZipSafely_CreatesExplicitDirectoryEntries()
    {
        using var directory = new TemporaryDirectory();
        string archivePath = Path.Combine(directory.Path, "update.zip");
        string destination = Path.Combine(directory.Path, "payload");
        CreateArchive(archivePath, archive => archive.CreateEntry("WinUI3/cache/"));

        LocalUpdateAgent.ExtractZipSafely(archivePath, destination);

        Assert.True(Directory.Exists(Path.Combine(destination, "WinUI3", "cache")));
    }

    [Fact]
    public void ExtractZipSafely_RejectsParentTraversal()
    {
        using var directory = new TemporaryDirectory();
        string archivePath = Path.Combine(directory.Path, "update.zip");
        string destination = Path.Combine(directory.Path, "payload");
        string outside = Path.Combine(directory.Path, "outside.txt");
        CreateArchive(archivePath, archive => WriteEntry(archive, "../outside.txt", "unsafe"));

        Assert.Throws<InvalidDataException>(() => LocalUpdateAgent.ExtractZipSafely(archivePath, destination));
        Assert.False(File.Exists(outside));
    }

    [Fact]
    public void ExtractZipSafely_RejectsSymbolicLinks()
    {
        using var directory = new TemporaryDirectory();
        string archivePath = Path.Combine(directory.Path, "update.zip");
        string destination = Path.Combine(directory.Path, "payload");
        CreateArchive(archivePath, archive =>
        {
            ZipArchiveEntry entry = archive.CreateEntry("link");
            entry.ExternalAttributes = (0xA000 | 0x1FF) << 16;
            using var writer = new StreamWriter(entry.Open());
            writer.Write("target");
        });

        Assert.Throws<InvalidDataException>(() => LocalUpdateAgent.ExtractZipSafely(archivePath, destination));
    }

    [Fact]
    public void FindPayloadRoot_FindsNestedReleaseDirectory()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "Integrated_Mod_Manager-v3.8.0");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        File.WriteAllText(Path.Combine(payload, "ModFolderCopier.exe"), "launcher");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "ModFolderCopier.WinUI.exe"), "runtime");

        string result = LocalUpdateAgent.FindPayloadRoot(directory.Path);

        Assert.Equal(payload, result, ignoreCase: true);
    }

    [Fact]
    public void FindPayloadRoot_AcceptsRenamedOfficialLauncher()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "Integrated_Mod_Manager-v3.9.0");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        File.WriteAllText(Path.Combine(payload, "IntegratedModManager.exe"), "launcher");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "ModFolderCopier.WinUI.exe"), "runtime");

        string result = LocalUpdateAgent.FindPayloadRoot(directory.Path);

        Assert.Equal(payload, result, ignoreCase: true);
    }

    [Fact]
    public void FindPayloadRoot_RejectsUnrelatedArchiveContent()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "README.txt"), "not an update");

        Assert.Throws<InvalidDataException>(() => LocalUpdateAgent.FindPayloadRoot(directory.Path));
    }

    [Theory]
    [InlineData("config.ini", true)]
    [InlineData("WinUI3/config.ini", true)]
    [InlineData("WinUI3/cache/app-index.db", true)]
    [InlineData("WinUI3/cache/images/preview.jpg", true)]
    // The embedded GameBanana page's sign-in (issue #129) is user data: an update keeps it.
    [InlineData("WinUI3/cache/gamebanana-webview2/EBWebView/Default/Network/Cookies", true)]
    [InlineData("backups/updates/backup.zip", true)]
    [InlineData("WinUI3/snapshots/user-ini/repo/20261023-120000-a.ini", true)]
    [InlineData("snapshots/a.ini", false)]
    [InlineData("cache/app-index.db", false)]
    [InlineData("WinUI3/cache-old/app-index.db", false)]
    [InlineData("config.ini.bak", false)]
    // External review P2-36: what the app writes beside its settings, and an update download, are never the app's own.
    [InlineData("WinUI3/copy-review-pending.json", true)]
    [InlineData("WinUI3/config.ini.unreadable-20261201-101010000", true)]
    [InlineData("WinUI3/beta-shell.json.tmp-0123456789abcdef0123456789abcdef", true)]
    [InlineData("WinUI3/copy-review-pending.json.tmp-0123456789abcdef0123456789abcdef", true)]
    [InlineData("WinUI3/beta-shell.json.restore-0123456789abcdef0123456789abcdef", true)]
    [InlineData("Integrated_Mod_Manager-v4.9.1.zip.0123456789abcdef0123456789abcdef.download", true)]
    [InlineData("WinUI3/config.ini.example", false)]
    public void IsPreserved_MatchesOnlyConfiguredFilesAndDirectories(string path, bool expected)
    {
        string platformPath = path.Replace('/', Path.DirectorySeparatorChar);

        Assert.Equal(expected, LocalUpdateAgent.IsPreserved(platformPath));
    }

    [Fact]
    public void ReadManagedFileSet_RejectsUnsafeManifestEntry()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, ".managed-files.txt"), "../outside.txt");

        Assert.Throws<InvalidDataException>(() => LocalUpdateAgent.ReadManagedFileSet(directory.Path));
    }

    [Fact]
    public void BuildPayloadManagedFileSet_ExcludesPreservedStateAndIncludesManifest()
    {
        using var directory = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(directory.Path, "WinUI3"));
        File.WriteAllText(Path.Combine(directory.Path, "WinUI3", "app.dll"), "runtime");
        File.WriteAllText(Path.Combine(directory.Path, "config.ini"), "user state");

        HashSet<string> result = LocalUpdateAgent.BuildPayloadManagedFileSet(directory.Path);

        Assert.Contains(Path.Combine("WinUI3", "app.dll"), result);
        Assert.Contains(".managed-files.txt", result);
        Assert.DoesNotContain("config.ini", result);
    }

    [Fact]
    public void GetPathInsideRoot_RejectsRootedAndSiblingPaths()
    {
        using var directory = new TemporaryDirectory();
        string outside = Path.Combine(Path.GetDirectoryName(directory.Path)!, "outside.txt");

        Assert.Throws<InvalidDataException>(() => LocalUpdateAgent.GetPathInsideRoot(directory.Path, outside));
        Assert.Throws<InvalidDataException>(() => LocalUpdateAgent.GetPathInsideRoot(directory.Path, "../outside.txt"));
    }

    [Fact]
    public void GetRelativePath_ReturnsNestedPathAndRejectsOutsideFile()
    {
        using var directory = new TemporaryDirectory();
        string root = Path.Combine(directory.Path, "root");
        string nested = Path.Combine(root, "WinUI3", "app.dll");
        string outside = Path.Combine(directory.Path, "outside.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);

        Assert.Equal(Path.Combine("WinUI3", "app.dll"), LocalUpdateAgent.GetRelativePath(root, nested));
        Assert.Throws<InvalidOperationException>(() => LocalUpdateAgent.GetRelativePath(root, outside));
    }

    [Fact]
    public void PayloadTransaction_RollbackRestoresReplacedFilesAndRemovesCreatedFiles()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        Directory.CreateDirectory(Path.Combine(install, "WinUI3"));
        File.WriteAllText(Path.Combine(payload, "WinUI3", "app.dll"), "new app");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "new.dll"), "new file");
        File.WriteAllText(Path.Combine(install, "WinUI3", "app.dll"), "old app");
        var createdFiles = new List<string>();

        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [], backedUp);
        LocalUpdateAgent.CopyPayload(payload, install, createdFiles);

        Assert.Equal("new app", File.ReadAllText(Path.Combine(install, "WinUI3", "app.dll")));
        Assert.Equal("new file", File.ReadAllText(Path.Combine(install, "WinUI3", "new.dll")));
        Assert.Single(createdFiles);

        LocalUpdateAgent.RollBackFiles(backup, install, createdFiles, backedUp);

        Assert.Equal("old app", File.ReadAllText(Path.Combine(install, "WinUI3", "app.dll")));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "new.dll")));
    }

    // Core review of c11cd84, finding 05: one locked file stopped the rollback, and the updater still said
    // the previous version was restored.
    [Fact]
    public void PayloadTransaction_RollbackContinuesPastALockedFileAndNamesIt()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        Directory.CreateDirectory(Path.Combine(install, "WinUI3"));
        foreach (string name in new[] { "a.dll", "b.dll", "c.dll" })
        {
            File.WriteAllText(Path.Combine(payload, "WinUI3", name), "new " + name);
            File.WriteAllText(Path.Combine(install, "WinUI3", name), "old " + name);
        }
        File.WriteAllText(Path.Combine(payload, "WinUI3", "added.dll"), "new file");
        var createdFiles = new List<string>();
        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [], backedUp);
        LocalUpdateAgent.CopyPayload(payload, install, createdFiles);
        string locked = Path.Combine(install, "WinUI3", "a.dll");

        List<string> unrestored;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            unrestored = LocalUpdateAgent.RollBackFiles(backup, install, createdFiles, backedUp);
        }

        Assert.Contains(unrestored, entry => entry.StartsWith(locked, StringComparison.OrdinalIgnoreCase));
        Assert.Single(unrestored);
        Assert.Equal("new a.dll", File.ReadAllText(locked));
        Assert.Equal("old b.dll", File.ReadAllText(Path.Combine(install, "WinUI3", "b.dll")));
        Assert.Equal("old c.dll", File.ReadAllText(Path.Combine(install, "WinUI3", "c.dll")));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "added.dll")));
        Assert.Equal("old a.dll", File.ReadAllText(Path.Combine(backup, "WinUI3", "a.dll")));

        string message = LocalUpdateAgent.RollbackMessage(true, false, backup, unrestored, "copy failed");
        Assert.DoesNotContain("were restored", message);
        Assert.Contains(backup, message);
        Assert.Contains(locked, message);
        Assert.DoesNotContain("已恢复上一版本", LocalUpdateAgent.RollbackMessage(false, false, backup, unrestored, "copy failed"));
        Assert.Contains("were restored", LocalUpdateAgent.RollbackMessage(true, true, backup, [], "copy failed"));
    }

    [Fact]
    public void PayloadTransaction_RollbackDoesNotReportALockedFileTheUpdateNeverChanged()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(payload);
        Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(payload, "app.dll"), "new");
        File.WriteAllText(Path.Combine(install, "app.dll"), "old");
        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [], backedUp);
        string locked = Path.Combine(install, "app.dll");

        List<string> unrestored;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            // The copy of the new file failed on the lock, so the installed file is still the old one.
            unrestored = LocalUpdateAgent.RollBackFiles(backup, install, [], backedUp);
        }

        Assert.Empty(unrestored);
        Assert.Equal("old", File.ReadAllText(locked));
    }

    // PR #191 re-check: the rollback walked the backup folder, so a backup that had gone missing was simply not
    // there to fail, and an install left half new was reported as restored and started again.
    [Fact]
    public void PayloadTransaction_AMissingBackupIsNamedAndTheRestIsStillRestored()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(payload);
        Directory.CreateDirectory(install);
        foreach (string name in new[] { "launcher.exe", "runtime.dll" })
        {
            File.WriteAllText(Path.Combine(payload, name), "new");
            File.WriteAllText(Path.Combine(install, name), "old");
        }
        var backedUp = new List<string>();
        var createdFiles = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [], backedUp);
        LocalUpdateAgent.CopyPayload(payload, install, createdFiles);
        File.Delete(Path.Combine(backup, "launcher.exe"));

        List<string> unrestored = LocalUpdateAgent.RollBackFiles(backup, install, createdFiles, backedUp);

        string launcher = Path.Combine(install, "launcher.exe");
        Assert.StartsWith(launcher + " (backup missing", Assert.Single(unrestored), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("new", File.ReadAllText(launcher));
        Assert.Equal("old", File.ReadAllText(Path.Combine(install, "runtime.dll")));
    }

    [Fact]
    public void PayloadTransaction_AMissingBackupFolderNamesEveryFileItHeld()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(payload);
        Directory.CreateDirectory(install);
        foreach (string name in new[] { "launcher.exe", "runtime.dll" })
        {
            File.WriteAllText(Path.Combine(payload, name), "new");
            File.WriteAllText(Path.Combine(install, name), "old");
        }
        var backedUp = new List<string>();
        var createdFiles = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [], backedUp);
        LocalUpdateAgent.CopyPayload(payload, install, createdFiles);
        Directory.Move(backup, backup + "-gone");

        List<string> unrestored = LocalUpdateAgent.RollBackFiles(backup, install, createdFiles, backedUp);

        Assert.Equal(2, unrestored.Count);
        Assert.All(unrestored, entry => Assert.Contains("(backup missing", entry, StringComparison.Ordinal));
        Assert.Equal(["launcher.exe", "runtime.dll"], backedUp.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void PayloadTransaction_AFailureBeforeAnyWriteRestoresWithoutComplaint()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(payload);
        Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(payload, "app.dll"), "new");
        File.WriteAllText(Path.Combine(install, "app.dll"), "old");
        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [], backedUp);

        Assert.Empty(LocalUpdateAgent.RollBackFiles(backup, install, [], backedUp));
        Assert.Empty(LocalUpdateAgent.RollBackFiles(string.Empty, install, [], []));
    }

    [Fact]
    public void RollbackMessage_ListsAtMostEightFilesAndCountsTheRest()
    {
        List<string> files = Enumerable.Range(1, 11).Select(index => "file" + index + ".dll").ToList();

        string message = LocalUpdateAgent.RollbackMessage(true, false, "backup", files, "error");

        Assert.Contains("file8.dll", message);
        Assert.DoesNotContain("file9.dll", message);
        Assert.Contains("3 more", message);
    }

    [Fact]
    public void PayloadTransaction_SuccessPreservesConfigurationAndRemovesObsoleteManagedFiles()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        Directory.CreateDirectory(Path.Combine(install, "WinUI3", "cache"));
        File.WriteAllText(Path.Combine(payload, "ModFolderCopier.exe"), "new launcher");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "ModFolderCopier.WinUI.exe"), "new runtime");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "config.ini"), "package config");
        File.WriteAllText(Path.Combine(install, "ModFolderCopier.exe"), "old launcher");
        File.WriteAllText(Path.Combine(install, "WinUI3", "ModFolderCopier.WinUI.exe"), "old runtime");
        File.WriteAllText(Path.Combine(install, "WinUI3", "obsolete.dll"), "obsolete");
        File.WriteAllText(Path.Combine(install, "WinUI3", "config.ini"), "user config");
        File.WriteAllText(Path.Combine(install, "WinUI3", "cache", "page.json"), "user cache");
        File.WriteAllLines(Path.Combine(install, ".managed-files.txt"),
        [
            "ModFolderCopier.exe",
            Path.Combine("WinUI3", "ModFolderCopier.WinUI.exe"),
            Path.Combine("WinUI3", "obsolete.dll"),
            ".managed-files.txt"
        ]);

        HashSet<string> newManagedFiles = LocalUpdateAgent.BuildPayloadManagedFileSet(payload);
        HashSet<string> previousManagedFiles = LocalUpdateAgent.ReadManagedFileSet(install);
        List<string> obsoleteFiles = previousManagedFiles
            .Except(newManagedFiles, StringComparer.OrdinalIgnoreCase)
            .Where(path => !LocalUpdateAgent.IsPreserved(path))
            .ToList();
        var createdFiles = new List<string>();

        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, obsoleteFiles, backedUp);
        LocalUpdateAgent.CopyPayload(payload, install, createdFiles);
        LocalUpdateAgent.DeleteObsoleteManagedFiles(install, obsoleteFiles);
        LocalUpdateAgent.WriteManagedFileSet(install, newManagedFiles, createdFiles);
        LocalUpdateAgent.RestorePreservedConfiguration(backup, install);

        Assert.Equal("new launcher", File.ReadAllText(Path.Combine(install, "ModFolderCopier.exe")));
        Assert.Equal("new runtime", File.ReadAllText(Path.Combine(install, "WinUI3", "ModFolderCopier.WinUI.exe")));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "obsolete.dll")));
        Assert.Equal("user config", File.ReadAllText(Path.Combine(install, "WinUI3", "config.ini")));
        Assert.Equal("user cache", File.ReadAllText(Path.Combine(install, "WinUI3", "cache", "page.json")));
        Assert.Equal(
            newManagedFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase),
            LocalUpdateAgent.ReadManagedFileSet(install).OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void PayloadTransaction_RollbackRestoresDeletedObsoleteFileAndManifest()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string backup = Path.Combine(directory.Path, "backup");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        Directory.CreateDirectory(Path.Combine(install, "WinUI3"));
        File.WriteAllText(Path.Combine(payload, "WinUI3", "new.dll"), "new");
        File.WriteAllText(Path.Combine(install, "WinUI3", "obsolete.dll"), "old obsolete");
        File.WriteAllLines(Path.Combine(install, ".managed-files.txt"),
            [Path.Combine("WinUI3", "obsolete.dll"), ".managed-files.txt"]);
        string obsolete = Path.Combine("WinUI3", "obsolete.dll");
        var createdFiles = new List<string>();

        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [obsolete], backedUp);
        LocalUpdateAgent.CopyPayload(payload, install, createdFiles);
        LocalUpdateAgent.DeleteObsoleteManagedFiles(install, [obsolete]);
        LocalUpdateAgent.WriteManagedFileSet(
            install,
            [Path.Combine("WinUI3", "new.dll"), ".managed-files.txt"],
            createdFiles);

        LocalUpdateAgent.RollBackFiles(backup, install, createdFiles, backedUp);

        Assert.Equal("old obsolete", File.ReadAllText(Path.Combine(install, obsolete)));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "new.dll")));
        Assert.Contains(obsolete, LocalUpdateAgent.ReadManagedFileSet(install));
    }

    [Fact]
    public void ManagedFileOperations_WriteReadAndDeleteOnlyRequestedFiles()
    {
        using var directory = new TemporaryDirectory();
        string install = Path.Combine(directory.Path, "install");
        Directory.CreateDirectory(Path.Combine(install, "WinUI3"));
        File.WriteAllText(Path.Combine(install, "WinUI3", "obsolete.dll"), "old");
        File.WriteAllText(Path.Combine(install, "WinUI3", "keep.dll"), "keep");
        var createdFiles = new List<string>();
        string[] managed = [Path.Combine("WinUI3", "keep.dll"), ".managed-files.txt"];

        LocalUpdateAgent.WriteManagedFileSet(install, managed, createdFiles);
        HashSet<string> restored = LocalUpdateAgent.ReadManagedFileSet(install);
        LocalUpdateAgent.DeleteObsoleteManagedFiles(install, [Path.Combine("WinUI3", "obsolete.dll")]);

        Assert.Equal(managed.OrderBy(path => path), restored.OrderBy(path => path));
        Assert.Contains(Path.Combine(install, ".managed-files.txt"), createdFiles);
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "obsolete.dll")));
        Assert.True(File.Exists(Path.Combine(install, "WinUI3", "keep.dll")));
    }

    [Fact]
    public void RestorePreservedConfiguration_ReplacesOnlyPreservedFiles()
    {
        using var directory = new TemporaryDirectory();
        string backup = Path.Combine(directory.Path, "backup");
        string install = Path.Combine(directory.Path, "install");
        Directory.CreateDirectory(backup);
        Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(backup, "config.ini"), "restored");
        File.WriteAllText(Path.Combine(install, "config.ini"), "changed");

        LocalUpdateAgent.RestorePreservedConfiguration(backup, install);

        Assert.Equal("restored", File.ReadAllText(Path.Combine(install, "config.ini")));
    }

    [Fact]
    public void CopyPayload_DoesNotInstallPackagedUserState()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3", "cache"));
        File.WriteAllText(Path.Combine(payload, "config.ini"), "root config");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "config.ini"), "runtime config");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "cache", "page.json"), "cache");
        File.WriteAllText(Path.Combine(payload, "application.dll"), "application");
        var createdFiles = new List<string>();

        LocalUpdateAgent.CopyPayload(payload, install, createdFiles);

        Assert.True(File.Exists(Path.Combine(install, "application.dll")));
        Assert.False(File.Exists(Path.Combine(install, "config.ini")));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "config.ini")));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "cache", "page.json")));
    }

    [Fact]
    public void ReadManagedFileSet_TreatsForwardSlashManifestsLikePayloadPaths()
    {
        // A "/" manifest used to make every subfolder file look obsolete, deleting it after the copy.
        using var directory = new TemporaryDirectory();
        File.WriteAllLines(Path.Combine(directory.Path, ".managed-files.txt"), ["WinUI3/app.dll", "WinUI3/zh-CN/strings.mui", "IntegratedModManager.exe"]);
        string payload = Path.Combine(directory.Path, "payload");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3", "zh-CN"));
        File.WriteAllText(Path.Combine(payload, "WinUI3", "app.dll"), "new");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "zh-CN", "strings.mui"), "new");
        File.WriteAllText(Path.Combine(payload, "IntegratedModManager.exe"), "new");

        HashSet<string> previous = LocalUpdateAgent.ReadManagedFileSet(directory.Path);

        Assert.Contains(Path.Combine("WinUI3", "app.dll"), previous);
        Assert.Empty(previous.Except(LocalUpdateAgent.BuildPayloadManagedFileSet(payload), StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void LongPath_PrefixesOnlyLongPathsAndRoundTrips()
    {
        string shortPath = @"C:\Games\IMM\WinUI3\app.dll";
        string longLocal = @"C:\" + string.Join(@"\", Enumerable.Repeat("深层 目录 segment", 20)) + @"\app.dll";
        string longUnc = @"\\server\share\" + string.Join(@"\", Enumerable.Repeat("segment", 40)) + @"\app.dll";

        Assert.Equal(shortPath, LocalUpdateAgent.LongPath(shortPath));
        Assert.Equal(@"\\?\" + longLocal, LocalUpdateAgent.LongPath(longLocal));
        Assert.Equal(@"\\?\UNC\server\share\", LocalUpdateAgent.LongPath(longUnc)[..21]);
        Assert.Equal(@"\\?\" + longLocal, LocalUpdateAgent.LongPath(@"\\?\" + longLocal));
        Assert.Equal(longLocal, LocalUpdateAgent.NormalPath(LocalUpdateAgent.LongPath(longLocal)));
        Assert.Equal(longUnc, LocalUpdateAgent.NormalPath(LocalUpdateAgent.LongPath(longUnc)));
    }

    [Fact]
    public void BackupCopyAndRollBack_WorkBeyondMaxPath()
    {
        // Issue #16: deep install folders failed while backing up; keep relative paths normal throughout.
        using var directory = new TemporaryDirectory();
        string deep = Path.Combine(directory.Path, string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat("深层 安装目录 with spaces", 8)));
        string install = Path.Combine(deep, "install");
        string payload = Path.Combine(deep, "payload");
        string backup = Path.Combine(install, "backups", "updates", "20261022-000000-v4.3.1", "files");
        string relative = Path.Combine("WinUI3", "Microsoft.Windows.ApplicationModel.WindowsAppRuntime.Projection.dll");
        Directory.CreateDirectory(Path.Combine(install, "WinUI3"));
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        File.WriteAllText(Path.Combine(install, relative), "old");
        File.WriteAllText(Path.Combine(payload, relative), "new");
        Assert.True(Path.Combine(backup, relative).Length > 300);
        var created = new List<string>();

        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backup, [], backedUp);
        LocalUpdateAgent.CopyPayload(payload, install, created);
        Assert.Equal("new", File.ReadAllText(Path.Combine(install, relative)));
        Assert.Empty(created);

        LocalUpdateAgent.RollBackFiles(backup, install, created, backedUp);
        Assert.Equal("old", File.ReadAllText(Path.Combine(install, relative)));
    }

    private static void CreateArchive(string path, Action<ZipArchive> build)
    {
        using FileStream stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        build(archive);
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }

    // Pre-release review (P1-2): an update cut off partway (power loss, a killed process) left old and new files mixed,
    // because what to put back was written only after the copy. The journal and the marker are on disk before the
    // install changes; the next start puts the install back exactly as it was and removes the marker.
    [Fact]
    public void UpdateCutOffPartway_IsPutBackOnTheNextStart()
    {
        using var directory = new TemporaryDirectory();
        string payload = Path.Combine(directory.Path, "payload");
        string install = Path.Combine(directory.Path, "install");
        string updateBackup = Path.Combine(install, "backups", "updates", "u1");
        string backupFiles = Path.Combine(updateBackup, "files");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        Directory.CreateDirectory(Path.Combine(install, "WinUI3"));
        File.WriteAllText(Path.Combine(payload, "WinUI3", "app.dll"), "new app");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "lib.dll"), "new lib");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "added.dll"), "added");
        File.WriteAllText(Path.Combine(install, "WinUI3", "app.dll"), "old app");
        File.WriteAllText(Path.Combine(install, "WinUI3", "lib.dll"), "old lib");
        File.WriteAllText(Path.Combine(install, ".managed-files.txt"), "WinUI3\\app.dll\nWinUI3\\lib.dll");
        string agent = Path.Combine(directory.Path, "agent.exe");
        File.WriteAllText(agent, "agent");
        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backupFiles, [], backedUp);

        LocalUpdateAgent.BeginUpdateJournal(install, updateBackup, backupFiles, backedUp,
            LocalUpdateAgent.FilesTheUpdateWillCreate(payload, install), agent);
        Assert.True(File.Exists(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName)));
        Assert.Equal("agent", File.ReadAllText(Path.Combine(updateBackup, LocalUpdateAgent.RecoveryAgentName)));
        // Cut off after part of the copy: one file replaced, one added, one still old.
        File.WriteAllText(Path.Combine(install, "WinUI3", "app.dll"), "new app");
        File.WriteAllText(Path.Combine(install, "WinUI3", "added.dll"), "added");

        List<string> left = LocalUpdateAgent.RecoverInterruptedUpdate(install, out string backupFolder);

        Assert.Empty(left);
        Assert.Equal(backupFiles, backupFolder);
        Assert.Equal("old app", File.ReadAllText(Path.Combine(install, "WinUI3", "app.dll")));
        Assert.Equal("old lib", File.ReadAllText(Path.Combine(install, "WinUI3", "lib.dll")));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "added.dll")));
        Assert.False(File.Exists(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName)));
    }

    // Without its journal nothing is changed, the marker stays, and the result says why: the launcher then does not
    // start a possibly mixed install.
    [Fact]
    public void UpdateCutOffPartway_WithoutItsJournalNothingChangesAndTheMarkerStays()
    {
        using var directory = new TemporaryDirectory();
        string install = Directory.CreateDirectory(Path.Combine(directory.Path, "install")).FullName;
        File.WriteAllText(Path.Combine(install, "app.dll"), "new app");
        File.WriteAllText(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName), Path.Combine(directory.Path, "gone"));

        List<string> left = LocalUpdateAgent.RecoverInterruptedUpdate(install, out _);

        Assert.NotEmpty(left);
        Assert.Equal("new app", File.ReadAllText(Path.Combine(install, "app.dll")));
        Assert.True(File.Exists(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName)));
    }

    // An update that finished, or a start with no update cut off, has nothing to recover.
    [Fact]
    public void FinishedUpdate_LeavesNothingToRecover()
    {
        using var directory = new TemporaryDirectory();
        string install = Directory.CreateDirectory(Path.Combine(directory.Path, "install")).FullName;
        string updateBackup = Path.Combine(directory.Path, "u1");
        LocalUpdateAgent.BeginUpdateJournal(install, updateBackup, Path.Combine(updateBackup, "files"), [], [], null);
        LocalUpdateAgent.EndUpdateJournal(install);

        Assert.False(File.Exists(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName)));
        Assert.Empty(LocalUpdateAgent.RecoverInterruptedUpdate(install, out _));
    }

    // Pre-release review of PR #204: a start while an update is still at work found the marker and put files back
    // under the running update. The recovery takes the update's lock first; while the update holds it nothing changes.
    [Fact]
    public void Recovery_WhileAnUpdateHoldsTheLock_ChangesNothing()
    {
        using var directory = new TemporaryDirectory();
        (string install, _) = InstallCutOffPartway(directory.Path);
        using var holder = new LockHolder(install);

        List<string> left = LocalUpdateAgent.RecoverUnderLock(install, TimeSpan.Zero, out _);

        Assert.Single(left);
        Assert.Equal("new app", File.ReadAllText(Path.Combine(install, "WinUI3", "app.dll")));
        Assert.True(File.Exists(Path.Combine(install, "WinUI3", "added.dll")));
        Assert.True(File.Exists(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName)));

        holder.Release();
        Assert.Empty(LocalUpdateAgent.RecoverUnderLock(install, TimeSpan.FromSeconds(5), out _));
        Assert.Equal("old app", File.ReadAllText(Path.Combine(install, "WinUI3", "app.dll")));
    }

    // An update cut off by a killed process leaves its lock behind: that one changes nothing any more, so the
    // recovery takes it over.
    [Fact]
    public void Recovery_TakesOverALockLeftByAnUpdateThatWasKilled()
    {
        using var directory = new TemporaryDirectory();
        (string install, _) = InstallCutOffPartway(directory.Path);
        var thread = new Thread(() => LocalUpdateAgent.TryAcquireUpdateLock(install, TimeSpan.Zero));
        thread.Start();
        thread.Join();

        Assert.Empty(LocalUpdateAgent.RecoverUnderLock(install, TimeSpan.FromSeconds(5), out _));
        Assert.Equal("old app", File.ReadAllText(Path.Combine(install, "WinUI3", "app.dll")));
    }

    // A new update does not start over an earlier one that was cut off: it would replace the only record of what to
    // put back.
    [Fact]
    public void NewUpdate_RefusesWhileAnEarlierOneIsNotPutBack()
    {
        using var directory = new TemporaryDirectory();
        (string install, _) = InstallCutOffPartway(directory.Path);

        Assert.Throws<InvalidOperationException>(() => LocalUpdateAgent.EnsureNoUnfinishedUpdate(install));
        LocalUpdateAgent.RecoverUnderLock(install, TimeSpan.FromSeconds(5), out _);
        LocalUpdateAgent.EnsureNoUnfinishedUpdate(install);
    }

    // The launcher that runs the recovery was overwritten in place, so a cut-off write could leave it unable to
    // start. A file is now never written into: a second name (hard link) for the old file still shows the old
    // content whole, which a write into it would have changed, and the new file takes the name in one step.
    [Fact]
    public void ReplaceFileWhole_NeverWritesIntoTheFileThere()
    {
        using var directory = new TemporaryDirectory();
        string source = Path.Combine(directory.Path, "new.exe");
        string destination = Path.Combine(directory.Path, "IntegratedModManager.exe");
        string oldFileByAnotherName = Path.Combine(directory.Path, "old-file.lnk");
        File.WriteAllText(source, "new launcher");
        File.WriteAllText(destination, "old launcher");
        Assert.True(CreateHardLinkW(oldFileByAnotherName, destination, IntPtr.Zero));

        LocalUpdateAgent.ReplaceFileWhole(source, destination);

        Assert.Equal("old launcher", File.ReadAllText(oldFileByAnotherName));
        Assert.Equal("new launcher", File.ReadAllText(destination));
        Assert.Empty(Directory.GetFiles(directory.Path, "*" + LocalUpdateAgent.ReplacementSuffix));
    }

    // Cut off while a copy was being written beside the launcher: the launcher is still the old one, whole, and the
    // recovery removes the half-written copy.
    [Fact]
    public void Recovery_RemovesACopyThatWasBeingWrittenWhenCutOff()
    {
        using var directory = new TemporaryDirectory();
        (string install, _) = InstallCutOffPartway(directory.Path);
        File.WriteAllText(Path.Combine(install, "IntegratedModManager.exe" + LocalUpdateAgent.ReplacementSuffix), "new laun");

        Assert.Empty(LocalUpdateAgent.RecoverUnderLock(install, TimeSpan.FromSeconds(5), out _));
        Assert.Equal("old launcher", File.ReadAllText(Path.Combine(install, "IntegratedModManager.exe")));
        Assert.Empty(Directory.GetFiles(install, "*" + LocalUpdateAgent.ReplacementSuffix, SearchOption.AllDirectories));
    }

    // PR #204 re-review: the clean-up swept every copy in the install folder, so a rollback could delete one another
    // update was writing. Only copies beside this update's own files go.
    [Fact]
    public void Rollback_LeavesCopiesBesideFilesThatAreNotThisUpdates()
    {
        using var directory = new TemporaryDirectory();
        (string install, _) = InstallCutOffPartway(directory.Path);
        string notOurs = Path.Combine(install, "WinUI3", "other.dll" + LocalUpdateAgent.ReplacementSuffix);
        File.WriteAllText(notOurs, "another update's copy");
        File.WriteAllText(Path.Combine(install, "WinUI3", "app.dll" + LocalUpdateAgent.ReplacementSuffix), "ours");

        Assert.Empty(LocalUpdateAgent.RecoverUnderLock(install, TimeSpan.FromSeconds(5), out _));
        Assert.Equal("another update's copy", File.ReadAllText(notOurs));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "app.dll" + LocalUpdateAgent.ReplacementSuffix)));
    }

    // PR #204 re-review: the marker went once every file was in place, before the new version was seen running, so an
    // update cut off while it waited, or while it put the old files back after a failed start, left nothing for the
    // next start. The marker now stays, saying "starting", and an update cut off then is still put back.
    [Fact]
    public void UpdateCutOffBeforeTheNewVersionWasSeenRunning_IsStillPutBack()
    {
        using var directory = new TemporaryDirectory();
        (string install, _) = InstallCutOffPartway(directory.Path);
        string updateBackup = File.ReadAllLines(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName))[0];
        LocalUpdateAgent.MarkUpdateStarting(install, updateBackup, "trial");
        Assert.Contains(LocalUpdateAgent.StartingPhaseLine, File.ReadAllLines(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName)));

        Assert.Empty(LocalUpdateAgent.RecoverUnderLock(install, TimeSpan.FromSeconds(5), out _));
        Assert.Equal("old app", File.ReadAllText(Path.Combine(install, "WinUI3", "app.dll")));
        Assert.Equal("old launcher", File.ReadAllText(Path.Combine(install, "IntegratedModManager.exe")));
        Assert.False(File.Exists(Path.Combine(install, "WinUI3", "added.dll")));
        Assert.False(File.Exists(Path.Combine(install, LocalUpdateAgent.PendingUpdateMarkerName)));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);

    // PR #204 re-review: the new version counted as started when any process of the program's path ran, so an old one
    // started meanwhile could confirm the update. Only a report with this trial's token confirms it, and only from a
    // process that runs the expected program.
    [Fact]
    public void TrialStart_IsConfirmedOnlyByThisTrialsReport()
    {
        using var directory = new TemporaryDirectory();
        string install = directory.Path;
        using Process self = Process.GetCurrentProcess();
        string runtime = self.MainModule!.FileName;
        string report = LocalUpdateAgent.TrialReportPath(install, "ours");

        Assert.False(LocalUpdateAgent.WaitForTrialReady(install, "ours", runtime, TimeSpan.FromMilliseconds(300), TimeSpan.Zero));
        File.WriteAllLines(LocalUpdateAgent.TrialReportPath(install, "another"), ["token=another", "pid=" + self.Id]);
        Assert.False(LocalUpdateAgent.WaitForTrialReady(install, "ours", runtime, TimeSpan.FromMilliseconds(300), TimeSpan.Zero));
        File.WriteAllLines(report, ["token=another", "pid=" + self.Id]);
        Assert.False(LocalUpdateAgent.WaitForTrialReady(install, "ours", runtime, TimeSpan.FromMilliseconds(300), TimeSpan.Zero));

        File.WriteAllLines(report, ["token=ours", "pid=" + self.Id]);
        Assert.False(LocalUpdateAgent.WaitForTrialReady(install, "ours", Path.Combine(install, "WinUI3", "ModFolderCopier.WinUI.exe"),
            TimeSpan.FromMilliseconds(300), TimeSpan.Zero));
        Assert.True(LocalUpdateAgent.WaitForTrialReady(install, "ours", runtime, TimeSpan.FromSeconds(5), TimeSpan.Zero));

        // Each updater removes only its own trial's report (PR #204 fourth review): one that never started this
        // trial cannot take the report away from the update that waits for it.
        LocalUpdateAgent.DeleteTrialReport(install, "another");
        Assert.True(File.Exists(report));
        Assert.True(LocalUpdateAgent.WaitForTrialReady(install, "ours", runtime, TimeSpan.FromSeconds(5), TimeSpan.Zero));
        LocalUpdateAgent.DeleteTrialReport(install, "ours");
        Assert.False(File.Exists(report));
        Assert.False(File.Exists(LocalUpdateAgent.TrialReportPath(install, "another")));
    }

    // PR #204 re-review: the app could be started again while the update prepared, and the update then wrote under
    // it. Before it changes anything the update looks for a process of this install's program.
    [Fact]
    public void ApplicationStartedAgain_IsFoundBeforeTheUpdateWrites()
    {
        using var directory = new TemporaryDirectory();
        string install = Path.Combine(directory.Path, "install");
        string program = Path.Combine(install, "WinUI3", "ModFolderCopier.WinUI.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), program);
        Assert.False(LocalUpdateAgent.IsApplicationRunningFrom(install));

        using Process running = Process.Start(new ProcessStartInfo(program, "-n 30 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        })!;
        try
        {
            Assert.True(LocalUpdateAgent.IsApplicationRunningFrom(install));
            Assert.False(LocalUpdateAgent.IsApplicationRunningFrom(Path.Combine(directory.Path, "other install")));
        }
        finally
        {
            running.Kill();
            running.WaitForExit();
        }
    }

    // An install with the journal written, one file replaced and one added, as an update cut off partway leaves it.
    private static (string Install, string BackupFiles) InstallCutOffPartway(string root)
    {
        string payload = Path.Combine(root, "payload");
        string install = Path.Combine(root, "install");
        string updateBackup = Path.Combine(install, "backups", "updates", "u1");
        string backupFiles = Path.Combine(updateBackup, "files");
        Directory.CreateDirectory(Path.Combine(payload, "WinUI3"));
        Directory.CreateDirectory(Path.Combine(install, "WinUI3"));
        File.WriteAllText(Path.Combine(payload, "WinUI3", "app.dll"), "new app");
        File.WriteAllText(Path.Combine(payload, "WinUI3", "added.dll"), "added");
        File.WriteAllText(Path.Combine(install, "WinUI3", "app.dll"), "old app");
        File.WriteAllText(Path.Combine(payload, "IntegratedModManager.exe"), "new launcher");
        File.WriteAllText(Path.Combine(install, "IntegratedModManager.exe"), "old launcher");
        var backedUp = new List<string>();
        LocalUpdateAgent.BackupFilesThatWillBeReplaced(payload, install, backupFiles, [], backedUp);
        LocalUpdateAgent.BeginUpdateJournal(install, updateBackup, backupFiles, backedUp,
            LocalUpdateAgent.FilesTheUpdateWillCreate(payload, install), null);
        File.WriteAllText(Path.Combine(install, "WinUI3", "app.dll"), "new app");
        File.WriteAllText(Path.Combine(install, "WinUI3", "added.dll"), "added");
        return (install, backupFiles);
    }

    // Holds the update lock on a thread of its own, as an update in another process would, until released.
    private sealed class LockHolder : IDisposable
    {
        private readonly ManualResetEventSlim _taken = new();
        private readonly ManualResetEventSlim _release = new();
        private readonly Thread _thread;

        public LockHolder(string installRoot)
        {
            _thread = new Thread(() =>
            {
                using LocalUpdateAgent.UpdateLock held = LocalUpdateAgent.TryAcquireUpdateLock(installRoot, TimeSpan.Zero);
                _taken.Set();
                _release.Wait();
            });
            _thread.Start();
            _taken.Wait();
        }

        public void Release()
        {
            _release.Set();
            _thread.Join();
        }

        public void Dispose()
        {
            if (_thread.IsAlive) Release();
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "imm-updater-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            // Windows and a virus scanner hold a program's file for a moment after it has ended.
            for (int attempt = 1; Directory.Exists(Path); attempt++)
            {
                try { Directory.Delete(Path, true); }
                catch (Exception ex) when (attempt < 20 && (ex is IOException or UnauthorizedAccessException)) { Thread.Sleep(100); }
            }
        }
    }
}
