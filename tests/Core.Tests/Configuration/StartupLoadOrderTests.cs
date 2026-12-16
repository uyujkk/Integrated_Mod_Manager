using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntegratedModManager.Core.Tests;

// Core review of c11cd84, finding 02: config.ini loads before beta-shell.json. A save from LoadLegacy wrote the
// still-empty repositories, presets, slots and copy records into beta-shell.json, and LoadShell then pruned the
// preset pictures as orphans. ConfigurationService needs the whole window to run, so its order is checked in source.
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

    [Fact]
    public void TrackedModDeduplication_RunsAfterTheShellLoadsAndWritesOnlyConfigIni()
    {
        Assert.Contains("DeduplicateTrackedMods", CalledNames(Method("LoadShell")));

        string[] calls = CalledNames(Method("DeduplicateTrackedMods"));
        Assert.Contains("Deduplicate", calls);
        Assert.Contains("WriteLegacyConfig", calls);
        Assert.DoesNotContain("Save", calls);
        Assert.DoesNotContain("SaveShell", calls);
    }

    private static MethodDeclarationSyntax Method(string name)
        => Assert.Single(Methods, method => method.Identifier.ValueText == name);

    private static string[] CalledNames(MethodDeclarationSyntax method)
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
