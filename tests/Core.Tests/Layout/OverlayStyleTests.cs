using IntegratedModManager.Core.Layout;

namespace IntegratedModManager.Core.Tests;

// OV-38: the overlay's style as it is saved.
public sealed class OverlayStyleTests
{
    [Fact]
    public void EveryStyle_IsReadBackFromItsName()
    {
        OverlayStyle[] all = Enum.GetValues<OverlayStyle>();
        Assert.All(all, style => Assert.Equal(style, OverlayStyles.Parse(OverlayStyles.Name(style))));
        Assert.Equal(all.Length, all.Select(OverlayStyles.Name).Distinct().Count());
    }

    [Theory]
    [InlineData(null, OverlayStyle.Industrial)]
    [InlineData("", OverlayStyle.Industrial)]
    [InlineData("a later version's", OverlayStyle.Industrial)]
    [InlineData(" Glass ", OverlayStyle.Glass)]
    public void Parse_FallsBackToTheDefault(string? saved, OverlayStyle style) => Assert.Equal(style, OverlayStyles.Parse(saved));
}
