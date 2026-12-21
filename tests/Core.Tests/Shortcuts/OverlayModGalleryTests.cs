using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class OverlayModGalleryTests
{
    private static readonly string[] Mods = [@"Aino\Summer", @"Aino\Winter", @"Bram\Summer", "Loose", "Bram/Coat"];

    [Fact]
    public void CharacterAndName_ComeFromTheRelativePath()
    {
        Assert.Equal("Aino", OverlayModGallery.CharacterOf(@"Aino\Summer"));
        Assert.Equal("Bram", OverlayModGallery.CharacterOf("Bram/Coat"));
        Assert.Equal(string.Empty, OverlayModGallery.CharacterOf("Loose"));
        Assert.Equal("Summer", OverlayModGallery.NameOf(@"Aino\Summer"));
        Assert.Equal("Loose", OverlayModGallery.NameOf("Loose"));
    }

    [Fact]
    public void Characters_AreListedOnceInNameOrder()
        => Assert.Equal(["", "Aino", "Bram"], OverlayModGallery.Characters(Mods));

    [Fact]
    public void Select_WithoutASearchShowsOnlyThatCharacter()
    {
        Assert.Equal([@"Aino\Summer", @"Aino\Winter"], OverlayModGallery.Select(Mods, mod => mod, "aino", null));
        Assert.Equal([@"Bram\Summer", "Bram/Coat"], OverlayModGallery.Select(Mods, mod => mod, "Bram", "  "));
    }

    [Fact]
    public void Select_ASearchFindsAModOfAnyCharacterByItsName()
    {
        // The same Mod name under two characters: both are shown, the character apart.
        Assert.Equal([@"Aino\Summer", @"Bram\Summer"], OverlayModGallery.Select(Mods, mod => mod, "Aino", "summ"));
        // The character folder is not searched, only the Mod's own name.
        Assert.Empty(OverlayModGallery.Select(Mods, mod => mod, "Aino", "bram"));
    }

    [Fact]
    public void FindPicture_PrefersAPreviewAndSkipsTexturesAndMissingFolders()
    {
        string folder = Path.Combine(Path.GetTempPath(), "imm-gallery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string[] extensions = [".png", ".jpg"];
            Assert.Null(OverlayModGallery.FindPicture(folder, extensions));
            File.WriteAllText(Path.Combine(folder, "mod.ini"), "[TextureOverrideBody]\nfilename = body.png\n");
            File.WriteAllBytes(Path.Combine(folder, "body.png"), [1]);
            Assert.Null(OverlayModGallery.FindPicture(folder, extensions));
            File.WriteAllBytes(Path.Combine(folder, "preview.jpg"), [1]);
            Assert.Equal(Path.Combine(folder, "preview.jpg"), OverlayModGallery.FindPicture(folder, extensions));
            Assert.Null(OverlayModGallery.FindPicture(Path.Combine(folder, "gone"), extensions));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // OV-17: previous and next go round the shown list and skip Mods whose folder is gone.
    [Fact]
    public void StepGoesRoundTheListBothWays()
    {
        string[] shown = ["A", "B", "C"];
        Assert.Equal(1, OverlayModGallery.Step(shown, 0, 1, _ => true));
        Assert.Equal(0, OverlayModGallery.Step(shown, 2, 1, _ => true));
        Assert.Equal(2, OverlayModGallery.Step(shown, 0, -1, _ => true));
        Assert.Equal(1, OverlayModGallery.Step(shown, 2, -1, _ => true));
    }

    [Fact]
    public void StepSkipsModsThatAreGone()
    {
        string[] shown = ["A", "B", "C"];
        Assert.Equal(2, OverlayModGallery.Step(shown, 0, 1, mod => mod != "B"));
        Assert.Equal(0, OverlayModGallery.Step(shown, 2, -1, mod => mod != "B"));
        Assert.Equal(-1, OverlayModGallery.Step(shown, 0, 1, mod => mod == "A"));
    }

    [Fact]
    public void AnEmptyListOrASingleMod_NeverStepsToTheSameMod()
    {
        Assert.Equal(-1, OverlayModGallery.Step(Array.Empty<string>(), -1, 1, _ => true));
        Assert.Equal(-1, OverlayModGallery.Step(["A"], 0, 1, _ => true));
        Assert.Equal(-1, OverlayModGallery.Step(["A"], 0, -1, _ => true));
    }

    [Fact]
    public void WithNoCurrentMod_ItStartsAtTheFirstOrTheLast()
    {
        string[] shown = ["A", "B", "C"];
        Assert.Equal(0, OverlayModGallery.Step(shown, -1, 1, _ => true));
        Assert.Equal(2, OverlayModGallery.Step(shown, -1, -1, _ => true));
        Assert.Equal(0, OverlayModGallery.Step(["A"], -1, 1, _ => true));
        Assert.Equal(1, OverlayModGallery.Step(shown, -1, 1, mod => mod != "A"));
    }
}
