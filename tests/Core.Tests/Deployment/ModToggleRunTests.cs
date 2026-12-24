using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Tests;

// OV-12: the shared enable/disable run, in isolated folders, through the copy and the link paths, with a failure
// injected at each stage. After a failure the source, the loader folder and the copy records are as before.
public sealed class ModToggleRunTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-toggle-run-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "repository");
    private string Target => Path.Combine(_root, "loader", "Mods");
    private string Backups => Path.Combine(_root, "backups");

    public ModToggleRunTests()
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

    [Fact]
    public async Task CopyInstall_Succeeds_AndCommits()
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: false);

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod), steps);

        Assert.True(result.Succeeded);
        Assert.True(result.Committed);
        Assert.Equal("Red", File.ReadAllText(Path.Combine(Deployed(mod), "mod.ini")));
        Assert.Single(steps.Records);
        Assert.True(steps.CommittedBackup);
    }

    [Theory]
    [InlineData(ModToggleStage.Deploy)]
    [InlineData(ModToggleStage.Commit)]
    public async Task CopyInstall_FailingAfterTheCopyIsPlaced_PutsTheFolderAndRecordsBack(ModToggleStage stage)
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: false) { FailAt = stage, FailAfterPlacing = true };
        string sourceBefore = State(mod);

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod), steps);

        Assert.False(result.Succeeded);
        Assert.False(result.Committed);
        Assert.Equal(stage, result.FailedStage);
        Assert.Equal([Deployed(mod)], result.Touched);
        Assert.False(Directory.Exists(Deployed(mod)));
        Assert.Empty(steps.Records);
        Assert.Equal(sourceBefore, State(mod));
        Assert.True(steps.RolledBack);
    }

    [Fact]
    public async Task CopyInstall_FailingMidCopy_ChangesNothingAndDropsTheBackup()
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: false) { FailAt = ModToggleStage.Deploy };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod), steps);

        Assert.Equal(ModToggleStage.Deploy, result.FailedStage);
        Assert.Empty(result.Touched);
        Assert.False(Directory.Exists(Deployed(mod)));
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Assert.Empty(steps.Records);
        Assert.True(steps.Discarded);
        Assert.False(steps.RolledBack);
    }

    [Fact]
    public async Task CopyRemove_FailingAtCommit_PutsTheCopyAndItsRecordBack()
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: false);
        Assert.True((await ModToggleRun.RunAsync(Install(mod), steps)).Succeeded);
        string deployedBefore = State(Deployed(mod));
        var removeSteps = new TestSteps(this, mod, links: false, steps.Records) { FailAt = ModToggleStage.Commit };

        ModToggleResult result = await ModToggleRun.RunAsync(Remove(mod), removeSteps);

        Assert.Equal(ModToggleStage.Commit, result.FailedStage);
        Assert.True(removeSteps.RolledBack);
        Assert.Equal(deployedBefore, State(Deployed(mod)));
        Assert.Single(removeSteps.Records);
    }

    [Fact]
    public async Task Remove_OfAFolderChangedAfterTheBackup_KeepsTheBackupAndTheFolder()
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: false);
        Assert.True((await ModToggleRun.RunAsync(Install(mod), steps)).Succeeded);
        var removeSteps = new TestSteps(this, mod, links: false, steps.Records)
        {
            AfterBackup = () => File.WriteAllText(Path.Combine(Deployed(mod), "mod.ini"), "Edited by the user")
        };

        ModToggleResult result = await ModToggleRun.RunAsync(Remove(mod), removeSteps);

        Assert.Equal(ModToggleStage.RemoveOld, result.FailedStage);
        Assert.True(result.BackupKept);
        Assert.Empty(result.Touched);
        Assert.False(removeSteps.Discarded);
        Assert.False(removeSteps.RolledBack);
        Assert.Equal("Edited by the user", File.ReadAllText(Path.Combine(Deployed(mod), "mod.ini")));
    }

    [Fact]
    public async Task LinkInstall_ReplacingASiblingLink_FailingAtDeploy_PutsTheOldLinkBack()
    {
        string old = Mod("Hero", "Blue");
        string mod = Mod("Hero", "Red");
        Assert.True((await ModToggleRun.RunAsync(Install(old), new TestSteps(this, old, links: true))).Succeeded);
        Assert.True(DirectoryLinkDeployment.PointsTo(Deployed(old), old));
        var steps = new TestSteps(this, mod, links: true) { FailAt = ModToggleStage.Deploy };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod, Deployed(old)), steps);

        Assert.Equal(ModToggleStage.Deploy, result.FailedStage);
        Assert.Equal([Deployed(old)], result.Touched);
        Assert.True(steps.RolledBack);
        Assert.True(DirectoryLinkDeployment.PointsTo(Deployed(old), old));
        Assert.False(Directory.Exists(Deployed(mod)));
        Assert.Equal("Blue", File.ReadAllText(Path.Combine(old, "mod.ini")));
    }

    [Fact]
    public async Task CopyReplace_OfTheCharactersCopy_LeavesOnlyTheNewOne_AndKeepsTheWeapon()
    {
        string old = Mod("Hero", "Blue"), mod = Mod("Hero", "Red"), weapon = Mod("Hero Weapons", "Sword");
        var first = new TestSteps(this, old, links: false);
        Assert.True((await ModToggleRun.RunAsync(Install(old), first)).Succeeded);
        var weaponSteps = new TestSteps(this, weapon, links: false, first.Records);
        Assert.True((await ModToggleRun.RunAsync(Install(weapon), weaponSteps)).Succeeded);
        string weaponBefore = State(Deployed(weapon));
        var steps = new TestSteps(this, mod, links: false, weaponSteps.Records) { ReplacedCopies = [Deployed(old)] };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod, Deployed(old)), steps);

        Assert.True(result.Succeeded);
        Assert.False(Directory.Exists(Deployed(old)));
        Assert.Equal("Red", File.ReadAllText(Path.Combine(Deployed(mod), "mod.ini")));
        Assert.Equal(weaponBefore, State(Deployed(weapon)));
        Assert.Equal(new[] { Deployed(mod), Deployed(weapon) }.Order(StringComparer.OrdinalIgnoreCase),
            steps.Records.Select(record => record.DeployedPath).Order(StringComparer.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyReplace_FailingToDeployTheNewMod_PutsTheOldCopyAndItsRecordBack(bool afterPlacing)
    {
        string old = Mod("Hero", "Blue"), mod = Mod("Hero", "Red");
        var first = new TestSteps(this, old, links: false);
        Assert.True((await ModToggleRun.RunAsync(Install(old), first)).Succeeded);
        string oldBefore = State(Deployed(old));
        var steps = new TestSteps(this, mod, links: false, first.Records)
        {
            ReplacedCopies = [Deployed(old)], FailAt = ModToggleStage.Deploy, FailAfterPlacing = afterPlacing
        };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod, Deployed(old)), steps);

        Assert.Equal(ModToggleStage.Deploy, result.FailedStage);
        Assert.True(steps.RolledBack);
        Assert.Equal(oldBefore, State(Deployed(old)));
        Assert.False(Directory.Exists(Deployed(mod)));
        Assert.Equal([Deployed(old)], steps.Records.Select(record => record.DeployedPath));
    }

    // Only the backup holds what the old copy was, and its record no longer describes what is there.
    [Fact]
    public async Task CopyReplace_WhenTheOldCopyChangedAfterTheBackup_KeepsTheBackupAndNamesTheFolder()
    {
        string old = Mod("Hero", "Blue"), mod = Mod("Hero", "Red");
        var first = new TestSteps(this, old, links: false);
        Assert.True((await ModToggleRun.RunAsync(Install(old), first)).Succeeded);
        var steps = new TestSteps(this, mod, links: false, first.Records)
        {
            ReplacedCopies = [Deployed(old)], AfterBackup = () => File.WriteAllText(Path.Combine(Deployed(old), "mod.ini"), "Edited by the user")
        };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod, Deployed(old)), steps);

        Assert.Equal(ModToggleStage.RemoveOld, result.FailedStage);
        Assert.Empty(result.Touched);
        Assert.True(result.BackupKept);
        Assert.False(result.SetAside);
        Assert.Equal(Deployed(old), result.ChangedFolder);
        Assert.False(steps.Discarded);
        Assert.Equal("Edited by the user", File.ReadAllText(Path.Combine(Deployed(old), "mod.ini")));
        Assert.False(Directory.Exists(Deployed(mod)));
    }

    [Fact]
    public async Task RemovingSeveralFolders_RemovesEachAndForgetsTheirRecords()
    {
        string red = Mod("Hero", "Red"), blue = Mod("Hero", "Blue"), coat = Mod("Friend", "Coat");
        var steps = new TestSteps(this, red, links: false);
        foreach (string mod in new[] { red, blue, coat })
            Assert.True((await ModToggleRun.RunAsync(Install(mod), new TestSteps(this, mod, links: false, steps.Records))).Succeeded);
        string coatBefore = State(Deployed(coat));
        var removeSteps = new TestSteps(this, red, links: false, steps.Records);

        ModToggleResult result = await ModToggleRun.RunAsync(new ModToggleRequest(ModToggleKind.Remove, Deployed(red), [Deployed(blue)]), removeSteps);

        Assert.True(result.Succeeded);
        Assert.False(Directory.Exists(Deployed(red)));
        Assert.False(Directory.Exists(Deployed(blue)));
        Assert.Equal(coatBefore, State(Deployed(coat)));
        Assert.Equal([Deployed(coat)], removeSteps.Records.Select(record => record.DeployedPath));
    }

    [Fact]
    public async Task RemovingSeveralFolders_WhenTheSecondChangedAfterTheBackup_PutsTheFirstBack()
    {
        string red = Mod("Hero", "Red"), blue = Mod("Hero", "Blue");
        var steps = new TestSteps(this, red, links: false);
        foreach (string mod in new[] { red, blue })
            Assert.True((await ModToggleRun.RunAsync(Install(mod), new TestSteps(this, mod, links: false, steps.Records))).Succeeded);
        string redBefore = State(Deployed(red));
        var removeSteps = new TestSteps(this, red, links: false, steps.Records)
        {
            AfterBackup = () => File.WriteAllText(Path.Combine(Deployed(blue), "mod.ini"), "Edited by the user")
        };

        ModToggleResult result = await ModToggleRun.RunAsync(new ModToggleRequest(ModToggleKind.Remove, Deployed(red), [Deployed(blue)]), removeSteps);

        Assert.Equal(ModToggleStage.RemoveOld, result.FailedStage);
        Assert.Equal([Deployed(red)], result.Touched);
        Assert.Equal(Deployed(blue), result.ChangedFolder);
        Assert.True(removeSteps.RolledBack);
        Assert.Equal(redBefore, State(Deployed(red)));
        Assert.Equal("Edited by the user", File.ReadAllText(Path.Combine(Deployed(blue), "mod.ini")));
        Assert.Equal(2, removeSteps.Records.Count);
    }

    [Fact]
    public async Task LinkInstall_FailingAfterTheLinkIsPlaced_RemovesOnlyThatLink()
    {
        string old = Mod("Hero", "Blue");
        string mod = Mod("Hero", "Red");
        Assert.True((await ModToggleRun.RunAsync(Install(old), new TestSteps(this, old, links: true))).Succeeded);
        var steps = new TestSteps(this, mod, links: true) { FailAt = ModToggleStage.Commit, FailAfterPlacing = true };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod, Deployed(old)), steps);

        Assert.Equal(ModToggleStage.Commit, result.FailedStage);
        Assert.Equal([Deployed(old), Deployed(mod)], result.Touched);
        Assert.True(DirectoryLinkDeployment.PointsTo(Deployed(old), old));
        Assert.False(Directory.Exists(Deployed(mod)));
        // The link went, not the Mod it pointed to.
        Assert.Equal("Red", File.ReadAllText(Path.Combine(mod, "mod.ini")));
    }

    [Fact]
    public async Task ChangedAfterConfirmation_StopsBeforeAnyWrite()
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: true) { FailAt = ModToggleStage.Check };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod), steps);

        Assert.Equal(ModToggleStage.Check, result.FailedStage);
        Assert.Empty(result.Touched);
        Assert.True(steps.Discarded);
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Assert.Empty(Directory.GetFileSystemEntries(Backups));
    }

    [Fact]
    public async Task AFailureAfterTheCommit_UndoesNothing()
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: false) { FailAt = ModToggleStage.AfterCommit };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod), steps);

        Assert.Equal(ModToggleStage.AfterCommit, result.FailedStage);
        Assert.True(result.Committed);
        Assert.False(steps.RolledBack);
        Assert.True(Directory.Exists(Deployed(mod)));
        Assert.Single(steps.Records);
    }

    [Fact]
    public async Task AFailedRollback_ReportsBothErrors()
    {
        string mod = Mod("Hero", "Red");
        var steps = new TestSteps(this, mod, links: false) { FailAt = ModToggleStage.Commit, FailAfterPlacing = true, FailRollback = true };

        ModToggleResult result = await ModToggleRun.RunAsync(Install(mod), steps);

        AggregateException both = Assert.IsType<AggregateException>(result.Error);
        Assert.Equal(2, both.InnerExceptions.Count);
    }

    private ModToggleRequest Install(string mod, params string[] siblings) => new(ModToggleKind.Install, Deployed(mod), siblings);

    private ModToggleRequest Remove(string mod) => new(ModToggleKind.Remove, Deployed(mod), []);

    private string Deployed(string mod) => ModDeploymentLayout.DeployedPath(Target, mod);

    private string Mod(string character, string name)
    {
        string path = Path.Combine(Source, character, name);
        Directory.CreateDirectory(Path.Combine(path, "tex"));
        File.WriteAllText(Path.Combine(path, "mod.ini"), name);
        File.WriteAllText(Path.Combine(path, "tex", "a.dds"), name + " texture");
        return path;
    }

    private static string State(string folder) => ModInstallTransactions.StateOf(folder);

    // The steps the app gives, with the real backup, removal, commit and rollback, and copy records in a list.
    private sealed class TestSteps(ModToggleRunTests test, string mod, bool links, List<CopyDeploymentRecord>? records = null) : IModToggleSteps
    {
        private List<CopyDeploymentRecord> _snapshot = [];

        public List<CopyDeploymentRecord> Records { get; private set; } = records ?? [];
        public ModToggleStage? FailAt { get; init; }
        public bool FailAfterPlacing { get; init; }
        public bool FailRollback { get; init; }
        public Action? AfterBackup { get; init; }
        public IReadOnlyList<string> ReplacedCopies { get; init; } = [];
        public bool Discarded { get; private set; }
        public bool RolledBack { get; private set; }
        public bool CommittedBackup { get; private set; }

        private string Target => test.Deployed(mod);
        private CopyDeploymentLedger Ledger => new("repo", test.Source, Records);

        private void FailIf(ModToggleStage stage)
        {
            if (FailAt == stage) throw new IOException("Injected failure at " + stage);
        }

        public Task<string> BackUpAsync()
        {
            _snapshot = Records.Select(record => new CopyDeploymentRecord
            {
                RepositoryId = record.RepositoryId, SourceRelativePath = record.SourceRelativePath, DeployedPath = record.DeployedPath,
                RecordedAtUtc = record.RecordedAtUtc, Origin = record.Origin
            }).ToList();
            string backup = ModInstallTransactions.Create(test.Backups, "Toggle", "repo", test.Target, test.Source,
                [Target, .. Directory.GetDirectories(test.Target).Where(path => !string.Equals(path, Target, StringComparison.OrdinalIgnoreCase))]);
            AfterBackup?.Invoke();
            return Task.FromResult(backup);
        }

        public Task CheckStillAgreedAsync()
        {
            FailIf(ModToggleStage.Check);
            return Task.CompletedTask;
        }

        public Task<TargetRemoval> RemoveAsBackedUpAsync(string backup, string target)
            => Task.FromResult(ModInstallTransactions.RemoveAsBackedUp(backup, target));

        public Exception NotRemoved(string target, TargetRemoval removal) => new IOException("Not as backed up: " + target);

        public void LeftBehind(string target, string leftAt) { }

        public void Removed(string target) => Ledger.Forget(target);

        public Task DeployAsync(Action<string> placed)
        {
            // Like the app (OV-16): a replaced copy is gone, so its record goes before the new Mod is deployed.
            foreach (string replaced in ReplacedCopies) Ledger.Forget(replaced);
            if (FailAt == ModToggleStage.Deploy && !FailAfterPlacing)
            {
                // A copy that stops halfway leaves only its staging folder, which is removed: nothing at the target.
                if (!links)
                {
                    string staging = Path.Combine(test.Target, ".partial-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(staging);
                    File.WriteAllText(Path.Combine(staging, "mod.ini"), "half");
                    SafeDirectoryTree.Delete(staging);
                }
                throw new IOException("Injected write failure");
            }
            if (links)
            {
                DirectoryLinkDeployment.CreateJunction(Target, mod);
                placed(ModInstallTransactions.LinkState(mod));
            }
            else
            {
                string staging = Path.Combine(test.Target, ".install-" + Guid.NewGuid().ToString("N"));
                SafeDirectoryTree.Copy(mod, staging);
                string staged = ModInstallTransactions.StateOf(staging);
                Directory.Move(staging, Target);
                placed(staged);
                Ledger.Record(mod, Target);
            }
            if (FailAfterPlacing) FailIf(ModToggleStage.Deploy);
            return Task.CompletedTask;
        }

        public Task CommitAsync(string backup, IReadOnlyDictionary<string, string> left)
        {
            FailIf(ModToggleStage.Commit);
            ModInstallTransactions.RecordCommitted(backup, ModInstallTransactions.ReadManifest(backup), left);
            CommittedBackup = true;
            return Task.CompletedTask;
        }

        public Task AfterCommitAsync()
        {
            FailIf(ModToggleStage.AfterCommit);
            return Task.CompletedTask;
        }

        public void Discard(string backup)
        {
            Discarded = true;
            SafeDirectoryTree.Delete(backup);
        }

        public Task RollbackAsync(string backup, IReadOnlyCollection<string> touched, IReadOnlyDictionary<string, string> left)
        {
            RolledBack = true;
            if (FailRollback) throw new IOException("Injected rollback failure");
            ModInstallTransactions.Rollback(backup, ModInstallTransactions.ReadManifest(backup), test.Target, test.Source,
                onlyTargets: touched, expectedStates: left);
            // The app puts the records saved with the backup back with the folders.
            Records.Clear();
            Records.AddRange(_snapshot);
            return Task.CompletedTask;
        }
    }
}
