using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Updates;

namespace IntegratedModManager.Core.Tests;

// The last findings of the 4.9.0 core review (c11cd84): 06, 09, 10, 11, 15, 16, 17, 20 and 22. Finding 19 is in
// CharacterNameReaderTests and 17's core part in LoaderHotReloadTests.
public sealed class RemainingReviewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-remaining-review-" + Guid.NewGuid().ToString("N"));
    private readonly List<CopyDeploymentRecord> _records = [];

    public RemainingReviewTests()
    {
        Directory.CreateDirectory(Repository);
        Directory.CreateDirectory(Loader);
    }

    private string Repository => Path.Combine(_root, "Repository");
    private string Loader => Path.Combine(_root, "Loader");
    private CopyDeploymentLedger Ledger => new("repo", Repository, _records);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Mod(string relative, string text = "[TextureOverride]\nhash = 1")
    {
        string path = Path.Combine(Repository, relative);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "mod.ini"), text);
        return path;
    }

    private static string CopyOf(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        return target;
    }

    // 09: two repository Mods match an unrecorded copy byte for byte; neither claims it, whichever is asked first.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ledger_ACopyTwoModsMatchIsNeithersInEitherOrder(bool bFirst)
    {
        string a = Mod(@"CharacterA\Skin"), b = Mod(@"CharacterB\Skin");
        string copy = CopyOf(b, Path.Combine(Loader, "Skin"));

        string[] order = bFirst ? [b, a] : [a, b];
        Assert.All(order, source => Assert.False(Ledger.Owns(source, copy)));
        Assert.Empty(_records);
        Assert.Empty(ModCombinationDeploymentPolicy.Capture(Repository, Loader, Ledger.Owns));
    }

    [Fact]
    public void Ledger_ACopyOnlyOneModMatchesIsStillClaimed()
    {
        string a = Mod(@"CharacterA\Skin"), b = Mod(@"CharacterB\Skin", "[TextureOverride]\nhash = 2");
        string copy = CopyOf(b, Path.Combine(Loader, "Skin"));

        Assert.False(Ledger.Owns(a, copy));
        Assert.True(Ledger.Owns(b, copy));
        Assert.Equal(CopyDeploymentOrigin.ClaimedByContent, Assert.Single(_records).Origin);
    }

    // 10: in copy mode, another Mod's recorded copy with the same name is replaced, not taken for the wanted Mod.
    [Fact]
    public void Plan_CopyModeSwitchesASameNamedModInsteadOfOnlyRemovingIt()
    {
        string a = Mod(@"CharacterA\Skin"), b = Mod(@"CharacterB\Skin", "[TextureOverride]\nhash = 2");
        string copy = CopyOf(a, Path.Combine(Loader, "Skin"));
        Ledger.Record(a, copy);

        ModCombinationDeploymentPlan plan = ModCombinationDeploymentPolicy.Plan(Repository, Loader, [@"CharacterB\Skin"], useLinks: false, Ledger.Owns);

        Assert.Equal([b], plan.InstallSources);
        Assert.Equal([copy], plan.RemoveTargets);
        Assert.Empty(plan.Unowned);

        // The wanted Mod's own copy is left as it is.
        ModCombinationDeploymentPlan same = ModCombinationDeploymentPolicy.Plan(Repository, Loader, [@"CharacterA\Skin"], useLinks: false, Ledger.Owns);
        Assert.Empty(same.InstallSources);
        Assert.Empty(same.RemoveTargets);
    }

    // 06: undoing an install puts the folder's records back; a folder placed there later is not the manager's.
    [Fact]
    public void Undo_PutsTheRecordsBackWithTheFolders()
    {
        string a = Mod(@"CharacterA\Skin");
        string target = Path.Combine(Loader, "Skin");
        string other = Path.Combine(Loader, "Other");
        Ledger.Record(Mod(@"CharacterA\Other"), CopyOf(Mod(@"CharacterA\Other"), other));
        string transaction = Path.Combine(_root, "backup");
        Directory.CreateDirectory(transaction);

        // Before the install the folder had no record; the install copies it and records it.
        TransactionCopyRecords.Save(transaction, _records, [target]);
        Ledger.Record(a, CopyOf(a, target));

        // Undo removes the copy; the user then puts a folder of their own there.
        Directory.Delete(target, recursive: true);
        lock (_records) Assert.True(TransactionCopyRecords.ApplyAfterUndo(_records, transaction, [target]));
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "mod.ini"), "[TextureOverride]\nhash = 7");

        Assert.False(Ledger.Owns(a, target));
        Assert.True(Ledger.Owns(Path.Combine(Repository, "CharacterA", "Other"), other));
        Assert.Single(_records);
    }

    [Fact]
    public void Undo_RestoresARecordTheInstallReplaced()
    {
        string a = Mod(@"CharacterA\Skin");
        string target = CopyOf(a, Path.Combine(Loader, "Skin"));
        Ledger.Adopt(a, target);
        CopyDeploymentRecord adopted = Assert.Single(_records);
        string transaction = Path.Combine(_root, "backup");
        Directory.CreateDirectory(transaction);
        TransactionCopyRecords.Save(transaction, _records, [target]);
        Ledger.Record(a, target);

        lock (_records) TransactionCopyRecords.ApplyAfterUndo(_records, transaction, [target]);

        Assert.Equal((CopyDeploymentOrigin.Adopted, adopted.RecordedAtUtc), (Assert.Single(_records).Origin, _records[0].RecordedAtUtc));
    }

    [Fact]
    public void Undo_OfAnEarlierBackupDropsTheRecords()
    {
        string a = Mod(@"CharacterA\Skin", "[TextureOverride]\nhash = 1");
        string target = CopyOf(a, Path.Combine(Loader, "Skin"));
        Ledger.Record(a, target);
        string transaction = Path.Combine(_root, "old-backup");
        Directory.CreateDirectory(transaction);
        File.WriteAllText(Path.Combine(target, "mod.ini"), "[TextureOverride]\nhash = 3");

        lock (_records) Assert.True(TransactionCopyRecords.ApplyAfterUndo(_records, transaction, [target]));

        Assert.Empty(_records);
        Assert.False(Ledger.Owns(a, target));
    }

    // 15: the repository an update goes to is the one that holds the Mod.
    [Fact]
    public void Update_GoesToTheOneRepositoryThatHoldsTheMod()
    {
        string first = Path.Combine(_root, "A"), second = Path.Combine(_root, "B");
        string mod = Path.Combine(second, "Character", "Skin");
        Assert.Equal(1, ModUpdateReplacement.OwningRepository([first, second], mod));
        Assert.Equal(-1, ModUpdateReplacement.OwningRepository([first], mod));
        // Nested repositories both hold it: not guessed.
        Assert.Equal(-1, ModUpdateReplacement.OwningRepository([_root, second], mod));
        Assert.Equal(-1, ModUpdateReplacement.OwningRepository([null, "", second + "x"], mod));
        Assert.Equal(1, ModUpdateReplacement.OwningRepository([null, second], mod));
    }

    // The window-side parts, checked in the source.
    // PR #200 third review, item 6: a review mark under a repository id that is gone (or came back under a new id)
    // protected nothing, and an identical copy was claimed. A mark for the same folder under any id now stops the
    // claim, until the user takes the folder over for this repository.
    [Fact]
    public void Ledger_AReviewMarkUnderAnotherRepositoryIdStillProtectsTheFolder()
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        new CopyDeploymentLedger("gone", Repository, _records).MarkForReview(deployed);
        var ledger = new CopyDeploymentLedger("new", Repository, _records);

        Assert.True(ledger.NeedsReview(deployed));
        Assert.False(ledger.Owns(source, deployed));
        Assert.False(ledger.Changed);
        Assert.Single(_records);
        Assert.Empty(ModCombinationDeploymentPolicy.Capture(Repository, Loader, ledger.Owns));

        // The user takes it over for this repository: that record decides from then on.
        ledger.Adopt(source, deployed);
        Assert.True(ledger.Owns(source, deployed));
        Assert.False(ledger.NeedsReview(deployed));

        // Another folder is not affected.
        string other = Mod(@"Character\Other", "[TextureOverride]\nhash = 2");
        Assert.True(ledger.Owns(other, CopyOf(other, Path.Combine(Loader, "Other"))));
    }

    [Fact]
    public void Wiring_TheWindowUsesTheFixes()
    {
        string winui = Path.Combine(RepositoryRoot(), "src", "WinUI3");
        string Read(params string[] parts) => File.ReadAllText(Path.Combine([winui, .. parts]));
        MethodDeclarationSyntax Method(string source, string name) => CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.Text == name);

        string updates = Read("Services", "ModTrackingService.Updates.cs");
        // 15: no longer the selected repository.
        string replace = Method(updates, "DownloadAndReplaceTrackedModAsync").ToString();
        Assert.DoesNotContain("Repositories.Selected;", replace, StringComparison.Ordinal);
        Assert.Contains("RepositoryHolding(result.Path)", replace, StringComparison.Ordinal);
        Assert.Contains("RepositoryHolding(row.Path)", Read("Pages", "UpdatesPage.xaml.cs"), StringComparison.Ordinal);
        // 22: preparing right after the queue.
        Assert.True(replace.IndexOf("Scheduler.AcquireAsync", StringComparison.Ordinal)
            < replace.IndexOf("DownloadTaskState.Preparing", StringComparison.Ordinal));
        // 16: results only for records still tracked as they were; rows from the live table.
        string check = Method(updates, "CheckTrackedModUpdatesAsync").ToString();
        Assert.Contains("ReferenceEquals(current, origin)", check, StringComparison.Ordinal);
        string rows = Method(Read("MainWindow.UpdatesHost.cs"), "BuildTrackedModRows").ToString();
        Assert.Contains("Tracking.Origins.Values.Select", rows, StringComparison.Ordinal);
        Assert.DoesNotContain("Tracking.Results.Select", rows, StringComparison.Ordinal);

        // 06: records saved with the backup and put back by the undo.
        string install = Read("Services", "Install", "InstallService.cs");
        Assert.Contains("TransactionCopyRecords.Save(", Method(install, "CreateInstallTransactionAsync").ToString(), StringComparison.Ordinal);
        string undo = Method(install, "RollbackInstallTransactionAsync").ToString();
        Assert.Contains("TransactionCopyRecords.ApplyAfterUndo(", undo, StringComparison.Ordinal);
        // PR #200 re-check: saved strictly, kept aside as review marks when that fails, and the user told.
        Assert.True(undo.IndexOf("TransactionCopyRecords.ApplyAfterUndo(", StringComparison.Ordinal)
            < undo.IndexOf("SaveRecordsOrMarkForReview(repository, restoredFolders)", StringComparison.Ordinal));
        Assert.Contains("InstallTransactions.UndoRecordsKeptAside", undo, StringComparison.Ordinal);
        Assert.Contains("InstallTransactions.UndoRecordsLost", undo, StringComparison.Ordinal);
        // PR #200 re-check: an undo left half done marks only the folders in neither state for review, saved strictly;
        // a refused undo or one that put everything back leaves the records alone.
        CatchClauseSyntax half = Assert.Single(Method(install, "RollbackInstallTransactionAsync").DescendantNodes().OfType<CatchClauseSyntax>());
        Assert.Contains("ModInstallTransactions.UnrestoredTargets(ex) is { Count: > 0 }", half.Filter!.ToString(), StringComparison.Ordinal);
        string halfBody = half.Block.ToString();
        Assert.True(halfBody.IndexOf("MarkForReview(folder)", StringComparison.Ordinal)
            < halfBody.IndexOf("SaveRecordsOrMarkForReview(repository", StringComparison.Ordinal));
        Assert.Contains("throw new IOException", halfBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Delete", halfBody, StringComparison.Ordinal);

        // 11: an added Mod gets a state in a preset with loader values.
        Assert.Contains("PersistentStates.Add(", Method(Read("Pages", "Workspace", "WorkspacePage.BatchModActions.cs"), "AddModsToPresetAsync").ToString(), StringComparison.Ordinal);

        // 17: the overlay switch passes what it wrote, and marks the slot active only when the loader read it (since
        // OV-08 in the reload step, which a retry of F10 shares).
        string slots = Read("Services", "Slots", "SlotService.cs");
        string swap = Method(slots, "SwitchSlotFromOverlayAsync").ToString();
        Assert.Contains("ReloadWrittenSlotAsync(slot, userIni, plan.Written)", swap, StringComparison.Ordinal);
        // What was written reaches the check that the loader read just that.
        Assert.Contains("}, written);", Method(slots, "ReloadWrittenSlotAsync").ToString(), StringComparison.Ordinal);
        Assert.Contains("HotReloadLoaderResultAsync(userIni, keySent, written?.File)", Method(slots, "ReloadLoaderAsync").ToString(), StringComparison.Ordinal);
        Assert.Contains("if (status.Stage == HotApplyStage.CheckInGame) slot.ActivatedAtUtc", Method(slots, "ReloadWrittenSlotAsync").ToString(), StringComparison.Ordinal);

        // 20: a link out of the repository is removed on its own, never through a backup that refuses it.
        string library = Read("Services", "Install", "ModToggleService.cs");
        string remove = Method(library, "RemoveForeignLinkAsync").ToString();
        Assert.DoesNotContain("CreateInstallTransactionAsync", remove, StringComparison.Ordinal);
        Assert.Contains("RemoveLink(linkPath)", remove, StringComparison.Ordinal);
        // PR #200 re-check: only the link the user confirmed, still pointing where it did.
        Assert.True(remove.IndexOf("TryGetStoredTarget(linkPath), pointsTo", StringComparison.Ordinal)
            is > 0 and var recheck && recheck < remove.IndexOf("RemoveLink(linkPath)", StringComparison.Ordinal));
    }

    // PR #200 third review, first batch: the window parts of the file protections. Their Core parts are tested by
    // behaviour in ModInstallTransactionsTests and UserIniSnapshotsTests, Enter in the UI tests (ShellFeatureTests).
    // PR #200 fourth review, item 4: another repository's review mark made after this repository's own record (both
    // with the same loader folder) outweighs it; a deploy or take-over after the mark decides again.
    [Fact]
    public void Ledger_ANewerReviewMarkUnderAnotherIdOutweighsAnOlderOwnRecord()
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        var ledger = new CopyDeploymentLedger("current", Repository, _records);
        ledger.Record(source, deployed);
        Assert.True(ledger.Owns(source, deployed));

        new CopyDeploymentLedger("other", Repository, _records).MarkForReview(deployed);
        Assert.False(ledger.Owns(source, deployed));
        Assert.True(ledger.NeedsReview(deployed));

        ledger.Adopt(source, deployed);
        Assert.True(ledger.Owns(source, deployed));
        Assert.False(ledger.NeedsReview(deployed));

        // An older mark does not outweigh a newer own record.
        _records.Add(new CopyDeploymentRecord { RepositoryId = "older", DeployedPath = deployed, Origin = CopyDeploymentOrigin.NeedsReview,
            RecordedAtUtc = DateTimeOffset.UnixEpoch });
        Assert.True(ledger.Owns(source, deployed));
    }

    // PR #200 fifth and sixth reviews: two repositories share the loader folder and have the same Mod, same name and
    // content. After B takes the folder over (or deploys it), A neither keeps its older record nor claims the folder
    // again by content: one folder is one repository's. No other repository's mark is involved.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ledger_AfterATakeOverTheOtherRepositoryCannotClaimTheFolderAgain(bool deploy)
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        var a = new CopyDeploymentLedger("A", Repository, _records);
        var b = new CopyDeploymentLedger("B", Repository, _records);
        a.Record(source, deployed);
        Assert.True(a.Owns(source, deployed));

        if (deploy) b.Record(source, deployed); else b.Adopt(source, deployed);

        Assert.True(b.Owns(source, deployed));
        Assert.DoesNotContain(_records, record => record.RepositoryId == "A");
        var aAgain = new CopyDeploymentLedger("A", Repository, _records);
        Assert.False(aAgain.Owns(source, deployed));
        Assert.False(aAgain.Changed);
        Assert.Single(_records);
    }

    // B, which does not own the folder, removes it after confirming; A's record of it goes too, so a different folder
    // put there later is not A's by that old record. A's review mark of the folder stays.
    [Fact]
    public void Ledger_RemovingTheFolderEndsEveryRepositorysOwnershipButNotOthersMarks()
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        string other = Mod(@"Character\Other");
        string otherDeployed = CopyOf(other, Path.Combine(Loader, "Other"));
        new CopyDeploymentLedger("A", Repository, _records).Record(source, deployed);
        new CopyDeploymentLedger("A", Repository, _records).MarkForReview(otherDeployed);

        Directory.Delete(deployed, recursive: true);
        var b = new CopyDeploymentLedger("B", Repository, _records);
        b.Forget(deployed);
        b.Forget(otherDeployed);

        Assert.DoesNotContain(_records, record => string.Equals(record.DeployedPath, Path.GetFullPath(deployed), StringComparison.OrdinalIgnoreCase));
        Directory.CreateDirectory(deployed);
        File.WriteAllText(Path.Combine(deployed, "mod.ini"), "something else");
        Assert.False(new CopyDeploymentLedger("A", Repository, _records).Owns(source, deployed));
        Assert.Contains(_records, record => record.RepositoryId == "A" && record.Origin == CopyDeploymentOrigin.NeedsReview);
    }

    // Report P1-03 (path aliases): A reaches the loader folder directly, B through a junction to it. The records are of
    // one folder: B does not claim it by content while A owns it, and B's take-over ends A's record.
    [Fact]
    public void Ledger_TwoPathsToOneFolderThroughALinkAreOneFolder()
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        string alias = Path.Combine(_root, "LoaderAlias");
        DirectoryLinkDeployment.CreateJunction(alias, Loader);
        try
        {
            string viaAlias = Path.Combine(alias, "Skin");
            new CopyDeploymentLedger("A", Repository, _records).Record(source, deployed);
            var b = new CopyDeploymentLedger("B", Repository, _records);

            Assert.False(b.Owns(source, viaAlias));
            b.Adopt(source, viaAlias);
            Assert.DoesNotContain(_records, record => record.RepositoryId == "A");
            Assert.False(new CopyDeploymentLedger("A", Repository, _records).Owns(source, deployed));
        }
        finally { DirectoryLinkDeployment.RemoveLink(alias); }
    }

    // An undo puts back every repository's record of the folders it restores, A's included, which B's take-over ended.
    [Fact]
    public void Ledger_AnUndoPutsBackTheRecordsOfEveryRepository()
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        string transaction = Directory.CreateDirectory(Path.Combine(_root, "backup")).FullName;
        new CopyDeploymentLedger("A", Repository, _records).Record(source, deployed);
        TransactionCopyRecords.Save(transaction, _records, [deployed]);

        new CopyDeploymentLedger("B", Repository, _records).Record(source, deployed);
        Assert.DoesNotContain(_records, record => record.RepositoryId == "A");

        Assert.True(TransactionCopyRecords.ApplyAfterUndo(_records, transaction, [deployed]));
        CopyDeploymentRecord restored = Assert.Single(_records);
        Assert.Equal("A", restored.RepositoryId);
        Assert.True(new CopyDeploymentLedger("A", Repository, _records).Owns(source, deployed));
    }

    // PR #200 eighth review: the undo saves and puts back records by the same folder identity as the ledger. A record
    // made through a junction to the loader folder is saved with a backup of the direct path, and an undo by the direct
    // path ends it too, so no record under the other path is left behind.
    [Fact]
    public void UndoRecords_MatchOneFolderReachedByTwoPaths()
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        string alias = Path.Combine(_root, "LoaderAlias");
        DirectoryLinkDeployment.CreateJunction(alias, Loader);
        try
        {
            string viaAlias = Path.Combine(alias, "Skin");
            string transaction = Directory.CreateDirectory(Path.Combine(_root, "backup")).FullName;
            new CopyDeploymentLedger("A", Repository, _records).Record(source, viaAlias);
            TransactionCopyRecords.Save(transaction, _records, [deployed]);

            new CopyDeploymentLedger("B", Repository, _records).Record(source, deployed);
            Assert.DoesNotContain(_records, record => record.RepositoryId == "A");

            Assert.True(TransactionCopyRecords.ApplyAfterUndo(_records, transaction, [deployed]));
            CopyDeploymentRecord restored = Assert.Single(_records);
            Assert.Equal("A", restored.RepositoryId);

            Assert.True(TransactionCopyRecords.ApplyAfterUndo(_records, Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName, [viaAlias]));
            Assert.Empty(_records);
        }
        finally { DirectoryLinkDeployment.RemoveLink(alias); }
    }

    // PR #200 eighth review: a take-over records only plain folders that are there and as the preview showed them.
    // A folder gone before its state was even read (absent both times), replaced by a link, changed, or not in the
    // preview is refused; a plain folder as previewed is not.
    [Fact]
    public void TakeOver_RefusesFoldersThatAreNotAsPreviewed()
    {
        string kept = CopyOf(Mod(@"Character\Kept"), Path.Combine(Loader, "Kept"));
        string changed = CopyOf(Mod(@"Character\Changed"), Path.Combine(Loader, "Changed"));
        string gone = Path.Combine(Loader, "Gone");
        string link = Path.Combine(Loader, "Link");
        string unlisted = CopyOf(Mod(@"Character\Unlisted"), Path.Combine(Loader, "Unlisted"));
        DirectoryLinkDeployment.CreateJunction(link, Mod(@"Character\Link"));
        try
        {
            var previewed = new[] { kept, changed, gone, link }.ToDictionary(path => path, ModInstallTransactions.StateOf, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(Path.Combine(changed, "user.ini"), "edited");

            Assert.Empty(CopyTakeOverCheck.Refused([kept], previewed));
            Assert.Equal([changed, gone, link, unlisted], CopyTakeOverCheck.Refused([kept, changed, gone, link, unlisted], previewed));
            Assert.Equal([gone, link], CopyTakeOverCheck.Refused([kept, gone, link], null));
        }
        finally { DirectoryLinkDeployment.RemoveLink(link); }
    }

    // The content is compared outside the lock: a mark made by another repository meanwhile stops the claim.
    [Fact]
    public void Ledger_AReviewMarkMadeWhileTheContentIsComparedStopsTheClaim()
    {
        string source = Mod(@"Character\Skin");
        string deployed = CopyOf(source, Path.Combine(Loader, "Skin"));
        var ledger = new CopyDeploymentLedger("current", Repository, _records, (_, _) =>
        {
            new CopyDeploymentLedger("other", Repository, _records).MarkForReview(deployed);
            return true;
        });

        Assert.False(ledger.Owns(source, deployed));
        Assert.DoesNotContain(_records, record => record.RepositoryId == "current");
    }

    // PR #200 fourth review: a deploy or combination restore that stops puts back only what it began to change (and
    // removes the unused backup when that is nothing; after the commit it undoes nothing); a batch delete checks the
    // repository after the confirmation and before each Mod.
    [Fact]
    public void Wiring_StoppedChangesAndBatchDelete()
    {
        string workspace = Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace");
        // OV-25: the combination restore's steps are in CombinationRestoreService.
        string combinations = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "WinUI3", "Services", "Combinations", "CombinationRestoreService.cs"));
        foreach (string source in new[] { combinations })
        {
            Assert.Contains("DiscardInstallTransaction(", source, StringComparison.Ordinal);
            Assert.Contains("onlyTargets: touched, expectedStates: left", source, StringComparison.Ordinal);
            // Fifth review: the deployed target counts once the copy or link is in place, not before.
            Assert.Contains("placed: state =>", source, StringComparison.Ordinal);
            Assert.DoesNotContain("touched.AddRange(", source, StringComparison.Ordinal);
            // Ninth review: a removed folder counts once it is removed, as a placed one does.
            int removal = source.IndexOf("ModInstallTransactions.RemoveAsBackedUp(", StringComparison.Ordinal);
            int touch = source.IndexOf("touched.Add(", removal, StringComparison.Ordinal);
            Assert.True(removal > 0 && touch > removal);
        }
        // OV-12: a single enable or disable runs in Core (ModToggleRun, tested by behaviour in ModToggleRunTests) with
        // the app's steps from the shared deploy service.
        string run = ToggleRunSource(), service = ToggleServiceSource();
        Assert.Contains("_services.Install.DiscardInstallTransaction(backup)", service, StringComparison.Ordinal);
        Assert.Contains("onlyTargets: touched, expectedStates: left", service, StringComparison.Ordinal);
        Assert.Contains("steps.DeployAsync(placed: state =>", run, StringComparison.Ordinal);
        Assert.DoesNotContain("touched.AddRange(", run, StringComparison.Ordinal);
        // A remove takes the target, then any further folders of the same change (OV-18), each counted once it is gone.
        Assert.Contains("foreach (string target in (string[])[request.TargetPath, .. request.SiblingLinks])", run, StringComparison.Ordinal);
        int removedAt = run.IndexOf("await steps.RemoveAsBackedUpAsync(backup, target)", StringComparison.Ordinal);
        Assert.True(removedAt > 0 && run.IndexOf("touched.Add(target)", removedAt, StringComparison.Ordinal) > removedAt);
        Assert.Contains("!committed && touched.Count == 0", run, StringComparison.Ordinal);
        Assert.True(run.IndexOf("committed = true;", StringComparison.Ordinal) > run.IndexOf("await steps.CommitAsync(backup, left);", StringComparison.Ordinal));

        string batch = File.ReadAllText(Path.Combine(workspace, "WorkspacePage.BatchModActions.cs"));
        int confirm = batch.IndexOf("ShowDangerConfirmAsync(confirm", StringComparison.Ordinal);
        int still = batch.IndexOf("IsStillSelected(repositoryId, repositorySource, repositoryTarget)", confirm, StringComparison.Ordinal);
        int perMod = batch.IndexOf("IsStillSelected(repositoryId, repositorySource, repositoryTarget) || !IsInRepository(mod.Path, repository)", still + 1, StringComparison.Ordinal);
        int removed = batch.IndexOf("RemoveModAndItsLinks(mod", StringComparison.Ordinal);
        Assert.True(confirm > 0 && still > confirm && perMod > still && removed > perMod);
        Assert.Contains("_modList.VisibleMods.Where(mod => IsInRepository(mod.Path, repository))", batch, StringComparison.Ordinal);
    }

    // Pre-release review (P1-2): the updater puts the journal and the marker on disk before it changes the install, and
    // removes the marker only once every new file is in place; the launcher puts a cut-off update back before the app
    // starts; a fresh Setup install removes a stale marker. The marker has one name in all three.
    [Fact]
    public void Wiring_AnUpdateCutOffIsPutBackBeforeTheAppStarts()
    {
        string root = RepositoryRoot();
        string agent = File.ReadAllText(Path.Combine(root, "src", "Launcher", "LocalUpdateAgent.cs"));
        string launcher = File.ReadAllText(Path.Combine(root, "src", "Launcher", "WinUILauncher.cs"));
        string setup = File.ReadAllText(Path.Combine(root, "installer", "IntegratedModManager.iss"));
        string main = agent[agent.IndexOf("private static int Main(", StringComparison.Ordinal)..];
        int begin = main.IndexOf("BeginUpdateJournal(", StringComparison.Ordinal);
        int copy = main.IndexOf("CopyPayload(payloadRoot", StringComparison.Ordinal);
        int manifest = main.IndexOf("WriteUpdateBackupManifest(updateBackupRoot", StringComparison.Ordinal);
        int starting = main.IndexOf("MarkUpdateStarting(installRoot, updateBackupRoot, trialToken);", manifest, StringComparison.Ordinal);
        int start = main.IndexOf("Process launcherProcess = Process.Start(", StringComparison.Ordinal);
        int seen = main.IndexOf("WaitForTrialReady(installRoot, trialToken", StringComparison.Ordinal);
        int end = main.IndexOf("EndUpdateJournal(installRoot);", seen, StringComparison.Ordinal);
        int success = main.IndexOf("RecordUpdateSuccess(", StringComparison.Ordinal);
        // The marker stays until the new version is seen running (PR #204 re-review).
        Assert.True(begin > 0 && begin < copy && copy < manifest && manifest < starting && starting < start
            && start < seen && seen < end && end < success);
        // Nothing is put back, and no copy touched, by an update that never wrote its journal.
        string failure = main[main.IndexOf("catch (Exception ex)", success, StringComparison.Ordinal)..];
        int guarded = failure.IndexOf("if (journalBegun)", StringComparison.Ordinal);
        Assert.True(guarded > 0 && guarded < failure.IndexOf("MarkUpdateRollingBack(", StringComparison.Ordinal)
            && failure.IndexOf("MarkUpdateRollingBack(", StringComparison.Ordinal) < failure.IndexOf("RollBackFiles(", StringComparison.Ordinal));
        Assert.Contains("if (restored && !lockRefused)", failure, StringComparison.Ordinal);
        Assert.Contains("recover-install-root", main, StringComparison.Ordinal);

        string launch = launcher[launcher.IndexOf("private static void Main(string[] args)", StringComparison.Ordinal)..];
        Assert.True(launch.IndexOf("RecoverInterruptedUpdate(baseDirectory", StringComparison.Ordinal)
            is > 0 and var recover && recover < launch.IndexOf("Process.Start(startInfo)", StringComparison.Ordinal));
        Assert.Contains("--recover-install-root", launcher, StringComparison.Ordinal);
        foreach (string source in new[] { agent, launcher })
            Assert.Contains("PendingUpdateMarkerName = \".update-in-progress\"", source, StringComparison.Ordinal);
        Assert.Contains("Type: files; Name: \"{app}\\.update-in-progress\"", setup, StringComparison.Ordinal);
    }

    // The app's report for an update's trial start: this trial's token and the reporting process, nothing for an
    // ordinary start; LocalUpdateAgent.TryReadTrialReport reads these lines.
    [Fact]
    public void UpdateTrialSignal_ReportsTheTokenAndProcessOnlyForATrial()
    {
        string install = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "imm-trial-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string report = Path.Combine(install, IntegratedModManager.Core.Infrastructure.UpdateTrialSignal.ReadyFilePrefix + "abc");
            IntegratedModManager.Core.Infrastructure.UpdateTrialSignal.ReportReady(install, null, 42);
            Assert.Empty(Directory.GetFiles(install));
            IntegratedModManager.Core.Infrastructure.UpdateTrialSignal.ReportReady(install, "abc", 42);
            Assert.Equal(["token=abc", "pid=42"], File.ReadAllLines(report));
            // A token from the environment that is not the updater's names no trial and leads nowhere else.
            Assert.Throws<ArgumentException>(() => IntegratedModManager.Core.Infrastructure.UpdateTrialSignal.ReportReady(install, "..\\x", 42));
            Assert.Empty(Directory.GetFiles(install, "*.tmp"));
            Assert.Equal(install, IntegratedModManager.Core.Infrastructure.UpdateTrialSignal.InstallRootOf(Path.Combine(install, "WinUI3") + Path.DirectorySeparatorChar));
        }
        finally { Directory.Delete(install, recursive: true); }
    }

    // PR #204 re-review: the update and the recovery share one lock, so a start during an update neither recovers nor
    // starts the app. The launcher (C# 5, its own compiler) and the agent build the lock name with the same code.
    [Fact]
    public void Wiring_UpdateAndRecoveryShareOneLock()
    {
        string root = RepositoryRoot();
        string agent = File.ReadAllText(Path.Combine(root, "src", "Launcher", "LocalUpdateAgent.cs"));
        string launcher = File.ReadAllText(Path.Combine(root, "src", "Launcher", "WinUILauncher.cs"));
        static string LockNameMethod(string source)
        {
            int start = source.IndexOf("internal static string UpdateLockName(", StringComparison.Ordinal);
            Assert.True(start > 0);
            int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
            return string.Concat(source[start..end].Where(c => !char.IsWhiteSpace(c)));
        }
        Assert.Equal(LockNameMethod(agent), LockNameMethod(launcher));

        string main = agent[agent.IndexOf("private static int Main(", StringComparison.Ordinal)..];
        int locked = main.IndexOf("updateLock = TryAcquireUpdateLock(installRoot", StringComparison.Ordinal);
        int unfinished = main.IndexOf("EnsureNoUnfinishedUpdate(installRoot);", StringComparison.Ordinal);
        int begin = main.IndexOf("BeginUpdateJournal(", StringComparison.Ordinal);
        Assert.True(locked > 0 && locked < unfinished && unfinished < begin);
        Assert.Contains("RecoverUnderLock(Path.GetFullPath(recoverRoot)", main, StringComparison.Ordinal);

        string recover = launcher[launcher.IndexOf("private static bool RecoverInterruptedUpdate(", StringComparison.Ordinal)..];
        int check = recover.IndexOf("UpdateStillRunning(installRoot)", StringComparison.Ordinal);
        Assert.True(check > 0 && check < recover.IndexOf("Process.Start(startInfo)", StringComparison.Ordinal));
        // The launcher the update starts while it waits starts the app: the marker then says "starting".
        Assert.True(recover.IndexOf("MarkerSaysStarting(marker)", check, StringComparison.Ordinal)
            < recover.IndexOf("MessageBox.Show(", check, StringComparison.Ordinal));
        Assert.Contains("\"phase=starting\"", launcher, StringComparison.Ordinal);
        // PR #204 third review: the lock is checked before the marker, so a start while the update still prepares
        // (no marker yet) waits too; only the launcher the update started, with its token, starts the app, and the
        // app it starts confirms the update with the same token.
        Assert.True(check < recover.IndexOf("if (!File.Exists(marker))", StringComparison.Ordinal));
        Assert.Contains("\"token=\" + trialToken", launcher, StringComparison.Ordinal);
        Assert.Contains("Arguments = \"--update-trial \" + trialToken", main, StringComparison.Ordinal);
        Assert.Contains("startInfo.EnvironmentVariables[\"IMM_UPDATE_TRIAL\"] = acceptedTrialToken", launcher, StringComparison.Ordinal);
        Assert.Equal("IMM_UPDATE_TRIAL", IntegratedModManager.Core.Infrastructure.UpdateTrialSignal.EnvironmentVariable);
        Assert.Contains("TrialReadyFilePrefix = \"" + IntegratedModManager.Core.Infrastructure.UpdateTrialSignal.ReadyFilePrefix + "\"", agent, StringComparison.Ordinal);
        // PR #204 fourth review: the report is removed only by the update whose trial it is.
        string cleanUp = main[main.IndexOf("finally", main.IndexOf("catch (Exception ex)", StringComparison.Ordinal), StringComparison.Ordinal)..];
        Assert.Contains("if (trialToken != null)", cleanUp, StringComparison.Ordinal);
        Assert.Contains("DeleteTrialReport(installRoot, trialToken);", cleanUp, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(main, @"DeleteTrialReport\(installRoot"));
        string app = File.ReadAllText(Path.Combine(root, "src", "WinUI3", "App.xaml.cs"));
        Assert.True(app.IndexOf("_window.Activate();", StringComparison.Ordinal) < app.IndexOf("ReportUpdateTrial();", StringComparison.Ordinal));
        // The app started again while the update prepared is found before anything is written.
        Assert.True(main.IndexOf("IsApplicationRunningFrom(installRoot)", StringComparison.Ordinal) is > 0 and var running
            && running < main.IndexOf("BeginUpdateJournal(", StringComparison.Ordinal));
        Assert.Contains("StartingPhaseLine = \"phase=starting\"", agent, StringComparison.Ordinal);
    }

    // PR #200 seventh review: a take-over is for the folders the preview showed, unchanged; the records are saved
    // strictly when they changed, whatever the mode; after a failed rollback only the folders it touched and did not put
    // back are marked for review.
    [Fact]
    public void Wiring_TakeOverRecheckAndRecordSaves()
    {
        string workspace = Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace");
        string page = File.ReadAllText(Path.Combine(workspace, "WorkspacePage.Combinations.cs"));
        // OV-25: the preview notes the external folders and the take-over passes them; the page asks in between.
        string combinations = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "WinUI3", "Services", "Combinations", "CombinationRestoreService.cs"));
        string library = ToggleServiceSource();
        Assert.Contains("previewedExternal = await Task.Run", ExternalReviewBackupTests.Method(combinations, "public async Task<CombinationRestorePlan> PrepareAsync("), StringComparison.Ordinal);
        Assert.Contains("AdoptCopies(repository, unowned, previewedExternal, presetSources)", ExternalReviewBackupTests.Method(combinations, "public CopyTakeOverResult TakeOver("), StringComparison.Ordinal);
        int seen = page.IndexOf("CombinationRestore.PrepareAsync(", StringComparison.Ordinal);
        int dialog = page.IndexOf("CombinationRestoreDialog.ConfirmAsync(", StringComparison.Ordinal);
        int adopt = page.IndexOf("CombinationRestore.TakeOver(plan)", StringComparison.Ordinal);
        int refused = page.IndexOf("takeOver.Refused.Count > 0", StringComparison.Ordinal);
        Assert.True(seen > 0 && seen < dialog && dialog < adopt && adopt < refused);
        // The check is in the take-over itself, before any record changes.
        string ownership = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "WinUI3", "Services", "Install", "InstallService.CopyOwnership.cs"));
        string take = ownership[ownership.IndexOf("public CopyTakeOverResult AdoptCopies(", StringComparison.Ordinal)..];
        Assert.True(take.IndexOf("CopyTakeOverCheck.Refused(folders, previewed)", StringComparison.Ordinal)
            is > 0 and var checkAt && checkAt < take.IndexOf("ledger.Adopt(", StringComparison.Ordinal));

        foreach (string source in new[] { combinations, library })
        {
            Assert.Matches(@"CopyRecordsChangedSince\(_?recordsBefore\)", source);
            Assert.DoesNotContain("!repository.UseDirectoryLinks && affected.Length > 0", source, StringComparison.Ordinal);
            Assert.Contains("CommitInstallTransactionAsync(", source, StringComparison.Ordinal);
            Assert.Matches(@"CommitInstallTransactionAsync\(\w+, left\)", source);
        }
        // PR #200 ninth review: a change removes a folder only as its backup holds it, and a folder counts as changed
        // once it is removed; a take-over finds every Mod before any record changes, and writes and saves as one step.
        foreach (string source in new[] { combinations, library })
        {
            Assert.Contains("ModInstallTransactions.RemoveAsBackedUp(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("touched.Add(target);\n                await Task.Run(() => _services.Install.DeleteDirectoryTreeSafely", source, StringComparison.Ordinal);
        }
        string removeLoop = combinations[combinations.IndexOf("foreach (string target in deployment.RemoveTargets)", StringComparison.Ordinal)..];
        Assert.True(removeLoop.IndexOf("RemoveAsBackedUp(", StringComparison.Ordinal) is > 0 and var removedAt
            && removedAt < removeLoop.IndexOf("touched.Add(target)", StringComparison.Ordinal));
        Assert.DoesNotContain("DeleteDirectoryTreeSafely(target)", combinations, StringComparison.Ordinal);
        // Tenth and eleventh reviews: a folder not as backed up, moved back or set aside, keeps the backup, gets nothing
        // put back, and is marked for review strictly; where it is only changes the message.
        string removing = removeLoop[..removeLoop.IndexOf("touched.Add(target)", StringComparison.Ordinal)];
        Assert.Contains("notAsBackedUp.Add(target);", removing, StringComparison.Ordinal);
        Assert.DoesNotContain("if (removal.LeftAside)", removing, StringComparison.Ordinal);
        Assert.Contains("if (notAsBackedUp.Count == 0) _services.Install.DiscardInstallTransaction(transaction);", combinations, StringComparison.Ordinal);
        Assert.Contains("if (rolledBack && notAsBackedUp.Count == 0)", combinations, StringComparison.Ordinal);
        Assert.Contains("IReadOnlyList<string> unverified = [.. rolledBack ? [] : touched, .. notAsBackedUp];", combinations, StringComparison.Ordinal);
        string run = ToggleRunSource();
        Assert.Contains("notAsBackedUp = removal.NotAsBackedUp;", run, StringComparison.Ordinal);
        // The backup stays (no discard, no rollback) and the service marks the old record for review.
        string failed = run[run.IndexOf("touched.Count == 0 && notAsBackedUp)", StringComparison.Ordinal)..];
        Assert.True(failed.IndexOf("else if", StringComparison.Ordinal) is > 0 and var nextBranch
            && nextBranch < failed.IndexOf("steps.Discard(backup)", StringComparison.Ordinal));
        Assert.DoesNotContain("steps.", failed[..failed.IndexOf("else if", StringComparison.Ordinal)], StringComparison.Ordinal);
        string kept = library[library.IndexOf("if (result.ChangedFolder is { } changed)", StringComparison.Ordinal)..];
        Assert.Contains("RestoreCopyRecordsExcept(services.Install.CopyRecordsSnapshot(), repository, [changed])", kept, StringComparison.Ordinal);
        int found = take.IndexOf("SourceForTakeOver(", StringComparison.Ordinal);
        int tryAt = take.IndexOf("try", found, StringComparison.Ordinal);
        int written = take.IndexOf("ledger.Adopt(", StringComparison.Ordinal);
        int saved = take.IndexOf("SaveShell(throwOnError: true)", StringComparison.Ordinal);
        int putBack = take.IndexOf("LoadCopyRecords(before)", StringComparison.Ordinal);
        Assert.True(found > 0 && found < tryAt && tryAt < written && written < saved && saved < putBack);

        // A failed rollback says which folders are in neither state, never which are as before: every touched folder,
        // and only those, is marked (PR #200 eighth review).
        Assert.Contains("RestoreCopyRecordsExcept(copyRecords, repository, unverified)", combinations, StringComparison.Ordinal);
        Assert.Contains("rolledBack ? [] : touched", combinations, StringComparison.Ordinal);
        Assert.DoesNotContain("UnrestoredTargets(", combinations, StringComparison.Ordinal);
        Assert.Contains("placed?.Invoke(ModInstallTransactions.LinkState(fullSourcePath))", library, StringComparison.Ordinal);
        Assert.Contains("staged = ModInstallTransactions.StateOf(targetPath);", library, StringComparison.Ordinal);
    }

    // PR #200 third review, item 7: the workspace saved and updated slots with the lenient reader (any folder of the
    // Mod's name, a shared runtime key silently dropped) and marked a restored slot current even when the hot reload
    // did not take. It now uses the overlay's strict capture, checks the folder again before writing, saves the
    // settings strictly, and marks a slot current only when the reload went through.
    [Fact]
    public void Wiring_WorkspaceSlotsAreCapturedStrictly()
    {
        string winui = Path.Combine(RepositoryRoot(), "src", "WinUI3");
        string slots = File.ReadAllText(Path.Combine(winui, "Pages", "Workspace", "WorkspacePage.StateSlots.cs"));
        MethodDeclarationSyntax Method(string name) => CSharpSyntaxTree.ParseText(slots).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.Text == name);

        Assert.DoesNotContain("ModPersistentPresetEngine.Capture(", slots, StringComparison.Ordinal);
        foreach (string name in new[] { "OnCapturePersistentSlotClicked", "UpdateSelectedPersistentSlotAsync" })
        {
            string method = Method(name).ToString();
            int capture = method.IndexOf("CaptureOneModStrictlyAsync(", StringComparison.Ordinal);
            int recheck = method.IndexOf("StillDeployedAsThisModAsync(", StringComparison.Ordinal);
            int save = method.IndexOf("SaveShell(throwOnError: true)", StringComparison.Ordinal);
            Assert.True(capture > 0 && capture < recheck && recheck < save, name);
            Assert.DoesNotContain("_host.SaveShellConfig()", method, StringComparison.Ordinal);
        }

        string restore = Method("OnRestorePersistentRuntimeClicked").ToString();
        int reload = restore.IndexOf("HotReloadLoaderWithResultAsync(", StringComparison.Ordinal);
        int marked = restore.IndexOf("if (active) slot.ActivatedAtUtc", StringComparison.Ordinal);
        Assert.True(reload > 0 && reload < marked);
        Assert.Single(restore.Split("ActivatedAtUtc =").Skip(1));

        string service = File.ReadAllText(Path.Combine(winui, "Services", "Slots", "SlotService.cs"));
        string strict = service[service.IndexOf("CaptureOneModStrictlyAsync(", StringComparison.Ordinal)..];
        Assert.True(strict.IndexOf("EnsureDeployedAsThisModAsync(", StringComparison.Ordinal)
            is > 0 and var ensured && ensured < strict.IndexOf("CaptureCombination(", StringComparison.Ordinal));
    }

    [Fact]
    public void Wiring_FileProtections()
    {
        string winui = Path.Combine(RepositoryRoot(), "src", "WinUI3");
        string Read(params string[] parts) => File.ReadAllText(Path.Combine([winui, .. parts]));
        MethodDeclarationSyntax Method(string source, string name) => CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(method => method.Identifier.Text == name);

        // 1: what the change left is noted at commit; an undo the user asks for keeps what changed since, while the
        // rollback right after a failed change does not ask.
        string install = Read("Services", "Install", "InstallService.cs");
        Assert.Contains("ModInstallTransactions.RecordCommitted(", Method(install, "CommitInstallTransactionAsync").ToString(), StringComparison.Ordinal);
        string undo = Method(install, "RollbackInstallTransactionAsync").ToString();
        Assert.Contains("afterFailure || replaced.Count > 0", undo, StringComparison.Ordinal);
        Assert.Contains("FoldersChangedSinceCommit(", undo, StringComparison.Ordinal);
        Assert.Contains("keepFolders: changed", undo, StringComparison.Ordinal);
        string library = Read("Pages", "Workspace", "WorkspacePage.LocalLibrary.cs");
        string service = Read("Services", "Install", "ModToggleService.cs");
        string combinations = Read("Services", "Combinations", "CombinationRestoreService.cs");
        Assert.Contains("clearLastTransaction: true, afterFailure: true", service, StringComparison.Ordinal);
        Assert.Contains("clearLastTransaction: true, afterFailure: true", combinations, StringComparison.Ordinal);
        Assert.DoesNotContain("afterFailure", Read("MainWindow.UpdatesHost.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("afterFailure", Read("Services", "Install", "InstallService.Backups.cs"), StringComparison.Ordinal);

        // 2: what the user agreed to is checked again after the backup, and a copy never goes into an existing folder.
        // The checks live in the body the single-flight wrapper runs (external review P2-10).
        // OV-12: the plan and questions are the shared deploy service's, the order of the change Core's ModToggleRun.
        // OV-14: what is at the target is read without asking (InspectAsync), then asked about, then run.
        string toggle = Method(service, "ToggleOnceAsync").ToString();
        Assert.Contains("ModInstallTransactions.StateOf(targetPath));", Method(service, "InspectAsync").ToString(), StringComparison.Ordinal);
        int seen = toggle.IndexOf("await InspectAsync(", StringComparison.Ordinal);
        int asked = toggle.IndexOf("ShowDangerConfirmAsync", StringComparison.Ordinal);
        int runs = toggle.IndexOf("await RunPlanAsync(plan, repository, view)", StringComparison.Ordinal);
        Assert.True(seen > 0 && seen < asked && asked < runs);
        Assert.Contains("ModToggleRun.RunAsync(request, steps)", Method(service, "RunPlanAsync").ToString(), StringComparison.Ordinal);
        string run = Method(ToggleRunSource(), "RunAsync").ToString();
        int backup = run.IndexOf("steps.BackUpAsync()", StringComparison.Ordinal);
        int recheck = run.IndexOf("steps.CheckStillAgreedAsync()", StringComparison.Ordinal);
        int change = run.IndexOf("steps.RemoveAsBackedUpAsync(backup, target)", StringComparison.Ordinal);
        Assert.True(backup > 0 && backup < recheck && recheck < change);
        string again = Method(service, "CheckStillAgreedAsync").ToString();
        Assert.Contains("ModInstallTransactions.StateOf(plan.TargetPath) == plan.SeenTarget", again, StringComparison.Ordinal);
        Assert.Contains("IsStillSelected(plan.RepositoryId, plan.RepositorySource, plan.TargetDir)", again, StringComparison.Ordinal);
        Assert.Contains("CreateInstallTransactionAsync(", Method(service, "BackUpAsync").ToString(), StringComparison.Ordinal);
        Assert.Contains("IsInRepository(modPath, repository)", Method(service, "Validate").ToString(), StringComparison.Ordinal);
        string copy = Method(service, "CopyDirectoryWithProgressAsync").ToString();
        Assert.Contains("Directory.Move(targetPath, fullTarget)", copy, StringComparison.Ordinal);
        Assert.Contains("overwrite: false", copy, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Copy(file, destinationFile, true)", copy, StringComparison.Ordinal);

        // 3: the snapshot's own bytes go to the hot reload, and a newer write after the restore is reported, not undone.
        string snapshot = Method(Read("Pages", "Workspace", "WorkspacePage.StateSlots.cs"), "RestoreUserIniSnapshotAsync").ToString();
        Assert.Contains("HotReloadLoaderAsync(userIni, written: new(restored.Written, []))", snapshot, StringComparison.Ordinal);
        Assert.Contains("catch (UserIniChangedAfterRestoreException", snapshot, StringComparison.Ordinal);

        // 4: Enter only on the repository page with the Mod list focused and nothing running; a switch drops the
        // lists and the running scan; delete checks the Mod's repository before and after the confirmation.
        string keys = Method(Read("MainWindow.Shell.cs"), "OnRootKeyDown").ToString();
        Assert.Contains("_shell.CurrentSection == PrimarySection.Repository && _workspaceView is { IsWorkspaceBusy: false } view", keys, StringComparison.Ordinal);
        Assert.Contains("view.ModListHasFocus()", keys, StringComparison.Ordinal);
        string repositories = Read("MainWindow.Repositories.cs");
        Assert.Contains("SelectRepository(repositoryId)", Method(repositories, "SwitchRepository").ToString(), StringComparison.Ordinal);
        string selecting = Method(repositories, "SelectRepository").ToString();
        Assert.Contains("_workspaceView?.ForgetRepositoryLists()", selecting, StringComparison.Ordinal);
        Assert.Contains("_pendingRepositoryRefresh = true", selecting, StringComparison.Ordinal);
        // Fourth review, item 3: a new repository is selected the same way; nothing else sets the selection here.
        Assert.Single(repositories.Split("_services.Repositories.SelectedId =").Skip(1));
        Assert.Equal(4, repositories.Split("SelectRepository(repository.Id)").Length - 1);
        Assert.Contains("CancelScanForRepositorySwitch()", Method(Read("Pages", "Workspace", "WorkspacePage.RepositoryGuard.cs"), "ForgetRepositoryLists").ToString(), StringComparison.Ordinal);
        string delete = Method(library, "OnDeleteSecondLevelClicked").ToString();
        int owner = delete.IndexOf("IsInRepository(item.Path, owner)", StringComparison.Ordinal);
        int confirm = delete.IndexOf("ShowDangerConfirmAsync", StringComparison.Ordinal);
        int still = delete.IndexOf("IsStillSelected(ownerId, ownerSource, ownerTarget)", StringComparison.Ordinal);
        int removed = delete.IndexOf("RemoveModAndItsLinks(item", StringComparison.Ordinal);
        Assert.True(owner > 0 && owner < confirm && confirm < still && still < removed);

        // 5: after a combination restore or a single deploy in copy mode, the records are saved strictly, kept aside
        // as review marks when that fails, and the result says so instead of a plain success.
        // OV-25: the service saves the records before it returns; the page shows the note it returns.
        string restore = combinations[combinations.IndexOf("if (transaction is not null) await _services.Install.CommitInstallTransactionAsync(transaction, left);", StringComparison.Ordinal)..];
        Assert.True(restore.IndexOf("SaveRecordsOrMarkForReview(repository, affected)", StringComparison.Ordinal)
            is > 0 and var strict && strict < restore.IndexOf("RecordsNotSavedNote(recordsSaved, affected)", StringComparison.Ordinal));
        string shown = Read("Pages", "Workspace", "WorkspacePage.Combinations.cs");
        shown = shown[shown.IndexOf("string recordsNote = outcome.RecordsNote;", StringComparison.Ordinal)..];
        Assert.Contains("CopyReview.RestoredButRecordsNotSaved", shown[..shown.IndexOf("catch (Exception ex)", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.True(run.IndexOf("steps.CommitAsync(backup, left)", StringComparison.Ordinal) is > 0 and var commit
            && commit < run.IndexOf("steps.AfterCommitAsync()", StringComparison.Ordinal));
        Assert.Contains("SaveRecordsOrMarkForReview(repository, recordFolders)", Method(service, "AfterCommitAsync").ToString(), StringComparison.Ordinal);
    }

    private static string ToggleRunSource()
        => File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "IntegratedModManager.Core", "Deployment", "ModToggleRun.cs"));

    private static string ToggleServiceSource()
        => File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "WinUI3", "Services", "Install", "ModToggleService.cs"));

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "test-all.ps1"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
