using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Win32.SafeHandles;
using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Tests;

// Review finding 12: a delete that fails must not leave the Mod half gone, its links cut and its records dropped.
public sealed class ModFolderRemovalTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-mod-removal-" + Guid.NewGuid().ToString("N"));
    private readonly string _mod;
    private readonly string _loader;
    private string Repository => Path.Combine(_root, "Repository");

    public ModFolderRemovalTests()
    {
        _mod = Path.Combine(_root, "Repository", "Character", "Skin");
        _loader = Path.Combine(_root, "Loader");
        Directory.CreateDirectory(_mod);
        Directory.CreateDirectory(_loader);
        File.WriteAllText(Path.Combine(_mod, "mod.ini"), "hash = 1");
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root)) return;
        foreach (string link in Directory.GetDirectories(_loader).Where(DirectoryLinkDeployment.IsDirectoryLink))
            DirectoryLinkDeployment.RemoveLink(link);
        foreach (string file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    // Pre-release review (P1-1): a character folder that is a junction to a folder outside the repository. The Mod
    // under it is really outside, so it is never confirmed for deletion, and nothing there is touched.
    [Fact]
    public void Capture_RefusesAModReachedThroughALinkToOutsideTheRepository()
    {
        string outside = Directory.CreateDirectory(Path.Combine(_root, "Elsewhere", "Skin")).FullName;
        File.WriteAllText(Path.Combine(outside, "precious.ini"), "not the repository's");
        string character = Path.Combine(Repository, "Linked");
        DirectoryLinkDeployment.CreateJunction(character, Path.Combine(_root, "Elsewhere"));
        try
        {
            Assert.Throws<ModFolderOutsideRepositoryException>(() => ModFolderRemoval.Capture(Path.Combine(character, "Skin"), Repository));
            Assert.Equal("not the repository's", File.ReadAllText(Path.Combine(outside, "precious.ini")));
        }
        finally { DirectoryLinkDeployment.RemoveLink(character); }
    }

    // The character folder becomes such a junction after the user confirmed: the delete checks again before anything
    // moves, refuses, and the folder outside keeps its files.
    [Fact]
    public void Remove_RefusesWhenAFolderOnTheWayBecameALinkAfterTheConfirmation()
    {
        string character = Path.Combine(Repository, "Character");
        ModFolderIdentity confirmed = ModFolderRemoval.Capture(_mod, Repository);
        string elsewhere = Path.Combine(_root, "Elsewhere");
        Directory.Move(character, elsewhere);
        DirectoryLinkDeployment.CreateJunction(character, elsewhere);
        try
        {
            Assert.Throws<ModFolderOutsideRepositoryException>(() => ModFolderRemoval.Remove(confirmed, []));
            Assert.Equal("hash = 1", File.ReadAllText(Path.Combine(elsewhere, "Skin", "mod.ini")));
            Assert.Empty(Directory.GetDirectories(elsewhere, ModFolderRemoval.LeftoverPrefix + "*"));
        }
        finally { DirectoryLinkDeployment.RemoveLink(character); }
    }

    // A repository reached through a link of its own (the whole library on another drive) is still that repository.
    [Fact]
    public void Remove_WorksForARepositoryReachedThroughALink()
    {
        string alias = Path.Combine(_root, "RepositoryAlias");
        DirectoryLinkDeployment.CreateJunction(alias, Repository);
        try
        {
            string viaAlias = Path.Combine(alias, "Character", "Skin");
            ModFolderRemoval.Remove(ModFolderRemoval.Capture(viaAlias, alias), []);
            Assert.False(Directory.Exists(_mod));
        }
        finally { DirectoryLinkDeployment.RemoveLink(alias); }
    }

    [Fact]
    public void Remove_DeletesTheFolderAndOnlyTheLinksToIt()
    {
        string link = Link("Skin", _mod);
        string other = Path.Combine(_root, "Repository", "Character", "Other");
        Directory.CreateDirectory(other);
        string otherLink = Link("Other", other);

        ModFolderRemovalResult result = ModFolderRemoval.Remove(ModFolderRemoval.Capture(_mod, Repository), [link, otherLink]);

        Assert.Null(result.Leftover);
        Assert.False(Directory.Exists(_mod));
        Assert.False(Directory.Exists(link));
        Assert.True(DirectoryLinkDeployment.PointsTo(otherLink, other));
        Assert.Equal(["Other"], Directory.GetDirectories(Path.GetDirectoryName(_mod)!).Select(Path.GetFileName));
    }

    [Fact]
    public void Remove_WithAFileOpenChangesNothing()
    {
        string link = Link("Skin", _mod);
        using (new FileStream(Path.Combine(_mod, "mod.ini"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(() => ModFolderRemoval.Remove(ModFolderRemoval.Capture(_mod, Repository), [link]));
        }

        Assert.Equal("hash = 1", File.ReadAllText(Path.Combine(_mod, "mod.ini")));
        Assert.True(DirectoryLinkDeployment.PointsTo(link, _mod));
        Assert.Equal(["Skin"], Directory.GetDirectories(Path.GetDirectoryName(_mod)!).Select(Path.GetFileName));
    }

    [Fact]
    public void Remove_PutsTheFolderAndTheRemovedLinksBackWhenALinkCannotBeRemoved()
    {
        string first = Link("A-Skin", _mod);
        string held = Link("B-Skin", _mod);
        using (SafeFileHandle handle = OpenLinkItself(held))
        {
            Assert.ThrowsAny<IOException>(() => ModFolderRemoval.Remove(ModFolderRemoval.Capture(_mod, Repository), [first, held]));
        }

        Assert.Equal("hash = 1", File.ReadAllText(Path.Combine(_mod, "mod.ini")));
        Assert.True(DirectoryLinkDeployment.PointsTo(first, _mod));
        Assert.True(DirectoryLinkDeployment.PointsTo(held, _mod));
        Assert.Equal(["Skin"], Directory.GetDirectories(Path.GetDirectoryName(_mod)!).Select(Path.GetFileName));
    }

    [Fact]
    public void Remove_KeepsFilesItCannotDeleteInAFolderTheLibrarySkips()
    {
        string link = Link("Skin", _mod);
        string locked = Path.Combine(_mod, "locked.ini");
        File.WriteAllText(locked, "kept");
        Assert.True(CreateHardLinkW(Path.Combine(_root, "elsewhere.ini"), locked, IntPtr.Zero), new Win32Exception().Message);
        File.SetAttributes(locked, FileAttributes.ReadOnly);

        ModFolderRemovalResult result = ModFolderRemoval.Remove(ModFolderRemoval.Capture(_mod, Repository), [link]);

        Assert.False(Directory.Exists(_mod));
        Assert.False(Directory.Exists(link));
        Assert.NotNull(result.Leftover);
        Assert.IsAssignableFrom<IOException>(result.LeftoverError);
        Assert.True(ModFolderRemoval.IsLeftover(result.Leftover!));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(result.Leftover!, "locked.ini")));
    }

    // Both delete paths go through the staged removal, and records go only after it returned.
    [Fact]
    public void Wiring_RecordsAreDroppedOnlyAfterTheModIsGone()
    {
        string pages = Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace");
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pages, "WorkspacePage.LocalLibrary.cs"))).GetRoot();
        MethodDeclarationSyntax remove = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "RemoveModAndItsLinks");
        string body = remove.Body!.ToString();
        int staged = body.IndexOf("ModFolderRemoval.Remove(", StringComparison.Ordinal);
        Assert.True(staged >= 0);
        Assert.True(staged < body.IndexOf("Origins.Remove(", StringComparison.Ordinal));
        Assert.True(staged < body.IndexOf("Links.Remove(", StringComparison.Ordinal));
        Assert.DoesNotContain("DeleteDirectoryTreeSafely", body, StringComparison.Ordinal);
        Assert.DoesNotContain("RemoveLink(", body, StringComparison.Ordinal);
        string batch = File.ReadAllText(Path.Combine(pages, "WorkspacePage.BatchModActions.cs"));
        Assert.Contains("RemoveModAndItsLinks(mod, links[mod], confirmedFolders[mod], loaderRoot)", batch, StringComparison.Ordinal);
    }

    // Main review P1-04: a folder swapped in at the confirmed path after the confirmation is neither deleted nor
    // stripped of its links; it is back at its path and the caller learns where it is.
    [Fact]
    public void Remove_RefusesAFolderSwappedInAfterTheConfirmation()
    {
        string link = Link("Skin", _mod);
        ModFolderIdentity confirmed = ModFolderRemoval.Capture(_mod, Repository);
        string original = Path.Combine(_root, "Original");
        Directory.Move(_mod, original);
        Directory.CreateDirectory(_mod);
        File.WriteAllText(Path.Combine(_mod, "mod.ini"), "hash = 2, another Mod");

        ModFolderChangedException error = Assert.Throws<ModFolderChangedException>(() => ModFolderRemoval.Remove(confirmed, [link]));

        Assert.Equal(_mod, error.Location);
        Assert.Equal("hash = 2, another Mod", File.ReadAllText(Path.Combine(_mod, "mod.ini")));
        Assert.True(DirectoryLinkDeployment.PointsTo(link, _mod));
        Assert.Equal("hash = 1", File.ReadAllText(Path.Combine(original, "mod.ini")));
        Assert.Equal(["Skin"], Directory.GetDirectories(Path.GetDirectoryName(_mod)!).Select(Path.GetFileName));
    }

    // The same when a Mod was put in place with the same file names (an update or a re-import meanwhile).
    [Fact]
    public void Remove_RefusesAFolderWhoseFilesChangedAfterTheConfirmation()
    {
        string link = Link("Skin", _mod);
        Directory.CreateDirectory(Path.Combine(_mod, "Textures"));
        File.WriteAllText(Path.Combine(_mod, "Textures", "body.dds"), "old texture");
        ModFolderIdentity confirmed = ModFolderRemoval.Capture(_mod, Repository);
        File.WriteAllText(Path.Combine(_mod, "Textures", "body.dds"), "a new texture of another length");

        Assert.Throws<ModFolderChangedException>(() => ModFolderRemoval.Remove(confirmed, [link]));

        Assert.Equal("a new texture of another length", File.ReadAllText(Path.Combine(_mod, "Textures", "body.dds")));
        Assert.True(DirectoryLinkDeployment.PointsTo(link, _mod));
        Assert.Equal(["Skin"], Directory.GetDirectories(Path.GetDirectoryName(_mod)!).Select(Path.GetFileName));
    }

    // Review of #202: a file whose content changed while its size and write time stayed the same is a change too.
    [Fact]
    public void Remove_RefusesChangedContentWithTheSameSizeAndWriteTime()
    {
        string link = Link("Skin", _mod);
        string ini = Path.Combine(_mod, "mod.ini");
        DateTime written = File.GetLastWriteTimeUtc(ini);
        ModFolderIdentity confirmed = ModFolderRemoval.Capture(_mod, Repository);
        File.WriteAllText(ini, "hash = 9");
        File.SetLastWriteTimeUtc(ini, written);
        Assert.Equal(8, new FileInfo(ini).Length);

        Assert.Throws<ModFolderChangedException>(() => ModFolderRemoval.Remove(confirmed, [link]));

        Assert.Equal("hash = 9", File.ReadAllText(ini));
        Assert.True(DirectoryLinkDeployment.PointsTo(link, _mod));
        Assert.Equal(["Skin"], Directory.GetDirectories(Path.GetDirectoryName(_mod)!).Select(Path.GetFileName));
    }

    // Review of #202: another folder with the very same entries, sizes, times and content is still another folder.
    [Fact]
    public void Remove_RefusesAnIdenticalCopySwappedIn()
    {
        string link = Link("Skin", _mod);
        string ini = Path.Combine(_mod, "mod.ini");
        ModFolderIdentity confirmed = ModFolderRemoval.Capture(_mod, Repository);
        string original = Path.Combine(_root, "Original");
        Directory.Move(_mod, original);
        Directory.CreateDirectory(_mod);
        File.Copy(Path.Combine(original, "mod.ini"), ini);
        File.SetLastWriteTimeUtc(ini, File.GetLastWriteTimeUtc(Path.Combine(original, "mod.ini")));
        Directory.SetCreationTimeUtc(_mod, Directory.GetCreationTimeUtc(original));

        ModFolderChangedException error = Assert.Throws<ModFolderChangedException>(() => ModFolderRemoval.Remove(confirmed, [link]));

        Assert.Equal(_mod, error.Location);
        Assert.Equal("hash = 1", File.ReadAllText(ini));
        Assert.Equal("hash = 1", File.ReadAllText(Path.Combine(original, "mod.ini")));
        Assert.True(DirectoryLinkDeployment.PointsTo(link, _mod));
    }

    // A folder added inside counts as a change too; an unchanged folder is still deleted after a second capture.
    [Fact]
    public void Remove_RefusesAnAddedFolderAndDeletesTheUnchangedOne()
    {
        ModFolderIdentity confirmed = ModFolderRemoval.Capture(_mod, Repository);
        Directory.CreateDirectory(Path.Combine(_mod, "Added"));
        Assert.Throws<ModFolderChangedException>(() => ModFolderRemoval.Remove(confirmed, []));
        Assert.True(Directory.Exists(Path.Combine(_mod, "Added")));

        ModFolderRemovalResult result = ModFolderRemoval.Remove(ModFolderRemoval.Capture(_mod, Repository), []);

        Assert.Null(result.Leftover);
        Assert.False(Directory.Exists(_mod));
    }

    // Both delete paths take the folder before the confirmation and hand it to the removal after it.
    [Fact]
    public void Wiring_BothDeletesRemoveOnlyTheFolderTakenBeforeTheConfirmation()
    {
        string pages = Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace");
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pages, "WorkspacePage.LocalLibrary.cs"))).GetRoot();
        string single = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "OnDeleteSecondLevelClicked").ToString();
        int capture = single.IndexOf("ModFolderRemoval.Capture(item.Path, ownerSource)", StringComparison.Ordinal);
        int confirm = single.IndexOf("ShowDangerConfirmAsync", StringComparison.Ordinal);
        int remove = single.IndexOf("RemoveModAndItsLinks(item, deployedLinks, confirmedFolder, loaderRoot)", StringComparison.Ordinal);
        Assert.True(capture > 0 && capture < confirm && confirm < remove);
        // With the loader folder taken once the user agreed: a random Mod may be coming by itself.
        const string Taken = "DeploymentGate.TryEnter(new DeploymentContext(\"delete\"";
        Assert.InRange(single.IndexOf(Taken, StringComparison.Ordinal), confirm, remove);
        Assert.True(single.IndexOf("catch (ModFolderChangedException", remove, StringComparison.Ordinal) > remove);

        var batchRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(pages, "WorkspacePage.BatchModActions.cs"))).GetRoot();
        string batch = batchRoot.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "DeleteModsAsync").ToString();
        capture = batch.IndexOf("ModFolderRemoval.Capture(mod.Path, repository.SourcePath)", StringComparison.Ordinal);
        confirm = batch.IndexOf("ShowDangerConfirmAsync", StringComparison.Ordinal);
        remove = batch.IndexOf("RemoveModAndItsLinks(mod, links[mod], confirmedFolders[mod], loaderRoot)", StringComparison.Ordinal);
        Assert.True(capture > 0 && capture < confirm && confirm < remove);
        Assert.InRange(batch.IndexOf(Taken, StringComparison.Ordinal), confirm, remove);
        Assert.True(batch.IndexOf("catch (ModFolderChangedException", remove, StringComparison.Ordinal) > remove);

        // Second review of #202: the removal hashes every file again, so it runs off the UI thread.
        string removal = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "RemoveModAndItsLinks").ToString();
        Assert.Contains("await Task.Run(() => ModFolderRemoval.Remove(confirmed, deployedLinks))", removal, StringComparison.Ordinal);
        // A link that came after the question is found before anything is deleted.
        Assert.InRange(removal.IndexOf("now.Links.Except(deployedLinks", StringComparison.Ordinal), 1, removal.IndexOf("ModFolderRemoval.Remove(", StringComparison.Ordinal));
        Assert.Contains("await RemoveModAndItsLinks(item, deployedLinks, confirmedFolder, loaderRoot)", single, StringComparison.Ordinal);
        Assert.Contains("await RemoveModAndItsLinks(mod, links[mod], confirmedFolders[mod], loaderRoot)", batch, StringComparison.Ordinal);
    }

    // Undoing the last change and restoring a backup change the same folder as every toggle, one at a time, and the undo is
    // the one the user was asked about.
    [Fact]
    public void Wiring_UndoAndRestoreTakeTheLoaderFolderAfterTheQuestion()
    {
        string app = Path.Combine(RepositoryRoot(), "src", "WinUI3");
        string window = File.ReadAllText(Path.Combine(app, "MainWindow.UpdatesHost.cs"));
        string backups = File.ReadAllText(Path.Combine(app, "Services", "Install", "InstallService.Backups.cs"));
        Assert.Contains("RollbackConfirmedAsync(asked, onlyWhileLast: true)", window, StringComparison.Ordinal);
        Assert.Contains("RollbackConfirmedAsync(backupPath, onlyWhileLast: false)", backups, StringComparison.Ordinal);
        Assert.DoesNotContain("RollbackInstallTransactionAsync(", window, StringComparison.Ordinal);
        string confirmed = CSharpSyntaxTree.ParseText(backups).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "RollbackConfirmedAsync").ToString();
        int taken = confirmed.IndexOf("DeploymentGate.TryEnter(", StringComparison.Ordinal), still = confirmed.IndexOf("string.Equals(LastTransactionPath, transactionPath", StringComparison.Ordinal);
        Assert.InRange(taken, 1, still);
        Assert.True(confirmed.IndexOf("RollbackInstallTransactionAsync(", StringComparison.Ordinal) > still);
    }

    private string Link(string name, string target)
    {
        string link = Path.Combine(_loader, name);
        DirectoryLinkDeployment.CreateJunction(link, target);
        return link;
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "test-all.ps1"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    // A handle on the junction itself without delete sharing makes its removal fail.
    private static SafeFileHandle OpenLinkItself(string path)
    {
        const uint GenericRead = 0x80000000, ShareRead = 1, OpenExisting = 3, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        SafeFileHandle handle = CreateFileW(path, GenericRead, ShareRead, IntPtr.Zero, OpenExisting, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception();
        return handle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);
}
