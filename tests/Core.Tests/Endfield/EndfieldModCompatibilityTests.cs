using IntegratedModManager.Core.Endfield;

namespace IntegratedModManager.Core.Tests;

public sealed class EndfieldModCompatibilityTests : IDisposable
{
    private readonly string _root = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "endfield-compat-tests", Guid.NewGuid().ToString("N"));

    public EndfieldModCompatibilityTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private const string CurrentMod = """
        ; EFMI MERGED SKELETON INI
        [Constants]
        global $required_efmi_version = 1.45
        global $object_guid = 12345

        [Present]
        $\EFMIv1\required_version = $required_efmi_version
        run = CommandList\EFMIv1\RegisterMod

        [TextureOverride_Body]
        hash = 0a1b2c3d
        match_first_index = 0
        match_index_count = 3000
        run = CommandList\RabbitFX\SetTextures
        Resource\RabbitFX\Diffuse = ref ResourceDiffuse

        [ResourceMergedSkeletonDataRW]
        type = RWStructuredBuffer
        stride = 16
        """;

    private static EndfieldLoaderState Loader(decimal efmi = 1.48m, string dll = "1.2.2", bool? rabbit = true, bool intel = false) =>
        new("EFMI", efmi, Version.Parse(dll), rabbit, rabbit == true ? "4.6" : null, intel);

    [Fact]
    public void CurrentModHasNoIssues()
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText(CurrentMod);
        Assert.Equal(1.45m, facts.RequiredEfmiVersion);
        Assert.True(facts.UsesEfmi);
        Assert.True(facts.UsesRabbitFx);
        Assert.False(facts.UsesDHash);
        Assert.Equal(0, facts.LegacySections);
        Assert.False(facts.MergedSkeletonRwBuffer);
        Assert.Empty(EndfieldModCompatibility.Evaluate(facts, Loader()));
    }

    [Theory]
    [InlineData("$\\EFMIv1\\required_version = 1.51", 1.51)]
    [InlineData("global $v060 = 1.5\n$\\EFMIv1\\required_version = $v060", 1.5)]
    [InlineData("global persist $req = 1.49\n$\\efmiv1\\REQUIRED_VERSION = $req", 1.49)]
    public void RequiredVersionIsReadFromLiteralsAndVariables(string text, double expected)
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText(text);
        Assert.Equal((decimal)expected, facts.RequiredEfmiVersion);
        Assert.True(facts.UsesEfmi);
    }

    [Fact]
    public void UnresolvedVariableLeavesTheVersionUnknown()
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText("$\\EFMIv1\\required_version = $missing");
        Assert.Null(facts.RequiredEfmiVersion);
        Assert.Empty(EndfieldModCompatibility.Evaluate(facts, Loader()));
    }

    [Fact]
    public void NewerRequiredVersionNeedsNewerEfmi()
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText("$\\EFMIv1\\required_version = 1.51");
        EndfieldIssue issue = Assert.Single(EndfieldModCompatibility.Evaluate(facts, Loader(efmi: 1.48m)));
        Assert.Equal(EndfieldIssueKind.NeedsNewerEfmi, issue.Kind);
        Assert.Equal("1.5.1", issue.Detail);
        Assert.Empty(EndfieldModCompatibility.Evaluate(facts, Loader(efmi: 1.51m)));
        Assert.Empty(EndfieldModCompatibility.Evaluate(facts, EndfieldLoaderState.Unknown));
    }

    [Fact]
    public void DHashFiltersNeedXxmiDll132()
    {
        const string text = """
            [CommandListDraw]
            ps-t[FilterDiffuse] = ref ResourceDiffuse
            [FilterDiffuse]
            match_format = BC7_UNORM
            match_dhash = 8cb4796369a42c84
            """;
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText(text);
        Assert.True(facts.UsesDHash);
        EndfieldIssue issue = Assert.Single(EndfieldModCompatibility.Evaluate(facts, Loader(dll: "1.2.2")));
        Assert.Equal(EndfieldIssueKind.NeedsNewerXxmiDll, issue.Kind);
        Assert.Equal("1.3.2", issue.Detail);
        Assert.Empty(EndfieldModCompatibility.Evaluate(facts, Loader(dll: "1.3.2")));
    }

    [Fact]
    public void FirstIndexWithoutIndexCountIsTheLegacyFormat()
    {
        const string text = """
            [TextureOverrideHead]
            hash = 11111111
            match_first_index = 0
            [TextureOverrideBody]
            hash = 11111111
            match_first_index = 3000
            match_index_count = 500
            [TextureOverrideTexture]
            hash = 22222222
            ; match_index_count = 1
            [ShaderOverrideSkip]
            match_first_index = 5
            """;
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText(text, "old.ini");
        Assert.Equal(1, facts.LegacySections);
        Assert.Equal("old.ini [TextureOverrideHead]", facts.LegacyExample);
        EndfieldIssue issue = Assert.Single(EndfieldModCompatibility.Evaluate(facts, Loader()));
        Assert.Equal(EndfieldIssueKind.LegacyMatching, issue.Kind);
    }

    [Fact]
    public void RabbitFxIsMissingOnlyWhenTheLoaderFolderWasReadWithoutOne()
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText(CurrentMod);
        Assert.Equal(EndfieldIssueKind.MissingRabbitFx, Assert.Single(EndfieldModCompatibility.Evaluate(facts, Loader(rabbit: false))).Kind);
        Assert.Empty(EndfieldModCompatibility.Evaluate(facts, Loader(rabbit: null)));
    }

    [Fact]
    public void ModThatDeclaresRabbitFxDoesNotDependOnIt()
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText("namespace = RabbitFX\n[CommandListX]\nrun = CommandList\\RabbitFX\\Run");
        Assert.True(facts.ProvidesRabbitFx);
        Assert.False(facts.UsesRabbitFx);
    }

    [Fact]
    public void RwBufferMergedSkeletonIsANoteOnlyOnIntel()
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText("[ResourceMergedSkeletonDataRW]\ntype = RWBuffer\nformat = R32G32B32A32_FLOAT\n[ResourceOther]\ntype = RWBuffer");
        Assert.True(facts.MergedSkeletonRwBuffer);
        Assert.Empty(EndfieldModCompatibility.Evaluate(facts, Loader(intel: false)));
        EndfieldIssue issue = Assert.Single(EndfieldModCompatibility.Evaluate(facts, Loader(intel: true)));
        Assert.True(issue.IsNote);
        Assert.False(EndfieldModCompatibility.ParseText("[ResourceOther]\ntype = RWBuffer").MergedSkeletonRwBuffer);
    }

    [Theory]
    [InlineData(1.48, "1.4.8")]
    [InlineData(1.5, "1.5")]
    [InlineData(2, "2")]
    [InlineData(1.451, "1.451")]
    public void EfmiVersionsAreShownAsReleaseNumbers(double value, string expected) =>
        Assert.Equal(expected, EndfieldModCompatibility.FormatEfmiVersion((decimal)value));

    [Fact]
    public void ReadModSkipsDisabledFilesAndMergesTheRest()
    {
        string mod = Path.Combine(_root, "Library", "Character", "Skin");
        Directory.CreateDirectory(Path.Combine(mod, "parts"));
        Directory.CreateDirectory(Path.Combine(mod, "DISABLED_old"));
        File.WriteAllText(Path.Combine(mod, "main.ini"), "$\\EFMIv1\\required_version = 1.45\nrun = CommandList\\EFMIv1\\RegisterMod");
        File.WriteAllText(Path.Combine(mod, "parts", "extra.ini"), "$\\EFMIv1\\required_version = 1.49");
        File.WriteAllText(Path.Combine(mod, "DISABLED_backup.ini"), "$\\EFMIv1\\required_version = 9.99");
        File.WriteAllText(Path.Combine(mod, "DISABLED_old", "a.ini"), "[TextureOverrideX]\nmatch_first_index = 0");

        EndfieldModReport report = EndfieldModCompatibility.Check(mod, "Character", Loader(efmi: 1.48m));

        Assert.Equal(2, report.Facts.IniFiles);
        Assert.Equal(1.49m, report.Facts.RequiredEfmiVersion);
        Assert.Equal(0, report.Facts.LegacySections);
        Assert.Equal("Skin", report.ModName);
        Assert.Equal(EndfieldModStatus.Problem, report.Status);
    }

    [Fact]
    public void ModWithoutIniOrEfmiInterfaceIsUnrecognized()
    {
        string empty = Path.Combine(_root, "Empty");
        Directory.CreateDirectory(empty);
        Assert.Equal(EndfieldModStatus.Unrecognized, EndfieldModCompatibility.Check(empty, "C", Loader()).Status);

        string plain = Path.Combine(_root, "Plain");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "mod.ini"), "[TextureOverrideX]\nhash = 1\nmatch_index_count = 3");
        Assert.Equal(EndfieldModStatus.Unrecognized, EndfieldModCompatibility.Check(plain, "C", Loader()).Status);
    }

    // Seen in real merged-skeleton Mods: they use EFMI pools and resources but never name a required version.
    [Theory]
    [InlineData("[ResourceMergedSkeleton]\npool_size = $count * $\\EFMIv1\\cfg_spatial_instance_load_ratio")]
    [InlineData("[CommandListDraw]\nrun = CommandList\\EFMI\\Component_DrawInstances")]
    public void EfmiInterfaceWithoutRequiredVersionIsStillAnEfmiMod(string text)
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText(text);
        Assert.True(facts.UsesEfmi);
        Assert.Null(facts.RequiredEfmiVersion);
        var report = new EndfieldModReport("p", "M", "C", facts, EndfieldModCompatibility.Evaluate(facts, Loader()));
        Assert.Equal(EndfieldModStatus.NoIssues, report.Status);
    }

    [Fact]
    public void RabbitFxItselfIsNotUnrecognized()
    {
        EndfieldModFacts facts = EndfieldModCompatibility.ParseText("namespace = RabbitFX\n; RabbitFX Version 4.6\n[ResourceDiffuse]");
        var report = new EndfieldModReport("p", "RabbitFX", "", facts, EndfieldModCompatibility.Evaluate(facts, Loader()));
        Assert.Equal(EndfieldModStatus.NoIssues, report.Status);
    }

    [Fact]
    public void ReadLoaderFindsEfmiVersionAndRabbitFx()
    {
        string efmi = Path.Combine(_root, "XXMI Launcher", "EFMI");
        string mods = Path.Combine(efmi, "Mods");
        Directory.CreateDirectory(Path.Combine(efmi, "Core", "EFMI"));
        File.WriteAllText(Path.Combine(efmi, "Core", "EFMI", "main.ini"), "[Constants]\nglobal $version = 1.48\nglobal $required_version = 0\n");
        Directory.CreateDirectory(Path.Combine(mods, "DISABLED RabbitFX"));
        File.WriteAllText(Path.Combine(mods, "DISABLED RabbitFX", "RabbitFX.ini"), "namespace = RabbitFX\n; RabbitFX Version 1.0");

        EndfieldLoaderState withoutRabbit = EndfieldModCompatibility.ReadLoader(mods, hasIntelGpu: true);
        Assert.Equal(1.48m, withoutRabbit.EfmiVersion);
        Assert.Equal(efmi, withoutRabbit.EfmiRoot);
        Assert.Null(withoutRabbit.XxmiDllVersion);
        Assert.False(withoutRabbit.RabbitFxLoaded);
        Assert.True(withoutRabbit.HasIntelGpu);

        Directory.CreateDirectory(Path.Combine(mods, "RabbitFX -ENDMI-"));
        File.WriteAllText(Path.Combine(mods, "RabbitFX -ENDMI-", "RabbitFX.ini"),
            "namespace = RabbitFX\r\n; RabbitFX -Arknights Endfield- Version 4.6 Experimental 4\r\n[Constants]\r\n");
        EndfieldLoaderState withRabbit = EndfieldModCompatibility.ReadLoader(mods + Path.DirectorySeparatorChar, hasIntelGpu: false);
        Assert.True(withRabbit.RabbitFxLoaded);
        Assert.Equal("4.6 Experimental 4", withRabbit.RabbitFxVersion);
    }

    [Fact]
    public void MissingLoaderFolderIsUnknown()
    {
        EndfieldLoaderState state = EndfieldModCompatibility.ReadLoader(Path.Combine(_root, "nowhere"), hasIntelGpu: false);
        Assert.Null(state.EfmiVersion);
        Assert.Null(state.RabbitFxLoaded);
        Assert.Null(state.EfmiRoot);
    }

    [Fact]
    public void OrderPutsProblemsFirst()
    {
        EndfieldModFacts registered = EndfieldModFacts.Empty with { IniFiles = 1, UsesEfmi = true };
        var clean = new EndfieldModReport("a", "A", "X", registered, []);
        var problem = new EndfieldModReport("b", "B", "Y", registered, [new EndfieldIssue(EndfieldIssueKind.MissingRabbitFx, "")]);
        var note = new EndfieldModReport("c", "C", "Z", registered, [new EndfieldIssue(EndfieldIssueKind.IntelMergedSkeleton, "")]);
        var unknown = new EndfieldModReport("d", "D", "W", EndfieldModFacts.Empty, []);
        Assert.Equal(["B", "C", "D", "A"], EndfieldModCompatibility.Order([clean, unknown, note, problem]).Select(report => report.ModName));
    }
}
