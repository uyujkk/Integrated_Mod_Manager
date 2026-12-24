namespace IntegratedModManager.Core.Layout;

/// <summary>How the overlay, its ball and the wheel are drawn (OV-38); in the order the settings list them.</summary>
public enum OverlayStyle
{
    /// <summary>Cut corners, thin lines and a yellow accent.</summary>
    Industrial,
    /// <summary>The game blurred behind a light sheen, where Windows can do that.</summary>
    Glass,
    /// <summary>Soft gradients with a highlight at the top.</summary>
    Refined,
    /// <summary>A control room's screen: almost black green in thin grey lines, blocks of colour for what is chosen, and a radar for the wheel.</summary>
    Heavy
}

/// <summary>The style as it is saved: a name, so that a later version can add or reorder styles.</summary>
public static class OverlayStyles
{
    public const OverlayStyle Default = OverlayStyle.Industrial;

    /// <summary>The saved style, or the default when there is none or this version does not know it.</summary>
    public static OverlayStyle Parse(string? saved) => saved?.Trim().ToLowerInvariant() switch
    {
        "glass" => OverlayStyle.Glass,
        "refined" => OverlayStyle.Refined,
        "heavy" => OverlayStyle.Heavy,
        _ => Default
    };

    public static string Name(OverlayStyle style) => style switch
    {
        OverlayStyle.Glass => "glass",
        OverlayStyle.Refined => "refined",
        OverlayStyle.Heavy => "heavy",
        _ => "industrial"
    };
}
