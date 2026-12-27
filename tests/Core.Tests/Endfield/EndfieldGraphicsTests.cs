using IntegratedModManager.Core.Endfield;

namespace IntegratedModManager.Core.Tests;

public sealed class EndfieldGraphicsTests
{
    [Theory]
    [InlineData("", EndfieldGraphicsMode.GameDefault)]
    [InlineData(null, EndfieldGraphicsMode.GameDefault)]
    [InlineData("-force-d3d11", EndfieldGraphicsMode.Direct3D11)]
    [InlineData("-popupwindow -FORCE-VULKAN -x 1", EndfieldGraphicsMode.Vulkan)]
    [InlineData("-force-d3d12", EndfieldGraphicsMode.Other)]
    [InlineData("-force-vulkan -force-d3d11", EndfieldGraphicsMode.Other)]
    [InlineData("-force-d3d11-singlethreaded -force-device-index 1", EndfieldGraphicsMode.GameDefault)]
    public void TheModeIsReadFromTheArguments(string? arguments, EndfieldGraphicsMode expected)
        => Assert.Equal(expected, EndfieldGraphics.Of(arguments));

    [Theory]
    [InlineData("", EndfieldGraphicsMode.Vulkan, "-force-vulkan")]
    [InlineData("-force-d3d11", EndfieldGraphicsMode.Vulkan, "-force-vulkan")]
    [InlineData("-popupwindow -force-d3d11 -screen-width 1920", EndfieldGraphicsMode.Vulkan, "-force-vulkan -popupwindow -screen-width 1920")]
    [InlineData("-popupwindow -force-vulkan", EndfieldGraphicsMode.GameDefault, "-popupwindow")]
    [InlineData("-force-vulkan -force-d3d12", EndfieldGraphicsMode.Direct3D11, "-force-d3d11")]
    [InlineData("-x  -force-d3d11 ", EndfieldGraphicsMode.Direct3D11, "-x  -force-d3d11")]
    [InlineData("-force-d3d12 -x", EndfieldGraphicsMode.Other, "-force-d3d12 -x")]
    public void ChoosingAModeKeepsTheOtherArguments(string arguments, EndfieldGraphicsMode mode, string expected)
        => Assert.Equal(expected, EndfieldGraphics.With(arguments, mode));
}
