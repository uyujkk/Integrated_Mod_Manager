using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Tests;

// External review of 8fb2e2a, P2-25 and P2-26: undoing an organized import of existing Mods.
public sealed class ExternalReviewImportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-import-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "old-library");
    private string Target => Path.Combine(_root, "repository", "Character");
    private string Manifest => Path.Combine(_root, "records", "import.json");

    public ExternalReviewImportTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Target);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private void Mod(string name)
    {
        string root = Path.Combine(Source, name);
        Directory.CreateDirectory(Path.Combine(root, "textures"));
        File.WriteAllText(Path.Combine(root, "mod.ini"), "[TextureOverride" + name + "]");
        File.WriteAllText(Path.Combine(root, "textures", "a.txt"), "texture " + name);
    }

    private async Task ImportAsync(params string[] names)
    {
        foreach (string name in names) Mod(name);
        await ExistingModImportService.ExecuteAsync(ExistingModImportService.Preview(Source, Target), Manifest);
    }

    [Fact]
    public async Task UndoKeepsACopyTheLoaderFolderLinksTo()
    {
        await ImportAsync("A", "B");
        string a = Path.Combine(Target, "A");

        ExistingModImportUndoResult result = ExistingModImportService.Undo(Manifest, Target,
            path => string.Equals(Path.GetFullPath(path), Path.GetFullPath(a), StringComparison.OrdinalIgnoreCase));

        Assert.Equal(["B"], result.Removed);
        Assert.Equal(["A"], result.Deployed!);
        Assert.Contains("A", result.Preserved);
        Assert.True(File.Exists(Path.Combine(a, "mod.ini")));
        // The kept copy stays in the record, so a later undo (after it is removed from the loader) still removes it.
        Assert.Equal(["A"], ExistingModImportService.Undo(Manifest, Target).Removed);
    }

    [Fact]
    public async Task UndoKeepsACopyWhoseLinkCheckFails()
    {
        await ImportAsync("A");

        ExistingModImportUndoResult result = ExistingModImportService.Undo(Manifest, Target, _ => throw new IOException("loader unreadable"));

        Assert.Empty(result.Removed);
        Assert.True(Directory.Exists(Path.Combine(Target, "A")));
    }

    [Fact]
    public async Task ARemovalThatFailsPartwayLeavesNoHalfModInTheLibrary()
    {
        await ImportAsync("A");

        ExistingModImportUndoResult result = ExistingModImportService.Undo(Manifest, Target, null, path =>
        {
            // Deletes one file, then fails as a file in use would.
            File.Delete(Path.Combine(path, "mod.ini"));
            throw new IOException("in use");
        });

        Assert.False(Directory.Exists(Path.Combine(Target, "A")));
        Assert.Empty(result.Removed);
        Assert.DoesNotContain("A", result.Preserved);
        string leftAside = Assert.Single(result.LeftAside!);
        Assert.StartsWith("A -> ", leftAside, StringComparison.Ordinal);
        string rest = leftAside["A -> ".Length..];
        Assert.True(File.Exists(Path.Combine(rest, "textures", "a.txt")));
        Assert.True(ModFolderRemoval.IsManagerWorkFolder(rest));
    }

    [Fact]
    public async Task ARemovalThatFailsBeforeDeletingAnythingPutsTheCopyBack()
    {
        await ImportAsync("A");

        ExistingModImportUndoResult result = ExistingModImportService.Undo(Manifest, Target, null, _ => throw new IOException("in use"));

        Assert.Equal(["A"], result.Preserved);
        Assert.Empty(result.LeftAside!);
        Assert.True(File.Exists(Path.Combine(Target, "A", "mod.ini")));
        Assert.Equal(["A"], ExistingModImportService.Undo(Manifest, Target).Removed);
    }

    [Fact]
    public void ARecordStoppedAfterAPublishedCopyStillNeedsTheRecoveryCheck()
    {
        var snapshot = new ImportDirectorySnapshot([], []);
        var stopped = new ExistingModImportManifest
        {
            Version = 2,
            Complete = false,
            Outputs = [new("A", snapshot, Guid.NewGuid().ToString("N"))],
            Pending = [],
        };
        Assert.True(ExistingModImportService.NeedsRecovery(stopped));

        stopped.Complete = true;
        Assert.False(ExistingModImportService.NeedsRecovery(stopped));
        Assert.False(ExistingModImportService.NeedsRecovery(new ExistingModImportManifest { Version = 2, Outputs = [], Pending = [] }));
    }

    // #203 review: a configured loader folder that cannot be reached does not mean nothing links to the copy.
    [Fact]
    public async Task UndoKeepsCopiesWhileTheLoaderFolderCannotBeReached()
    {
        await ImportAsync("A");
        string unreachable = Path.Combine(_root, "disconnected-drive", "Mods");

        ExistingModImportUndoResult result = ExistingModImportService.Undo(Manifest, Target,
            path => DirectoryLinkDeployment.MayBeLinked(path, unreachable));

        Assert.Empty(result.Removed);
        Assert.Equal(["A"], result.Deployed!);
        Assert.True(Directory.Exists(Path.Combine(Target, "A")));
    }

    [Fact]
    public async Task UndoRemovesCopiesWhenTheLoaderFolderWasScannedOrIsNotSet()
    {
        await ImportAsync("A", "B");
        string loader = Path.Combine(_root, "Mods");
        Directory.CreateDirectory(loader);
        Assert.False(DirectoryLinkDeployment.MayBeLinked(Path.Combine(Target, "B"), "  "));

        ExistingModImportUndoResult result = ExistingModImportService.Undo(Manifest, Target,
            path => DirectoryLinkDeployment.MayBeLinked(path, loader));

        Assert.Equal(["A", "B"], result.Removed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ImportPageMovesTheUndoEntryOnlyOnceACopyExists()
    {
        string source = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace",
            "WorkspacePage.ExistingModImport.cs"));
        string show = ExternalReviewBackupTests.Method(source, "private async Task ShowExistingModImportAsync()");
        int execute = show.IndexOf("ExistingModImportService.ExecuteAsync(", StringComparison.Ordinal);
        int firstAssignment = show.IndexOf("LastImportManifest = manifest", StringComparison.Ordinal);
        Assert.True(execute > 0 && firstAssignment > 0);
        // The only assignment is inside UseForUndo, called after a copy is recorded, not before the import starts.
        Assert.Contains("void UseForUndo()", show[..firstAssignment], StringComparison.Ordinal);
        Assert.Contains("if (done == 1) UseForUndo();", show, StringComparison.Ordinal);
        Assert.Contains("HasImportOutputs(manifest)", show, StringComparison.Ordinal);

        string service = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Workspace",
            "WorkspaceService.Imports.cs"));
        Assert.Contains("ExistingModImportService.NeedsRecovery(record)", service, StringComparison.Ordinal);
        string undo = ExternalReviewBackupTests.Method(source, "private async Task UndoExistingModImportAsync()");
        Assert.Contains("DirectoryLinkDeployment.MayBeLinked(path, loaderRoot)", undo, StringComparison.Ordinal);
    }
}
