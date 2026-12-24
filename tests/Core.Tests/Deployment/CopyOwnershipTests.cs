using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

// Issue #107: a copied folder counts as a Mod's deployment only when the manager recognises it as its own copy.
public sealed class CopyOwnershipTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-ownership-" + Guid.NewGuid().ToString("N"));
    private readonly List<CopyDeploymentRecord> _records = [];

    public CopyOwnershipTests()
    {
        Directory.CreateDirectory(Repository);
        Directory.CreateDirectory(Loader);
    }

    private string Repository => Path.Combine(_root, "Repository");
    private string Loader => Path.Combine(_root, "Loader");
    private CopyDeploymentLedger Ledger => new("repo", Repository, _records);

    public void Dispose()
    {
        DeleteTree(_root);
    }

    // Links first, without following them.
    private static void DeleteTree(string root)
    {
        if (!Directory.Exists(root)) return;
        if (DirectoryLinkDeployment.IsDirectoryLink(root)) { DirectoryLinkDeployment.RemoveLink(root); return; }
        foreach (string folder in Directory.GetDirectories(root)) DeleteTree(folder);
        Directory.Delete(root, recursive: true);
    }

    private string Mod(string relative, params (string Name, string Text)[] files)
    {
        string path = Path.Combine(Repository, relative);
        Directory.CreateDirectory(path);
        foreach (var file in files.Length == 0 ? [("mod.ini", "[TextureOverride]\nhash = 1")] : files)
            File.WriteAllText(Path.Combine(path, file.Name), file.Text);
        return path;
    }

    private static string CopyOf(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        return target;
    }

    [Fact]
    public void Ledger_ARecordedCopyStaysOwnedAfterItIsEdited()
    {
        string source = Mod(@"TestCharacter\TestModA");
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        Ledger.Record(source, copy);
        File.AppendAllText(Path.Combine(copy, "mod.ini"), "\n; edited by the user");

        Assert.True(Ledger.Owns(source, copy));
    }

    [Fact]
    public void Ledger_ClaimsAnOldIdenticalCopyAndRecordsIt()
    {
        // The migration the user chose (A): no record, same files and sizes.
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "a"), ("texture.dds", "bytes"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        CopyDeploymentLedger ledger = Ledger;

        Assert.True(ledger.Owns(source, copy));
        Assert.True(ledger.Changed);
        Assert.Equal(CopyDeploymentOrigin.ClaimedByContent, Assert.Single(_records).Origin);
    }

    [Fact]
    public void Ledger_DoesNotClaimAnEditedOldCopy()
    {
        string source = Mod(@"TestCharacter\TestModA");
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        File.AppendAllText(Path.Combine(copy, "mod.ini"), "\n; edited");

        Assert.False(Ledger.Owns(source, copy));
        Assert.Empty(_records);
    }

    // Core review of 4.9.0, P1: names and sizes alone claimed a copy whose file was edited without changing its
    // length, and a later preset restore could then remove the user's folder.
    [Fact]
    public void Ledger_DoesNotClaimACopyEditedWithoutChangingAnySize()
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "hash = 1111"), ("texture.dds", "bytes"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        File.WriteAllText(Path.Combine(copy, "mod.ini"), "hash = 2222");

        Assert.False(CopyDeploymentLedger.SameContent(source, copy));
        Assert.False(Ledger.Owns(source, copy));
        Assert.Empty(_records);
    }

    // PR #195 re-check: a claim that 4.9.0 recorded by names and sizes was trusted as it was, so a folder it had
    // claimed wrongly could still be removed by a preset restore after the upgrade.
    [Fact]
    public void Ledger_AnEarlierClaimBySizeIsDroppedWhenTheContentDiffers()
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "hash = 1111"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        File.WriteAllText(Path.Combine(copy, "mod.ini"), "hash = 2222");
        _records.Add(new CopyDeploymentRecord
        {
            RepositoryId = "repo", SourceRelativePath = @"TestCharacter\TestModA", DeployedPath = copy, Origin = CopyDeploymentOrigin.ClaimedBySize
        });
        CopyDeploymentLedger ledger = Ledger;

        Assert.False(ledger.Owns(source, copy));
        Assert.True(ledger.Changed);
        Assert.Empty(_records);
        Assert.Equal("hash = 2222", File.ReadAllText(Path.Combine(copy, "mod.ini")));
        Assert.Empty(ModCombinationDeploymentPolicy.Capture(Repository, Loader, Ledger.Owns));
    }

    [Fact]
    public void Ledger_AnEarlierClaimBySizeWithTheSameContentIsKeptAndMarkedChecked()
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "hash = 1111"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        _records.Add(new CopyDeploymentRecord
        {
            RepositoryId = "repo", SourceRelativePath = @"TestCharacter\TestModA", DeployedPath = copy, Origin = CopyDeploymentOrigin.ClaimedBySize
        });

        Assert.True(Ledger.Owns(source, copy));
        Assert.Equal(CopyDeploymentOrigin.ClaimedByContent, Assert.Single(_records).Origin);

        // From then on it is a record like any other: an edit made later does not undo it.
        File.WriteAllText(Path.Combine(copy, "mod.ini"), "hash = 2222");
        Assert.True(Ledger.Owns(source, copy));
    }

    [Theory]
    [InlineData(CopyDeploymentOrigin.Copied)]
    [InlineData(CopyDeploymentOrigin.Adopted)]
    public void Ledger_CopiedAndAdoptedRecordsAreNotCheckedAgain(string origin)
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "hash = 1111"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        File.WriteAllText(Path.Combine(copy, "mod.ini"), "edited by the user");
        _records.Add(new CopyDeploymentRecord { RepositoryId = "repo", SourceRelativePath = @"TestCharacter\TestModA", DeployedPath = copy, Origin = origin });

        Assert.True(Ledger.Owns(source, copy));
        Assert.Equal(origin, Assert.Single(_records).Origin);
    }

    // PR #195 re-check: the content is compared outside the lock. A record written meanwhile by another operation
    // must not be overwritten, and an old claim changed meanwhile must not be decided from what was seen before.
    [Fact]
    public void Ledger_ARecordWrittenDuringTheComparisonIsNotOverwritten()
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "hash = 1111"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        CopyDeploymentLedger ledger = null!;
        int compared = 0;
        ledger = new CopyDeploymentLedger("repo", Repository, _records, (first, second) =>
        {
            if (compared++ == 0) new CopyDeploymentLedger("repo", Repository, _records).Adopt(first, second);
            return CopyDeploymentLedger.SameContent(first, second);
        });

        Assert.True(ledger.Owns(source, copy));
        Assert.Equal(1, compared);
        Assert.Equal(CopyDeploymentOrigin.Adopted, Assert.Single(_records).Origin);
    }

    [Theory]
    [InlineData(CopyDeploymentOrigin.Copied, true)]
    [InlineData(CopyDeploymentOrigin.Adopted, true)]
    [InlineData(null, false)]
    public void Ledger_AnOldClaimChangedDuringTheComparisonIsDecidedAgain(string? replacedBy, bool owned)
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "hash = 1111"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        File.WriteAllText(Path.Combine(copy, "mod.ini"), "hash = 2222");
        _records.Add(new CopyDeploymentRecord
        {
            RepositoryId = "repo", SourceRelativePath = @"TestCharacter\TestModA", DeployedPath = copy, Origin = CopyDeploymentOrigin.ClaimedBySize
        });
        int compared = 0;
        var ledger = new CopyDeploymentLedger("repo", Repository, _records, (first, second) =>
        {
            if (compared++ == 0)
            {
                var other = new CopyDeploymentLedger("repo", Repository, _records);
                if (replacedBy == CopyDeploymentOrigin.Copied) other.Record(first, second);
                else if (replacedBy == CopyDeploymentOrigin.Adopted) other.Adopt(first, second);
                else other.Forget(second);
            }

            return CopyDeploymentLedger.SameContent(first, second);
        });

        Assert.Equal(owned, ledger.Owns(source, copy));
        if (replacedBy is null) Assert.Empty(_records);
        else Assert.Equal(replacedBy, Assert.Single(_records).Origin);
        Assert.Equal("hash = 2222", File.ReadAllText(Path.Combine(copy, "mod.ini")));
    }

    // PR #197 re-check: after a failed rollback the touched folders lost their records, and a scan could then claim one
    // again by its content. A folder marked for review is no Mod's, also after the records are saved and read back.
    [Fact]
    public void Ledger_AFolderMarkedForReviewIsNotClaimedEvenAfterARestart()
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "hash = 1111"));
        Mod(@"TestCharacter\TestModB", ("mod.ini", "other"));
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        Ledger.MarkForReview(copy);

        Assert.False(Ledger.Owns(source, copy));
        Assert.True(Ledger.NeedsReview(copy));

        // Saved with the settings and read back by the next start.
        var reloaded = System.Text.Json.JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(System.Text.Json.JsonSerializer.Serialize(_records))!;
        var ledger = new CopyDeploymentLedger("repo", Repository, reloaded);
        Assert.False(ledger.Owns(source, copy));
        Assert.Equal(CopyDeploymentOrigin.NeedsReview, Assert.Single(reloaded).Origin);
        Assert.Equal(string.Empty, reloaded[0].SourceRelativePath);

        // Neither counted as deployed nor planned for removal; it is shown as an external folder.
        Assert.Empty(ModCombinationDeploymentPolicy.Capture(Repository, Loader, ledger.Owns));
        ModCombinationDeploymentPlan plan = ModCombinationDeploymentPolicy.Plan(Repository, Loader, [@"TestCharacter\TestModB"], useLinks: false, ledger.Owns);
        Assert.Empty(plan.RemoveTargets);
        Assert.Contains(copy, plan.Unowned, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("hash = 1111", File.ReadAllText(Path.Combine(copy, "mod.ini")));
    }

    [Theory]
    [InlineData(CopyDeploymentOrigin.Adopted)]
    [InlineData(CopyDeploymentOrigin.Copied)]
    public void Ledger_AReviewMarkIsClearedOnlyByATakeOverOrANewDeployment(string by)
    {
        string source = Mod(@"TestCharacter\TestModA");
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        Ledger.MarkForReview(copy);

        if (by == CopyDeploymentOrigin.Adopted) Ledger.Adopt(source, copy);
        else Ledger.Record(source, copy);

        Assert.False(Ledger.NeedsReview(copy));
        Assert.Equal(by, Assert.Single(_records).Origin);
        Assert.True(Ledger.Owns(source, copy));
    }

    [Fact]
    public void Ledger_ComparesFilesLargerThanOneReadAndInSubfolders()
    {
        byte[] large = new byte[300_000];
        new Random(7).NextBytes(large);
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "a"));
        Directory.CreateDirectory(Path.Combine(source, "textures"));
        File.WriteAllBytes(Path.Combine(source, "textures", "body.dds"), large);
        string same = Path.Combine(Loader, "Same");
        string changed = Path.Combine(Loader, "Changed");
        foreach (string copy in new[] { same, changed })
        {
            CopyOf(source, copy);
            Directory.CreateDirectory(Path.Combine(copy, "textures"));
            File.WriteAllBytes(Path.Combine(copy, "textures", "body.dds"), large);
        }

        large[250_000] ^= 0xFF;
        File.WriteAllBytes(Path.Combine(changed, "textures", "body.dds"), large);

        Assert.True(CopyDeploymentLedger.SameContent(source, same));
        Assert.False(CopyDeploymentLedger.SameContent(source, changed));
    }

    [Fact]
    public void Ledger_DoesNotClaimACopyWithAnExtraOrMissingFile()
    {
        string source = Mod(@"TestCharacter\TestModA", ("mod.ini", "a"), ("b.ini", "b"));
        string extra = CopyOf(source, Path.Combine(Loader, "Extra"));
        File.WriteAllText(Path.Combine(extra, "notes.txt"), "x");
        string missing = CopyOf(source, Path.Combine(Loader, "Missing"));
        File.Delete(Path.Combine(missing, "b.ini"));

        Assert.False(CopyDeploymentLedger.SameContent(source, extra));
        Assert.False(CopyDeploymentLedger.SameContent(source, missing));
    }

    [Fact]
    public void Ledger_ARecordForAnotherSourceIsNotThisMods()
    {
        string a = Mod(@"CharacterA\Shared");
        string b = Mod(@"CharacterB\Shared", ("mod.ini", "different"));
        string copy = CopyOf(a, Path.Combine(Loader, "Shared"));
        Ledger.Record(a, copy);

        Assert.True(Ledger.Owns(a, copy));
        Assert.False(Ledger.Owns(b, copy));
    }

    // The loader folder by another path: a junction to it.
    private string LoaderLink()
    {
        string link = Path.Combine(_root, "LoaderLink");
        DirectoryLinkDeployment.CreateJunction(link, Loader);
        return link;
    }

    // The repository's loader path was changed to a link to the same folder and back. A decision made by one path left
    // the record made by the other, which then decided again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ledger_ADecisionByAnotherPathToTheFolderReplacesTheOldRecord(bool linkFirst)
    {
        string first = Mod(@"CharacterOne\Skin"), second = Mod(@"CharacterTwo\Skin", ("mod.ini", "hash = 2"));
        string direct = CopyOf(second, Path.Combine(Loader, "Skin")), linked = Path.Combine(LoaderLink(), "Skin");
        (string before, string after) = linkFirst ? (linked, direct) : (direct, linked);
        Ledger.Record(first, before);

        Ledger.Record(second, after);

        foreach (string path in new[] { before, after })
        {
            Assert.False(Ledger.Owns(first, path));
            Assert.False(Ledger.OwnsByRecord(first, path));
            Assert.True(Ledger.Owns(second, path));
            Assert.True(Ledger.OwnsByRecord(second, path));
        }
        Assert.Single(_records);
    }

    // Settings from before this fix may hold a record for each path.
    [Fact]
    public void Ledger_OfTwoRecordsForOneFolderTheNewerDecides()
    {
        string first = Mod(@"CharacterOne\Skin"), second = Mod(@"CharacterTwo\Skin", ("mod.ini", "hash = 2"));
        string direct = CopyOf(second, Path.Combine(Loader, "Skin")), linked = Path.Combine(LoaderLink(), "Skin");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _records.Add(new() { RepositoryId = "repo", SourceRelativePath = @"CharacterOne\Skin", DeployedPath = direct, RecordedAtUtc = now.AddDays(-1) });
        _records.Add(new() { RepositoryId = "repo", SourceRelativePath = @"CharacterTwo\Skin", DeployedPath = linked, RecordedAtUtc = now });

        Assert.False(Ledger.Owns(first, direct));
        Assert.True(Ledger.Owns(second, direct));
        Ledger.Forget(direct);
        Assert.Empty(_records);
    }

    [Fact]
    public void Ledger_AReviewMarkMadeByAnotherPathProtectsTheFolder()
    {
        string source = Mod(@"TestCharacter\TestModA");
        string direct = CopyOf(source, Path.Combine(Loader, "TestModA")), linked = Path.Combine(LoaderLink(), "TestModA");
        Ledger.Record(source, direct);
        Ledger.MarkForReview(linked);

        Assert.True(Ledger.NeedsReview(direct));
        Assert.False(Ledger.Owns(source, direct));

        Ledger.Adopt(source, direct);
        Assert.False(Ledger.NeedsReview(linked));
        Assert.True(Ledger.Owns(source, linked));
    }

    // An old claim by sizes that proves wrong is dropped for good, not handed to the record of the other path.
    [Fact]
    public void Ledger_AWrongOldClaimDropsEveryRecordOfTheFolder()
    {
        string source = Mod(@"TestCharacter\TestModA");
        string direct = CopyOf(source, Path.Combine(Loader, "TestModA")), linked = Path.Combine(LoaderLink(), "TestModA");
        File.AppendAllText(Path.Combine(direct, "mod.ini"), "; edited");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _records.Add(new() { RepositoryId = "repo", SourceRelativePath = @"TestCharacter\TestModA", DeployedPath = linked, RecordedAtUtc = now.AddDays(-1), Origin = CopyDeploymentOrigin.ClaimedBySize });
        _records.Add(new() { RepositoryId = "repo", SourceRelativePath = @"TestCharacter\TestModA", DeployedPath = direct, RecordedAtUtc = now, Origin = CopyDeploymentOrigin.ClaimedBySize });

        Assert.False(Ledger.Owns(source, direct));
        Assert.Empty(_records);
    }

    [Fact]
    public void Ledger_ForgetsARemovedCopy()
    {
        string source = Mod(@"TestCharacter\TestModA");
        string copy = CopyOf(source, Path.Combine(Loader, "TestModA"));
        Ledger.Record(source, copy);
        Ledger.Forget(copy);
        File.AppendAllText(Path.Combine(copy, "mod.ini"), "\n; changed");

        Assert.Empty(_records);
        Assert.False(Ledger.Owns(source, copy));
    }

    [Fact]
    public void Plan_KeepsAnUnrelatedFolderWithTheSameNameOutOfTheRemoval()
    {
        // The reproduction: TestModA in the loader is the user's own folder; the preset holds only TestModB.
        Mod(@"TestCharacter\TestModA");
        Mod(@"TestCharacter\TestModB");
        string foreign = Path.Combine(Loader, "TestModA");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "foreign-user-data.txt"), "keep");

        ModCombinationDeploymentPlan plan = ModCombinationDeploymentPolicy.Plan(Repository, Loader, [@"TestCharacter\TestModB"], useLinks: false, Ledger.Owns);

        Assert.DoesNotContain(foreign, plan.RemoveTargets, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(foreign, plan.Unowned, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(ModCombinationDeploymentPolicy.Capture(Repository, Loader, Ledger.Owns));
    }

    [Fact]
    public void Plan_RemovesARecordedCopy()
    {
        string a = Mod(@"TestCharacter\TestModA");
        Mod(@"TestCharacter\TestModB");
        string copy = CopyOf(a, Path.Combine(Loader, "TestModA"));
        Ledger.Record(a, copy);
        File.AppendAllText(Path.Combine(copy, "mod.ini"), "\n; edited");

        ModCombinationDeploymentPlan plan = ModCombinationDeploymentPolicy.Plan(Repository, Loader, [@"TestCharacter\TestModB"], useLinks: false, Ledger.Owns);

        Assert.Contains(copy, plan.RemoveTargets, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(plan.Unowned);
    }

    [Fact]
    public void Capture_ARecordPicksOneOfTwoSourcesWithTheSameName()
    {
        // Same-named sources: the record says whose copy it is, instead of guessing or failing.
        string a = Mod(@"CharacterA\Shared");
        Mod(@"CharacterB\Shared", ("mod.ini", "different"));
        Ledger.Record(a, CopyOf(a, Path.Combine(Loader, "Shared")));

        Assert.Equal([@"CharacterA\Shared"], ModCombinationDeploymentPolicy.Capture(Repository, Loader, Ledger.Owns));
    }

    [Fact]
    public void Plan_AnExternalJunctionIsNeitherOwnedNorRemoved()
    {
        Mod(@"TestCharacter\TestModB");
        string outside = Path.Combine(_root, "Outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        Mod(@"TestCharacter\TestModA");
        DirectoryLinkDeployment.CreateJunction(Path.Combine(Loader, "TestModA"), outside);

        ModCombinationDeploymentPlan plan = ModCombinationDeploymentPolicy.Plan(Repository, Loader, [@"TestCharacter\TestModB"], useLinks: false, Ledger.Owns);

        Assert.Empty(plan.RemoveTargets);
        Assert.True(File.Exists(Path.Combine(outside, "keep.txt")));
    }

    [Fact]
    public void Plan_AnExternalFolderInTheWayIsNotInstalledOver()
    {
        Mod(@"TestCharacter\TestModA");
        string foreign = Path.Combine(Loader, "TestModA");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "foreign-user-data.txt"), "keep");

        ModCombinationDeploymentPlan plan = ModCombinationDeploymentPolicy.Plan(Repository, Loader, [@"TestCharacter\TestModA"], useLinks: false, Ledger.Owns);

        Assert.Empty(plan.InstallSources);
        Assert.Contains(foreign, plan.Unowned, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Preview_ShowsTheExternalFolderAndKeepsIt()
    {
        Mod(@"TestCharacter\TestModA");
        Mod(@"TestCharacter\TestModB");
        string foreign = Path.Combine(Loader, "TestModA");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "foreign-user-data.txt"), "keep");
        var request = new CombinationRestoreRequest(Repository, Loader, [@"TestCharacter\TestModB"], false, false, [], string.Empty, Ledger.Owns);

        CombinationRestorePreview preview = CombinationRestorePreviewService.Prepare(request);

        Assert.True(preview.CanRestore);
        Assert.Contains(preview.Mods, mod => mod.Action == CombinationModAction.UnownedCopy && mod.Path.Equals(foreign, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(preview.Mods, mod => mod.Action == CombinationModAction.Remove);
    }

    [Fact]
    public void Preview_BlocksTheRestoreWhenAnExternalFolderIsInTheWay()
    {
        Mod(@"TestCharacter\TestModA");
        Directory.CreateDirectory(Path.Combine(Loader, "TestModA"));
        File.WriteAllText(Path.Combine(Loader, "TestModA", "foreign-user-data.txt"), "keep");
        var request = new CombinationRestoreRequest(Repository, Loader, [@"TestCharacter\TestModA"], false, false, [], string.Empty, Ledger.Owns);

        CombinationRestorePreview preview = CombinationRestorePreviewService.Prepare(request);

        Assert.False(preview.CanRestore);
        Assert.Contains(preview.Issues, issue => issue.Code == CombinationPreviewIssueCode.UnownedCopyInTheWay);
    }

    [Fact]
    public void Preview_AfterTakingOverTheFolderIsTheModsDeployment()
    {
        string a = Mod(@"TestCharacter\TestModA");
        Mod(@"TestCharacter\TestModB");
        string foreign = Path.Combine(Loader, "TestModA");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "edited-copy.txt"), "x");
        Ledger.Adopt(a, foreign);
        var request = new CombinationRestoreRequest(Repository, Loader, [@"TestCharacter\TestModB"], false, false, [], string.Empty, Ledger.Owns);

        CombinationRestorePreview preview = CombinationRestorePreviewService.Prepare(request);

        Assert.Contains(preview.Mods, mod => mod.Action == CombinationModAction.Remove && mod.Path.Equals(foreign, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(CopyDeploymentOrigin.Adopted, Assert.Single(_records).Origin);
    }

    // Taking over an external folder needs the one repository Mod with its name (stage J finish, step 4: moved to Core).
    [Fact]
    public void SourceForDeployedFolder_FindsTheOneModWithThatName()
    {
        string a = Mod(@"TestCharacter\TestModA");
        Mod(@"TestCharacter\TestModB");

        Assert.Equal(a, CopyDeploymentLedger.SourceForDeployedFolder(Repository, Path.Combine(Loader, "testmoda") + Path.DirectorySeparatorChar));
        Assert.Null(CopyDeploymentLedger.SourceForDeployedFolder(Repository, Path.Combine(Loader, "Unknown")));
    }

    [Fact]
    public void SourceForDeployedFolder_IsUnknownWhenTwoCharactersHaveTheName()
    {
        Mod(@"TestCharacter\Shared");
        Mod(@"OtherCharacter\Shared");

        Assert.Null(CopyDeploymentLedger.SourceForDeployedFolder(Repository, Path.Combine(Loader, "Shared")));
        Assert.Null(CopyDeploymentLedger.SourceForDeployedFolder(Path.Combine(_root, "Missing"), Path.Combine(Loader, "Shared")));
    }

    [Fact]
    public void SourceForDeployedFolder_DoesNotFollowLinkedCharacters()
    {
        string outside = Path.Combine(_root, "Outside");
        Directory.CreateDirectory(Path.Combine(outside, "Linked"));
        DirectoryLinkDeployment.CreateJunction(Path.Combine(Repository, "LinkedCharacter"), outside);

        Assert.Null(CopyDeploymentLedger.SourceForDeployedFolder(Repository, Path.Combine(Loader, "Linked")));
    }
}
