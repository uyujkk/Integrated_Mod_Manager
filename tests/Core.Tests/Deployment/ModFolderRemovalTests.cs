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

    [Fact]
    public void Remove_DeletesTheFolderAndOnlyTheLinksToIt()
    {
        string link = Link("Skin", _mod);
        string other = Path.Combine(_root, "Repository", "Character", "Other");
        Directory.CreateDirectory(other);
        string otherLink = Link("Other", other);

        ModFolderRemovalResult result = ModFolderRemoval.Remove(_mod, [link, otherLink]);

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
            Assert.ThrowsAny<IOException>(() => ModFolderRemoval.Remove(_mod, [link]));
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
            Assert.ThrowsAny<IOException>(() => ModFolderRemoval.Remove(_mod, [first, held]));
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

        ModFolderRemovalResult result = ModFolderRemoval.Remove(_mod, [link]);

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
        Assert.Contains("RemoveModAndItsLinks(mod, links[mod])", batch, StringComparison.Ordinal);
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
