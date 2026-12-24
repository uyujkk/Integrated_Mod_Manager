using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The heavy style's colours (OV-38), those of a control room's screens: almost black green, thin grey lines, and blocks of a
/// colour that each mean one thing. The accent, a pale gold, is in <see cref="OverlayLook"/>.
/// </summary>
internal static class OverlayConsole
{
    /// <summary>Windows' own typeface after the lettering on machines, for numbers and titles; it leaves Chinese to the system's.</summary>
    public static FontFamily Lettering => new("Bahnschrift");

    /// <summary>What is written as in an SVG path, for a drawing of many small parts.</summary>
    public static Geometry Drawing(string path) => (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), path);

    /// <summary>Small crosses at even distances, as on squared paper, where there is room for one.</summary>
    public static Geometry Crosses(double left, double top, double right, double bottom, Func<double, double, bool>? room = null)
    {
        const double Step = 24, Arm = 2.5;
        var path = new StringBuilder();
        for (double y = top; y <= bottom; y += Step)
            for (double x = left; x <= right; x += Step)
                if (room is null || room(x, y))
                    path.Append(CultureInfo.InvariantCulture, $"M{x - Arm} {y}h{2 * Arm}M{x} {y - Arm}v{2 * Arm}");
        return path.Length == 0 ? new GeometryGroup() : Drawing(path.ToString());
    }

    /// <summary>Frames and the lines that divide a screen.</summary>
    public static Color Line(bool dark) => dark ? OverlayLook.Rgb(111, 126, 124) : OverlayLook.Rgb(124, 140, 137);

    /// <summary>Scales, circles and what else is printed on it.</summary>
    public static Color Print(bool dark) => dark ? OverlayLook.Rgb(201, 210, 208) : OverlayLook.Rgb(58, 74, 72);

    /// <summary>The bar with a window's title.</summary>
    public static Color Title(bool dark) => dark ? OverlayLook.Rgb(54, 69, 67) : OverlayLook.Rgb(188, 203, 200);

    /// <summary>The block behind what is chosen, which has a bar of the accent at each end.</summary>
    public static Color Block(bool dark) => dark ? OverlayLook.Rgb(34, 59, 59) : OverlayLook.Rgb(190, 212, 208);

    /// <summary>The name of what is chosen, on that block.</summary>
    public static Color Marked(bool dark) => dark ? OverlayLook.Rgb(239, 183, 101) : OverlayLook.Rgb(116, 62, 8);

    /// <summary>The radar's beam.</summary>
    public static Color Beam(bool dark) => dark ? OverlayLook.Rgb(58, 165, 124) : OverlayLook.Rgb(38, 140, 102);
}
