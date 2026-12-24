using IntegratedModManager.Core.Deployment;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntegratedModManager.Core.Tests;

// PR #197 re-check: review marks saved through a call that only logs a failed write could be lost, and a restart
// would then read the old copy records back. Marks that cannot be saved with the settings go to a file beside them.
public sealed class CopyReviewJournalTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-journal-" + Guid.NewGuid().ToString("N"));

    private string Repository => Path.Combine(_root, "Repository");
    private string Loader => Path.Combine(_root, "Loader");
    private string Journal => Path.Combine(_root, CopyReviewJournal.FileName);

    public CopyReviewJournalTests()
    {
        Directory.CreateDirectory(Path.Combine(Repository, "Character", "Skin"));
        File.WriteAllText(Path.Combine(Repository, "Character", "Skin", "mod.ini"), "hash = 1");
        Directory.CreateDirectory(Path.Combine(Loader, "Skin"));
        File.WriteAllText(Path.Combine(Loader, "Skin", "mod.ini"), "hash = 1");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void AMarkKeptAsideStillProtectsTheFolderAfterARestart()
    {
        string source = Path.Combine(Repository, "Character", "Skin");
        string folder = Path.Combine(Loader, "Skin");
        // The settings on disk still hold the record from before the failed rollback.
        var saved = new List<CopyDeploymentRecord> { new() { RepositoryId = "repo", SourceRelativePath = @"Character\Skin", DeployedPath = folder } };
        var session = new List<CopyDeploymentRecord>(saved);
        new CopyDeploymentLedger("repo", Repository, session).MarkForReview(folder);

        CopyReviewJournal.Write(Journal, session.Where(record => record.Origin == CopyDeploymentOrigin.NeedsReview));

        // Next start: the old settings load, then the kept marks go in over their records.
        var restarted = System.Text.Json.JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(System.Text.Json.JsonSerializer.Serialize(saved))!;
        Assert.True(new CopyDeploymentLedger("repo", Repository, restarted).Owns(source, folder));
        Assert.Equal(1, CopyReviewJournal.MergeInto(restarted, CopyReviewJournal.Read(Journal)));

        var ledger = new CopyDeploymentLedger("repo", Repository, restarted);
        Assert.False(ledger.Owns(source, folder));
        Assert.True(ledger.NeedsReview(folder));
        Assert.Equal(CopyDeploymentOrigin.NeedsReview, Assert.Single(restarted).Origin);
    }

    // PR #197 re-check: a mark kept aside must not undo a take-over (or a new deployment) made after it.
    [Theory]
    [InlineData(CopyDeploymentOrigin.Adopted)]
    [InlineData(CopyDeploymentOrigin.Copied)]
    public void MergeInto_ALaterDecisionForTheFolderWinsOverAKeptMark(string decidedBy)
    {
        string source = Path.Combine(Repository, "Character", "Skin");
        string folder = Path.Combine(Loader, "Skin");
        var session = new List<CopyDeploymentRecord>();
        var ledger = new CopyDeploymentLedger("repo", Repository, session);
        ledger.MarkForReview(folder);
        CopyReviewJournal.Write(Journal, session.ToList());
        Thread.Sleep(20);
        if (decidedBy == CopyDeploymentOrigin.Adopted) ledger.Adopt(source, folder);
        else ledger.Record(source, folder);

        // Restart: the settings with the take-over were saved; the kept mark is older.
        var restarted = System.Text.Json.JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(System.Text.Json.JsonSerializer.Serialize(session))!;
        Assert.Equal(0, CopyReviewJournal.MergeInto(restarted, CopyReviewJournal.Read(Journal)));

        Assert.Equal(decidedBy, Assert.Single(restarted).Origin);
        Assert.True(new CopyDeploymentLedger("repo", Repository, restarted).Owns(source, folder));
        // The decision holds the mark, so the file may go once these records were saved.
        Assert.True(CopyReviewJournal.IsHeldBy(restarted, CopyReviewJournal.Read(Journal)));
    }

    // The mark was kept aside while the loader folder was reached through a link; the settings name the folder itself.
    [Fact]
    public void AMarkMadeByAnotherPathToTheFolderIsForThatFolder()
    {
        string link = Path.Combine(_root, "LoaderLink");
        DirectoryLinkDeployment.CreateJunction(link, Loader);
        try
        {
            string folder = Path.Combine(Loader, "Skin"), linked = Path.Combine(link, "Skin");
            var marked = new List<CopyDeploymentRecord>();
            new CopyDeploymentLedger("repo", Repository, marked).MarkForReview(linked);
            CopyReviewJournal.Write(Journal, marked);
            var restarted = new List<CopyDeploymentRecord>
            {
                new() { RepositoryId = "repo", SourceRelativePath = @"Character\Skin", DeployedPath = folder, RecordedAtUtc = marked[0].RecordedAtUtc.AddDays(-1) }
            };

            Assert.Equal(1, CopyReviewJournal.MergeInto(restarted, CopyReviewJournal.Read(Journal)));
            Assert.Equal(CopyDeploymentOrigin.NeedsReview, Assert.Single(restarted).Origin);

            // An undo of the folder settles it, whichever path the undo names.
            Assert.True(CopyReviewJournal.SettleAfterUndo(Journal, [folder], DateTimeOffset.UtcNow.AddSeconds(1)));
            Assert.False(File.Exists(Journal));
        }
        finally
        {
            DirectoryLinkDeployment.RemoveLink(link);
        }
    }

    // A record read without a time (written by hand, or by a version that had none) never counts as a later decision.
    [Fact]
    public void MergeInto_ARecordWithoutATimeDoesNotWinOverAMark()
    {
        string folder = Path.Combine(Loader, "Skin");
        var marked = new List<CopyDeploymentRecord>();
        new CopyDeploymentLedger("repo", Repository, marked).MarkForReview(folder);
        var restarted = System.Text.Json.JsonSerializer.Deserialize<List<CopyDeploymentRecord>>(
            $$"""[ { "RepositoryId": "repo", "SourceRelativePath": "Character/Skin", "DeployedPath": {{System.Text.Json.JsonSerializer.Serialize(folder)}}, "Origin": "copied" } ]""")!;

        Assert.Equal(1, CopyReviewJournal.MergeInto(restarted, marked));
        Assert.Equal(CopyDeploymentOrigin.NeedsReview, Assert.Single(restarted).Origin);
    }

    // PR #197 re-check: a save that succeeded does not by itself mean the file's marks were in it.
    [Fact]
    public void DeleteIfHeldBy_RemovesTheFileOnlyWhenTheSavedRecordsHoldEveryMark()
    {
        string a = Path.Combine(Loader, "A"), b = Path.Combine(Loader, "B");
        var marked = new List<CopyDeploymentRecord>();
        var ledger = new CopyDeploymentLedger("repo", Repository, marked);
        ledger.MarkForReview(a);
        ledger.MarkForReview(b);
        CopyReviewJournal.Write(Journal, marked.ToList());

        Assert.False(CopyReviewJournal.DeleteIfHeldBy(Journal, []));
        Assert.False(CopyReviewJournal.DeleteIfHeldBy(Journal, marked.Take(1)));
        Assert.True(File.Exists(Journal));
        // A record older than the mark (from before the failed rollback) does not hold it.
        Assert.False(CopyReviewJournal.DeleteIfHeldBy(Journal,
            [marked[0], new CopyDeploymentRecord { RepositoryId = "repo", SourceRelativePath = "x", DeployedPath = b, RecordedAtUtc = DateTimeOffset.UtcNow.AddDays(-1) }]));

        Assert.True(CopyReviewJournal.DeleteIfHeldBy(Journal, marked));
        Assert.False(File.Exists(Journal));
        Assert.True(CopyReviewJournal.DeleteIfHeldBy(Journal, []));
    }

    [Fact]
    public void DeleteIfHeldBy_KeepsAFileThatCannotBeRead()
    {
        File.WriteAllText(Journal, "not json");

        Assert.ThrowsAny<Exception>(() => CopyReviewJournal.DeleteIfHeldBy(Journal, []));
        Assert.Equal("not json", File.ReadAllText(Journal));
    }

    [Fact]
    public void Write_KeepsEarlierMarksAndReplacesOnesForTheSameFolder()
    {
        CopyDeploymentRecord Mark(string repository, string name) => new()
        {
            RepositoryId = repository, DeployedPath = Path.Combine(Loader, name), Origin = CopyDeploymentOrigin.NeedsReview
        };
        CopyReviewJournal.Write(Journal, [Mark("repo", "A"), Mark("repo", "B")]);
        CopyReviewJournal.Write(Journal, [Mark("repo", "B"), Mark("other", "A")]);

        List<CopyDeploymentRecord> marks = CopyReviewJournal.Read(Journal);

        Assert.Equal(3, marks.Count);
        Assert.Single(marks, mark => mark.RepositoryId == "repo" && mark.DeployedPath.EndsWith("B", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp-*"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""[ { "RepositoryId": "repo", "DeployedPath": "x", "Origin": "copied" } ]""")]
    [InlineData("""[ { "RepositoryId": "repo", "DeployedPath": "", "Origin": "review" } ]""")]
    // PR #197 re-check: well-formed JSON with a path that only fails once it is used.
    [InlineData("""[ { "RepositoryId": "repo", "DeployedPath": "relative\\Skin", "Origin": "review" } ]""")]
    [InlineData("""[ { "RepositoryId": "repo", "DeployedPath": "C:\\Loader\\Sk\u0000in", "Origin": "review" } ]""")]
    [InlineData("""[ { "RepositoryId": "repo", "DeployedPath": "C:\\Loader\\Sk|in", "Origin": "review" } ]""")]
    [InlineData("""[ { "RepositoryId": "repo", "DeployedPath": "C:\\", "Origin": "review" } ]""")]
    [InlineData("""[ { "RepositoryId": "", "DeployedPath": "C:\\Loader\\Skin", "Origin": "review" } ]""")]
    public void Read_AFileThatCannotBeReadIsNeverTakenForEmpty(string text)
    {
        File.WriteAllText(Journal, text);

        Assert.ThrowsAny<Exception>(() => CopyReviewJournal.Read(Journal));
        // Adding to it fails too, instead of replacing the marks it may hold.
        Assert.ThrowsAny<Exception>(() => CopyReviewJournal.Write(Journal,
            [new CopyDeploymentRecord { RepositoryId = "repo", DeployedPath = Path.Combine(Loader, "Skin"), Origin = CopyDeploymentOrigin.NeedsReview }]));
        Assert.Equal(text, File.ReadAllText(Journal));
    }

    // The window parts: the marks are saved strictly, kept aside when that fails, merged in at start, and the file is
    // removed only after the settings holding them were saved.
    // PR #200 re-check: with the settings file gone, the start creates repositories with new ids. A mark naming the old
    // id protected nothing, and with no record at all an identical copy was claimed.
    [Fact]
    public void Rehome_AMarkWhoseRepositoryIsGoneProtectsTheFolderInTheRepositoryHoldingIt()
    {
        string source = Path.Combine(Repository, "Character", "Skin");
        string folder = Path.Combine(Loader, "Skin");
        var mark = new CopyDeploymentRecord { RepositoryId = "old", DeployedPath = folder, Origin = CopyDeploymentOrigin.NeedsReview, RecordedAtUtc = DateTimeOffset.UtcNow };
        var records = new List<CopyDeploymentRecord>();
        Assert.True(new CopyDeploymentLedger("new", Repository, records).Owns(source, folder));
        records.Clear();

        List<CopyDeploymentRecord> rehomed = CopyReviewJournal.Rehome([mark], [("new", Loader), ("other", Path.Combine(_root, "Elsewhere"))]);
        CopyReviewJournal.MergeInto(records, rehomed);

        CopyDeploymentRecord moved = Assert.Single(rehomed);
        Assert.Equal("new", moved.RepositoryId);
        Assert.Equal(mark.RecordedAtUtc, moved.RecordedAtUtc);
        Assert.False(new CopyDeploymentLedger("new", Repository, records).Owns(source, folder));
        Assert.Equal("old", mark.RepositoryId);
    }

    [Fact]
    public void Rehome_KeepsAMarkOfAKnownRepositoryAndOneNoSingleRepositoryHolds()
    {
        string folder = Path.Combine(Loader, "Skin");
        var known = new CopyDeploymentRecord { RepositoryId = "a", DeployedPath = folder, Origin = CopyDeploymentOrigin.NeedsReview };
        var shared = new CopyDeploymentRecord { RepositoryId = "gone", DeployedPath = folder, Origin = CopyDeploymentOrigin.NeedsReview };
        var outside = new CopyDeploymentRecord { RepositoryId = "gone", DeployedPath = Path.Combine(_root, "Other", "Skin"), Origin = CopyDeploymentOrigin.NeedsReview };
        var root = new CopyDeploymentRecord { RepositoryId = "gone", DeployedPath = Loader, Origin = CopyDeploymentOrigin.NeedsReview };

        List<CopyDeploymentRecord> result = CopyReviewJournal.Rehome([known, shared, outside, root], [("a", Loader), ("b", Loader + Path.DirectorySeparatorChar), ("c", null)]);

        Assert.Same(known, result[0]);
        Assert.Same(shared, result[1]);
        Assert.Same(outside, result[2]);
        Assert.Same(root, result[3]);
        Assert.Same(outside, CopyReviewJournal.Rehome([outside], [("a", Loader + "-copy")])[0]);
    }

    [Fact]
    public void Write_ReplacingPutsTheRehomedMarksInPlaceOfTheOldOnes()
    {
        string folder = Path.Combine(Loader, "Skin");
        var old = new CopyDeploymentRecord { RepositoryId = "old", DeployedPath = folder, Origin = CopyDeploymentOrigin.NeedsReview };
        var other = new CopyDeploymentRecord { RepositoryId = "old", DeployedPath = Path.Combine(Loader, "Other"), Origin = CopyDeploymentOrigin.NeedsReview };
        CopyReviewJournal.Write(Journal, [old, other]);
        List<CopyDeploymentRecord> rehomed = CopyReviewJournal.Rehome([old], [("new", Loader)]);

        CopyReviewJournal.Write(Journal, rehomed, replacing: [old]);

        List<CopyDeploymentRecord> kept = CopyReviewJournal.Read(Journal);
        Assert.Equal(2, kept.Count);
        Assert.Contains(kept, mark => mark.RepositoryId == "new" && mark.DeployedPath == folder);
        Assert.Contains(kept, mark => mark.RepositoryId == "old" && mark.DeployedPath == other.DeployedPath);
        Assert.True(CopyReviewJournal.IsHeldBy(rehomed.Append(other), kept));
    }

    [Fact]
    public void Wiring_SavesStrictlyKeepsAsideAndRemovesOnlyAfterASave()
    {
        SyntaxNode install = Parse("Services", "Install", "InstallService.CopyOwnership.cs");
        // The rollback's marks and an undo's records go through the same strict save (PR #200 re-check).
        Assert.Single(Invocations(Method(install, "RestoreCopyRecordsExcept"), "SaveRecordsOrMarkForReview"));
        MethodDeclarationSyntax except = Method(install, "SaveRecordsOrMarkForReview");
        InvocationExpressionSyntax save = Assert.Single(Invocations(except, "SaveShell"));
        Assert.Equal("throwOnError: true", Assert.Single(save.ArgumentList.Arguments).ToString());
        InvocationExpressionSyntax aside = Assert.Single(Invocations(except, "Write"));
        Assert.Contains("CopyReviewJournal", aside.Expression.ToString(), StringComparison.Ordinal);
        Assert.True(save.SpanStart < aside.SpanStart);
        Assert.DoesNotContain(Invocations(except, "_saveShellConfig"), _ => true);

        MethodDeclarationSyntax apply = Method(install, "ApplyPendingReviewMarks");
        // Reading and merging share one protective branch.
        InvocationExpressionSyntax merge = Assert.Single(Invocations(apply, "MergeInto"));
        TryStatementSyntax guarded = merge.Ancestors().OfType<TryStatementSyntax>().First();
        Assert.True(guarded.Block.Span.Contains(merge.Span));
        Assert.Contains("UnreadableReviewJournal = path", Assert.Single(guarded.Catches).ToString(), StringComparison.Ordinal);
        InvocationExpressionSyntax strict = Assert.Single(Invocations(apply, "SaveShell"));
        Assert.Equal("throwOnError: true", Assert.Single(strict.ArgumentList.Arguments).ToString());
        Assert.True(Assert.Single(Invocations(apply, "MergeInto")).SpanStart < strict.SpanStart);
        Assert.True(strict.SpanStart < Assert.Single(Invocations(apply, "TryDeleteReviewJournal")).SpanStart);
        Assert.Contains(apply.DescendantNodes().OfType<IfStatementSyntax>(), check => check.Condition.ToString() == "!settingsLoadedFromFile");
        // Nothing removes the file except through the check that its marks were saved.
        Assert.DoesNotContain(Invocations(install, "Delete"), call => call.Expression.ToString().StartsWith("File.", StringComparison.Ordinal));
        Assert.Single(Invocations(Method(install, "TryDeleteReviewJournal"), "DeleteIfHeldBy"));
        Assert.Contains(Invocations(except, "TryDeleteReviewJournal"), call => call.ArgumentList.Arguments.Count == 1);

        // An unreadable file stops every ownership decision and every take-over.
        MethodDeclarationSyntax owns = Method(install, "OwnsCopy");
        Assert.Contains("UnreadableReviewJournal is not null", owns.ToString(), StringComparison.Ordinal);
        Assert.Contains("UnreadableReviewJournal is not null", Method(install, "AdoptCopies").ToString(), StringComparison.Ordinal);
        Assert.Contains("UnreadableReviewJournal = path", apply.ToString(), StringComparison.Ordinal);

        SyntaxNode configuration = Parse("Services", "Settings", "ConfigurationService.cs");
        // PR #200 re-check: also when the settings file is missing, before the settings are written.
        InvocationExpressionSyntax[] applies = Invocations(Method(configuration, "LoadShell"), "ApplyPendingReviewMarks").ToArray();
        Assert.Equal(2, applies.Length);
        IfStatementSyntax missing = Assert.Single(Method(configuration, "LoadShell").DescendantNodes().OfType<IfStatementSyntax>(),
            // External review P2-31: a missing file with backups is read from its backup instead.
            check => check.Condition.ToString()
                == "!File.Exists(_services.ShellConfig.ShellConfigPath) && !_services.ShellConfig.HasBackup(_services.ShellConfig.ShellConfigPath)");
        InvocationExpressionSyntax early = Assert.Single(applies, call => missing.Statement.Span.Contains(call.Span));
        Assert.Equal("settingsLoadedFromFile: false", Assert.Single(early.ArgumentList.Arguments).ToString());
        Assert.True(early.SpanStart < Assert.Single(Invocations(missing, "SaveShell")).SpanStart);
        Assert.Contains("CopyReviewJournal.Rehome(", apply.ToString(), StringComparison.Ordinal);

        SyntaxNode combinations = Parse("Services", "Combinations", "CombinationRestoreService.cs");
        string restore = Assert.Single(combinations.DescendantNodes().OfType<MethodDeclarationSyntax>(),
            method => Invocations(method, "RestoreCopyRecordsExcept").Any()).ToString();
        Assert.Contains("ReviewMarksSaved.InJournal", restore, StringComparison.Ordinal);
        Assert.Contains("ReviewMarksSaved.NotSaved", restore, StringComparison.Ordinal);
    }

    private static SyntaxNode Parse(params string[] parts)
        => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine([RepositoryRoot(), "src", "WinUI3", .. parts]))).GetRoot();

    private static MethodDeclarationSyntax Method(SyntaxNode root, string name)
        => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), method => method.Identifier.ValueText == name);

    private static IEnumerable<InvocationExpressionSyntax> Invocations(SyntaxNode node, string name)
        => node.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(invocation => invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText == name,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText == name,
            _ => false
        });

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "IntegratedModManager.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
