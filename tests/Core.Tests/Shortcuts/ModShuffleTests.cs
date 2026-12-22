using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class ModShuffleTests
{
    private static readonly string[] Three = [@"Kay\A", @"Kay\B", @"Kay\C"];

    // Whatever the random numbers are: in a round each of the three comes once, and never the one in use twice running.
    [Fact]
    public void ARoundRepeatsNothing_ForAnySeed()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var shuffle = new ModShuffle();
            string[] current = [];
            var picks = new List<string>();
            for (int turn = 0; turn < 9; turn++)
            {
                string mod = shuffle.Pick("r", Three, null, [], current, random.Next).Mod!;
                Assert.DoesNotContain(mod, current);
                shuffle.Count("r", mod, current);
                picks.Add(mod);
                current = [mod];
            }
            // Three to begin with; then two at a time, with the one in use before them.
            Assert.Equal(3, picks.Take(3).Distinct().Count());
            for (int start = 2; start + 2 < picks.Count; start += 2) Assert.Equal(3, picks.Skip(start).Take(3).Distinct().Count());
        }
    }

    // The Mod in use at the start comes back only after all the others.
    [Fact]
    public void TheModInUse_CountsAsHavingCome()
    {
        var shuffle = new ModShuffle();
        string[] current = [@"kay\a"];
        var picks = new List<string>();
        for (int turn = 0; turn < 3; turn++)
        {
            string mod = shuffle.Pick("r", Three, null, [], current, _ => 0).Mod!;
            shuffle.Count("r", mod, current);
            picks.Add(mod);
            current = [mod];
        }
        Assert.Equal([@"Kay\B", @"Kay\C", @"Kay\A"], picks);
    }

    [Fact]
    public void APickThatWasNotSwitchedTo_ComesAgain()
    {
        var shuffle = new ModShuffle();
        Assert.Equal(@"Kay\A", shuffle.Pick("r", Three, null, [], [], _ => 0).Mod);
        Assert.Equal(@"Kay\A", shuffle.Pick("r", Three, null, [], [], _ => 0).Mod);
        shuffle.Count("r", @"Kay\A", []);
        Assert.Equal(@"Kay\B", shuffle.Pick("r", Three, null, [], [], _ => 0).Mod);
        // Another character's round is its own.
        Assert.Equal(@"Kay\A", shuffle.Pick("other", Three, null, [], [], _ => 0).Mod);
    }

    [Fact]
    public void FavouritesAndExclusionsCountAtOnce_InTheMiddleOfARound()
    {
        var shuffle = new ModShuffle();
        shuffle.Count("r", @"Kay\A", []);
        Assert.Equal(@"Kay\C", shuffle.Pick("r", Three, null, [@"kay\b"], [@"Kay\A"], _ => 0).Mod);
        Assert.Equal(@"Kay\B", shuffle.Pick("r", Three, [@"Kay\B", @"Kay\Gone"], [], [@"Kay\A"], _ => 0).Mod);
        // All that is left came already: the next round, from what is left.
        shuffle.Count("r", @"Kay\B", [@"Kay\A"]);
        Assert.Equal(@"Kay\B", shuffle.Pick("r", Three, null, [@"Kay\C"], [@"Kay\A"], _ => 0).Mod);
    }

    [Fact]
    public void WithoutACandidate_ItSaysWhy()
    {
        var shuffle = new ModShuffle();
        (string?, ShuffleEmpty) Pick(string[] mods, string[]? starred, string[] excluded, string[] current) => shuffle.Pick("r", mods, starred, excluded, current, _ => 0);
        Assert.Equal((null, ShuffleEmpty.NoMods), Pick([], null, [], []));
        Assert.Equal((null, ShuffleEmpty.NoFavorites), Pick(Three, [@"Mia\A"], [], []));
        Assert.Equal((null, ShuffleEmpty.AllExcluded), Pick(Three, null, Three, []));
        Assert.Equal((null, ShuffleEmpty.AllExcluded), Pick(Three, [@"Kay\A"], [@"Kay\A"], []));
        Assert.Equal((null, ShuffleEmpty.OnlyCurrent), Pick(Three, null, [@"Kay\B", @"Kay\C"], [@"Kay\A"]));
    }
}
