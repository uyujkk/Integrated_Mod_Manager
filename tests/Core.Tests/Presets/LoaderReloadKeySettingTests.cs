using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

public sealed class LoaderReloadKeySettingTests
{
    [Fact]
    public void Parse_ReadsReloadConfigFromHunting()
    {
        LoaderReloadKeySetting setting = LoaderReloadKeySetting.Parse(
            "[Loader]\r\nreload_config = VK_F1\r\n[Hunting]\r\nhunting = 0\r\n; reload_config = VK_F2\r\nreload_config = no_modifiers VK_F10 ; the default\r\n");
        Assert.Equal(LoaderReloadKeyStatus.Configured, setting.Status);
        Assert.Equal("no_modifiers VK_F10", setting.Expression);
        Assert.Equal([(ushort)0x79], setting.Plan!.Keys);
    }

    [Fact]
    public void Parse_AnotherKeyIsSentAsConfigured()
        => Assert.Equal([(ushort)0x11, (ushort)0x79],
            LoaderReloadKeySetting.Parse("[Hunting]\nreload_config = ctrl VK_F10\n").Plan!.Keys);

    [Theory]
    [InlineData(null, LoaderReloadKeyStatus.NoFile)]
    [InlineData("[Hunting]\nhunting = 1\n", LoaderReloadKeyStatus.NotSet)]
    [InlineData("[Hunting]\nreload_config =\n", LoaderReloadKeyStatus.NotSet)]
    [InlineData("[Hunting]\nreload_config = VK_LBUTTON\n", LoaderReloadKeyStatus.Unsupported)]
    [InlineData("[Hunting]\nreload_config = VK_NOT_A_KEY\n", LoaderReloadKeyStatus.Unsupported)]
    public void Parse_WithoutASendableKeyNothingIsSent(string? text, LoaderReloadKeyStatus expected)
    {
        LoaderReloadKeySetting setting = LoaderReloadKeySetting.Parse(text);
        Assert.Equal(expected, setting.Status);
        Assert.Null(setting.Plan);
    }

    [Fact]
    public void D3dxIniBeside_IsNextToTheUserIni()
        => Assert.Equal(Path.Combine(@"C:\Loader", "d3dx.ini"), LoaderReloadKeySetting.D3dxIniBeside(@"C:\Loader\d3dx_user.ini"));
}
