using IntegratedModManager.Core.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The overlay's panel in one of the styles (OV-38), behind its title bar and content: its shape, its edge and the
/// industrial style's lines. The panel carries the user's opacity; text and buttons are drawn over it.
/// </summary>
internal sealed class OverlayPanelSkin
{
    private const double Cut = 16, AccentLine = 74, LineHeight = 3, HatchWidth = 72, HatchHeight = 5;
    private readonly OverlayLook look;
    private readonly GradientStop top = new() { Offset = 0 }, bottom = new() { Offset = 1 };
    private readonly SolidColorBrush edge = new(), accent = new(), faint = new();
    private readonly Path? shape, hatch;
    private readonly Rectangle? accentLine, line;

    /// <param name="corner">How round the window is (DIP); Windows 11 rounds it itself.</param>
    public OverlayPanelSkin(OverlayLook look, double corner)
    {
        this.look = look;
        Root = new Grid { IsHitTestVisible = false };
        Brush fill = OverlayLook.Gradient(top, bottom, down: true);
        if (look.Style is not OverlayStyle.Industrial)
        {
            Root.Children.Add(new Border { Background = fill, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(corner) });
            return;
        }
        shape = new Path { Fill = fill, Stroke = edge, StrokeThickness = 1 };
        accentLine = new Rectangle { Width = AccentLine, Height = LineHeight, Fill = accent };
        line = new Rectangle { Height = LineHeight, Fill = faint };
        Canvas.SetLeft(line, AccentLine);
        hatch = new Path { Fill = faint, Data = Hatch() };
        // On a canvas, which takes no part in how large the panel is.
        var canvas = new Canvas();
        foreach (Shape part in new Shape[] { shape, line, accentLine, hatch }) canvas.Children.Add(part);
        Root.Children.Add(canvas);
        Root.SizeChanged += (_, args) => Fit(args.NewSize);
    }

    public Grid Root { get; }

    /// <summary>One row has no room for the marks at the bottom.</summary>
    public void SetOneRow(bool on)
    {
        if (hatch is not null) hatch.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <param name="opacity">Of the panel, 0 to 1.</param>
    /// <param name="blurred">Windows draws the blurred game behind the window, tinted with that opacity; only a sheen lies over it.</param>
    public void Paint(bool dark, double opacity, bool blurred)
    {
        (Color from, Color to) = look.Panel(dark);
        if (blurred)
        {
            top.Color = dark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255);
            bottom.Color = dark ? Color.FromArgb(4, 255, 255, 255) : Color.FromArgb(30, 255, 255, 255);
        }
        else
        {
            top.Color = OverlayLook.Alpha(from, 255 * opacity);
            bottom.Color = OverlayLook.Alpha(to, 255 * opacity);
        }
        // An almost transparent panel keeps a faint outline, so that it can still be found and dragged.
        double strength = .4 + .6 * opacity;
        accent.Color = OverlayLook.Alpha(look.Accent(dark), 255 * strength);
        Color ink = dark ? OverlayLook.Rgb(255, 255, 255) : OverlayLook.Rgb(0, 0, 0);
        faint.Color = OverlayLook.Alpha(ink, 64 * strength);
        edge.Color = OverlayLook.Alpha(ink, (look.Style, dark) switch { (OverlayStyle.Glass, true) => 62, (_, true) => 34, _ => 40 } * strength);
    }

    private void Fit(Size size)
    {
        if (shape is null || line is null || hatch is null || size.Width <= 0 || size.Height <= 0) return;
        shape.Data = OverlayLook.CutCorners(size.Width, size.Height, Cut, inset: .5);
        line.Width = Math.Max(0, size.Width - Cut - AccentLine);
        Canvas.SetLeft(hatch, Math.Max(0, size.Width - HatchWidth - 12));
        Canvas.SetTop(hatch, Math.Max(0, size.Height - HatchHeight - 4));
    }

    // Slanted marks, as on a warning label.
    private static GeometryGroup Hatch()
    {
        var marks = new GeometryGroup { Children = new GeometryCollection() };
        for (double x = 0; x + 8 <= HatchWidth; x += 7)
            marks.Children.Add(OverlayLook.Shape([new(x + 4, 0), new(x + 7, 0), new(x + 3, HatchHeight), new(x, HatchHeight)]));
        return marks;
    }
}
