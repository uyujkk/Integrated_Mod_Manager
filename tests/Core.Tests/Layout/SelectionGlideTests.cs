using IntegratedModManager.Core.Layout;

namespace IntegratedModManager.Core.Tests;

public sealed class SelectionGlideTests
{
    private static readonly double[] Times = [.. Enumerable.Range(0, 101).Select(step => step / 100.0)];

    [Fact]
    public void Progress_GoesFromStartToEndWithoutTurningBackOrJumping()
    {
        double[] progress = [.. Times.Select(SelectionGlide.ProgressAt)];
        Assert.Equal((0, 1), (progress[0], progress[^1]));
        for (int step = 1; step < progress.Length; step++) Assert.InRange(progress[step] - progress[step - 1], 0, 0.05);
        Assert.True(progress[3] < 0.05, "a gentle start");
    }

    [Theory]
    [InlineData(-40)]
    [InlineData(40)]
    [InlineData(-200)]
    public void Bar_StartsAtTheOldPlaceEndsAtRestAndStaysShort(double from)
    {
        var glide = new SelectionGlide(from, 16, 16);
        Assert.Equal((from, 16), (glide.PositionAt(0), glide.LengthAt(0)));
        Assert.Equal((0, 16), (Math.Abs(glide.PositionAt(1)), glide.LengthAt(1)));
        Assert.All(Times, progress => Assert.InRange(glide.LengthAt(progress), 16, 34));
    }

    // Neither end of the bar goes the wrong way, which would look like a twitch at the start.
    [Theory]
    [InlineData(-40)]
    [InlineData(-200)]
    public void Bar_BothEndsOnlyMoveTowardsTheNewPlace(double from)
    {
        var glide = new SelectionGlide(from, 16, 16);
        double[] upper = [.. Times.Select(progress => glide.PositionAt(progress) - glide.LengthAt(progress) / 2)], lower = [.. Times.Select(progress => glide.PositionAt(progress) + glide.LengthAt(progress) / 2)];
        for (int step = 1; step < Times.Length; step++)
        {
            Assert.True(upper[step] >= upper[step - 1] - 1e-9, $"the upper end at {Times[step]}");
            Assert.True(lower[step] >= lower[step - 1] - 1e-9, $"the lower end at {Times[step]}");
        }
    }
}
