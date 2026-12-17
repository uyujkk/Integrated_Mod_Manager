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

    // A copy that fails leaves the cover the Mod had, and no temporary file.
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
        Assert.Equal(["cover.png", "mod.ini", "preview.png"], Directory.GetFiles(_mod).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    // A picture from elsewhere replaces the earlier imported cover; the picture itself stays where it was.
    [Fact]
    public void Import_ReplacesTheEarlierImportedCover()
    {
        string preview = Write(_mod, "preview.png", "earlier cover");
        Write(_mod, "preview.jpg", "older cover");
        string source = Write(_outside, "new.png", "new cover");

        ModCoverImportResult result = ModCoverImport.Import(_mod, source, Extensions);

        Assert.Equal(preview, result.SavedPath);
        Assert.Equal("new cover", File.ReadAllText(preview));
        Assert.Equal("new cover", File.ReadAllText(source));
        Assert.Equal(["mod.ini", "preview.png"], Directory.GetFiles(_mod).Select(Path.GetFileName).Order(StringComparer.Ordinal));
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

        ModCoverImportResult result = ModCoverImport.Import(_mod, source, Extensions);

        Assert.Equal(Path.Combine(_mod, "preview-2.png"), result.SavedPath);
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

        Assert.Equal(Path.Combine(_mod, "preview.png"), result.SavedPath);
        Assert.Equal("texture", File.ReadAllText(result.SavedPath));
        Assert.Equal("texture", File.ReadAllText(texture));
    }

    // The page imports through ModCoverImport and deletes nothing of its own.
    [Fact]
    public void Wiring_ThePageImportsThroughModCoverImport()
    {
        string page = Path.Combine(RepositoryRoot(), "src", "WinUI3", "Pages", "Workspace", "WorkspacePage.LocalLibrary.cs");
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(page)).GetRoot();
        string import = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "ImportPreviewImageAsync").ToString();
        Assert.Contains("ModCoverImport.Import(item.Path, imagePath, MainWindow.ImageExtensions)", import, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Delete(", import, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Copy(", import, StringComparison.Ordinal);
    }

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
