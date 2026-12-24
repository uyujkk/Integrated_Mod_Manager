using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The wheel's parts in the overlay's style (OV-38): the disc, what lights up in a chosen direction, the cards and the middle.
/// It only draws; what is chosen and where the entries are is the wheel's own (OV-37).
/// </summary>
internal sealed class OverlayWheelDrawing
{
    private const double Middle = OverlayWheel.Size / 2, Edge = Middle - 1, CardCut = 10;
    // What lights up keeps this distance from the lines beside it.
    private const double LineGap = 4;
    private readonly OverlayLook look;
    private readonly bool dark;
    private readonly Color background, element, ink, accent;

    /// <param name="background">The plain disc, used in high contrast.</param>
    /// <param name="element">The plain cards, used in high contrast.</param>
    public OverlayWheelDrawing(OverlayLook look, bool dark, Color background, Color element, Color text)
    {
        this.look = look;
        this.dark = dark;
        this.background = background;
        this.element = element;
        Text = new SolidColorBrush(text);
        ink = dark ? OverlayLook.Rgb(255, 255, 255) : OverlayLook.Rgb(0, 0, 0);
        accent = look.Accent(dark);
    }

    public Brush Text { get; }

    /// <summary>The chosen card's text, where the card is filled with the accent.</summary>
    public Brush ChosenText => look.Style is OverlayStyle.Industrial ? new SolidColorBrush(look.OnAccent(dark)) : Text;

    private Brush Ink(double alpha) => new SolidColorBrush(OverlayLook.Alpha(ink, alpha));

    /// <summary>Everything under the cards that is always there.</summary>
    public IEnumerable<UIElement> Disc(int count)
    {
        var disc = new Ellipse { Width = OverlayWheel.Size, Height = OverlayWheel.Size, Fill = new SolidColorBrush(OverlayLook.Alpha(background, 225)) };
        yield return disc;
        if (look.Style is not { } style) yield break;
        (Color top, Color bottom) = look.Panel(dark);
        disc.Fill = OverlayLook.Gradient(OverlayLook.Alpha(top, style is OverlayStyle.Glass ? 214 : 236), OverlayLook.Alpha(bottom, style is OverlayStyle.Glass ? 222 : 240));
        disc.Stroke = Ink(style is OverlayStyle.Glass ? 84 : 44);
        disc.StrokeThickness = 1;
        // Between one entry's directions and the next one's, clear of the cards, the middle and the edge.
        if (count > 1)
            yield return Lines(Enumerable.Range(0, count).Select(index => (OverlayWheel.Sector(index, count).From, OverlayWheel.DeadZone + 18, Edge - (style is OverlayStyle.Industrial ? 24 : 14))), Ink(dark ? 30 : 36));
        if (style is not OverlayStyle.Industrial) yield break;
        const int Ticks = 72;
        yield return Lines(Enumerable.Range(0, Ticks).Select(tick => (2 * Math.PI * tick / Ticks, tick % 9 == 0 ? Edge - 12 : Edge - 7, Edge - 1)), Ink(110));
        yield return Ring(Edge - 14, Ink(44), 1);
        Ellipse dashed = Ring(OverlayWheel.DeadZone + 6, new SolidColorBrush(OverlayLook.Alpha(accent, 200)), 1);
        dashed.StrokeDashArray = new DoubleCollection { 4, 3 };
        yield return dashed;
    }

    /// <summary>What lights up in an entry's direction, hidden until it is chosen; null in high contrast.</summary>
    public UIElement? Sector(int index, int count)
    {
        if (look.Style is not { } style) return null;
        var parts = new Canvas { Opacity = 0, IsHitTestVisible = false };
        var fill = new SolidColorBrush(OverlayLook.Alpha(accent, dark ? 44 : 60));
        double rim = style is OverlayStyle.Industrial ? 4 : 3, inner = OverlayWheel.DeadZone + 12, outer = Edge - (style is OverlayStyle.Industrial ? 18 : 8);
        if (count == 1)
        {
            // The one entry is every direction.
            Ellipse all = Ring((outer + inner) / 2, fill, outer - inner);
            parts.Children.Add(all);
            return parts;
        }
        (double from, double to) = OverlayWheel.Sector(index, count);
        parts.Children.Add(new Path { Fill = fill, Data = Wedge(from, to, inner, outer) });
        if (style is not OverlayStyle.Glass)
            parts.Children.Add(new Path { Stroke = new SolidColorBrush(accent), StrokeThickness = rim, Data = Arc(from, to, Edge - rim / 2) });
        return parts;
    }

    /// <summary>A card's background and what is drawn over it once it is chosen (hidden until then), without its content.</summary>
    public (UIElement[] Back, UIElement[] Chosen) Card()
    {
        const double Width = OverlayWheel.EntryWidth, Height = OverlayWheel.EntryHeight;
        if (look.Style is OverlayStyle.Industrial)
        {
            Path Cut(Color color) => new() { Fill = new SolidColorBrush(color), Data = OverlayLook.CutCorners(Width, Height, CardCut) };
            var line = new Rectangle { Width = Width - CardCut, Height = 2, Fill = Ink(84), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            return ([Cut(dark ? Color.FromArgb(246, 38, 39, 42) : Color.FromArgb(246, 250, 250, 251)), line], [Cut(accent)]);
        }
        Border Area(Brush fill, Brush border, double thickness) => new()
        {
            Background = fill, BorderBrush = border, BorderThickness = new Thickness(thickness), CornerRadius = new CornerRadius(look.Style is OverlayStyle.Glass ? 12 : look.Style is null ? 8 : 10)
        };
        var none = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        var line2 = new SolidColorBrush(accent);
        return look.Style switch
        {
            OverlayStyle.Glass => ([Area(dark ? Ink(30) : new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), Ink(dark ? 44 : 26), 1)],
                [OverlayLook.Glow(Width, Height, accent), Area(new SolidColorBrush(OverlayLook.Alpha(OverlayLook.Mix(look.Panel(dark).Top, accent, .3), 235)), line2, 1.5)]),
            OverlayStyle.Refined => ([Area(dark ? OverlayLook.Gradient(OverlayLook.Rgb(66, 74, 92), OverlayLook.Rgb(39, 44, 54)) : OverlayLook.Gradient(OverlayLook.Rgb(255, 255, 255), OverlayLook.Rgb(238, 242, 248)), Ink(dark ? 34 : 24), 1)],
                [OverlayLook.Glow(Width, Height, accent), Area(dark ? OverlayLook.Gradient(OverlayLook.Rgb(74, 86, 110), OverlayLook.Rgb(44, 52, 68)) : OverlayLook.Gradient(OverlayLook.Rgb(255, 255, 255), OverlayLook.Rgb(232, 240, 252)), line2, 2)]),
            _ => ([Area(new SolidColorBrush(element), none, 2)], [Area(none, line2, 2)])
        };
    }

    public CornerRadius PictureCorner => look.PictureCorner;

    /// <summary>The middle, which says what is chosen.</summary>
    public Border Hub(double width, double height, bool round)
    {
        var hub = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(round ? height / 2 : look.Style is OverlayStyle.Industrial ? 0 : 8) };
        (Brush Fill, Brush? Rim) parts = look.Style switch
        {
            OverlayStyle.Industrial => (new SolidColorBrush(dark ? Color.FromArgb(250, 20, 21, 22) : Color.FromArgb(250, 250, 250, 251)), Ink(90)),
            OverlayStyle.Glass => (new SolidColorBrush(dark ? Color.FromArgb(150, 20, 25, 33) : Color.FromArgb(190, 255, 255, 255)), Ink(64)),
            OverlayStyle.Refined => (dark ? OverlayLook.Gradient(OverlayLook.Rgb(62, 70, 88), OverlayLook.Rgb(33, 37, 46)) : OverlayLook.Gradient(OverlayLook.Rgb(255, 255, 255), OverlayLook.Rgb(234, 239, 247)), Ink(40)),
            _ => (new SolidColorBrush(element), null)
        };
        hub.Background = parts.Fill;
        if (parts.Rim is not { } rim) return hub;
        hub.BorderBrush = rim;
        hub.BorderThickness = new Thickness(1);
        return hub;
    }

    private static Point At(double angle, double distance)
    {
        (double x, double y) = OverlayWheel.Toward(angle, distance);
        return new Point(Middle + x, Middle + y);
    }

    private static Ellipse Ring(double radius, Brush stroke, double thickness)
    {
        // The stroke lies inside an ellipse's size.
        double size = 2 * radius + thickness;
        var ring = new Ellipse { Width = size, Height = size, Stroke = stroke, StrokeThickness = thickness };
        Canvas.SetLeft(ring, Middle - size / 2);
        Canvas.SetTop(ring, Middle - size / 2);
        return ring;
    }

    private static Path Lines(IEnumerable<(double Angle, double From, double To)> lines, Brush stroke)
    {
        var all = new GeometryGroup { Children = new GeometryCollection() };
        foreach ((double angle, double from, double to) in lines)
            all.Children.Add(new LineGeometry { StartPoint = At(angle, from), EndPoint = At(angle, to) });
        return new Path { Data = all, Stroke = stroke, StrokeThickness = 1 };
    }

    // The turn that takes a point at this distance off the line by the gap, the same all along the line.
    private static double Beside(double distance) => Math.Asin(LineGap / distance);

    private static PathGeometry Arc(double from, double to, double radius) => Figure(At(from + Beside(radius), radius), closed: false,
        new ArcSegment { Point = At(to - Beside(radius), radius), Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise });

    private static PathGeometry Wedge(double from, double to, double inner, double outer) => Figure(At(from + Beside(inner), inner), closed: true,
        new LineSegment { Point = At(from + Beside(outer), outer) },
        new ArcSegment { Point = At(to - Beside(outer), outer), Size = new Size(outer, outer), SweepDirection = SweepDirection.Clockwise },
        new LineSegment { Point = At(to - Beside(inner), inner) },
        new ArcSegment { Point = At(from + Beside(inner), inner), Size = new Size(inner, inner), SweepDirection = SweepDirection.Counterclockwise });

    private static PathGeometry Figure(Point start, bool closed, params PathSegment[] segments)
    {
        var all = new PathSegmentCollection();
        foreach (PathSegment segment in segments) all.Add(segment);
        return new PathGeometry { Figures = new PathFigureCollection { new PathFigure { StartPoint = start, IsClosed = closed, Segments = all } } };
    }
}
