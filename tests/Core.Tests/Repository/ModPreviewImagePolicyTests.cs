using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Tests;

public sealed class ModPreviewImagePolicyTests : IDisposable
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-preview-policy-" + Guid.NewGuid().ToString("N"));

    public ModPreviewImagePolicyTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void TextureOnlyModReturnsNullSoOnlineShowcaseCanBeDownloaded()
    {
        string[] files =
        [
            @"C:\Mod\YaeBodyDiffuse.png",
            @"C:\Mod\YaeBodyOutlineMap.png",
            @"C:\Mod\DressOutline.png",
            @"C:\Mod\HeadLightMap.png",
            @"C:\Mod\AyakaBodyShadowRamp.jpg",
            @"C:\Mod\MizukiFaceHeadDiffuseMod.png",
            @"C:\Mod\mod.ini"
        ];

        Assert.Null(ModPreviewImagePolicy.SelectPreviewImage(files, Extensions));
    }

    [Fact]
    public void PrefersNamedAndKeywordPreviewsOverGenericImagesAndIgnoresTextures()
    {
        string[] exactVsKeyword =
        [
            @"C:\Mod\0cover.png",
            @"C:\Mod\YaeBodyDiffuse.png",
            @"C:\Mod\preview.jpg"
        ];
        Assert.Equal(@"C:\Mod\preview.jpg", ModPreviewImagePolicy.SelectPreviewImage(exactVsKeyword, Extensions));

        string[] onlineGeneratedBeatsExactPreview =
        [
            @"C:\Mod\preview.png",
            @"C:\Mod\preview-online.jpg"
        ];
        Assert.Equal(@"C:\Mod\preview-online.jpg", ModPreviewImagePolicy.SelectPreviewImage(onlineGeneratedBeatsExactPreview, Extensions));

        string[] coverBeatsGenericAndTexture =
        [
            @"C:\Mod\01.png",
            @"C:\Mod\0cover.png",
            @"C:\Mod\VentiHeadDiffuse2.png",
            @"C:\Mod\VentiHeadOutlineMap1.png"
        ];
        Assert.Equal(@"C:\Mod\0cover.png", ModPreviewImagePolicy.SelectPreviewImage(coverBeatsGenericAndTexture, Extensions));

        string[] chineseKeywordBeatsGeneric =
        [
            @"C:\Mod\a.png",
            @"C:\Mod\角色预览.png"
        ];
        Assert.Equal(@"C:\Mod\角色预览.png", ModPreviewImagePolicy.SelectPreviewImage(chineseKeywordBeatsGeneric, Extensions));

        string[] previewWithOutlineWordInTitleIsKept =
        [
            @"C:\Mod\Outline Preview.png",
            @"C:\Mod\BodyDiffuse.png"
        ];
        Assert.Equal(@"C:\Mod\Outline Preview.png", ModPreviewImagePolicy.SelectPreviewImage(previewWithOutlineWordInTitleIsKept, Extensions));
    }

    [Fact]
    public void NonTextureScreenshotsRemainValidPreviewsWithoutFalsePositives()
    {
        string[] screenshot =
        [
            @"C:\Mod\GenshinImpact 2026-08-09 18-22-512.png",
            @"C:\Mod\BodyDiffuse.png"
        ];
        Assert.Equal(@"C:\Mod\GenshinImpact 2026-08-09 18-22-512.png", ModPreviewImagePolicy.SelectPreviewImage(screenshot, Extensions));

        // "discover" must not match the "cover" token, so "preview 1.png" still wins.
        string[] discoverVsPreview =
        [
            @"C:\Mod\discover.png",
            @"C:\Mod\preview 1.png"
        ];
        Assert.Equal(@"C:\Mod\preview 1.png", ModPreviewImagePolicy.SelectPreviewImage(discoverVsPreview, Extensions));

        // Empty extensions or blank entries behave safely.
        Assert.Null(ModPreviewImagePolicy.SelectPreviewImage(["", " ", @"C:\Mod\.png"], Extensions));
        Assert.Null(ModPreviewImagePolicy.SelectPreviewImage(screenshot, []));
    }

    [Fact]
    public void FindExistingPreviewIgnoresImagesReferencedByModIniFiles()
    {
        string modDir = Path.Combine(_root, "ini-referenced");
        Directory.CreateDirectory(Path.Combine(modDir, "sub"));
        string customTex = Path.Combine(modDir, "tex0.png");
        string subReferenced = Path.Combine(modDir, "overlay_help.png");
        File.WriteAllText(customTex, "png");
        File.WriteAllText(subReferenced, "png");
        File.WriteAllText(Path.Combine(modDir, "mod.ini"), """
            ; comment line
            [ResourceTex0]
            filename = tex0.png ; inline comment
            invalid line without equals
            other = value
            filename =
            filename = missing.dds
            """);
        File.WriteAllText(Path.Combine(modDir, "sub", "child.ini"), """
            [ResourceOverlay]
            filename = "..\overlay_help.png"
            """);

        Assert.Null(ModPreviewImagePolicy.FindExistingPreview(modDir, Extensions));

        string realPreview = Path.Combine(modDir, "01.jpg");
        File.WriteAllText(realPreview, "jpg");
        Assert.Equal(realPreview, ModPreviewImagePolicy.FindExistingPreview(modDir, Extensions));

        // Missing or empty directory returns null safely.
        Assert.Null(ModPreviewImagePolicy.FindExistingPreview(Path.Combine(_root, "does-not-exist"), Extensions));
        string emptyDir = Path.Combine(_root, "empty");
        Directory.CreateDirectory(emptyDir);
        Assert.Null(ModPreviewImagePolicy.FindExistingPreview(emptyDir, Extensions));
    }

    [Fact]
    public void FindExistingPreviewSkipsDirectoryLinksDuringIniScan()
    {
        string modDir = Path.Combine(_root, "linked-mod");
        string outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(modDir);
        Directory.CreateDirectory(outside);
        string realImage = Path.Combine(modDir, "showcase_01.png");
        File.WriteAllText(realImage, "png");
        File.WriteAllText(Path.Combine(outside, "evil.ini"), "[Resource]\nfilename = ..\\linked-mod\\showcase_01.png\n");

        string linkPath = Path.Combine(modDir, "linked");
        DirectoryLinkDeployment.CreateJunction(linkPath, outside);
        try
        {
            Assert.Equal(realImage, ModPreviewImagePolicy.FindExistingPreview(modDir, Extensions));
        }
        finally
        {
            DirectoryLinkDeployment.RemoveLink(linkPath);
        }
    }

    [Fact]
    public void ChoosePreviewFilePathNeverOverwritesExistingFiles()
    {
        string modDir = Path.Combine(_root, "choose-path");
        Directory.CreateDirectory(modDir);

        string first = ModPreviewImagePolicy.ChoosePreviewFilePath(modDir, "jpg");
        Assert.Equal(Path.Combine(modDir, "preview.jpg"), first);

        File.WriteAllText(first, "existing");
        string second = ModPreviewImagePolicy.ChoosePreviewFilePath(modDir, ".jpg");
        Assert.Equal(Path.Combine(modDir, "preview-online.jpg"), second);

        File.WriteAllText(second, "existing");
        string third = ModPreviewImagePolicy.ChoosePreviewFilePath(modDir, ".jpg");
        Assert.Equal(Path.Combine(modDir, "preview-online-2.jpg"), third);

        string slot2 = ModPreviewImagePolicy.ChoosePreviewFilePath(modDir, ".jpg", slotIndex: 2);
        Assert.Equal(Path.Combine(modDir, "preview-2.jpg"), slot2);

        File.WriteAllText(slot2, "existing");
        string slot2Collision = ModPreviewImagePolicy.ChoosePreviewFilePath(modDir, ".jpg", slotIndex: 2);
        Assert.Equal(Path.Combine(modDir, "preview-3.jpg"), slot2Collision);
    }

    [Theory]
    [InlineData("YaeBodyDiffuse.png", true)]
    [InlineData("ColumbinaEyeADiffuse.png", true)]
    [InlineData("LinneaBodyADiffuse.png", true)]
    [InlineData("LinneaBodyAOutlineMap.png", true)]
    [InlineData("SandroneBodyAShadowRamp.jpg", true)]
    [InlineData("AShadowRealmALightMap.jpg", true)]
    [InlineData("TallyENDiffuse.png", true)]
    [InlineData("BaseBodyTexFXMask.png", true)]
    [InlineData("DressOutline.png", true)]
    [InlineData("Body_LightMap.png", true)]
    [InlineData("AyakaBodyShadowRamp.jpg", true)]
    [InlineData("BodyAlbedoMap.png", true)]
    [InlineData("Albedo.png", false)]
    [InlineData("preview.jpg", false)]
    [InlineData("0cover1.png", false)]
    [InlineData("1.png", false)]
    [InlineData("", false)]
    public void IsLikelyTextureAssetClassifiesCommonNames(string fileName, bool expected)
        => Assert.Equal(expected, ModPreviewImagePolicy.IsLikelyTextureAsset(fileName));

    [Fact]
    public void GetPreviewCandidatesExcludesTexturesAndPreservesShowcaseOrder()
    {
        string[] files =
        [
            @"C:\Mod\ColumbinaBodyDiffuse.png",
            @"C:\Mod\ColumbinaEyeADiffuse.png",
            @"C:\Mod\preview.jpg",
            @"C:\Mod\showcase_2.png",
            @"C:\Mod\mod.ini"
        ];

        IReadOnlyList<string> candidates = ModPreviewImagePolicy.GetPreviewCandidates(files, Extensions);

        Assert.Equal([@"C:\Mod\preview.jpg", @"C:\Mod\showcase_2.png"], candidates);
        Assert.Empty(ModPreviewImagePolicy.GetPreviewCandidates(files, []));

        string[] multiOnline =
        [
            @"C:\Mod\preview-10.jpg",
            @"C:\Mod\preview-2.jpg",
            @"C:\Mod\preview.jpg",
            @"C:\Mod\preview-3.jpg"
        ];
        Assert.Equal(
            [@"C:\Mod\preview.jpg", @"C:\Mod\preview-2.jpg", @"C:\Mod\preview-3.jpg", @"C:\Mod\preview-10.jpg"],
            ModPreviewImagePolicy.GetPreviewCandidates(multiOnline, Extensions));

        string[] numberedScreenshots =
        [
            @"C:\Mod\Screenshot 10.png",
            @"C:\Mod\Screenshot 2.png"
        ];
        IReadOnlyList<string> screenshotCandidates = ModPreviewImagePolicy.GetPreviewCandidates(numberedScreenshots, Extensions);
        Assert.Equal([@"C:\Mod\Screenshot 2.png", @"C:\Mod\Screenshot 10.png"], screenshotCandidates);
        Assert.Equal(screenshotCandidates[0], ModPreviewImagePolicy.SelectPreviewImage(numberedScreenshots, Extensions));
        Assert.Equal(screenshotCandidates[0], ModPreviewImagePolicy.SelectPreviewImage(numberedScreenshots, Extensions, preferredFileName: null));
    }

    [Fact]
    public void SelectPreviewImageHonorsPreferredShowcaseFileAndFallsBackWhenMissing()
    {
        string[] files =
        [
            @"C:\Mod\preview.jpg",
            @"C:\Mod\0cover2.png",
            @"C:\Mod\BodyDiffuse.png"
        ];

        Assert.Equal(@"C:\Mod\0cover2.png", ModPreviewImagePolicy.SelectPreviewImage(files, Extensions, "0cover2.png"));
        Assert.Equal(@"C:\Mod\0cover2.png", ModPreviewImagePolicy.SelectPreviewImage(files, Extensions, "0COVER2.PNG"));
        // Texture files and deleted files must not override default selection.
        Assert.Equal(@"C:\Mod\preview.jpg", ModPreviewImagePolicy.SelectPreviewImage(files, Extensions, "BodyDiffuse.png"));
        Assert.Equal(@"C:\Mod\preview.jpg", ModPreviewImagePolicy.SelectPreviewImage(files, Extensions, "missing.png"));
        Assert.Equal(@"C:\Mod\preview.jpg", ModPreviewImagePolicy.SelectPreviewImage(files, Extensions, preferredFileName: null));
    }

    [Fact]
    public void StepPreviewCandidateCyclesForwardAndBackwardWithWrapAround()
    {
        string[] candidates = [@"C:\Mod\1.png", @"C:\Mod\2.png", @"C:\Mod\3.png"];

        Assert.Equal(@"C:\Mod\2.png", ModPreviewImagePolicy.StepPreviewCandidate(candidates, @"C:\Mod\1.png", 1));
        Assert.Equal(@"C:\Mod\1.png", ModPreviewImagePolicy.StepPreviewCandidate(candidates, @"C:\Mod\3.png", 1));
        Assert.Equal(@"C:\Mod\3.png", ModPreviewImagePolicy.StepPreviewCandidate(candidates, @"C:\Mod\1.png", -1));
        Assert.Equal(@"C:\Mod\2.png", ModPreviewImagePolicy.StepPreviewCandidate(candidates, @"C:\Mod\unknown.png", 1));
        Assert.Null(ModPreviewImagePolicy.StepPreviewCandidate([@"C:\Mod\1.png"], @"C:\Mod\1.png", 1));
        Assert.Null(ModPreviewImagePolicy.StepPreviewCandidate(candidates, @"C:\Mod\1.png", 0));
    }

    [Fact]
    public void ChooseImportPreviewFilePathAvoidsIniReferencedAssets()
    {
        string temp = Path.Combine(Path.GetTempPath(), "imm-preview-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string iniRefPng = Path.Combine(temp, "preview.png");
            File.WriteAllText(iniRefPng, "texture");
            File.WriteAllText(Path.Combine(temp, "mod.ini"), "[ResourceTex]\nfilename = preview.png\n");

            HashSet<string> iniReferenced = ModPreviewImagePolicy.CollectIniReferencedImagePaths(temp, Extensions);
            Assert.True(ModPreviewImagePolicy.IsIniReferencedPath(iniRefPng, iniReferenced));

            string chosen = ModPreviewImagePolicy.ChooseImportPreviewFilePath(temp, ".png", iniReferenced);
            Assert.Equal(Path.Combine(temp, "preview-2.png"), chosen);

            string chosenJpg = ModPreviewImagePolicy.ChooseImportPreviewFilePath(temp, ".jpg", iniReferenced);
            Assert.Equal(Path.Combine(temp, "preview.jpg"), chosenJpg);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }
}
