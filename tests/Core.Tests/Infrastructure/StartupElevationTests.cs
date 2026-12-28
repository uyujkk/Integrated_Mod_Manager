using IntegratedModManager.Core.Infrastructure;

namespace IntegratedModManager.Core.Tests.Infrastructure;

public sealed class StartupElevationTests
{
    [Theory]
    [InlineData(true, false, false, false, true)]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, false, true, false)]
    public void ItAsksOnlyOnceAndOnlyWhenChosen(bool chosen, bool elevated, bool restarted, bool trial, bool expected)
        => Assert.Equal(expected, StartupElevation.IsNeeded(chosen, elevated, restarted, trial));

    [Theory]
    [InlineData("{\"StartAsAdministrator\": true}", true)]
    [InlineData("\uFEFF{\"StartAsAdministrator\": true}", true)]
    [InlineData("{\"StartAsAdministrator\": false}", false)]
    [InlineData("{\"StartAsAdministrator\": \"true\"}", false)]
    [InlineData("{\"Language\": \"en\"}", false)]
    [InlineData("[]", false)]
    [InlineData("{\"StartAs", false)]
    [InlineData("", false)]
    public void TheChoiceIsReadFromTheSettings(string text, bool expected)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, text);
            Assert.Equal(expected, StartupElevation.IsChosen(path));
        }
        finally { File.Delete(path); }
        Assert.False(StartupElevation.IsChosen(path));
    }
}
