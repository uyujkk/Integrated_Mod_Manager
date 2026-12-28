using IntegratedModManager.Core.Shortcuts;

namespace IntegratedModManager.Core.Tests.Shortcuts;

public sealed class PointerKeeperTests
{
    private static readonly (int, int) Middle = (1920, 1080);

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1921, 1079)]
    [InlineData(1950, 1100)] // The mouse moved a little since.
    public void APullToTheMiddleIsUndone_AsOftenAsItComes(int x, int y)
    {
        var keeper = new PointerKeeper(3200, 700);
        for (int pull = 0; pull < 3; pull++)
        {
            Assert.Equal((3200, 700), keeper.Look((x, y), Middle));
            Assert.Null(keeper.Look((3200, 700), Middle));
        }
    }

    [Fact]
    public void AfterTheUserMovesItGoesBackToTheNewPlace()
    {
        var keeper = new PointerKeeper(3200, 700);
        Assert.Null(keeper.Look((3260, 760), Middle));
        Assert.Null(keeper.Look((2700, 900), Middle));
        Assert.Equal((2700, 900), keeper.Look((1920, 1080), Middle));
    }

    [Fact]
    public void TheUserMayMoveThroughTheMiddle()
    {
        var keeper = new PointerKeeper(2300, 1090);
        for (int x = 2300; x > 1500; x -= 37) Assert.Null(keeper.Look((x, 1090), Middle));
        Assert.Equal(1523, keeper.Home.X);
    }

    [Fact]
    public void APlaceNearTheMiddleIsKeptToo()
        => Assert.Equal((1960, 1080), new PointerKeeper(1960, 1080).Look((1920, 1080), Middle));
}
