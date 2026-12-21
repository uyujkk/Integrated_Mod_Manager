using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

public sealed class CombinationPresetPreviewTests
{
    private static readonly string[] Repository = [@"Aino\Summer", @"Aino\Winter", @"Bram\Coat"];

    private static bool Exists(string mod) => Repository.Contains(mod, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Compare_ExactlyTheEnabledModsWithoutValuesIsCurrent()
    {
        CombinationPresetPreview preview = CombinationPresetPreview.Compare([@"Aino\Summer", "Bram/Coat"], 0, Exists, [@"bram\coat", @"Aino\Summer"]);
        Assert.Equal(CombinationMatch.Current, preview.Match);
        Assert.Equal(2, preview.ModCount);
        Assert.Empty(preview.ToEnable);
        Assert.Empty(preview.ToDisable);
    }

    [Fact]
    public void Compare_ValuesThatCannotBeCheckedAreNeverMarkedCurrent()
        => Assert.Equal(CombinationMatch.ModsMatchValuesUnchecked,
            CombinationPresetPreview.Compare([@"Aino\Summer"], 3, Exists, [@"Aino\Summer"]).Match);

    [Fact]
    public void Compare_ListsWhatApplyingWouldEnableAndDisable()
    {
        CombinationPresetPreview preview = CombinationPresetPreview.Compare([@"Aino\Winter", @"Bram\Coat"], 0, Exists, [@"Aino\Summer", @"Bram\Coat"]);
        Assert.Equal(CombinationMatch.Different, preview.Match);
        Assert.Equal([@"Aino\Winter"], preview.ToEnable);
        Assert.Equal([@"Aino\Summer"], preview.ToDisable);
    }

    [Fact]
    public void Compare_AMissingModIsShownAndKeepsThePresetFromBeingCurrent()
    {
        CombinationPresetPreview preview = CombinationPresetPreview.Compare([@"Aino\Summer", @"Cleo\Gone"], 0, Exists, [@"Aino\Summer"]);
        Assert.Equal([@"Cleo\Gone"], preview.Missing);
        Assert.Empty(preview.ToEnable);
        Assert.Equal(CombinationMatch.Different, preview.Match);
    }

    [Fact]
    public void Compare_WithoutKnowingTheEnabledModsSaysSo()
    {
        CombinationPresetPreview preview = CombinationPresetPreview.Compare([@"Aino\Summer", @"Cleo\Gone"], 1, Exists, null);
        Assert.Equal(CombinationMatch.Unknown, preview.Match);
        Assert.Equal([@"Cleo\Gone"], preview.Missing);
        Assert.Empty(preview.ToDisable);
    }
}
