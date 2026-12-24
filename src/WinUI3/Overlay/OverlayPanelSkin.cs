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
/// industrial style's or the heavy one's lines. The panel carries the user's opacity; text and buttons are drawn over it.
/// </summary>
internal sealed class OverlayPanelSkin
{
    private const double Cut = 16, AccentLine = 74, LineHeight = 3, HatchWidth = 72, HatchHeight = 5;
    private readonly OverlayLook look;
    private readonly GradientStop top = new() { Offset = 0 }, bottom = new() { Offset = 1 };
    private readonly SolidColorBrush edge = new(), accent = new(), faint = new();
    private readonly Path? shape, hatch;
    private readonly Rectangle? accentLine, line;
    private readonly ConsoleWindow? console;

    /// <param name="corner">How round the window is (DIP); Windows 11 rounds it itself.</param>
    public OverlayPanelSkin(OverlayLook look, double corner)
    {
        this.look = look;
        Root = new Grid { IsHitTestVisible = false };
        Brush fill = OverlayLook.Gradient(top, bottom, down: true);
        if (look.Style is OverlayStyle.Heavy)
        {
            console = new ConsoleWindow(fill, accent);
            Root.Children.Add(console.Canvas);
            Root.SizeChanged += (_, args) => console.Fit(args.NewSize);
            return;
        }
        if (look.Style is not OverlayStyle.Industrial)
        {
            Root.Children.Add(new Border { Background = fill, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(corner) });
            return;
        }
        shape = new Path { Fill = fill, Stroke = edge, StrokeThickness = 1 };
        accentLine = new Rectangle { Width = AccentLine, Height = LineHeight, Fill = accent };
        line = new Rectangle { Height = LineHeight, Fill = faint };
        Canvas.SetLeft(line, AccentLine);
        hatch = new Path { Fill = faint, Data = Marks() };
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
        console?.SetOneRow(on);
    }

    /// <summary>Where the browsed Mod is in its list, 0 to 1, on the heavy style's scale; null when no list is shown.</summary>
    public void MarkPlace(double? place) => console?.MarkPlace(place);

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
        console?.Paint(dark, opacity, strength);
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
    private static GeometryGroup Marks()
    {
        var marks = new GeometryGroup { Children = new GeometryCollection() };
        for (double x = 0; x + 8 <= HatchWidth; x += 7)
            marks.Children.Add(OverlayLook.Shape([new(x + 4, 0), new(x + 7, 0), new(x + 3, HatchHeight), new(x, HatchHeight)]));
        return marks;
    }

    // The heavy style's panel, as a window on a control room's screen: squared paper, a bar with a notch for the title and a
    // line of the accent below it, clamps at the sides, and along the bottom a scale that shows where in the list one is.
    private sealed class ConsoleWindow
    {
        private const double Notch = 7, NotchTo = 176, LineAt = ShortcutOverlayWindow.TitleRowHeight + 1, Side = 14, Mark = 5, Stripes = 50, Clamp = 28, Corner = 13;
        private readonly SolidColorBrush line = new(), title = new(), print = new(), paper = new();
        private readonly Path body, crosses, bar, outline, scale, notch, blocks, clamps, corners, stripes, pointer;
        private readonly Line under;
        private readonly Rectangle start;
        private bool oneRow;
        private double? place;
        private Size size;

        public ConsoleWindow(Brush fill, Brush accent)
        {
            body = new Path { Fill = fill };
            bar = new Path { Fill = title };
            under = new Line { Stroke = accent, StrokeThickness = 1.5, Y1 = LineAt, Y2 = LineAt };
            outline = new Path { Stroke = line, StrokeThickness = 1 };
            scale = new Path { Stroke = print, StrokeThickness = 1, Opacity = .55 };
            crosses = new Path { Stroke = paper, StrokeThickness = 1 };
            notch = new Path { Fill = print, Opacity = .55 };
            start = new Rectangle { Width = 58, Height = 3, Fill = accent };
            Canvas.SetTop(start, LineAt - .75);
            blocks = new Path { Fill = print, Opacity = .5 };
            clamps = new Path { Fill = line };
            corners = new Path { Stroke = print, StrokeThickness = 2 };
            stripes = new Path { Fill = accent, Opacity = .55 };
            pointer = new Path { Fill = accent, Data = OverlayLook.Shape([new(-4, 0), new(4, 0), new(0, 6)]) };
            foreach (UIElement part in new UIElement[] { body, crosses, bar, notch, under, start, blocks, outline, clamps, corners, scale, stripes, pointer }) Canvas.Children.Add(part);
        }

        // Which takes no part in how large the panel is.
        public Canvas Canvas { get; } = new();

        /// <param name="strength">0 to 1; less on a panel that is almost transparent.</param>
        public void Paint(bool dark, double opacity, double strength)
        {
            line.Color = OverlayLook.Alpha(OverlayConsole.Line(dark), 255 * strength);
            title.Color = OverlayLook.Alpha(OverlayConsole.Title(dark), 255 * opacity);
            print.Color = OverlayLook.Alpha(OverlayConsole.Print(dark), 255 * strength);
            paper.Color = OverlayLook.Alpha(OverlayConsole.Print(dark), (dark ? 24 : 34) * strength);
        }

        /// <summary>One row is all title, and has no room for the rest.</summary>
        public void SetOneRow(bool on)
        {
            oneRow = on;
            foreach (UIElement part in new UIElement[] { crosses, bar, notch, under, start, blocks, clamps, corners, scale, stripes }) part.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            Fit(size);
        }

        public void MarkPlace(double? now)
        {
            place = now;
            pointer.Visibility = place is null || oneRow ? Visibility.Collapsed : Visibility.Visible;
            if (place is not { } share || size.Width <= 0) return;
            double last = Math.Floor((ScaleTo(size.Width) - Side) / Mark) * Mark;
            Canvas.SetLeft(pointer, Side + .5 + Math.Clamp(share, 0, 1) * Math.Max(0, last));
            Canvas.SetTop(pointer, size.Height - 21);
        }

        private static double ScaleTo(double width) => width - Side - Stripes - 10;

        public void Fit(Size now)
        {
            size = now;
            (double right, double bottom) = (now.Width - .5, now.Height - .5);
            if (right <= Side || bottom <= Side) return;
            MarkPlace(place);
            // Between the title and the buttons, where the window's edge steps back.
            double from = right * .42, to = right - NotchTo;
            bool notched = !oneRow && to - from >= 4 * Notch;
            Point[] top = !notched ? [new(.5, .5), new(right, .5)]
                : [new(.5, .5), new(from, .5), new(from + Notch, .5 + Notch), new(to - Notch, .5 + Notch), new(to, .5), new(right, .5)];
            Point[] all = [.. top, new(right, bottom), new(.5, bottom)];
            body.Data = OverlayLook.Shape(all);
            outline.Data = OverlayLook.Shape(all);
            if (oneRow) return;
            bar.Data = OverlayLook.Shape([.. top, new(right, LineAt), new(.5, LineAt)]);
            under.X2 = now.Width;
            var marks = new GeometryGroup { Children = new GeometryCollection() };
            for (int index = 0; Side + index * Mark <= ScaleTo(now.Width); index++)
            {
                double x = Math.Round(Side + index * Mark) + .5;
                marks.Children.Add(new LineGeometry { StartPoint = new(x, bottom - 6), EndPoint = new(x, bottom - 6 - (index % 10 == 0 ? 7 : 3.5)) });
            }
            scale.Data = marks;
            crosses.Data = OverlayConsole.Crosses(Side + 12.5, LineAt + 23.5, right - 10, bottom - 24);
            double middle = Math.Round((from + to) / 2);
            notch.Data = notched ? Bars(new(middle - 12, 10, 10, 2), new(middle + 2, 10, 10, 2)) : null;
            blocks.Data = Bars([.. Enumerable.Range(0, 3).Select(index => new Rect(now.Width - Side - 4 - index * 8, LineAt + 4, 4, 4))]);
            clamps.Data = Bars([.. new[] { .25, .5, .75 }.SelectMany(part => new[] { 0, now.Width - 4 }.Select(x => new Rect(x, Math.Round(now.Height * part - Clamp / 2), 4, Clamp)))]);
            corners.Data = OverlayConsole.Drawing(FormattableString.Invariant(
                $"M1 {now.Height - Corner}V{now.Height - 1}H{Corner}M{now.Width - 1} {now.Height - Corner}V{now.Height - 1}H{now.Width - Corner}"));
            var slanted = new GeometryGroup { Children = new GeometryCollection() };
            for (int index = 0; index < 7; index++)
            {
                double x = now.Width - Side - Stripes + index * 7, y = now.Height - 14;
                slanted.Children.Add(OverlayLook.Shape([new(x + 5, y), new(x + 8, y), new(x + 3, y + 7), new(x, y + 7)]));
            }
            stripes.Data = slanted;
        }

        private static GeometryGroup Bars(params Rect[] all)
        {
            var bars = new GeometryGroup { Children = new GeometryCollection() };
            foreach (Rect each in all) bars.Children.Add(new RectangleGeometry { Rect = each });
            return bars;
        }
    }
}
