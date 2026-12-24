using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Tests;

public sealed class ModFileConflictDetectorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-conflicts-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _links = [];
    private string Target => Path.Combine(_root, "Mods");

    public ModFileConflictDetectorTests()
    {
        Directory.CreateDirectory(Target);
    }

    public void Dispose()
    {
        foreach (string link in _links.Where(Directory.Exists))
        {
            DirectoryLinkDeployment.RemoveLink(link);
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("mod.ini", true)]
    [InlineData(@"textures\body.dds", true)]
    [InlineData(@"preview\readme.txt", true)]
    [InlineData("preview.png", false)]
    [InlineData("Cover.JPG", false)]
    [InlineData("thumbnail.webp", false)]
    [InlineData("image.png", false)]
    [InlineData("README.md", false)]
    [InlineData("Read Me.txt", false)]
    [InlineData("license.txt", false)]
    [InlineData("desktop.ini", false)]
    // What the loader compiled from a shader is no conflict; the shader itself, and other .bin files, are.
    [InlineData("Skin.ps_5_0.8000.bin", false)]
    [InlineData(@"Shaders\Skin.cs_5_0.8000.bin", false)]
    [InlineData(@"Shaders\Skin.hlsl", true)]
    [InlineData(@"Shaders\Skin.bin", true)]
    public void IsConflictRelevantRelativePath_IgnoresOnlyRootLevelExtras(string relativePath, bool expected)
    {
        Assert.Equal(expected, ModFileConflictDetector.IsConflictRelevantRelativePath(relativePath));
    }

    [Fact]
    public void Detect_ReportsSharedFilesButNotRootExtras()
    {
        string incoming = Mod(_root, "Incoming", "mod.ini", @"tex\a.dds", "preview.png", "readme.txt");
        Mod(Target, "Installed", "mod.ini", @"tex\a.dds", "preview.png", "readme.txt");
        Mod(Target, "Unrelated", "other.ini");

        List<string> conflicts = ModFileConflictDetector.Detect(incoming, Target, []);

        Assert.Equal(new[] { "Installed  →  mod.ini", @"Installed  →  tex\a.dds" }, conflicts.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Detect_SkipsIgnoredTargetsAndBrokenLinks()
    {
        string incoming = Mod(_root, "Incoming", "mod.ini");
        string previous = Mod(Target, "Incoming", "mod.ini");
        string gone = Mod(_root, "Gone", "mod.ini");
        Link(Path.Combine(Target, "Broken"), gone);
        Directory.Delete(gone, recursive: true);

        Assert.Empty(ModFileConflictDetector.Detect(incoming, Target, [previous]));
    }

    [Fact]
    public void Detect_FollowsInstalledJunctionsToTheirRepositoryFolder()
    {
        string incoming = Mod(_root, "Incoming", "mod.ini");
        string repositoryMod = Mod(Path.Combine(_root, "repo"), "Linked", "mod.ini");
        Link(Path.Combine(Target, "Linked"), repositoryMod);

        Assert.Equal(new[] { "Linked  →  mod.ini" }, ModFileConflictDetector.Detect(incoming, Target, []));
    }

    [Fact]
    public void Detect_StopsAfterOneHundredConflicts()
    {
        string[] files = Enumerable.Range(0, 120).Select(index => $"f{index:D3}.ini").ToArray();
        string incoming = Mod(_root, "Incoming", files);
        Mod(Target, "Installed", files);

        Assert.Equal(100, ModFileConflictDetector.Detect(incoming, Target, []).Count);
    }

    [Fact]
    public void Detect_SkipsDisabledInstalledModFolders()
    {
        string incoming = Mod(_root, "Incoming", "merged.ini");
        Mod(Target, "DISABLED_OldSkin", "merged.ini");

        Assert.Empty(ModFileConflictDetector.Detect(incoming, Target, []));
    }

    [Fact]
    public void Detect_IgnoresSharedPathsBetween3DMigotoModsWithDisjointHashes()
    {
        string incoming = ModWithContents(
            _root,
            "Aino bunny",
            ("merged.ini", "[TextureOverrideAinoIB]\nhash = 3738cbb7\n"),
            ("help.ini", "[TextureOverrideCharacterPosition]\nhash = 11bba20d\nmatch_priority = 100\n"),
            ("help.txt", "Aino help"),
            ("outline.dds", "aino-outline"),
            (@"Face\Mouth\base.buf", "aino-mouth"));
        ModWithContents(
            Target,
            "Rose Quartz (Navia)",
            ("merged.ini", "[TextureOverrideNaviaIB]\nhash = 7321d0b1\n"),
            ("help.ini", "[TextureOverrideCharacterPosition]\nhash = 5f7651ab\nmatch_priority = 100\n"),
            ("help.txt", "Navia help"),
            ("outline.dds", "navia-outline"),
            (@"Face\Mouth\base.buf", "navia-mouth"));

        Assert.Empty(ModFileConflictDetector.Detect(incoming, Target, []));
    }

    [Fact]
    public void Detect_IgnoresSharedPathsWhenDrawIndicesOrOverrideTypesDoNotOverlap()
    {
        string incoming = ModWithContents(
            _root,
            "PartA",
            ("merged.ini", "[TextureOverrideHead]\nhash = 11112222\nmatch_first_index = 0\n[TextureOverrideShaderHex]\nhash = abcdef12\n"));
        ModWithContents(
            Target,
            "PartB",
            ("merged.ini", "[TextureOverrideBody]\nhash = 11112222\nmatch_first_index = 4500\n[ShaderOverrideShaderHex]\nhash = abcdef12\n"));

        Assert.Empty(ModFileConflictDetector.Detect(incoming, Target, []));
    }

    [Fact]
    public void Detect_ReportsSharedPathsWhen3DMigotoModsOverrideTheSameHash()
    {
        string incoming = ModWithContents(
            _root,
            "AyakaSkinA",
            ("merged.ini", "[TextureOverrideAyakaIB]\nhash = 0cafd227\n"),
            ("DISABLED_old.ini", "[TextureOverrideIgnored]\nhash = deadbeef\n"));
        ModWithContents(
            Target,
            "AyakaSkinB",
            ("merged.ini", "[TextureOverrideAyakaIB]\nhash = 0cafd227\n"));

        Assert.Equal(new[] { "AyakaSkinB  →  merged.ini" }, ModFileConflictDetector.Detect(incoming, Target, []));
    }

    [Fact]
    public void Detect_FallsBackToPathMatchWhenEitherModLacksCompleteHashes()
    {
        string incoming = ModWithContents(
            _root,
            "Aino bunny",
            ("merged.ini", "[TextureOverrideAinoIB]\nhash = 3738cbb7\n"),
            (@"tex\shared.dds", "a"));
        ModWithContents(
            Target,
            "AssetOnly",
            (@"tex\shared.dds", "b"));
        ModWithContents(
            Target,
            "OversizedIni",
            ("merged.ini", "[TextureOverrideNaviaIB]\nhash = 7321d0b1\n" + new string(';', 2 * 1024 * 1024 + 1)));

        List<string> conflicts = ModFileConflictDetector.Detect(incoming, Target, []);

        Assert.Equal(
            new[] { @"AssetOnly  →  tex\shared.dds", "OversizedIni  →  merged.ini" },
            conflicts.Order(StringComparer.Ordinal));
    }

    private void Link(string link, string target)
    {
        DirectoryLinkDeployment.CreateJunction(link, target);
        _links.Add(link);
    }

    private static string Mod(string parent, string name, params string[] files)
    {
        return ModWithContents(parent, name, files.Select(relative => (relative, relative)).ToArray());
    }

    private static string ModWithContents(string parent, string name, params (string RelativePath, string Content)[] files)
    {
        string mod = Path.Combine(parent, name);
        Directory.CreateDirectory(mod);
        foreach ((string relative, string content) in files)
        {
            string file = Path.Combine(mod, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }

        return mod;
    }
}
