using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntegratedModManager.Core.Tests;

// Core review of c11cd84, finding 02: config.ini loads before beta-shell.json. A save from LoadLegacy wrote the
// still-empty repositories, presets, slots and copy records into beta-shell.json, and LoadShell then pruned the
// preset pictures as orphans. ConfigurationService needs the whole window to run, so its order is checked in source;
// the behaviour it relies on is tested in OnlineDownloadSessionTests (which records go) and LegacyConfigFileTests
// (which lines of config.ini change).
public sealed class StartupLoadOrderTests
{
    private static readonly MethodDeclarationSyntax[] Methods = ReadConfigurationServiceMethods();

    [Fact]
    public void LoadLegacy_SavesNothingAndLeavesDeduplicationToLoadShell()
    {
        string[] calls = CalledNames(Method("LoadLegacy"));

        Assert.DoesNotContain("Save", calls);
        Assert.DoesNotContain("SaveShell", calls);
        Assert.DoesNotContain("WriteLegacyConfig", calls);
        Assert.DoesNotContain("Deduplicate", calls);
        Assert.DoesNotContain("DeduplicateTrackedMods", calls);
    }

    // PR #190 review, R3: a default repository (empty list, no usable ID) must not decide what counts as a duplicate.
    [Fact]
    public void TrackedModDeduplication_RunsOnlyWhenTheShellAndItsRepositoriesCameFromTheFile()
    {
        InvocationExpressionSyntax call = Assert.Single(Method("LoadShell").DescendantNodes().OfType<InvocationExpressionSyntax>(),
            invocation => invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "DeduplicateTrackedMods" });
        IfStatementSyntax guard = Assert.IsType<IfStatementSyntax>(call.Ancestors().First(node => node is StatementSyntax and not ExpressionStatementSyntax));
        string[] conditions = guard.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(name => name.Identifier.ValueText).ToArray();
        Assert.Equal(["loadedFromFile", "repositoriesFromFile"], conditions);
        Assert.IsType<BinaryExpressionSyntax>(guard.Condition);
        Assert.Equal(SyntaxKind.LogicalAndExpression, guard.Condition.Kind());
    }

    // Core review of c11cd84, finding 13: the shell file and its backups are checked as the class they are read into,
    // and a file that cannot be read at all is copied aside before defaults are saved over it.
    [Fact]
    public void LoadShell_ChecksTheFileAsItsClassAndKeepsAnUnreadableOne()
    {
        MethodDeclarationSyntax load = Method("LoadShell");
        InvocationExpressionSyntax read = Assert.Single(load.DescendantNodes().OfType<InvocationExpressionSyntax>(),
            invocation => invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "ReadConfigurationTextWithRecovery" });
        Assert.Equal("BetaShellConfig.IsValidText", read.ArgumentList.Arguments[1].ToString());

        CatchClauseSyntax failure = Assert.Single(load.DescendantNodes().OfType<CatchClauseSyntax>());
        Assert.Contains("KeepUnreadableShellConfig", CalledNames(failure));
        Assert.Contains("PreserveUnreadable", CalledNames(Method("KeepUnreadableShellConfig")));
    }

    // Core review of c11cd84, finding 14: Save called SaveShell without throwOnError, so a beta-shell.json that could
    // not be written was only logged and Save still returned true.
    [Fact]
    public void Save_WritesTheShellStrictlyAndReturnsBothResults()
    {
        MethodDeclarationSyntax save = Method("Save");
        InvocationExpressionSyntax shell = Assert.Single(save.DescendantNodes().OfType<InvocationExpressionSyntax>(),
            invocation => invocation.Expression is IdentifierNameSyntax { Identifier.ValueText: "SaveShell" });
        Assert.Equal("throwOnError: true", Assert.Single(shell.ArgumentList.Arguments).ToString());
        Assert.Contains(save.DescendantNodes().OfType<IdentifierNameSyntax>(), name => name.Identifier.ValueText == "WriteLegacyConfig");
        ReturnStatementSyntax last = save.Body!.Statements.OfType<ReturnStatementSyntax>().Last();
        Assert.Equal("legacySaved && shellSaved", last.Expression!.ToString());
    }

    // PR #190 review, R4: rewriting the whole config.ini at startup stored the default theme.
    [Fact]
    public void TrackedModDeduplication_RewritesOnlyTheTrackedModsOfConfigIni()
    {
        string[] calls = CalledNames(Method("DeduplicateTrackedMods"));
        Assert.Contains("Deduplicate", calls);
        Assert.Contains("ReplaceOrigins", calls);
        Assert.DoesNotContain("WriteLegacyConfig", calls);
        Assert.DoesNotContain("Save", calls);
        Assert.DoesNotContain("SaveShell", calls);
    }

    private static MethodDeclarationSyntax Method(string name)
        => Assert.Single(Methods, method => method.Identifier.ValueText == name);

    private static string[] CalledNames(SyntaxNode method)
        => method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Select(invocation => invocation.Expression switch
            {
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
                _ => string.Empty
            })
            .ToArray();

    private static MethodDeclarationSyntax[] ReadConfigurationServiceMethods()
    {
        string path = Path.Combine(FindRepositoryRoot(), "src", "WinUI3", "Services", "Settings", "ConfigurationService.cs");
        SyntaxNode root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        return root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "IntegratedModManager.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("IntegratedModManager.sln was not found above the test output.");
    }
}
