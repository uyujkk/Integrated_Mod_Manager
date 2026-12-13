using IntegratedModManager.Core.Archives;

namespace IntegratedModManager.Core.Tests;

public sealed class ArchiveImportLayoutTests : IDisposable
{
    private static readonly string[] Extensions = [".tar.gz", ".zip", ".7z", ".rar", ".tar", ".gz"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-archive-layout-" + Guid.NewGuid().ToString("N"));

    public ArchiveImportLayoutTests()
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
    public void FlatArchiveGetsItsOwnModFolderAndNothingScattersIntoTheCharacterFolder()
    {
        string extracted = Extracted("flat",
            "mod.ini", "Body.ib", Path.Combine("textures", "Body Diffuse.dds"));
        string character = CharacterFolder("角色 A", "Existing Mod");

        ArchiveImportPlan plan = ArchiveImportLayout.Plan(extracted, @"C:\Downloads\水墨旗袍 v5.2.zip", Extensions);
        string installed = ArchiveImportLayout.Install(plan, character);

        Assert.Equal(ArchiveLayoutKind.Mixed, plan.Kind);
        Assert.Equal(Path.Combine(character, "水墨旗袍 v5.2"), installed);
        Assert.True(File.Exists(Path.Combine(installed, "mod.ini")));
        Assert.True(File.Exists(Path.Combine(installed, "textures", "Body Diffuse.dds")));
        Assert.Equal(new[] { "Existing Mod", "水墨旗袍 v5.2" }, Directory.GetDirectories(character).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(Directory.GetFiles(character));
        Assert.False(new DirectoryInfo(installed).Attributes.HasFlag(FileAttributes.Hidden));
    }

    [Fact]
    public void ArchiveWithOneTopLevelFolderIsNotNestedAgain()
    {
        string extracted = Extracted("single",
            Path.Combine("Skin", "mod.ini"), Path.Combine("Skin", "res", "a.dds"), Path.Combine("__MACOSX", "Skin", "._mod.ini"), "Thumbs.db");
        string character = CharacterFolder("Char");

        ArchiveImportPlan plan = ArchiveImportLayout.Plan(extracted, "Other name.7z", Extensions);
        string installed = ArchiveImportLayout.Install(plan, character);

        Assert.Equal(ArchiveLayoutKind.SingleFolder, plan.Kind);
        Assert.Equal(Path.Combine(character, "Skin"), installed);
        Assert.True(File.Exists(Path.Combine(installed, "res", "a.dds")));
        Assert.False(Directory.Exists(Path.Combine(installed, "Skin")));
        Assert.False(Directory.Exists(Path.Combine(installed, "__MACOSX")));
    }

    [Theory]
    [InlineData(new[] { "a.ini", "b.buf" }, ArchiveLayoutKind.FlatFiles)]
    [InlineData(new[] { "a.ini", "Folder/b.buf" }, ArchiveLayoutKind.Mixed)]
    [InlineData(new[] { "One/a.ini", "Two/b.ini" }, ArchiveLayoutKind.MultipleFolders)]
    [InlineData(new[] { "One/a.ini", "desktop.ini", ".DS_Store" }, ArchiveLayoutKind.SingleFolder)]
    public void LayoutIsClassifiedIgnoringArchiveClutter(string[] files, ArchiveLayoutKind expected)
    {
        string extracted = Extracted("kind", files.Select(file => file.Replace('/', Path.DirectorySeparatorChar)).ToArray());

        ArchiveImportPlan plan = ArchiveImportLayout.Plan(extracted, "Pack.zip", Extensions);

        Assert.Equal(expected, plan.Kind);
        Assert.Equal(expected == ArchiveLayoutKind.SingleFolder ? "One" : "Pack", plan.ModFolderName);
    }

    [Fact]
    public void EmptyArchiveIsRejected()
    {
        string extracted = Extracted("empty", "__MACOSX/x".Replace('/', Path.DirectorySeparatorChar));

        var error = Assert.Throws<InvalidDataException>(() => ArchiveImportLayout.Plan(extracted, "Empty.zip", Extensions));
        Assert.True(ArchiveErrors.Is(error, ArchiveErrorKind.Empty));
        Assert.False(ArchiveErrors.Is(error, ArchiveErrorKind.LinkEntry));
    }

    [Theory]
    [InlineData("My Mod.tar.gz", "My Mod")]
    [InlineData("Skin.tar", "Skin")]
    [InlineData("name. .7z", "name")]
    [InlineData("CON.zip", "ImportedMod")]
    [InlineData("com1.rar", "ImportedMod")]
    [InlineData(".zip", "ImportedMod")]
    [InlineData(".imm-import-x.zip", "ImportedMod")]
    [InlineData("a|b?.zip", "a_b_")]
    [InlineData("Console.zip", "Console")]
    public void FolderNameFromArchiveIsAValidWindowsName(string archive, string expected) =>
        Assert.Equal(expected, ArchiveImportLayout.FolderNameFromArchive(archive, Extensions));

    [Fact]
    public void ExistingFolderIsNeverMergedOrOverwritten()
    {
        string extracted = Extracted("conflict", "mod.ini");
        string character = CharacterFolder("Char", "Pack");
        File.WriteAllText(Path.Combine(character, "Pack", "mod.ini"), "original");

        ArchiveImportPlan plan = ArchiveImportLayout.Plan(extracted, "Pack.zip", Extensions);
        var error = Assert.Throws<ArchiveImportConflictException>(() => ArchiveImportLayout.Install(plan, character));

        Assert.Equal(Path.Combine(character, "Pack"), error.Destination);
        Assert.Equal("original", File.ReadAllText(Path.Combine(character, "Pack", "mod.ini")));
        Assert.Equal(new[] { "Pack" }, Directory.GetDirectories(character).Select(Path.GetFileName));
    }

    [Fact]
    public void CancellationLeavesNoHalfWrittenModOrStagingFolder()
    {
        string extracted = Extracted("cancel", "mod.ini", "b.buf");
        string character = CharacterFolder("Char");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        ArchiveImportPlan plan = ArchiveImportLayout.Plan(extracted, "Pack.zip", Extensions);
        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveImportLayout.Install(plan, character, cancellation.Token));

        Assert.Empty(Directory.GetFileSystemEntries(character));
    }

    [Fact]
    public void InstallRefusesNamesThatEscapeTheCharacterFolder()
    {
        string extracted = Extracted("escape", "mod.ini");
        string character = CharacterFolder("Char");

        var plan = new ArchiveImportPlan(ArchiveLayoutKind.FlatFiles, extracted, Path.Combine("..", "Outside"));

        Assert.ThrowsAny<InvalidDataException>(() => ArchiveImportLayout.Install(plan, character));
        Assert.False(Directory.Exists(Path.Combine(_root, "Outside")));
        Assert.Throws<DirectoryNotFoundException>(() => ArchiveImportLayout.Install(plan, Path.Combine(_root, "missing")));
    }

    [Fact]
    public void HoistMovesASingleTopFolderUpOneLevelKeepingRelativePaths()
    {
        string extracted = Extracted("hoist",
            Path.Combine("Skin", "mod.ini"), Path.Combine("Skin", "Skin", "inner.dds"), Path.Combine("Skin", "res", "a.dds"), Path.Combine("__MACOSX", "x"));

        Assert.True(ArchiveImportLayout.HoistSingleTopFolder(extracted));

        Assert.True(File.Exists(Path.Combine(extracted, "mod.ini")));
        Assert.True(File.Exists(Path.Combine(extracted, "Skin", "inner.dds")));
        Assert.True(File.Exists(Path.Combine(extracted, "res", "a.dds")));
        Assert.DoesNotContain(Directory.GetDirectories(extracted), path => Path.GetFileName(path).StartsWith(".imm-import-", StringComparison.Ordinal));
    }

    [Fact]
    public void HoistChangesNothingForOtherLayoutsOrCollidingClutter()
    {
        string flat = Extracted("hoist-flat", "mod.ini", Path.Combine("Folder", "a.dds"));
        string colliding = Extracted("hoist-collide", Path.Combine("Skin", "Thumbs.db"), "Thumbs.db");
        string empty = Extracted("hoist-empty");
        Directory.CreateDirectory(Path.Combine(empty, "Only"));

        Assert.False(ArchiveImportLayout.HoistSingleTopFolder(flat));
        Assert.False(ArchiveImportLayout.HoistSingleTopFolder(colliding));
        Assert.False(ArchiveImportLayout.HoistSingleTopFolder(empty));
        Assert.True(File.Exists(Path.Combine(flat, "Folder", "a.dds")));
        Assert.True(File.Exists(Path.Combine(colliding, "Skin", "Thumbs.db")));
        Assert.True(Directory.Exists(Path.Combine(empty, "Only")));
    }

    [Fact]
    public void HoistUnwrapsNestedSingleFolderWrappersUpToDepthCap()
    {
        string nestedSameName = Extracted("hoist-nested",
            Path.Combine("Mualani", "Mualani", "mod.ini"),
            Path.Combine("Mualani", "Mualani", "preview.jpg"),
            Path.Combine("Mualani", "Mualani", "res", "a.dds"));

        Assert.True(ArchiveImportLayout.HoistSingleTopFolder(nestedSameName));
        Assert.True(File.Exists(Path.Combine(nestedSameName, "mod.ini")));
        Assert.True(File.Exists(Path.Combine(nestedSameName, "preview.jpg")));
        Assert.True(File.Exists(Path.Combine(nestedSameName, "res", "a.dds")));
        Assert.False(Directory.Exists(Path.Combine(nestedSameName, "Mualani")));

        string deep = Extracted("hoist-deep",
            Path.Combine("L1", "L2", "L3", "L4", "L5", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolder(deep));
        // Capped at 4 hoisted levels, leaving only L5\mod.ini.
        Assert.True(File.Exists(Path.Combine(deep, "L5", "mod.ini")));

        string disabledTop = Extracted("hoist-disabled-top",
            Path.Combine("DISABLED CoolMod", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolder(disabledTop));
        Assert.True(File.Exists(Path.Combine(disabledTop, "mod.ini")));
        Assert.False(Directory.Exists(Path.Combine(disabledTop, "DISABLED CoolMod")));

        string disabledNested = Extracted("hoist-disabled-nested",
            Path.Combine("Wrapper", "DISABLED Variant", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolder(disabledNested));
        Assert.True(File.Exists(Path.Combine(disabledNested, "mod.ini")));
        Assert.False(Directory.Exists(Path.Combine(disabledNested, "DISABLED Variant")));

        string disabledWithSibling = Extracted("hoist-disabled-sibling",
            Path.Combine("Wrapper", "Main", "mod.ini"),
            Path.Combine("Wrapper", "DISABLED Variant", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolder(disabledWithSibling));
        Assert.True(File.Exists(Path.Combine(disabledWithSibling, "Main", "mod.ini")));
        Assert.True(File.Exists(Path.Combine(disabledWithSibling, "DISABLED Variant", "mod.ini")));

        string singlePass = Extracted("hoist-single-pass",
            Path.Combine("Wrapper", "Variant", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolder(singlePass, maxDepth: 1));
        Assert.True(File.Exists(Path.Combine(singlePass, "Variant", "mod.ini")));
        Assert.False(ArchiveImportLayout.HoistSingleTopFolder(singlePass, maxDepth: 0));
    }

    [Fact]
    public void HoistForReplacementMatchesInstalledRelativeIniPathsAcrossSingleAndMultiLayerLayouts()
    {
        // Case 1: Legacy 1-pass install left Variant/mod.ini; replacement archive has Wrapper/Variant/mod.ini.
        string legacyInstalled = Extracted("replace-legacy-installed", Path.Combine("Variant", "mod.ini"));
        string legacyPayload = Extracted("replace-legacy-payload", Path.Combine("Wrapper", "Variant", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(legacyPayload, legacyInstalled));
        Assert.True(File.Exists(Path.Combine(legacyPayload, "Variant", "mod.ini")));
        Assert.False(File.Exists(Path.Combine(legacyPayload, "mod.ini")));

        // Case 2: Fresh multi-pass install hoisted Outer/Inner to Variant/mod.ini + README.txt;
        // replacement with the same Outer/Inner/Variant/mod.ini layout must also hoist 2 levels.
        string multiInstalled = Extracted("replace-multi-installed",
            "README.txt",
            Path.Combine("Variant", "mod.ini"));
        string multiPayload = Extracted("replace-multi-payload",
            Path.Combine("Outer", "Inner", "README.txt"),
            Path.Combine("Outer", "Inner", "Variant", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(multiPayload, multiInstalled));
        Assert.True(File.Exists(Path.Combine(multiPayload, "README.txt")));
        Assert.True(File.Exists(Path.Combine(multiPayload, "Variant", "mod.ini")));
        Assert.False(Directory.Exists(Path.Combine(multiPayload, "Inner")));

        // Case 3: Refactored archive with no overlapping INI paths falls back to standard full hoist.
        string refactoredInstalled = Extracted("replace-old-ini", Path.Combine("OldDir", "old.ini"));
        string refactoredPayload = Extracted("replace-new-ini", Path.Combine("Outer", "Inner", "new.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(refactoredPayload, refactoredInstalled));
        Assert.True(File.Exists(Path.Combine(refactoredPayload, "new.ini")));

        // Case 4: Archive containing only a DISABLED top folder still hoists to match an already-hoisted Mod.
        string disabledInstalled = Extracted("replace-disabled-installed", "mod.ini");
        string disabledPayload = Extracted("replace-disabled-payload", Path.Combine("DISABLED CoolMod", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(disabledPayload, disabledInstalled));
        Assert.True(File.Exists(Path.Combine(disabledPayload, "mod.ini")));
        Assert.False(Directory.Exists(Path.Combine(disabledPayload, "DISABLED CoolMod")));

        // Case 5: If an installed Mod intentionally kept a DISABLED subfolder, replacement preserves that depth.
        string preservedDisabledInstalled = Extracted("replace-preserved-disabled-installed",
            Path.Combine("DISABLED Variant", "mod.ini"));
        string preservedDisabledPayload = Extracted("replace-preserved-disabled-payload",
            Path.Combine("Wrapper", "DISABLED Variant", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(preservedDisabledPayload, preservedDisabledInstalled));
        Assert.True(File.Exists(Path.Combine(preservedDisabledPayload, "DISABLED Variant", "mod.ini")));
        Assert.False(File.Exists(Path.Combine(preservedDisabledPayload, "mod.ini")));

        // Case 4: Missing or INI-less installed directory falls back to standard full hoist.
        string missingPayload = Extracted("replace-missing-existing", Path.Combine("Outer", "Inner", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(missingPayload, Path.Combine(_root, "does-not-exist")));
        Assert.True(File.Exists(Path.Combine(missingPayload, "mod.ini")));

        string noIniInstalled = Extracted("replace-no-ini-installed", "readme.txt");
        string noIniPayload = Extracted("replace-no-ini-payload", Path.Combine("Outer", "Inner", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(noIniPayload, noIniInstalled));
        Assert.True(File.Exists(Path.Combine(noIniPayload, "mod.ini")));

        // Case 5: OS clutter (desktop.ini) is excluded from replacement INI matching so Variant/mod.ini is preserved.
        string desktopIniInstalled = Extracted("replace-desktop-installed",
            "desktop.ini",
            Path.Combine("Variant", "mod.ini"));
        string desktopIniPayload = Extracted("replace-desktop-payload",
            Path.Combine("Wrapper", "Variant", "desktop.ini"),
            Path.Combine("Wrapper", "Variant", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(desktopIniPayload, desktopIniInstalled));
        Assert.True(File.Exists(Path.Combine(desktopIniPayload, "Variant", "mod.ini")));
        Assert.False(File.Exists(Path.Combine(desktopIniPayload, "mod.ini")));

        // Case 6: Retained root clutter blocks unreachable deeper hoists so a reachable shallower match is chosen.
        string clutterInstalled = Extracted("replace-clutter-installed",
            Path.Combine("B", "C", "mod.ini"));
        string clutterPayload = Extracted("replace-clutter-payload",
            "Thumbs.db",
            Path.Combine("Wrapper", "B", "C", "Thumbs.db"),
            Path.Combine("Wrapper", "B", "C", "mod.ini"));
        Assert.True(ArchiveImportLayout.HoistSingleTopFolderForReplacement(clutterPayload, clutterInstalled));
        Assert.True(File.Exists(Path.Combine(clutterPayload, "B", "C", "mod.ini")));
    }

    [Fact]
    public void PlanUnwrapsNestedSingleFolderWrappersWhilePreservingOuterName()
    {
        string extracted = Extracted("plan-nested",
            Path.Combine("Outer", "Inner", "mod.ini"),
            Path.Combine("Outer", "Inner", "preview.jpg"),
            Path.Combine("Outer", "Thumbs.db"));
        string character = CharacterFolder("Char");

        ArchiveImportPlan plan = ArchiveImportLayout.Plan(extracted, "Pack.zip", Extensions);
        string installed = ArchiveImportLayout.Install(plan, character);

        Assert.Equal(ArchiveLayoutKind.SingleFolder, plan.Kind);
        Assert.Equal(Path.Combine(character, "Outer"), installed);
        Assert.True(File.Exists(Path.Combine(installed, "mod.ini")));
        Assert.True(File.Exists(Path.Combine(installed, "preview.jpg")));

        string disabledExtracted = Extracted("plan-disabled-sole",
            Path.Combine("ModA", "DISABLED Option", "mod.ini"));
        ArchiveImportPlan disabledPlan = ArchiveImportLayout.Plan(disabledExtracted, "ModA.zip", Extensions);
        string disabledInstalled = ArchiveImportLayout.Install(disabledPlan, character);
        Assert.Equal(Path.Combine(character, "ModA"), disabledInstalled);
        Assert.True(File.Exists(Path.Combine(disabledInstalled, "mod.ini")));
        Assert.False(Directory.Exists(Path.Combine(disabledInstalled, "DISABLED Option")));

        string disabledSiblingExtracted = Extracted("plan-disabled-sibling",
            Path.Combine("ModB", "Main", "mod.ini"),
            Path.Combine("ModB", "DISABLED Option", "mod.ini"));
        ArchiveImportPlan disabledSiblingPlan = ArchiveImportLayout.Plan(disabledSiblingExtracted, "ModB.zip", Extensions);
        string disabledSiblingInstalled = ArchiveImportLayout.Install(disabledSiblingPlan, character);
        Assert.Equal(Path.Combine(character, "ModB"), disabledSiblingInstalled);
        Assert.True(File.Exists(Path.Combine(disabledSiblingInstalled, "Main", "mod.ini")));
        Assert.True(File.Exists(Path.Combine(disabledSiblingInstalled, "DISABLED Option", "mod.ini")));

        string emptyLeaf = Path.Combine(_root, "plan-empty-leaf");
        Directory.CreateDirectory(Path.Combine(emptyLeaf, "Outer", "EmptyInner"));
        ArchiveImportPlan emptyPlan = ArchiveImportLayout.Plan(emptyLeaf, "Pack.zip", Extensions);
        Assert.Equal(ArchiveLayoutKind.SingleFolder, emptyPlan.Kind);
        Assert.Equal("Outer", emptyPlan.ModFolderName);
    }

    private string Extracted(string name, params string[] files)
    {
        string root = Path.Combine(_root, "extracted-" + name);
        Directory.CreateDirectory(root);
        foreach (string file in files)
        {
            string path = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file);
        }

        return root;
    }

    private string CharacterFolder(string name, params string[] existingMods)
    {
        string path = Path.Combine(_root, "repository", name);
        Directory.CreateDirectory(path);
        foreach (string mod in existingMods)
        {
            Directory.CreateDirectory(Path.Combine(path, mod));
        }

        return path;
    }
}
