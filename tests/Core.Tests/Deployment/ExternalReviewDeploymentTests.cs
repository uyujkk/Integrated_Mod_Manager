using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Tests;

// External review of PR #200 (8fb2e2a), P2 findings about deploying from the repository page: P2-10, P2-11, P2-21,
// P2-22, P2-23.
public sealed class ExternalReviewDeploymentTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-deploy-" + Guid.NewGuid().ToString("N"));
    private readonly List<CopyDeploymentRecord> _records = [];
    private string Repository => Path.Combine(_root, "Repository");
    private string Loader => Path.Combine(_root, "Loader");

    public ExternalReviewDeploymentTests()
    {
        Directory.CreateDirectory(Repository);
        Directory.CreateDirectory(Loader);
    }

    public void Dispose()
    {
        foreach (string directory in Directory.Exists(Loader) ? Directory.GetDirectories(Loader) : [])
            if (DirectoryLinkDeployment.IsDirectoryLink(directory)) DirectoryLinkDeployment.RemoveLink(directory);
        SafeDirectoryTree.Delete(_root);
    }

    // P2-21: the list showed a Mod as deployed whenever a folder with its name was in the loader folder, so two
    // same-named Mods both showed as deployed. A copy is now shown as the Mod's only when the records give it to it.
    [Fact]
    public void OwnsByRecord_ShowsACopyOnlyForTheModItIsRecordedFor()
    {
        string first = Mod(@"A\Skin");
        string second = Mod(@"B\Skin");
        string folder = CopyOf(first);
        var ledger = new CopyDeploymentLedger("repo", Repository, _records);
        ledger.Record(first, folder);

        Assert.Equal(ModDeploymentKind.OwnedCopy, ModDeploymentIdentity.Of(first, folder, ledger.OwnsByRecord));
        Assert.Equal(ModDeploymentKind.ExternalCopy, ModDeploymentIdentity.Of(second, folder, ledger.OwnsByRecord));
    }

    [Fact]
    public void OwnsByRecord_ReadsNoContentAndRecordsNothing()
    {
        string source = Mod(@"A\Skin");
        string folder = CopyOf(source);
        var ledger = new CopyDeploymentLedger("repo", Repository, _records, (_, _) => throw new InvalidOperationException("content read"));

        Assert.False(ledger.OwnsByRecord(source, folder));
        Assert.Empty(_records);
        Assert.False(ledger.Changed);
    }

    [Fact]
    public void OwnsByRecord_IsFalseForAReviewMarkOrAnotherRepositorysLaterRecord()
    {
        string source = Mod(@"A\Skin");
        string folder = CopyOf(source);
        var ledger = new CopyDeploymentLedger("repo", Repository, _records);
        ledger.Record(source, folder);
        _records[0].RecordedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);
        new CopyDeploymentLedger("other", Repository, _records).MarkForReview(folder);

        Assert.False(ledger.OwnsByRecord(source, folder));

        _records.Clear();
        ledger.MarkForReview(folder);
        Assert.False(ledger.OwnsByRecord(source, folder));
    }

    [Fact]
    public void WorkspaceState_UsesTheRecordsNotTheFolderName()
    {
        string states = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Workspace", "WorkspaceService.States.cs"));
        Assert.Contains("ModDeploymentIdentity.Of(directoryPath, targetPath, ownsByRecord ?? CopiesByRecord(", states, StringComparison.Ordinal);
        Assert.Contains("CopyLedger(repository).OwnsByRecord", states, StringComparison.Ordinal);
        Assert.DoesNotContain("IsDirectoryLink(targetPath) ? T(\"Localization.Linked\") : T(\"Localization.Copied\")", states, StringComparison.Ordinal);
    }

    // P2-22: two repository Mods with one name: the take-over refused the folder, as no single Mod has its name, and the
    // preset could not go on. The preset's own Mod of that name is now the one chosen.
    [Fact]
    public void SourceForTakeOver_UsesTheChosenModWhenSeveralShareTheName()
    {
        string chosen = Mod(@"A\Skin");
        Mod(@"B\Skin");
        string folder = Directory.CreateDirectory(Path.Combine(Loader, "Skin")).FullName;

        Assert.Null(CopyDeploymentLedger.SourceForDeployedFolder(Repository, folder));
        Assert.Null(CopyDeploymentLedger.SourceForTakeOver(Repository, folder, null));
        Assert.Equal(chosen, CopyDeploymentLedger.SourceForTakeOver(Repository, folder,
            new Dictionary<string, string> { [folder + Path.DirectorySeparatorChar] = chosen }));
    }

    [Fact]
    public void SourceForTakeOver_RefusesAChoiceThatIsNotARepositoryModOfThatName()
    {
        string other = Mod(@"A\Other");
        string outside = Directory.CreateDirectory(Path.Combine(_root, "Outside", "Skin")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(Loader, "Skin")).FullName;

        Assert.Null(CopyDeploymentLedger.SourceForTakeOver(Repository, folder, new Dictionary<string, string> { [folder] = other }));
        Assert.Null(CopyDeploymentLedger.SourceForTakeOver(Repository, folder, new Dictionary<string, string> { [folder] = outside }));
    }

    [Fact]
    public void CombinationTakeOver_PassesThePresetsMods()
    {
        string combinations = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Combinations", "CombinationRestoreService.cs"));
        Assert.Contains("AdoptCopies(repository, unowned, previewedExternal, presetSources)", combinations, StringComparison.Ordinal);
        string ownership = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Install", "InstallService.CopyOwnership.cs"));
        Assert.Contains("CopyDeploymentLedger.SourceForTakeOver(repository.SourcePath, deployed, chosenSources)", ownership, StringComparison.Ordinal);
    }

    // P2-11: a sibling link agreed to be replaced was removed by its path alone, even when it had been pointed elsewhere
    // since. Removing it as its backup holds it keeps a link that changed.
    [Fact]
    public void RemoveAsBackedUp_KeepsASiblingLinkPointedElsewhereSinceTheBackup()
    {
        string agreed = Mod(@"A\First");
        string other = Mod(@"A\Second");
        string link = Path.Combine(Loader, "First");
        DirectoryLinkDeployment.CreateJunction(link, agreed);
        string backups = Directory.CreateDirectory(Path.Combine(_root, "Backups")).FullName;
        string backup = ModInstallTransactions.Create(backups, "Switch", "repo", Loader, Repository, [link]);
        DirectoryLinkDeployment.RemoveLink(link);
        DirectoryLinkDeployment.CreateJunction(link, other);

        TargetRemoval removal = ModInstallTransactions.RemoveAsBackedUp(backup, link);

        Assert.False(removal.Removed);
        Assert.Equal(other, DirectoryLinkDeployment.TryGetStoredTarget(link));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public void ToggleDeployment_IsSingleFlightAndChecksSiblingLinks()
    {
        // OV-12: the toggle is the shared deploy service's, so the window, the overlay and shortcuts share one guard.
        string library = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Install", "ModToggleService.cs"));
        // P2-10: the guard is taken before the first await and released in a finally.
        string toggle = ExternalReviewBackupTests.Method(library, "public async Task<ModToggleOutcome> ToggleAsync(");
        // OV-13: the guard is the loader folder's, shared with the combination restore, and freed by the lease.
        Assert.True(toggle.IndexOf("services.DeploymentGate.TryEnter(context) is not { } lease", StringComparison.Ordinal) is > 0 and var guard
            && guard < toggle.IndexOf("await ", StringComparison.Ordinal));
        Assert.True(toggle.IndexOf("using (lease)", StringComparison.Ordinal) is > 0 and var held
            && held < toggle.IndexOf("await ToggleOnceAsync(", StringComparison.Ordinal));
        string shell = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "MainWindow.Shell.cs"));
        Assert.Contains("e.Key == VirtualKey.Enter && !e.KeyStatus.WasKeyDown", shell, StringComparison.Ordinal);
        // P2-11: the sibling links are checked against what the user saw and removed only as backed up.
        Assert.Contains("plan.SeenSiblings.FirstOrDefault(pair => ModInstallTransactions.StateOf(pair.Key) != pair.Value)", library, StringComparison.Ordinal);
        Assert.Contains("ModInstallTransactions.RemoveAsBackedUp(backup, target)", library, StringComparison.Ordinal);
        Assert.DoesNotContain("DirectoryLinkDeployment.RemoveLink(", library[..library.IndexOf("private async Task RemoveForeignLinkAsync", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    // P2-23: the selection was restored from every Mod of the character, filtered or not, and stayed on a hidden Mod
    // when nothing matched.
    [Fact]
    public void ModList_SelectsOnlyAmongVisibleMods()
    {
        string workspace = Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace");
        string view = File.ReadAllText(Path.Combine(workspace, "WorkspacePage.RepositoryWorkspace.cs"));
        Assert.Contains("RepositoryWorkspacePolicy.PreserveSelection(visible.Select(mod => mod.Path), current)", view, StringComparison.Ordinal);
        Assert.Contains("if (visible.Length == 0 && _services.Workspace.CurrentModPath is not null) ApplySecondLevelSelectionState(null, preserveStatus: true);", view, StringComparison.Ordinal);
        string library = File.ReadAllText(Path.Combine(workspace, "WorkspacePage.LocalLibrary.cs"));
        Assert.DoesNotContain("ApplySecondLevelSelectionState(_services.Workspace.SecondLevelItems[0]", library, StringComparison.Ordinal);
    }

    private string Mod(string relative)
    {
        string path = Path.Combine(Repository, relative);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "mod.ini"), "[TextureOverride]\nhash = 1");
        return path;
    }

    private string CopyOf(string source)
    {
        string target = Path.Combine(Loader, Path.GetFileName(source));
        SafeDirectoryTree.Copy(source, target);
        return target;
    }
}
