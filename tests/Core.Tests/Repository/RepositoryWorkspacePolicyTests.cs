using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Tests;

public sealed class RepositoryWorkspacePolicyTests
{
    [Theory]
    [InlineData(773, 290, true)]
    [InlineData(773, 1000, false)]
    [InlineData(719, 290, false)]
    [InlineData(780, 1000, true)]
    [InlineData(double.NaN, 290, false)]
    public void ShortViewportsKeepRecoveryBesideThePresetBrowser(double width, double height, bool expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.InlineCombinationRecovery(width, height));

    // The lists of a small window's presets were a few pixels high; the page scrolls instead.
    [Theory]
    [InlineData(290, true, 360)]
    [InlineData(290, false, 590)]
    [InlineData(800, false, 800)]
    [InlineData(800, true, 800)]
    [InlineData(double.NaN, true, 360)]
    public void PresetsKeepRoomForTheirLists(double height, bool inlineRecovery, double expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.PresetsHeight(height, inlineRecovery));

    [Theory]
    [InlineData(314, 120)]
    [InlineData(400, 140)]
    [InlineData(580, 203)]
    [InlineData(1000, 220)]
    [InlineData(double.NaN, 120)]
    [InlineData(double.PositiveInfinity, 120)]
    [InlineData(-1, 120)]
    public void StackedRecoveryReservesRoomForCommandsAndBrowsing(double height, double expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.StackedRecoveryHeight(height), 4);

    [Theory]
    [InlineData(320, false)]
    [InlineData(760, false)]
    [InlineData(979, false)]
    [InlineData(980, true)]
    [InlineData(1440, true)]
    [InlineData(3440, true)]
    public void DetailsFitWithoutShrinkingTheCategoryColumn(double width, bool inline)
    {
        var layout = RepositoryWorkspacePolicy.Layout(width);
        Assert.Equal(inline, layout.InlineDetails);
        Assert.InRange(layout.CategoryWidth, 176, 220);
        Assert.InRange(layout.CoverColumns, 1, 8);
        Assert.True(layout.CoverWidth >= 140);
        if (inline) Assert.True(width - layout.CategoryWidth - layout.DetailWidth - 24 >= 240);
        else Assert.Equal(0, layout.DetailWidth);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-1)]
    public void InvalidMeasurementsUseSafeSmallWindowLayout(double width)
    {
        var layout = RepositoryWorkspacePolicy.Layout(width);
        Assert.False(layout.InlineDetails);
        Assert.Equal(1, layout.CoverColumns);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("  ", true)]
    [InlineData("CYBER", true)]
    [InlineData("提弗 Cyber", true)]
    [InlineData("cyber missing", false)]
    public void SearchMatchesAllTermsAcrossNameAndCategory(string? query, bool matches)
        => Assert.Equal(matches, RepositoryWorkspacePolicy.MatchesQuery("Typhoeus Cyber Sarkaz", "提弗洛斯", query));

    [Fact]
    public void PresentationChangesPreserveSelectionByPathRatherThanIndex()
    {
        string[] paths = [@"G:\Mods\A", @"G:\Mods\B"];
        Assert.Equal(paths[1], RepositoryWorkspacePolicy.PreserveSelection(paths.AsEnumerable().Reverse(), @"g:\mods\b"));
        Assert.Equal(paths[0], RepositoryWorkspacePolicy.PreserveSelection(paths, @"G:\Mods\missing"));
        Assert.Null(RepositoryWorkspacePolicy.PreserveSelection([], @"G:\Mods\B"));
    }

    [Theory]
    [InlineData(500, 600, RepositoryCoverSize.Medium, 476, 1, 280, 332, 260, 476)]
    [InlineData(800, 600, RepositoryCoverSize.Small, 776, 3, 200, 206, 134, 253)]
    [InlineData(800, 600, RepositoryCoverSize.Medium, 776, 2, 280, 280, 208, 384)]
    [InlineData(800, 600, RepositoryCoverSize.Large, 776, 1, 440, 501, 429, 776)]
    [InlineData(3000, 600, RepositoryCoverSize.Small, 2976, 8, 200, 269, 197, 365)]
    [InlineData(200, 120, RepositoryCoverSize.Medium, 176, 1, 176, 140, 68, 176)]
    // A low view holds two in a row rather than one with empty sides.
    [InlineData(800, 300, RepositoryCoverSize.Large, 776, 2, 376, 280, 208, 384)]
    public void CoverGrid_FillsRowsAndNeverOutgrowsTheView(double width, double height, RepositoryCoverSize size,
        double gallery, int columns, double minWidth, double itemHeight, double preview, double card)
        => Assert.Equal(new RepositoryCoverGrid(gallery, columns, minWidth, itemHeight, preview, card),
            RepositoryWorkspacePolicy.CoverGrid(width, height, size));

    [Fact]
    public void CoverGrid_ToleratesAnUnmeasuredViewer()
        => Assert.Equal(new RepositoryCoverGrid(140, 1, 140, 140, 68, 140), RepositoryWorkspacePolicy.CoverGrid(double.NaN, double.NaN));

    [Theory]
    [InlineData(5, 2, true, ModListEmptyKind.None)]
    [InlineData(5, 0, true, ModListEmptyKind.NoMatches)]
    [InlineData(5, 0, false, ModListEmptyKind.NoMatches)]
    [InlineData(0, 0, true, ModListEmptyKind.NoMods)]
    [InlineData(0, 0, false, ModListEmptyKind.NoCharacter)]
    public void EmptyKind_SaysWhyTheListIsEmpty(int total, int visible, bool hasCharacter, ModListEmptyKind expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.EmptyKind(total, visible, hasCharacter));

    [Theory]
    [InlineData(null, "Ann|bob|Carol")]
    [InlineData("  ", "Ann|bob|Carol")]
    [InlineData("o", "bob|Carol")]
    [InlineData(" B ", "bob")]
    [InlineData("zz", "")]
    public void FilterByName_KeepsOrderAndIgnoresCaseAndSpaces(string? keyword, string expected)
        => Assert.Equal(expected, string.Join('|', RepositoryWorkspacePolicy.FilterByName(new[] { "Ann", "bob", "Carol" }, name => name, keyword)));

    [Theory]
    [InlineData("已复制", ModStateTone.Deployed)]
    [InlineData("已链接", ModStateTone.Deployed)]
    [InlineData("未部署", ModStateTone.NotDeployed)]
    [InlineData("未选择", ModStateTone.Neutral)]
    [InlineData("", ModStateTone.Neutral)]
    [InlineData(null, ModStateTone.Neutral)]
    public void StateTone_ReadsTheCurrentLanguagesLabels(string? state, ModStateTone expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.StateTone(state, "未部署", "已复制", "已链接"));

    [Fact]
    public void StateTone_IgnoresCase()
        => Assert.Equal(ModStateTone.Deployed, RepositoryWorkspacePolicy.StateTone("LINKED", "Not deployed", "Copied", "Linked"));

    [Theory]
    [InlineData(@"C:\Repo", @"C:\Repo\Ann\Outfit", @"…\Ann\Outfit")]
    [InlineData(@"C:\Repo\", @"C:\Repo\Ann\Outfit", @"…\Ann\Outfit")]
    [InlineData(@"C:\Repo", @"D:\Other\Outfit", @"D:\Other\Outfit")]
    [InlineData(@"C:\Repo", @"C:\Elsewhere\Outfit", @"C:\Elsewhere\Outfit")]
    [InlineData("  ", @"C:\Repo\Ann\Outfit", @"C:\Repo\Ann\Outfit")]
    [InlineData(null, @"C:\Repo\Ann\Outfit", @"C:\Repo\Ann\Outfit")]
    public void DisplayPath_ShortensOnlyPathsInsideTheRepository(string? root, string path, string expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.DisplayPath(root, path));

    [Theory]
    [InlineData(ModStateTone.Deployed, ModStateFilter.All, true)]
    [InlineData(ModStateTone.NotDeployed, ModStateFilter.All, true)]
    [InlineData(ModStateTone.Deployed, ModStateFilter.Deployed, true)]
    [InlineData(ModStateTone.NotDeployed, ModStateFilter.Deployed, false)]
    [InlineData(ModStateTone.Neutral, ModStateFilter.Deployed, false)]
    [InlineData(ModStateTone.Deployed, ModStateFilter.NotDeployed, false)]
    [InlineData(ModStateTone.NotDeployed, ModStateFilter.NotDeployed, true)]
    [InlineData(ModStateTone.Neutral, ModStateFilter.NotDeployed, true)]
    public void MatchesStateFilter_SplitsDeployedFromTheRest(ModStateTone tone, ModStateFilter filter, bool expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.MatchesStateFilter(tone, filter));

    [Fact]
    public void ReplacedByDeploy_NamesTheOtherDeployedMod()
        => Assert.Equal("Outfit-Casual", RepositoryWorkspacePolicy.ReplacedByDeploy(
            [("Outfit-Casual", ModStateTone.Deployed), ("Weapon-Glow", ModStateTone.NotDeployed)], "Weapon-Glow"));

    [Fact]
    public void ReplacedByDeploy_IgnoresTheModItself()
        => Assert.Null(RepositoryWorkspacePolicy.ReplacedByDeploy(
            [("Outfit-Casual", ModStateTone.Deployed), ("Weapon-Glow", ModStateTone.NotDeployed)], "outfit-casual"));

    [Fact]
    public void ReplacedByDeploy_IsNullWhenNothingIsDeployed()
        => Assert.Null(RepositoryWorkspacePolicy.ReplacedByDeploy([("Hair-Pack", ModStateTone.NotDeployed)], "Other"));

    [Theory]
    [InlineData(false, false, false, 0, false)]
    [InlineData(true, true, false, 2, false)]
    [InlineData(true, true, true, 3, true)]
    public void RepositorySetup_CountsTheDoneSteps(bool game, bool folder, bool target, int done, bool complete)
    {
        var setup = new RepositorySetup(game, folder, target);
        Assert.Equal(done, setup.Done);
        Assert.Equal(complete, setup.IsComplete);
    }

    [Fact]
    public void DraggedWidthsAreKeptWithinTheirBounds()
    {
        RepositoryWorkspaceLayout layout = RepositoryWorkspacePolicy.Layout(1600, 260, 420);
        Assert.Equal(260, layout.CategoryWidth);
        Assert.Equal(420, layout.DetailWidth);

        layout = RepositoryWorkspacePolicy.Layout(1600, 90, 900);
        Assert.Equal(RepositoryWorkspacePolicy.MinCharacterWidth, layout.CategoryWidth);
        Assert.Equal(RepositoryWorkspacePolicy.MaxDetailWidth, layout.DetailWidth);
    }

    [Fact]
    public void DraggedWidthsLeaveTheModListItsMinimum()
    {
        RepositoryWorkspaceLayout layout = RepositoryWorkspacePolicy.Layout(1000, 360, 560);
        double list = 1000 - layout.CategoryWidth - layout.DetailWidth - 2 * RepositoryWorkspacePolicy.SplitterWidth;
        Assert.True(list >= RepositoryWorkspacePolicy.MinModListWidth, $"Mod list {list}");
        Assert.True(layout.DetailWidth >= RepositoryWorkspacePolicy.MinDetailWidth);
    }

    [Fact]
    public void WithoutDraggedWidthsTheLayoutIsTheDefault()
        => Assert.Equal(RepositoryWorkspacePolicy.Layout(1400), RepositoryWorkspacePolicy.Layout(1400, null, null));

    [Fact]
    public void ANarrowWorkspaceIgnoresTheDetailWidth()
    {
        RepositoryWorkspaceLayout layout = RepositoryWorkspacePolicy.Layout(800, 240, 500);
        Assert.False(layout.InlineDetails);
        Assert.Equal(0, layout.DetailWidth);
        Assert.Equal(240, layout.CategoryWidth);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void ShouldSelectDownloadedMod_DoesNotInterruptActiveRepositoryBrowsing(
        bool repositoryPageShown, bool hasSelectedCharacter, bool expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.ShouldSelectDownloadedMod(repositoryPageShown, hasSelectedCharacter));

    [Theory]
    [InlineData(@"D:\Mods", @"D:\Mods", "", "", 320, true)]
    [InlineData(@"D:\Mods ", @" d:\mods", " Amber ", "amber", 12.5, true)]
    [InlineData(@"D:\Mods", @"D:\Mods", "", "amber", 320, false)]
    [InlineData(@"D:\Mods", @"D:\Mods", "amber", "", 320, false)]
    [InlineData(@"D:\Mods", @"D:\Mods", "", "", 0, false)]
    [InlineData(@"D:\Mods", @"D:\Mods", "", "", -10, false)]
    [InlineData(@"D:\Mods", @"D:\Mods", "", "", double.NaN, false)]
    [InlineData(@"D:\Mods", @"D:\Other", "", "", 320, false)]
    [InlineData("", @"D:\Mods", "", "", 320, false)]
    [InlineData(@"D:\Mods", null, "", "", 320, false)]
    public void ShouldRestoreCharacterScrollOffset_OnlyForPositiveOffsetInTheSameRepositoryAndSearch(
        string? previousSourcePath, string? currentSourcePath, string? previousSearch, string? currentSearch, double savedOffset, bool expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.ShouldRestoreCharacterScrollOffset(
            previousSourcePath, currentSourcePath, previousSearch, currentSearch, savedOffset));

    [Theory]
    [InlineData(0, true, 1)]
    [InlineData(1, true, 2)]
    [InlineData(2, false, 1)]
    [InlineData(1, false, 0)]
    [InlineData(0, false, 0)]
    public void NextBusyDepth_ReferenceCountsAndClampsAtZero(int currentDepth, bool busy, int expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.NextBusyDepth(currentDepth, busy));

    // A folder that an unfinished download installs into or extracts to, or one that holds it, cannot be renamed, deleted
    // or deployed; a sibling, a neighbour or a folder whose name only starts the same way can.
    [Theory]
    [InlineData(@"D:\Mods\Amber", true)]
    [InlineData(@"d:\mods\amber\", true)]
    [InlineData(@"D:\Mods\Amber\New Mod", true)]
    [InlineData(@"D:\Mods", true)]
    [InlineData(@"D:\Mods\Amber\Other Mod", false)]
    [InlineData(@"D:\Mods\Amberlyn", false)]
    [InlineData(@"D:\Mods\Lisa", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TouchesActiveDownload_IsTheDownloadFolderOrHoldsIt(string? folder, bool expected)
        => Assert.Equal(expected, RepositoryWorkspacePolicy.TouchesActiveDownload(folder, [@"D:\Mods\Amber\New Mod", "  "]));

    [Fact]
    public void TouchesActiveDownload_IsFalseWithoutAnyDownload()
        => Assert.False(RepositoryWorkspacePolicy.TouchesActiveDownload(@"D:\Mods\Amber", []));
}
