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
    [Fact]
    public void Wiring_SavesStrictlyKeepsAsideAndRemovesOnlyAfterASave()
    {
        SyntaxNode install = Parse("Services", "Install", "InstallService.CopyOwnership.cs");
        MethodDeclarationSyntax except = Method(install, "RestoreCopyRecordsExcept");
        InvocationExpressionSyntax save = Assert.Single(Invocations(except, "SaveShell"));
        Assert.Equal("throwOnError: true", Assert.Single(save.ArgumentList.Arguments).ToString());
        InvocationExpressionSyntax aside = Assert.Single(Invocations(except, "Write"));
        Assert.Contains("CopyReviewJournal", aside.Expression.ToString(), StringComparison.Ordinal);
        Assert.True(save.SpanStart < aside.SpanStart);
        Assert.DoesNotContain(Invocations(except, "_saveShellConfig"), _ => true);

        MethodDeclarationSyntax apply = Method(install, "ApplyPendingReviewMarks");
        InvocationExpressionSyntax strict = Assert.Single(Invocations(apply, "SaveShell"));
        Assert.Equal("throwOnError: true", Assert.Single(strict.ArgumentList.Arguments).ToString());
        Assert.True(Assert.Single(Invocations(apply, "MergeInto")).SpanStart < strict.SpanStart);
        Assert.True(strict.SpanStart < Assert.Single(Invocations(apply, "Delete")).SpanStart);
        Assert.Contains(apply.DescendantNodes().OfType<IfStatementSyntax>(), check => check.Condition.ToString() == "!settingsLoadedFromFile");

        SyntaxNode configuration = Parse("Services", "Settings", "ConfigurationService.cs");
        Assert.Single(Invocations(Method(configuration, "LoadShell"), "ApplyPendingReviewMarks"));

        SyntaxNode combinations = Parse("Pages", "Workspace", "WorkspacePage.Combinations.cs");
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
