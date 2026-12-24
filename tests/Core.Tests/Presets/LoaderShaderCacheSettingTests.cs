using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

public sealed class LoaderShaderCacheSettingTests
{
    // Shaped like the d3dx.ini that XXMI ships.
    private const string Ini = "[Loader]\r\ncache_shaders = 9\r\n[Rendering]\r\n; cache all compiled .txt shaders into .bin. this removes loading stalls.\r\n; cache_shaders = 1\r\ncache_shaders = 0\r\n\r\nstorage_directory = ShaderCache\r\n[Device]\r\n";

    [Fact]
    public void Read_TakesTheRenderingSectionValueOnly()
    {
        Assert.False(LoaderShaderCacheSetting.Read(Ini));
        Assert.True(LoaderShaderCacheSetting.Read("[rendering]\n\tCACHE_SHADERS=1 ; kept\n"));
    }

    [Fact]
    public void Write_ChangesOnlyTheNumber_AndBack()
    {
        string written = LoaderShaderCacheSetting.Write(Ini, true)!;

        Assert.Equal(Ini.Replace("\r\ncache_shaders = 0", "\r\ncache_shaders = 1"), written);
        Assert.True(LoaderShaderCacheSetting.Read(written));
        Assert.Equal(Ini, LoaderShaderCacheSetting.Write(written, false));
    }

    [Theory]
    [InlineData("[Rendering]\r\n; cache_shaders = 0\r\n")]
    [InlineData("[Rendering]\r\ncache_shaders =\r\n")]
    [InlineData("[Rendering]\r\ncache_shaders = 2\r\n")]
    [InlineData("[Rendering]\r\n[System]\r\ncache_shaders = 0\r\n")]
    [InlineData("")]
    public void AFileThatDoesNotSay_IsNotChanged(string ini)
    {
        Assert.Null(LoaderShaderCacheSetting.Read(ini));
        Assert.Null(LoaderShaderCacheSetting.Write(ini, true));
    }
}
