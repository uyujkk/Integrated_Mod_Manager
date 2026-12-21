using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Tests;

// OV-19: an undo that cannot ask refuses when the user changed a folder after the change.
public sealed class LastChangeUndoTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-undo-last-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(_root, "repository");
    private string Target => Path.Combine(_root, "loader");
    private string Backups => Path.Combine(_root, "backups");

    public LastChangeUndoTests()
    {
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Target);
        Directory.CreateDirectory(Backups);
    }

    public void Dispose() => SafeDirectoryTree.Delete(_root);

    // A committed change that copied a Mod into the loader folder.
    private (string Path, ModInstallTransaction Transaction, string Deployed) CopiedMod()
    {
        string deployed = Path.Combine(Target, "Red");
        string backup = ModInstallTransactions.Create(Backups, "Install Red", "repo", Target, Source, [deployed]);
        Directory.CreateDirectory(deployed);
        File.WriteAllText(Path.Combine(deployed, "mod.ini"), "Red");
        ModInstallTransaction transaction = ModInstallTransactions.ReadManifest(backup);
        ModInstallTransactions.RecordCommitted(backup, transaction,
            new Dictionary<string, string> { [deployed] = ModInstallTransactions.StateOf(deployed) });
        return (backup, ModInstallTransactions.ReadManifest(backup), deployed);
    }

    [Fact]
    public void AFolderAsTheChangeLeftIt_DoesNotBlock()
    {
        (string backup, ModInstallTransaction transaction, _) = CopiedMod();

        UndoBlockers blockers = LastChangeUndo.Check(backup, transaction, Target, Source);

        Assert.True(blockers.None);
        Assert.True(LastChangeUndo.BelongsTo(transaction, Target));
    }

    [Fact]
    public void AFolderEditedAfterTheChange_Blocks()
    {
        (string backup, ModInstallTransaction transaction, string deployed) = CopiedMod();
        File.AppendAllText(Path.Combine(deployed, "mod.ini"), "; edited");

        UndoBlockers blockers = LastChangeUndo.Check(backup, transaction, Target, Source);

        Assert.False(blockers.None);
        Assert.Equal([Path.GetFullPath(deployed)], blockers.ChangedSince);
    }

    [Fact]
    public void AChangeInAnotherLoaderFolder_DoesNotBelongHere()
    {
        (_, ModInstallTransaction transaction, _) = CopiedMod();

        Assert.False(LastChangeUndo.BelongsTo(transaction, Path.Combine(_root, "other loader")));
        Assert.False(LastChangeUndo.BelongsTo(transaction, string.Empty));
    }
}
