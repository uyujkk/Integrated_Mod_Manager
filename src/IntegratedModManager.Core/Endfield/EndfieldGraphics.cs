using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Endfield;

/// <summary>How the game draws, as its start arguments ask for.</summary>
public enum EndfieldGraphicsMode
{
    /// <summary>The arguments name none, so the game takes its own.</summary>
    GameDefault,
    Vulkan,
    Direct3D11,

    /// <summary>Another one, or several at once.</summary>
    Other
}

/// <summary>
/// The graphics mode in Endfield's start arguments. EFMI needs Direct3D 11. EFF chooses none itself: it starts with
/// the game under Vulkan and under Direct3D 11.
/// </summary>
public static partial class EndfieldGraphics
{
    private const string Vulkan = "-force-vulkan", Direct3D11 = "-force-d3d11";

    public static EndfieldGraphicsMode Of(string? arguments)
        => ModePattern().Matches(arguments ?? string.Empty).Select(match => match.Value.Trim().ToLowerInvariant()).Distinct().ToArray() switch
        {
            [] => EndfieldGraphicsMode.GameDefault,
            [Vulkan] => EndfieldGraphicsMode.Vulkan,
            [Direct3D11] => EndfieldGraphicsMode.Direct3D11,
            _ => EndfieldGraphicsMode.Other
        };

    /// <summary>The arguments asking for <paramref name="mode"/>; the user's others stay.</summary>
    public static string With(string? arguments, EndfieldGraphicsMode mode)
    {
        string text = (arguments ?? string.Empty).Trim();
        if (mode == EndfieldGraphicsMode.Other || Of(text) == mode) return text;
        string others = ModePattern().Replace(text, string.Empty).Trim();
        string wanted = mode switch { EndfieldGraphicsMode.Vulkan => Vulkan, EndfieldGraphicsMode.Direct3D11 => Direct3D11, _ => string.Empty };
        return (wanted + " " + others).Trim();
    }

    [GeneratedRegex(@"(?<!\S)-force-(?:vulkan|d3d11|d3d12|glcore|opengl)(?!\S)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModePattern();
}
