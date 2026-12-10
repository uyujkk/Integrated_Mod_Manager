using IntegratedModManager.Core.Updates;

namespace IntegratedModManager.Core.Tests;

public sealed class ApplicationReleasePolicyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StableAppUpdatesHonorSavedConfiguration(bool requested)
    {
        Assert.False(ApplicationReleasePolicy.IsPrerelease);
        Assert.True(ApplicationReleasePolicy.ApplicationSelfUpdateEnabled);
        Assert.Equal(requested, ApplicationReleasePolicy.CanCheckApplicationUpdates(requested));
        Assert.Equal((bool?)!requested, ApplicationReleasePolicy.UpdateSettingToSave<bool?>(!requested, requested));
    }

    [Fact]
    public void StableUsesConsistentVersionAndRetainsPublicReferenceLink()
    {
        Assert.Equal("v4.8.11", ApplicationReleasePolicy.VersionLabel);
        Assert.Equal(new Version(4, 8, 11, 0), Version.Parse(ApplicationReleasePolicy.FileVersion));
        Assert.Equal("https://github.com/uyujkk/Integrated_Mod_Manager/releases/latest", ApplicationReleasePolicy.ReleasePageUrl);
    }

    // The Developer Tools ship with every release (a separate asset) and carry the app's version.
    [Fact]
    public void DeveloperToolsCarryTheAppVersion()
    {
        string? folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "IntegratedModManager.sln"))) folder = Path.GetDirectoryName(folder);
        Assert.NotNull(folder);
        string info = File.ReadAllText(Path.Combine(folder, "tools", "DeveloperTools", "AssemblyInfo.cs"));
        string version = ApplicationReleasePolicy.FileVersion;
        Assert.Contains($"[assembly: AssemblyVersion(\"{version}\")]", info);
        Assert.Contains($"[assembly: AssemblyFileVersion(\"{version}\")]", info);
        Assert.Contains($"[assembly: AssemblyInformationalVersion(\"{ApplicationReleasePolicy.VersionLabel[1..]}\")]", info);
    }

    [Fact]
    public void BuildsWithoutSelfUpdateKeepTheLoadedUpdateSettings()
    {
        Assert.Equal("Daily", ApplicationReleasePolicy.UpdateSettingToSave("Manual", "Daily", selfUpdateEnabled: false));
        Assert.Equal((bool?)true, ApplicationReleasePolicy.UpdateSettingToSave<bool?>(false, true, selfUpdateEnabled: false));
        Assert.Null(ApplicationReleasePolicy.UpdateSettingToSave<bool?>(false, null, selfUpdateEnabled: false));
    }

    [Fact]
    public void StableSavesTheCurrentUpdateSettings()
    {
        Assert.Equal("Manual", ApplicationReleasePolicy.UpdateSettingToSave("Manual", "Daily", selfUpdateEnabled: true));
        Assert.Equal((bool?)false, ApplicationReleasePolicy.UpdateSettingToSave<bool?>(false, true, selfUpdateEnabled: true));
    }
}
