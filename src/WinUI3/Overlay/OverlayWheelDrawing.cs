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
    // How much of the disc is there, and of what lies under a card's picture and text, which stays easy to read.
    private readonly double ground, backing;
    // The heavy style's: how far its field reaches, with a scale outside it, the circle between the middle and the cards, and
    // the entries' numbers inside that.
    private const double Field = Edge - 14, Orbit = 106, NumbersAt = 92;

    /// <param name="background">The plain disc, used in high contrast.</param>
    /// <param name="element">The plain cards, used in high contrast.</param>
    /// <param name="opacity">How much of the ground covers the game, in percent; high contrast covers it all.</param>
    public OverlayWheelDrawing(OverlayLook look, bool dark, Color background, Color element, Color text, int opacity)
    {
        ground = look.Style is null ? 1 : opacity / 100.0;
        backing = .5 + .5 * ground;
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
    public Brush ChosenText => look.Style switch
    {
        OverlayStyle.Industrial => new SolidColorBrush(look.OnAccent(dark)),
        OverlayStyle.Heavy => new SolidColorBrush(OverlayConsole.Marked(dark)),
        _ => Text
    };

    /// <summary>Before the name of what is in use.</summary>
    public string CurrentSign => look.Style is OverlayStyle.Heavy ? "◆ " : "● ";

    private Brush Ink(double alpha) => new SolidColorBrush(OverlayLook.Alpha(ink, alpha));

    /// <summary>What lies under everything and stays as other entries come.</summary>
    public IEnumerable<UIElement> Disc(bool empty)
    {
        var disc = new Ellipse { Width = OverlayWheel.Size, Height = OverlayWheel.Size, Fill = new SolidColorBrush(OverlayLook.Alpha(background, 225)), Opacity = ground };
        yield return disc;
        if (look.Style is not { } style) yield break;
        (Color top, Color bottom) = look.Panel(dark);
        disc.Fill = OverlayLook.Gradient(OverlayLook.Alpha(top, style is OverlayStyle.Glass ? 214 : 236), OverlayLook.Alpha(bottom, style is OverlayStyle.Glass ? 222 : 240));
        disc.Stroke = Ink(style is OverlayStyle.Glass ? 84 : 44);
        disc.StrokeThickness = 1;
        if (style is OverlayStyle.Heavy)
        {
            foreach (UIElement part in Radar(disc, empty, bottom)) yield return part;
            yield break;
        }
        if (style is not OverlayStyle.Industrial) yield break;
        const int Ticks = 72;
        yield return Lines(Enumerable.Range(0, Ticks).Select(tick => (2 * Math.PI * tick / Ticks, tick % 9 == 0 ? Edge - 12 : Edge - 7, Edge - 1)), Ink(110));
        yield return Ring(Edge - 14, Ink(44), 1);
        Ellipse dashed = Ring(OverlayWheel.DeadZone + 6, new SolidColorBrush(OverlayLook.Alpha(accent, 200)), 1);
        dashed.StrokeDashArray = new DoubleCollection { 4, 3 };
        yield return dashed;
    }

    /// <summary>What divides the disc between so many entries.</summary>
    public IEnumerable<UIElement> Divisions(int count)
    {
        if (look.Style is not { } style || count == 0) yield break;
        if (style is OverlayStyle.Heavy)
        {
            foreach (UIElement part in Bearings(count)) yield return part;
            yield break;
        }
        // Between one entry's directions and the next one's, clear of the cards, the middle and the edge.
        if (count > 1)
            yield return Lines(Enumerable.Range(0, count).Select(index => (OverlayWheel.Sector(index, count).From, OverlayWheel.DeadZone + 18, Edge - (style is OverlayStyle.Industrial ? 24 : 14))), Ink(dark ? 30 : 36));
    }

    // A radar's screen: squared paper, circles and a scale along the edge.
    private IEnumerable<UIElement> Radar(Ellipse disc, bool empty, Color bottom)
    {
        disc.Fill = new SolidColorBrush(OverlayLook.Alpha(bottom, 246));
        disc.Stroke = Print(190);
        disc.StrokeThickness = 1.5;
        yield return Ring(Field, new SolidColorBrush(OverlayConsole.Line(dark)), 1);
        const int Marks = 144, Eighth = Marks / 8;
        yield return Lines(Enumerable.Range(0, Marks).Where(mark => mark % Eighth != 0)
            .Select(mark => (2 * Math.PI * mark / Marks, Field + (mark % 6 == 0 ? 3 : 6), Edge - 3)), Print(150));
        var blocks = new GeometryGroup { Children = new GeometryCollection() };
        for (double turn = 0; turn < 2 * Math.PI - .01; turn += Math.PI / 4)
            blocks.Children.Add(OverlayLook.Shape([At(turn - .0175, Edge - 3), At(turn + .0175, Edge - 3), At(turn + .0175, Field + 3), At(turn - .0175, Field + 3)]));
        yield return new Path { Data = blocks, Fill = Print(215) };
        double clear = empty ? 0 : Orbit + 7;
        yield return new Path
        {
            Data = OverlayConsole.Crosses(Middle - 287.5, Middle - 287.5, Middle + 288, Middle + 288, (x, y) => Math.Sqrt((x - Middle) * (x - Middle) + (y - Middle) * (y - Middle)) is var away && away > clear && away < Field - 9),
            Stroke = Print(dark ? 31 : 42), StrokeThickness = 1
        };
        // An empty wheel's middle is wide.
        if (!empty) yield return Ring(Orbit, new SolidColorBrush(OverlayLook.Alpha(OverlayConsole.Line(dark), 200)), 1);
    }

    // The radar's number for every direction, and a dashed line with an arrow between every two.
    private IEnumerable<UIElement> Bearings(int count)
    {
        double step = 2 * Math.PI / count;
        yield return Lines(Enumerable.Range(0, 72).Select(mark => 2 * Math.PI * mark / 72).Where(turn => turn % step is var past && past > .17 && step - past > .17).Select(turn => (turn, Orbit - 6, Orbit - 3)), Print(115));
        for (int index = 0; index < count; index++) yield return Number(index, count, Print(185));
        if (count < 2) yield break;
        double[] between = [.. Enumerable.Range(0, count).Select(index => OverlayWheel.Sector(index, count).From)];
        Path lines = Lines(between.Select(line => (line, Orbit + 12, Field - 22)), Print(140));
        lines.StrokeDashArray = new DoubleCollection { 3, 4 };
        yield return lines;
        foreach (double line in between)
            yield return new Path { Data = OverlayLook.Shape([At(line, Field - 7), At(line - .017, Field - 15), At(line + .017, Field - 15)]), Fill = Print(215) };
    }

    private static TextBlock Number(int index, int count, Brush color)
    {
        const double Width = 24, Size = 10.5;
        Point at = At(2 * Math.PI * index / count, NumbersAt);
        var number = new TextBlock
        {
            Text = (index + 1).ToString("00"), Width = Width, TextAlignment = TextAlignment.Center, Foreground = color, FontFamily = OverlayConsole.Lettering, FontSize = Size,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, IsHitTestVisible = false
        };
        Canvas.SetLeft(number, at.X - Width / 2);
        Canvas.SetTop(number, at.Y - Size * .6);
        return number;
    }

    private SolidColorBrush Print(double alpha) => new(OverlayLook.Alpha(OverlayConsole.Print(dark), alpha));

    /// <summary>What lights up on the disc for one entry only, hidden until it is chosen; null for nothing.</summary>
    public UIElement? Lit(int index, int count)
    {
        if (look.Style is not OverlayStyle.Heavy) return null;
        TextBlock number = Number(index, count, ChosenText);
        number.Opacity = 0;
        return number;
    }

    // The beam, brighter towards the edge and along its sides, and a mark of the accent on the scale and at the middle.
    private Canvas Beam(int count)
    {
        var parts = new Canvas { Opacity = 0, IsHitTestVisible = false };
        var mark = new SolidColorBrush(accent);
        var screen = new SolidColorBrush(look.Panel(dark).Bottom);
        const double Inner = OverlayWheel.DeadZone + 20, Outer = Field - .5, OnScale = (Field + Edge) / 2, AtMiddle = OverlayWheel.DeadZone + 5;
        Color beam = OverlayConsole.Beam(dark);
        if (count == 1)
        {
            foreach (UIElement part in new UIElement[]
            {
                Ring((Outer + Inner) / 2, new SolidColorBrush(OverlayLook.Alpha(beam, 70)), Outer - Inner), Ring(OnScale, screen, 11), Ring(OnScale, mark, 5), Ring(AtMiddle, mark, 4)
            }) parts.Children.Add(part);
            return parts;
        }
        (double from, double to) = OverlayWheel.Sector(0, count);
        double middle = (from + to) / 2, near = Math.Min((to - from) / 2 - .1, .36);
        // The brush counts from the corner of the wedge, which points up; the wheel's middle is this far to the right of it.
        var center = new Point(Outer * Math.Sin(Math.Min((to - from) / 2 - Beside(Outer), Math.PI / 2)), Outer);
        parts.Children.Add(new Path
        {
            Data = Wedge(from, to, Inner, Outer),
            Fill = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center, RadiusX = Outer, RadiusY = Outer,
                GradientStops = { new GradientStop { Color = OverlayLook.Alpha(beam, 10), Offset = .25 }, new GradientStop { Color = OverlayLook.Alpha(beam, 158), Offset = 1 } }
            }
        });
        const double SideFrom = 150, SideTo = Field - 5, Inside = Field - 7;
        var bright = new SolidColorBrush(OverlayLook.Alpha(OverlayLook.Mix(beam, dark ? OverlayLook.Rgb(255, 255, 255) : OverlayLook.Rgb(0, 0, 0), .3), 150));
        var sides = new GeometryGroup { Children = new GeometryCollection() };
        sides.Children.Add(new LineGeometry { StartPoint = At(from + Beside(SideFrom), SideFrom), EndPoint = At(from + Beside(SideTo), SideTo) });
        sides.Children.Add(new LineGeometry { StartPoint = At(to - Beside(SideFrom), SideFrom), EndPoint = At(to - Beside(SideTo), SideTo) });
        parts.Children.Add(new Path { Data = sides, Stroke = bright, StrokeThickness = 1 });
        parts.Children.Add(new Path { Data = Between(from + .05, to - .05, Inside), Stroke = bright, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 2, 4 } });
        parts.Children.Add(new Path { Data = Between(from + .02, to - .02, OnScale), Stroke = screen, StrokeThickness = 11 });
        parts.Children.Add(new Path { Data = Between(from + .03, to - .03, OnScale), Stroke = mark, StrokeThickness = 5 });
        parts.Children.Add(new Path { Data = Between(middle - near, middle + near, AtMiddle), Stroke = mark, StrokeThickness = 4 });
        return parts;
    }

    private static PathGeometry Between(double from, double to, double radius) => Figure(At(from, radius), closed: false,
        new ArcSegment { Point = At(to, radius), Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise });

    /// <summary>What lights up in the first entry's direction, hidden until one is chosen, and is turned to that one; null in high contrast.</summary>
    public UIElement? Sector(int count)
    {
        if (look.Style is not { } style || count == 0) return null;
        if (style is OverlayStyle.Heavy) return Beam(count);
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
        (double from, double to) = OverlayWheel.Sector(0, count);
        parts.Children.Add(new Path { Fill = fill, Data = Wedge(from, to, inner, outer) });
        if (style is not OverlayStyle.Glass)
            parts.Children.Add(new Path { Stroke = new SolidColorBrush(accent), StrokeThickness = rim, Data = Arc(from, to, Edge - rim / 2) });
        return parts;
    }

    /// <summary>A card's background and what is drawn over it once it is chosen (hidden until then), without its content.</summary>
    public (UIElement[] Back, UIElement[] Chosen) Card()
    {
        (UIElement[] Back, UIElement[] Chosen) card = CardParts();
        // The first part is the card itself. A chosen one is covered by its own, which hides the game.
        card.Back[0].Opacity = backing;
        // A card of glass is hardly more than an edge: the less there is of the disc, the more it needs a ground of its own.
        if (look.Style is not OverlayStyle.Glass || ground == 1) return card;
        var under = new Border { Background = new SolidColorBrush(OverlayLook.Alpha(look.Panel(dark).Bottom, 255)), CornerRadius = new CornerRadius(12), Opacity = .65 * (1 - ground) };
        return ([under, .. card.Back], card.Chosen);
    }

    private (UIElement[] Back, UIElement[] Chosen) CardParts()
    {
        const double Width = OverlayWheel.EntryWidth, Height = OverlayWheel.EntryHeight;
        if (look.Style is OverlayStyle.Industrial)
        {
            Path Cut(Color color) => new() { Fill = new SolidColorBrush(color), Data = OverlayLook.CutCorners(Width, Height, CardCut) };
            var line = new Rectangle { Width = Width - CardCut, Height = 2, Fill = Ink(84), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            return ([Cut(dark ? Color.FromArgb(246, 38, 39, 42) : Color.FromArgb(246, 250, 250, 251)), line], [Cut(accent)]);
        }
        if (look.Style is OverlayStyle.Heavy)
        {
            const double Fold = 9;
            Rectangle Block(Color color) => new() { Fill = new SolidColorBrush(color) };
            Rectangle Bar(HorizontalAlignment side) => new() { Width = 4, Fill = new SolidColorBrush(accent), HorizontalAlignment = side };
            Rectangle plain = Block(dark ? OverlayLook.Rgb(18, 29, 29) : OverlayLook.Rgb(246, 249, 248));
            plain.Stroke = new SolidColorBrush(OverlayLook.Alpha(OverlayConsole.Line(dark), 210));
            plain.StrokeThickness = 1;
            var corner = new Path { Data = OverlayLook.Shape([new(1, Height - Fold - 1), new(Fold + 1, Height - 1), new(1, Height - 1)]), Fill = new SolidColorBrush(OverlayConsole.Line(dark)) };
            var bracket = new Path { Data = OverlayConsole.Drawing(FormattableString.Invariant($"M{Width - 10} 1H{Width - 1}V10")), Stroke = Print(230), StrokeThickness = 1.5 };
            return ([plain, corner, bracket], [Block(OverlayConsole.Block(dark)), Bar(HorizontalAlignment.Left), Bar(HorizontalAlignment.Right)]);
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

    /// <summary>One of the small pictures outside a card, without the picture; a rim in the disc's colour keeps it apart from the next.</summary>
    public Border Small(bool current, UIElement content)
    {
        Color under = look.Style is null ? background : look.Panel(dark).Bottom, line = look.Style is OverlayStyle.Heavy ? OverlayConsole.Print(dark) : look.Style is null ? ((SolidColorBrush)Text).Color : ink;
        var frame = new Border
        {
            Child = content, CornerRadius = new CornerRadius(look.PictureCorner.TopLeft / 2), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(current ? accent : OverlayLook.Mix(under, line, look.Style is null ? 1 : .45)), Background = new SolidColorBrush(OverlayLook.Mix(under, ink, .1))
        };
        return new Border
        {
            Width = OverlayWheel.StackWidth, Height = OverlayWheel.StackHeight, Padding = new Thickness(1), CornerRadius = new CornerRadius(look.PictureCorner.TopLeft / 2 + 1),
            Background = new SolidColorBrush(OverlayLook.Alpha(under, 255)), Child = frame
        };
    }

    public CornerRadius PictureCorner => look.PictureCorner;

    /// <summary>The middle, which says what is chosen.</summary>
    public Border Hub(double width, double height, bool round)
    {
        var hub = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(round ? height / 2 : look.Style is OverlayStyle.Industrial or OverlayStyle.Heavy ? 0 : 8) };
        (Brush Fill, Brush? Rim) parts = look.Style switch
        {
            OverlayStyle.Industrial => (new SolidColorBrush(dark ? Color.FromArgb(250, 20, 21, 22) : Color.FromArgb(250, 250, 250, 251)), Ink(90)),
            OverlayStyle.Glass => (new SolidColorBrush(dark ? Color.FromArgb(150, 20, 25, 33) : Color.FromArgb(190, 255, 255, 255)), Ink(64)),
            OverlayStyle.Heavy => (new SolidColorBrush(dark ? OverlayLook.Rgb(15, 26, 27) : OverlayLook.Rgb(248, 250, 250)), Print(180)),
            OverlayStyle.Refined => (dark ? OverlayLook.Gradient(OverlayLook.Rgb(62, 70, 88), OverlayLook.Rgb(33, 37, 46)) : OverlayLook.Gradient(OverlayLook.Rgb(255, 255, 255), OverlayLook.Rgb(234, 239, 247)), Ink(40)),
            _ => (new SolidColorBrush(element), null)
        };
        parts.Fill.Opacity = backing;
        hub.Background = parts.Fill;
        if (parts.Rim is not { } rim) return hub;
        hub.BorderBrush = rim;
        hub.BorderThickness = new Thickness(1);
        return hub;
    }

    /// <summary>What is drawn over the middle, beside its text.</summary>
    public IEnumerable<UIElement> OverHub(bool empty)
    {
        if (look.Style is not OverlayStyle.Heavy || empty) yield break;
        const double Rim = OverlayWheel.DeadZone;
        // To the left and the right, where the text is not as wide.
        yield return Lines(Enumerable.Range(-4, 9).SelectMany(mark => new[] { Math.PI / 2, 3 * Math.PI / 2 }.Select(side => (side + mark * Math.PI / 30, Rim - 7.5, Rim - 4.5))), Print(130));
        foreach (double y in new[] { Middle - Rim + 9, Middle + Rim - 11 })
        {
            var bar = new Rectangle { Width = 20, Height = 2, Fill = new SolidColorBrush(accent), Opacity = .8, IsHitTestVisible = false };
            Canvas.SetLeft(bar, Middle - 10);
            Canvas.SetTop(bar, y);
            yield return bar;
        }
    }

    /// <summary>The middle's rim, drawn as far around as time is over; to be set with <see cref="Fill"/>.</summary>
    public (Path Rim, ArcSegment Arc) Timer()
    {
        const double Radius = OverlayWheel.DeadZone - 1.5;
        var arc = new ArcSegment { Point = At(0, Radius), Size = new Size(Radius, Radius), SweepDirection = SweepDirection.Clockwise };
        return (new Path { Data = Figure(At(0, Radius), closed: false, arc), Stroke = new SolidColorBrush(accent), StrokeThickness = 3, Visibility = Visibility.Collapsed, IsHitTestVisible = false }, arc);
    }

    public static void Fill(ArcSegment arc, double share)
    {
        // A whole turn would end where it begins, which draws nothing.
        double turn = Math.Min(share, .9999) * 2 * Math.PI;
        arc.IsLargeArc = turn > Math.PI;
        arc.Point = At(turn, arc.Size.Width);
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
