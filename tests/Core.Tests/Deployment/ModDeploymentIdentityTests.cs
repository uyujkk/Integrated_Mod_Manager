using IntegratedModManager.Core.Deployment;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntegratedModManager.Core.Tests;

// Core review of c11cd84, finding 03: slot restores, the shortcut panel and "write as Mod defaults" only checked that a
// folder with the Mod's name existed, so an external copy of that name was written as this Mod.
public sealed class ModDeploymentIdentityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-identity-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _links = [];

    private string Source => Path.Combine(_root, "Repository", "Character", "Skin");
    private string Deployed => Path.Combine(_root, "Loader", "Skin");

    public ModDeploymentIdentityTests()
    {
        Directory.CreateDirectory(Source);
        File.WriteAllText(Path.Combine(Source, "mod.ini"), "global persist $state = 3");
        Directory.CreateDirectory(Path.Combine(_root, "Loader"));
    }

    public void Dispose()
    {
        foreach (string link in _links.Where(DirectoryLinkDeployment.IsDirectoryLink)) DirectoryLinkDeployment.RemoveLink(link);
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Of_NamesEachKindOfFolder()
    {
        Assert.Equal(ModDeploymentKind.NotDeployed, ModDeploymentIdentity.Of(Source, Deployed, (_, _) => true));

        File.WriteAllText(Deployed, "x");
        Assert.Equal(ModDeploymentKind.File, ModDeploymentIdentity.Of(Source, Deployed, (_, _) => true));
        File.Delete(Deployed);

        Link(Deployed, Source);
        Assert.Equal(ModDeploymentKind.Linked, ModDeploymentIdentity.Of(Source, Deployed, (_, _) => false));
        DirectoryLinkDeployment.RemoveLink(Deployed);

        string other = Directory.CreateDirectory(Path.Combine(_root, "Repository", "Other", "Skin")).FullName;
        Link(Deployed, other);
        Assert.Equal(ModDeploymentKind.ForeignLink, ModDeploymentIdentity.Of(Source, Deployed, (_, _) => true));
        DirectoryLinkDeployment.RemoveLink(Deployed);
    }

    [Fact]
    public void Of_ACopyIsThisModOnlyWhenItIsOwned()
    {
        Directory.CreateDirectory(Deployed);
        File.WriteAllText(Path.Combine(Deployed, "mod.ini"), "global persist $state = 3");
        string? asked = null;

        Assert.Equal(ModDeploymentKind.OwnedCopy, ModDeploymentIdentity.Of(Source, Deployed, (source, target) => { asked = target; return true; }));
        Assert.Equal(Deployed, asked);
        Assert.Equal(ModDeploymentKind.ExternalCopy, ModDeploymentIdentity.Of(Source, Deployed, (_, _) => false));
        Assert.True(ModDeploymentIdentity.IsThisMod(ModDeploymentKind.OwnedCopy));
        Assert.True(ModDeploymentIdentity.IsThisMod(ModDeploymentKind.Linked));
        Assert.False(ModDeploymentIdentity.IsThisMod(ModDeploymentKind.ExternalCopy));
        Assert.False(ModDeploymentIdentity.IsThisMod(ModDeploymentKind.ForeignLink));
    }

    // The same check, with the real ledger: an external copy with the same name and the same INI variables is not
    // this Mod, and checking it changes nothing in it.
    [Fact]
    public void Of_WithTheLedgerAnExternalSameNamedCopyIsNotThisModAndIsLeftAsItWas()
    {
        Directory.CreateDirectory(Deployed);
        const string external = "global persist $state = 1\n; the user's own";
        File.WriteAllText(Path.Combine(Deployed, "mod.ini"), external);
        var records = new List<CopyDeploymentRecord>();
        var ledger = new CopyDeploymentLedger("repo", Path.Combine(_root, "Repository"), records);

        Assert.Equal(ModDeploymentKind.ExternalCopy, ModDeploymentIdentity.Of(Source, Deployed, ledger.Owns));
        Assert.Empty(records);
        Assert.Equal(external, File.ReadAllText(Path.Combine(Deployed, "mod.ini")));
    }

    // Every place that writes slot values goes through the check, and checks again after its confirmation dialog.
    [Fact]
    public void SlotWriters_CheckTheDeploymentAndNotOnlyTheFolderName()
    {
        MethodDeclarationSyntax restore = MethodCalling("WorkspacePage.StateSlots.cs", "PlanRuntimeRestore");
        Assert.Equal(2, Calls(restore, "EnsureDeployedAsThisModAsync"));
        Assert.True(Position(restore, "EnsureDeployedAsThisModAsync", last: true) < Position(restore, "ApplyRuntimeRestore"));

        // A slot chosen in the overlay, and an EFF switch set by its value.
        MethodDeclarationSyntax[] panel = MethodsCalling(Path.Combine("..", "..", "Services", "Slots", "SlotService.cs"), "PlanRuntimeRestore");
        Assert.Equal(2, panel.Length);
        Assert.All(panel, method => Assert.True(Position(method, "EnsureDeployedAsThisModAsync") < Position(method, "PlanRuntimeRestore")));

        MethodDeclarationSyntax capture = MethodCalling(Path.Combine("..", "..", "Services", "Shortcuts", "ShortcutPanelService.Presets.cs"), "CaptureCombination");
        Assert.True(Position(capture, "EnsureDeployedAsThisModAsync") < Position(capture, "ShowAsync"));
        // PR #197 re-check: and again after the dialog and the capture preparation, right before the values are read.
        Assert.True(Position(capture, "PrepareOverlayCaptureAsync") < Position(capture, "EnsureDeployedAsThisModAsync", last: true));
        Assert.True(Position(capture, "EnsureDeployedAsThisModAsync", last: true) < Position(capture, "CaptureCombination"));
        Assert.DoesNotContain("DeployThisModUnderItsMatching", capture.ToString(), StringComparison.Ordinal);

        MethodDeclarationSyntax defaults = MethodCalling("WorkspacePage.StateSlots.cs", "PlanModIniDefaults");
        Assert.Equal(2, Calls(defaults, "DeploymentKindAsync"));
        Assert.DoesNotContain("plans[0]", defaults.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Directory.Exists", restore.ToString() + string.Concat<MethodDeclarationSyntax>(panel) + defaults, StringComparison.Ordinal);
    }

    // Core review of e4b8fa2, P1: after a failed rollback of a combination restore, the copy records from before were
    // written back although the folders were not all put back.
    [Fact]
    public void CombinationRestore_WritesTheOldRecordsBackOnlyAfterAFullRollback()
    {
        MethodDeclarationSyntax restore = MethodCalling(Path.Combine("..", "..", "Services", "Combinations", "CombinationRestoreService.cs"), "RollbackInstallTransactionAsync");
        InvocationExpressionSyntax writeBack = Assert.Single(Invocations(restore, "RestoreCopyRecords"));
        Assert.Contains("repository", Assert.Single(Invocations(restore, "RestoreCopyRecordsExcept")).ArgumentList.ToString(), StringComparison.Ordinal);
        IfStatementSyntax guard = writeBack.Ancestors().OfType<IfStatementSyntax>().First();
        // PR #200 tenth and eleventh reviews: and only when every folder to remove was as backed up.
        Assert.Equal("rolledBack && notAsBackedUp.Count == 0", guard.Condition.ToString());
        Assert.True(guard.Statement.Span.Contains(writeBack.Span));
        Assert.Contains(Invocations(restore, "RestoreCopyRecordsExcept"), call => guard.Else!.Span.Contains(call.Span));
        Assert.Contains(restore.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
            assignment => assignment.Left.ToString() == "rolledBack" && assignment.Right.ToString().Contains("RollbackInstallTransactionAsync", StringComparison.Ordinal));
    }

    private void Link(string link, string target)
    {
        DirectoryLinkDeployment.CreateJunction(link, target);
        _links.Add(link);
    }

    private static MethodDeclarationSyntax MethodCalling(string file, string name) => Assert.Single(MethodsCalling(file, name));

    private static MethodDeclarationSyntax[] MethodsCalling(string file, string name)
    {
        string path = Path.GetFullPath(Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace", file));
        SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        return [.. root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(method => Invocations(method, name).Any())];
    }

    private static IEnumerable<InvocationExpressionSyntax> Invocations(SyntaxNode node, string name)
        => node.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(invocation => invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText == name,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText == name,
            _ => false
        });

    private static int Calls(SyntaxNode node, string name) => Invocations(node, name).Count();

    private static int Position(SyntaxNode node, string name, bool last = false)
    {
        InvocationExpressionSyntax[] calls = Invocations(node, name).ToArray();
        Assert.NotEmpty(calls);
        return (last ? calls[^1] : calls[0]).SpanStart;
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "IntegratedModManager.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
