using IntegratedModManager.Core.Layout;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The colours, corners and edges of the overlay, its ball and the wheel in the chosen style (OV-38). The brushes are shared:
/// painting them again recolours everything that is open. In high contrast there is no style, only plain areas.
/// </summary>
internal sealed class OverlayLook
{
    private readonly GradientStop _elementTop = new() { Offset = 0 }, _elementBottom = new() { Offset = 1 };
    private readonly GradientStop _chosenFrom = new() { Offset = 0 }, _chosenTo = new() { Offset = 1 };
    private readonly SolidColorBrush _plainElement = new(), _edge = new(), _accent = new(), _onAccent = new(), _sunk = new();
    // The heavy style's block and name of what is chosen.
    private readonly SolidColorBrush _block = new(), _marked = new();
    private readonly double _controlCorner;

    /// <param name="style">Null in high contrast.</param>
    public OverlayLook(OverlayStyle? style)
    {
        Style = style;
        _controlCorner = style switch
        {
            OverlayStyle.Industrial or OverlayStyle.Heavy => 0,
            OverlayStyle.Glass => 8,
            OverlayStyle.Refined => 6,
            _ => ((CornerRadius)Application.Current.Resources["ControlCornerRadius"]).TopLeft
        };
        ElementBrush = style is OverlayStyle.Refined ? Gradient(_elementTop, _elementBottom, down: true) : _plainElement;
        ChosenBrush = Gradient(_chosenFrom, _chosenTo, down: style is not (OverlayStyle.Industrial or OverlayStyle.Heavy));
        var secondary = (Style)Application.Current.Resources["SecondaryButtonStyle"];
        ButtonStyle = secondary;
        if (style is null) return;
        ButtonStyle = new Style(typeof(Button)) { BasedOn = secondary };
        ButtonStyle.Setters.Add(new Setter(Control.CornerRadiusProperty, Corner));
        ButtonStyle.Setters.Add(new Setter(Control.BorderBrushProperty, _edge));
        ButtonStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(style is OverlayStyle.Industrial ? 0 : 1)));
    }

    public OverlayStyle? Style { get; }

    /// <summary>The backing of buttons, rows and labels; its opacity is the user's.</summary>
    public Brush ElementBrush { get; }

    public SolidColorBrush HoverBrush { get; } = new();

    /// <summary>The backing of the row that is chosen.</summary>
    public Brush ChosenBrush { get; }

    public Brush AccentBrush => _accent;

    /// <summary>The heavy style's block behind what is chosen and behind a tab that is not.</summary>
    public Brush BlockBrush => _block;

    /// <summary>The name of a chosen row, which only the heavy style colours.</summary>
    public Brush? MarkedBrush => Style is OverlayStyle.Heavy ? _marked : null;

    public Brush EdgeBrush => _edge;

    /// <summary>The overlay's buttons; the app's secondary button in high contrast.</summary>
    public Style ButtonStyle { get; }

    public CornerRadius Corner => new(_controlCorner);

    public CornerRadius PictureCorner => new(Style switch { OverlayStyle.Industrial or OverlayStyle.Heavy => 0, OverlayStyle.Glass => 6, _ => 4 });

    /// <param name="lightBacking">The text is dark, so what is behind it has to be light, whatever the theme is.</param>
    public void PaintElements(bool dark, bool lightBacking, int elementOpacity)
    {
        byte alpha = OverlayAppearancePolicy.ElementAlpha(elementOpacity), hoverAlpha = OverlayAppearancePolicy.HoverAlpha(elementOpacity);
        (Color top, Color bottom, Color hover) = (Style, lightBacking) switch
        {
            (OverlayStyle.Industrial, false) => (Rgb(47, 48, 51), Rgb(47, 48, 51), Rgb(74, 75, 79)),
            (OverlayStyle.Industrial, true) => (Rgb(250, 250, 251), Rgb(250, 250, 251), Rgb(214, 215, 218)),
            (OverlayStyle.Glass, false) => (Rgb(92, 102, 118), Rgb(92, 102, 118), Rgb(122, 134, 152)),
            (OverlayStyle.Glass, true) => (Rgb(255, 255, 255), Rgb(255, 255, 255), Rgb(226, 233, 242)),
            (OverlayStyle.Refined, false) => (Rgb(68, 76, 94), Rgb(43, 48, 59), Rgb(84, 94, 116)),
            (OverlayStyle.Refined, true) => (Rgb(255, 255, 255), Rgb(238, 242, 248), Rgb(222, 229, 240)),
            (OverlayStyle.Heavy, false) => (Rgb(22, 33, 31), Rgb(22, 33, 31), Rgb(52, 80, 78)),
            (OverlayStyle.Heavy, true) => (Rgb(244, 248, 247), Rgb(244, 248, 247), Rgb(204, 221, 217)),
            (_, false) => (Rgb(45, 45, 55), Rgb(45, 45, 55), Rgb(68, 68, 78)),
            _ => (Rgb(235, 235, 235), Rgb(235, 235, 235), Rgb(215, 215, 215))
        };
        // Glass is seen through its buttons too.
        if (Style is OverlayStyle.Glass) (alpha, hoverAlpha) = ((byte)(alpha * .55), (byte)Math.Max(hoverAlpha * .7, 96));
        _elementTop.Color = _plainElement.Color = Alpha(top, alpha);
        _elementBottom.Color = Alpha(bottom, alpha);
        HoverBrush.Color = Alpha(hover, hoverAlpha);
        Color accent = Accent(dark);
        _accent.Color = accent;
        _onAccent.Color = OnAccent(dark);
        (double from, double to) = Style switch { OverlayStyle.Industrial => (.34, .06), OverlayStyle.Heavy => (.12, .12), _ => (.36, .2) };
        byte chosenAlpha = Math.Max(alpha, (byte)150);
        _chosenFrom.Color = Alpha(Mix(top, accent, from), chosenAlpha);
        _chosenTo.Color = Alpha(Mix(bottom, accent, to), chosenAlpha);
        _edge.Color = Edge(lightBacking);
        _sunk.Color = Alpha(lightBacking ? Rgb(228, 236, 234) : Rgb(13, 22, 21), alpha);
        _block.Color = Alpha(OverlayConsole.Block(!lightBacking), chosenAlpha);
        _marked.Color = OverlayConsole.Marked(!lightBacking);
    }

    /// <summary>Marks a row's button as chosen or not; the industrial look has a bar at the left instead of an outline.</summary>
    public void MarkRow(Button row, bool chosen)
    {
        if (Style is null)
        {
            row.BorderThickness = new Thickness(chosen ? 2 : 1);
            return;
        }
        if (Style is OverlayStyle.Heavy)
        {
            row.Background = chosen ? _block : _sunk;
            row.BorderThickness = chosen ? new Thickness(4, 0, 4, 0) : new Thickness(1);
            if (!chosen) return;
            row.BorderBrush = AccentBrush;
            row.Padding = new Thickness(Math.Max(0, row.Padding.Left - 3), row.Padding.Top + 1, Math.Max(0, row.Padding.Right - 3), row.Padding.Bottom + 1);
            return;
        }
        if (Style is OverlayStyle.Industrial) row.BorderThickness = new Thickness(chosen ? 4 : 2, 0, 0, 0);
        if (!chosen) return;
        // The row's content stays where it is as its edge gets wider.
        Thickness padding = row.Padding;
        if (Style is OverlayStyle.Industrial) row.Padding = padding with { Left = Math.Max(0, padding.Left - 2) };
        else
        {
            row.BorderThickness = new Thickness(2);
            row.Padding = new Thickness(Math.Max(0, padding.Left - 1), Math.Max(0, padding.Top - 1), Math.Max(0, padding.Right - 1), Math.Max(0, padding.Bottom - 1));
        }
        row.BorderBrush = AccentBrush;
        row.Background = ChosenBrush;
    }

    /// <summary>What the controls inside an element take from the look, by the names WinUI's own templates use.</summary>
    public void ApplyTo(FrameworkElement root, Brush text)
    {
        ResourceDictionary resources = root.Resources;
        void Set(object value, params string[] keys)
        {
            foreach (string key in keys) resources[key] = value;
        }
        foreach (string control in new[] { "Button", "ToggleButton", "ComboBox" })
        {
            Set(ElementBrush, control + "Background", control + "BackgroundDisabled");
            Set(HoverBrush, control + "BackgroundPointerOver", control + "BackgroundPressed");
        }
        Set(text, "ComboBoxPlaceHolderForeground");
        Set(HoverBrush, "ComboBoxBackgroundFocused");
        Set(ElementBrush, "ComboBoxBackgroundUnfocused");
        if (Style is null) return;

        Set(Corner, "ControlCornerRadius");
        foreach (string control in new[] { "Button", "ToggleButton", "ComboBox", "SplitButton" })
        {
            Set(_edge, control + "BorderBrush", control + "BorderBrushDisabled");
            Set(_accent, control + "BorderBrushPointerOver", control + "BorderBrushPressed");
        }
        // The search box keeps its colours while it is typed in: its own ones are the app's.
        Set(ElementBrush, "SplitButtonBackground", "SplitButtonBackgroundDisabled", "TextControlBackground", "TextControlBackgroundFocused");
        Set(HoverBrush, "SplitButtonBackgroundPointerOver", "SplitButtonBackgroundPressed", "TextControlBackgroundPointerOver");
        Set(_edge, "SplitButtonBorderBrushDivider", "TextControlBorderBrush");
        Set(_accent, "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused", "SelectorBarItemPillFill",
            "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPressed",
            "ToggleButtonBorderBrushChecked", "ToggleButtonBorderBrushCheckedPointerOver", "ToggleButtonBorderBrushCheckedPressed",
            "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed",
            "ToggleSwitchStrokeOn", "ToggleSwitchStrokeOnPointerOver", "ToggleSwitchStrokeOnPressed");
        Set(_onAccent, "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver", "ToggleButtonForegroundCheckedPressed",
            "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed");
        if (Style is not (OverlayStyle.Industrial or OverlayStyle.Heavy)) return;
        Set(_accent, "SelectorBarItemBackgroundSelected", "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
            "AccentButtonBorderBrush", "AccentButtonBorderBrushPointerOver", "AccentButtonBorderBrushPressed");
        Set(_onAccent, "SelectorBarItemForegroundSelected", "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed");
    }

    /// <summary>The style's own yellow or pale gold, else the user's Windows accent in the shade Windows uses on that theme.</summary>
    public Color Accent(bool dark) => Style is OverlayStyle.Industrial ? dark ? Rgb(247, 233, 46) : Rgb(236, 205, 0)
        : Style is OverlayStyle.Heavy ? dark ? Rgb(238, 205, 156) : Rgb(152, 92, 26)
        : Style is null && Application.Current.Resources["AccentFillColorDefaultBrush"] is SolidColorBrush system ? system.Color
        : new Windows.UI.ViewManagement.UISettings().GetColorValue(dark ? Windows.UI.ViewManagement.UIColorType.AccentLight2 : Windows.UI.ViewManagement.UIColorType.AccentDark1);

    /// <summary>Text on the accent.</summary>
    public Color OnAccent(bool dark) => dark || Style is OverlayStyle.Industrial ? Rgb(20, 20, 20) : Rgb(255, 255, 255);

    private Color Edge(bool light) => Style switch
    {
        OverlayStyle.Industrial => light ? Color.FromArgb(110, 0, 0, 0) : Color.FromArgb(82, 255, 255, 255),
        OverlayStyle.Glass => light ? Color.FromArgb(44, 0, 0, 0) : Color.FromArgb(40, 255, 255, 255),
        OverlayStyle.Heavy => light ? Rgb(142, 157, 154) : Rgb(74, 88, 85),
        _ => light ? Color.FromArgb(28, 0, 0, 0) : Color.FromArgb(30, 255, 255, 255)
    };

    /// <summary>The panel from top to bottom, without its opacity.</summary>
    public (Color Top, Color Bottom) Panel(bool dark) => (Style, dark) switch
    {
        (OverlayStyle.Industrial, true) => (Rgb(31, 32, 35), Rgb(16, 17, 18)),
        (OverlayStyle.Industrial, false) => (Rgb(241, 242, 243), Rgb(222, 223, 226)),
        (OverlayStyle.Glass, true) => (Rgb(58, 66, 78), Rgb(24, 28, 36)),
        (OverlayStyle.Glass, false) => (Rgb(250, 252, 255), Rgb(226, 233, 242)),
        (OverlayStyle.Heavy, true) => (Rgb(13, 24, 25), Rgb(9, 16, 17)),
        (OverlayStyle.Heavy, false) => (Rgb(238, 243, 242), Rgb(219, 227, 225)),
        (_, true) => (Rgb(55, 63, 81), Rgb(23, 26, 33)),
        _ => (Rgb(252, 253, 255), Rgb(226, 231, 240))
    };

    public static Color Rgb(byte red, byte green, byte blue) => Color.FromArgb(255, red, green, blue);

    public static Color Alpha(Color color, double alpha) => Color.FromArgb((byte)Math.Clamp(Math.Round(alpha), 0, 255), color.R, color.G, color.B);

    public static Color Mix(Color from, Color to, double part)
    {
        byte Between(byte a, byte b) => (byte)Math.Round(a + (b - a) * part);
        return Color.FromArgb(255, Between(from.R, to.R), Between(from.G, to.G), Between(from.B, to.B));
    }

    public static LinearGradientBrush Gradient(GradientStop first, GradientStop last, bool down) => new()
    {
        StartPoint = new Point(0, 0), EndPoint = down ? new Point(0, 1) : new Point(1, 0), GradientStops = { first, last }
    };

    public static LinearGradientBrush Gradient(Color first, Color last) =>
        Gradient(new GradientStop { Color = first, Offset = 0 }, new GradientStop { Color = last, Offset = 1 }, down: true);

    /// <summary>A rectangle without its top right and bottom left corner.</summary>
    public static PathGeometry CutCorners(double width, double height, double cut, double inset = 0)
    {
        double left = inset, top = inset, right = Math.Max(inset, width - inset), bottom = Math.Max(inset, height - inset);
        cut = Math.Min(cut, Math.Min(right - left, bottom - top));
        return Shape([new(left, top), new(right - cut, top), new(right, top + cut), new(right, bottom), new(left + cut, bottom), new(left, bottom - cut)]);
    }

    public static PathGeometry Shape(IReadOnlyList<Point> points)
    {
        var segments = new PathSegmentCollection();
        foreach (Point point in points.Skip(1)) segments.Add(new LineSegment { Point = point });
        return new PathGeometry { Figures = new PathFigureCollection { new PathFigure { StartPoint = points[0], IsClosed = true, Segments = segments } } };
    }

    /// <summary>A part of a circle, in degrees clockwise from the top.</summary>
    public static PathGeometry Arc(double x, double y, double radius, double from, double to)
    {
        Point At(double degrees) => new(x + radius * Math.Sin(degrees * Math.PI / 180), y - radius * Math.Cos(degrees * Math.PI / 180));
        var arc = new ArcSegment { Point = At(to), Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise, IsLargeArc = to - from > 180 };
        return new PathGeometry { Figures = new PathFigureCollection { new PathFigure { StartPoint = At(from), Segments = new PathSegmentCollection { arc } } } };
    }

    /// <summary>
    /// A soft light around a rectangle of this size, to lie behind it. The light is on a canvas inside the one returned:
    /// an element whose visual was handed out refuses an opacity transition, which the wheel sets on what it lights up.
    /// </summary>
    public static Canvas Glow(double width, double height, Color color)
    {
        var host = new Canvas { Width = width, Height = height, IsHitTestVisible = false };
        Compositor compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        DropShadow shadow = compositor.CreateDropShadow();
        shadow.BlurRadius = 18;
        shadow.Color = color;
        shadow.Opacity = .65f;
        SpriteVisual visual = compositor.CreateSpriteVisual();
        visual.Size = new System.Numerics.Vector2((float)width, (float)height);
        visual.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(host, visual);
        return new Canvas { Width = width, Height = height, IsHitTestVisible = false, Children = { host } };
    }
}
