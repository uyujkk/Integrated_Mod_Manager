using IntegratedModManager.Core.Configuration;

namespace IntegratedModManager.Core.Tests.Configuration;

public sealed class PageHintsTests
{
    [Fact]
    public void OnlyAFirstInstallGetsThem_EachOnce()
    {
        PageHints hints = PageHints.Load(firstInstall: true, saved: null);
        Assert.Equal(["repository", "online", "updates", "shortcuts"], hints.Pending);
        Assert.True(hints.Finish("online"));
        Assert.False(hints.Finish("online"));

        PageHints next = PageHints.Load(firstInstall: false, saved: [.. hints.Pending, "unknown"]);
        Assert.Equal(["repository", "updates", "shortcuts"], next.Pending);
        Assert.Empty(PageHints.Load(firstInstall: false, saved: null).Pending);
    }
}
