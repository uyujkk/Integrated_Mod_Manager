using IntegratedModManager.Core.Repository;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace IntegratedModManager.Core.Tests;

// Main review P1-06: importing a cover must never lose the picture being imported or the cover the Mod had.
public sealed class ModCoverImportTests : IDisposable
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-cover-import-" + Guid.NewGuid().ToString("N"));
    private readonly string _mod;
    private readonly string _outside;

    public ModCoverImportTests()
    {
        _mod = Path.Combine(_root, "Repository", "Character", "Skin");
        _outside = Path.Combine(_root, "Pictures");
        Directory.CreateDirectory(_mod);
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_mod, "mod.ini"), "[TextureOverrideBody]\nhash = 1\n");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    // The picture chosen is the Mod's own cover.png: it is the cover as it is, and nothing is copied or removed.
    [Fact]
    public void Import_UsesAShowcaseImageOfTheModWhereItIs()
    {
        string cover = Write(_mod, "cover.png", "author cover");
        string preview = Write(_mod, "preview.png", "earlier cover");

        ModCoverImportResult result = ModCoverImport.Import(_mod, cover, Extensions);

        Assert.Equal(cover, result.SavedPath);
        Assert.Equal("author cover", File.ReadAllText(cover));
        Assert.Equal("earlier cover", File.ReadAllText(preview));
        Assert.Empty(result.NotRemoved);
    }

    // The picture chosen is the Mod's own preview.jpg while it already has a preview.png: the jpg stays and is used.
    [Fact]
    public void Import_NeverRemovesThePictureBeingImported()
    {
        string jpg = Write(_mod, "preview.jpg", "chosen");
        Write(_mod, "preview.png", "earlier cover");

        ModCoverImportResult result = ModCoverImport.Import(_mod, jpg, Extensions);

        Assert.Equal(jpg, result.SavedPath);
        Assert.Equal("chosen", File.ReadAllText(jpg));
    }

    // A copy that fails leaves every file of the Mod as it was, and no temporary file.
    [Fact]
    public void Import_ACopyThatFailsKeepsTheOldCover()
    {
        string preview = Write(_mod, "preview.png", "earlier cover");
        string cover = Write(_mod, "cover.png", "author cover");
        string source = Write(_outside, "new.png", "new cover");

        using (new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => ModCoverImport.Import(_mod, source, Extensions));
        }

        Assert.Equal("earlier cover", File.ReadAllText(preview));
        Assert.Equal("author cover", File.ReadAllText(cover));
        Assert.Equal(["cover.png", "mod.ini", "preview.png"], Names());
    }

    // Review of #202: a picture from outside goes to a new file; the Mod's own preview.png and preview.jpg both stay.
    [Fact]
    public void Import_FromOutsideKeepsTheModsOwnPreviewFiles()
    {
        string png = Write(_mod, "preview.png", "author png");
        string jpg = Write(_mod, "preview.jpg", "author jpg");
        string source = Write(_outside, "new.png", "new cover");

        ModCoverImportResult result = ModCoverImport.Import(_mod, source, Extensions, recordedCover: "preview.png");

        Assert.True(ModCoverImport.IsImportedCoverName(Path.GetFileName(result.SavedPath)));
        Assert.Equal(_mod, Path.GetDirectoryName(result.SavedPath));
        Assert.Equal("new cover", File.ReadAllText(result.SavedPath));
        Assert.Equal("author png", File.ReadAllText(png));
        Assert.Equal("author jpg", File.ReadAllText(jpg));
        Assert.Equal("new cover", File.ReadAllText(source));
        Assert.Equal(4, Names().Length);
    }

    // The cover the app imported and recorded before is replaced by the new one; nothing else goes.
    [Fact]
    public void Import_ReplacesOnlyTheRecordedEarlierImport()
    {
        string first = ModCoverImport.Import(_mod, Write(_outside, "first.png", "first"), Extensions).SavedPath;
        string other = Write(_mod, "preview-imm-0000abcd.png", "not recorded");
        string source = Write(_outside, "second.jpg", "second");

        ModCoverImportResult result = ModCoverImport.Import(_mod, source, Extensions, recordedCover: Path.GetFileName(first));

        Assert.False(File.Exists(first));
        Assert.Equal("second", File.ReadAllText(result.SavedPath));
        Assert.Equal("not recorded", File.ReadAllText(other));
        Assert.Empty(result.NotRemoved);
    }

    // Several covers side by side: the Mod's own cover, thumbnail and image files and the textures its .ini uses stay.
    [Fact]
    public void Import_KeepsTheModsOwnCoversAndItsTextures()
    {
        File.WriteAllText(Path.Combine(_mod, "mod.ini"), "[ResourceBody]\nfilename = preview.png\n");
        string texture = Write(_mod, "preview.png", "texture");
        string cover = Write(_mod, "cover.png", "author cover");
        string thumbnail = Write(_mod, "thumbnail.jpg", "author thumbnail");
        string image = Write(_mod, "image.webp", "author image");
        string source = Write(_outside, "new.png", "new cover");

        ModCoverImportResult result = ModCoverImport.Import(_mod, source, Extensions, recordedCover: "cover.png");

        Assert.Equal("new cover", File.ReadAllText(result.SavedPath));
        Assert.Equal("texture", File.ReadAllText(texture));
        Assert.Equal("author cover", File.ReadAllText(cover));
        Assert.Equal("author thumbnail", File.ReadAllText(thumbnail));
        Assert.Equal("author image", File.ReadAllText(image));
    }

    // A texture of the Mod chosen as the picture is copied as the cover, not moved or removed.
    [Fact]
    public void Import_CopiesATextureOfTheModAndKeepsIt()
    {
        string texture = Write(_mod, "BodyDiffuse.png", "texture");

        ModCoverImportResult result = ModCoverImport.Import(_mod, texture, Extensions);

        Assert.True(ModCoverImport.IsImportedCoverName(Path.GetFileName(result.SavedPath)));
        Assert.Equal("texture", File.ReadAllText(result.SavedPath));
        Assert.Equal("texture", File.ReadAllText(texture));
    }

    // The imported name is a showcase candidate, so the Mod shows it.
    [Fact]
    public void ImportedCoverIsAPreviewCandidate()
    {
        string saved = ModCoverImport.Import(_mod, Write(_outside, "new.png", "new cover"), Extensions).SavedPath;
        Assert.Equal(saved, ModPreviewImagePolicy.SelectPreviewImage(Directory.GetFiles(_mod), Extensions, Path.GetFileName(saved)));
        Assert.False(ModCoverImport.IsImportedCoverName("preview.png"));
        Assert.False(ModCoverImport.IsImportedCoverName(@"..\preview-imm-0000abcd.png"));
    }

    // The page imports through ModCoverImport and deletes nothing of its own.
    [Fact]
    public void Wiring_ThePageImportsThroughModCoverImport()
    {
        string page = Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace", "WorkspacePage.LocalLibrary.cs");
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(page)).GetRoot();
        string import = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "ImportPreviewImageAsync").ToString();
        Assert.Contains("ModCoverImport.Import(item.Path, imagePath, MainWindow.ImageExtensions, recordedCover)", import, StringComparison.Ordinal);
        Assert.True(import.IndexOf("PreferredLocalPreviewFile(item.Path)", StringComparison.Ordinal) < import.IndexOf("ModCoverImport.Import(", StringComparison.Ordinal));
        Assert.DoesNotContain("File.Delete(", import, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Copy(", import, StringComparison.Ordinal);
    }

    private string[] Names() => Directory.GetFiles(_mod).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

    private static string Write(string folder, string name, string content)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "test-all.ps1"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
