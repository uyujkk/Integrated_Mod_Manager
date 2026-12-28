using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests.Eff;

/// <summary>What the overlay has to know of EFF's own panel and its small performance window.</summary>
public sealed class EffOverlayTests
{
    [Theory]
    [InlineData("[Hotkeys]\ngui=F8\n", "F8")]
    [InlineData("[Hotkeys]\nreload=F10\n", "INSERT")]
    [InlineData(null, "INSERT")]
    public void ThePanelsKeyIsReadOrEffsOwn(string? ini, string key)
    {
        LoaderReloadKeySetting setting = LoaderReloadKeySetting.ParseEffPanel(ini);
        Assert.Equal(key, setting.Expression);
        Assert.NotNull(setting.Plan);
    }

    [Fact]
    public void ThePanelMovesOffTheMonitorByTheShortestWayThatFits()
    {
        var screen = new WindowRect(0, 0, 1920, 1080);
        var monitor = new WindowRect(1586, 14, 320, 88);
        Assert.Null(OverlayLayoutPolicy.StayClear(new(100, 100, 400, 600), monitor, screen, 8));
        Assert.Equal(new WindowRect(1500, 110, 400, 600), OverlayLayoutPolicy.StayClear(new(1500, 20, 400, 600), monitor, screen, 8));
        // Too tall to go below it: to its side.
        Assert.Equal(new WindowRect(1178, 20, 400, 1040), OverlayLayoutPolicy.StayClear(new(1500, 20, 400, 1040), monitor, screen, 8));
        // Nowhere beside it: it stays.
        Assert.Null(OverlayLayoutPolicy.StayClear(new(0, 0, 1920, 1080), monitor, screen, 8));
    }
}
