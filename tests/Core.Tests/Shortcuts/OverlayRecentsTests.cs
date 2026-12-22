using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class OverlayRecentsTests
{
    private static int _minute;

    private static RecentUse Mod(string repository, string path)
        => new(repository, RecentUseKind.Mod, path, string.Empty, path, new DateTimeOffset(2026, 12, 21, 10, _minute++ % 60, 0, TimeSpan.Zero));

    private static RecentUse Preset(string repository, RecentUseKind kind, string id)
        => new(repository, kind, kind == RecentUseKind.Slot ? @"Kay\Coat" : string.Empty, id, "Look " + id, DateTimeOffset.UnixEpoch);

    private static IReadOnlyList<RecentUse> Used(params RecentUse[] uses)
        => uses.Aggregate((IReadOnlyList<RecentUse>)[], OverlayRecents.Add);

    [Fact]
    public void UsedAgain_ComesFirst_AndIsListedOnce()
    {
        IReadOnlyList<RecentUse> recents = Used(Mod("first", @"Kay\A"), Mod("first", @"Kay\B"), Mod("first", "kay/a"));
        Assert.Equal([@"kay\a", @"Kay\B"], recents.Select(item => item.ModPath));
        Assert.True(recents[0].UsedAtUtc > recents[1].UsedAtUtc);
    }

    // A slot and a combination may share an id, and a slot is not its Mod.
    [Fact]
    public void ModsSlotsAndCombinationsAreSeparateEntries()
    {
        IReadOnlyList<RecentUse> recents = Used(Mod("first", @"Kay\Coat"), Preset("first", RecentUseKind.Slot, "1"),
            Preset("first", RecentUseKind.Combination, "1"), Preset("first", RecentUseKind.Slot, "1"));
        Assert.Equal([RecentUseKind.Slot, RecentUseKind.Combination, RecentUseKind.Mod], recents.Select(item => item.Kind));
    }

    [Fact]
    public void RepositoriesAreKeptApart_AlsoWhenClearedOrFull()
    {
        IReadOnlyList<RecentUse> recents = Used(Mod("second", @"Kay\A"), Mod("first", @"Kay\A"));
        Assert.Equal([@"Kay\A"], OverlayRecents.Of(recents, "second").Select(item => item.ModPath));
        Assert.Empty(OverlayRecents.Of(recents, null));
        for (int index = 0; index < OverlayRecents.Limit + 5; index++) recents = OverlayRecents.Add(recents, Mod("first", @"Kay\M" + index));
        Assert.Equal(OverlayRecents.Limit, OverlayRecents.Of(recents, "first").Count);
        Assert.Equal(@"Kay\M24", OverlayRecents.Of(recents, "first")[0].ModPath);
        Assert.Single(OverlayRecents.Of(recents, "second"));
        Assert.Equal(["second"], OverlayRecents.Clear(recents, "first").Select(item => item.RepositoryId));
    }

    [Fact]
    public void RenamedCharacter_MovesItsUsesInThatRepositoryOnly()
    {
        IReadOnlyList<RecentUse> recents = Used(Mod("second", @"Kay\A"), Mod("first", @"Kay\A"), Mod("first", @"Mia\A"));
        string? Map(string path) => path.StartsWith(@"Kay\", StringComparison.Ordinal) ? "Kira" + path[3..] : null;
        Assert.Equal([@"first:Mia\A", @"first:Kira\A", @"second:Kay\A"],
            OverlayRecents.Rename(recents, "first", Map).Select(item => item.RepositoryId + ":" + item.ModPath));

        IReadOnlyList<OverlayFavorite> favorites = [new("first", @"Kay\A"), new("second", @"Kay\A"), new("first", @"Mia\A")];
        Assert.Equal([new("first", @"Kira\A"), new("second", @"Kay\A"), new("first", @"Mia\A")], OverlayFavorites.Rename(favorites, "first", Map));
    }

    [Fact]
    public void DamagedEntriesOfASettingsFileAreLeftOut()
    {
        RecentUse good = Mod("first", @"Kay\A");
        Assert.Equal([good], OverlayRecents.Valid([null, good with { RepositoryId = null! }, good with { ModPath = string.Empty },
            good with { Kind = (RecentUseKind)9 }, good with { Name = null! }, Preset("first", RecentUseKind.Slot, string.Empty), good]));
        Assert.Empty(OverlayRecents.Valid(null));
    }
}
