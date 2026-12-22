using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests;

public sealed class OverlayFavoritesTests
{
    [Fact]
    public void AFavouriteBelongsToItsRepository_SoTheSameNameElsewhereIsNotStarred()
    {
        IReadOnlyList<OverlayFavorite> favorites = OverlayFavorites.Toggle([], "first", @"Kay\Coat");
        Assert.True(OverlayFavorites.Contains(favorites, "first", "Kay/Coat"));
        Assert.False(OverlayFavorites.Contains(favorites, "second", @"Kay\Coat"));
        favorites = OverlayFavorites.Toggle(favorites, "second", @"Kay\Coat");
        favorites = OverlayFavorites.Toggle(favorites, "first", @"kay\coat");
        Assert.Equal([new OverlayFavorite("second", @"Kay\Coat")], favorites);
        Assert.Empty(OverlayFavorites.Of(favorites, null));
    }

    [Fact]
    public void MissingFavouritesAreListedUntilRemoved_AndOtherRepositoriesKeepTheirs()
    {
        IReadOnlyList<OverlayFavorite> favorites =
            [new("first", @"Kay\Coat"), new("first", @"Kay\Gone"), new("second", @"Kay\Gone")];
        Assert.Equal([@"Kay\Gone"], OverlayFavorites.Missing(favorites, "first", [@"Kay\Coat", @"Kay\Other"]));
        favorites = OverlayFavorites.Remove(favorites, "first", @"Kay\Gone");
        Assert.Empty(OverlayFavorites.Missing(favorites, "first", [@"Kay\Coat"]));
        Assert.Equal([@"Kay\Gone"], OverlayFavorites.Of(favorites, "second"));
    }

    [Fact]
    public void FavouritesComeFirst_EachPartInItsOwnOrder()
    {
        string[] mods = [@"Kay\A", @"Kay\B", @"Kay\C", @"Kay\D"];
        Assert.Equal([@"Kay\B", @"Kay\D", @"Kay\A", @"Kay\C"], OverlayFavorites.FavoritesFirst(mods, mod => mod, [@"Kay\D", @"kay/b"]));
        Assert.Equal(mods, OverlayFavorites.FavoritesFirst(mods, mod => mod, []));
    }
}
