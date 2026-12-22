using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class CharacterFollowViewTests
{
    // The page as it uses the view: what is recognised is confirmed first, and the shown character moves only when told.
    private sealed class Page
    {
        private readonly CharacterConfirmation _confirmation = new();
        public CharacterFollowView View { get; } = new();
        public string? Shown { get; set; }
        public int Moves { get; private set; }

        public void See(params string?[] looks)
        {
            foreach (string? look in looks) Go(View.Observe(_confirmation.Observe(look), Shown));
        }

        public void Choose(string role) { Shown = role; View.Choose(role); }
        public void Lock(bool locked) => Go(View.SetLocked(locked, Shown));
        private void Go(string? role) { if (role is null) return; Shown = role; Moves++; }
    }

    [Fact]
    public void JitterAndUnknownFrames_NeverMoveTheView()
    {
        var page = new Page { Shown = "A" };
        page.See("A", "A", "A", "B", "A", "B", "B", "A", null, "B", "B", null, "B");
        Assert.Equal("A", page.Shown);
        Assert.Equal(0, page.Moves);
        page.See("B", "B", "B", "B");
        Assert.Equal("B", page.Shown);
        Assert.Equal(1, page.Moves);
        page.See(null, null, null, null);
        Assert.Equal("B", page.Shown);
    }

    [Fact]
    public void Locked_TheViewStays_AndUnlockingGoesToTheCharacterInTheField()
    {
        var page = new Page { Shown = "A" };
        page.Lock(true);
        page.See("B", "B", "B", null);
        Assert.Equal("A", page.Shown);
        Assert.Equal("B", page.View.Recognized);
        page.Lock(false);
        Assert.Equal("B", page.Shown);
        page.See("C", "C", "C");
        Assert.Equal("C", page.Shown);
    }

    [Fact]
    public void ChoosingAMod_LocksOnlyForAnotherCharacter()
    {
        var page = new Page();
        page.See("A", "A", "A");
        page.Choose("a");
        Assert.False(page.View.Locked);
        page.See("B", "B", "B");
        Assert.Equal("B", page.Shown);
        page.Choose("C");
        Assert.True(page.View.Locked);
        page.See("B", "B", "B");
        Assert.Equal("C", page.Shown);
        page.View.Reset();
        Assert.False(page.View.Locked);
        // Nothing recognised yet: what the user chose stays until it is unlocked.
        page.Choose("C");
        page.See("A", "A", "A");
        Assert.Equal("C", page.Shown);
    }

    [Theory]
    [InlineData("A,B,C", "B,C", "C", "B", 2, false)]     // the one chosen for the character before
    [InlineData("A,B,C", "B,C", "A", "B", 1, false)]     // chosen before but disabled now: the one used last
    [InlineData("A,B,C", "", "", "c,B", 2, false)]       // none enabled: every Mod counts
    [InlineData("A,B,C", "B,C", "", "A", 1, true)]       // nothing tells which: the first, said so
    [InlineData("A,B,C", "C", "", "", 2, false)]         // the only enabled one
    [InlineData("", "", "A", "A", -1, false)]
    public void ModFor_PrefersTheUsersChoiceThenTheLastUse(string mods, string enabled, string preferred, string recent, int index, bool guessed)
    {
        static string[] List(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal((index, guessed), CharacterFollowView.ModFor(List(mods), List(enabled).Contains, preferred.Length == 0 ? null : preferred, List(recent)));
    }
}
