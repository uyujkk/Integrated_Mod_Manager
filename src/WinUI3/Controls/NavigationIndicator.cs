using System.Diagnostics;
using System.Numerics;
using IntegratedModManager.Core.Layout;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The bar beside the chosen entry of a navigation view, with a movement of its own. Every entry cuts its content off at its
/// edge, so the control's bar, which is moved inside the entries, grows until it is cut off in the old one and comes out
/// again in the new one. This one glides above the whole list and is handed to the new entry when it is there.
/// Each entry gets a bar in the place of the control's, which is clipped away, so size, colour and place stay the theme's.
/// An entry whose template has no such place keeps the control's bar.
/// </summary>
internal sealed class NavigationIndicator
{
    private const string Part = "SelectionIndicator", Own = "GlidingSelectionIndicator";

    private readonly NavigationView _navigation;
    private readonly Func<bool> _reduced;
    private NavigationViewItem? _current;
    private readonly Dictionary<ItemsRepeater, Traveller> _travellers = [];
    private SelectionGlide? _glide;
    private long _glideStarted;

    public NavigationIndicator(NavigationView navigation, Func<bool> reduced)
    {
        _navigation = navigation;
        _reduced = reduced;
        _current = navigation.SelectedItem as NavigationViewItem;
        foreach (NavigationViewItem item in navigation.MenuItems.Concat(navigation.FooterMenuItems).OfType<NavigationViewItem>())
        {
            // A hidden entry has no template yet; it gets its bar with the first size.
            if (BarOf(item) is null) item.SizeChanged += OnFirstSize;
        }
        navigation.SelectionChanged += (_, args) => Choose(args.SelectedItemContainer as NavigationViewItem);
    }

    private void OnFirstSize(object sender, SizeChangedEventArgs e)
    {
        var item = (NavigationViewItem)sender;
        if (BarOf(item) is not null) item.SizeChanged -= OnFirstSize;
    }

    private Rectangle? BarOf(NavigationViewItem item)
    {
        if (MainWindow.FindNamed<Rectangle>(item, Part) is not { } part || VisualTreeHelper.GetParent(part) is not Panel place) return null;
        if (place.Children.OfType<Rectangle>().FirstOrDefault(child => child.Name == Own) is { } known) return known;
        var bar = new Rectangle { Name = Own, Width = part.Width, Height = part.Height, RadiusX = part.RadiusX, RadiusY = part.RadiusY, IsHitTestVisible = false };
        bar.SetBinding(Shape.FillProperty, new Binding { Source = part, Path = new PropertyPath(nameof(Shape.Fill)) });
        place.Children.Add(bar);
        if (MainWindow.FindNamed<Grid>(item, "LayoutRoot") is { } back) back.BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(120) };
        part.Clip = new RectangleGeometry();
        ElementCompositionPreview.SetIsTranslationEnabled(bar, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(bar);
        visual.CenterPoint = new Vector3((float)bar.Width / 2, (float)bar.Height / 2, 0);
        visual.Opacity = ReferenceEquals(item, _current) ? 1 : 0;
        return bar;
    }

    private void Choose(NavigationViewItem? next)
    {
        if (ReferenceEquals(next, _current)) return;
        NavigationViewItem? last = _current;
        _current = next;
        SelectionGlide? running = _glide;
        _glide = null;
        foreach (Traveller traveller in _travellers.Values) traveller.Hide();
        Rectangle? from = last is null ? null : BarOf(last), to = next is null ? null : BarOf(next);
        double? way = from is null || to is null || _reduced() ? null : Way(last!, from, to);
        if (from is not null) Rest(from, 0);
        if (to is null) return;
        Rest(to, 1);
        if (way is not { } distance || distance == 0) return;

        if (ListOf(next!) is not { } list || !ReferenceEquals(list, ListOf(last!)))
        {
            // The entries above and those at the bottom are lists of their own, far apart: the bar goes in one and comes in
            // the other.
            float side = Math.Sign(distance);
            Leave(from!, -side);
            Arrive(to, side);
            return;
        }
        (double start, double length) = (distance, to.Height);
        if (running is not null)
        {
            // Chosen again on the way: on from where the bar is now.
            double progress = SelectionGlide.ProgressAt(Stopwatch.GetElapsedTime(_glideStarted).TotalMilliseconds / SelectionGlide.Milliseconds);
            (start, length) = (distance + running.PositionAt(progress), running.LengthAt(progress));
        }
        var glide = new SelectionGlide(start, length, to.Height);
        if (!_travellers.TryGetValue(list, out Traveller? bar)) _travellers[list] = bar = new Traveller(list);
        bar.Go(to, ((UIElement)VisualTreeHelper.GetParent(to)).TransformToVisual(list).TransformPoint(default), glide);
        Visual waiting = ElementCompositionPreview.GetElementVisual(to);
        waiting.StartAnimation("Opacity", Switch(waiting.Compositor, 0, 1));
        (_glide, _glideStarted) = (glide, Stopwatch.GetTimestamp());
    }

    // From the new bar's place to the old one's, in pixels down; nothing when one of them is not laid out.
    private static double? Way(NavigationViewItem last, Rectangle from, Rectangle to)
    {
        if (last.Visibility != Visibility.Visible || from.ActualHeight <= 0 || to.ActualHeight <= 0) return null;
        return ((UIElement)VisualTreeHelper.GetParent(from)).TransformToVisual((UIElement)VisualTreeHelper.GetParent(to)).TransformPoint(default).Y;
    }

    private static ItemsRepeater? ListOf(DependencyObject item)
    {
        DependencyObject? at = item;
        while (at is not null and not ItemsRepeater) at = VisualTreeHelper.GetParent(at);
        return at as ItemsRepeater;
    }

    // From one value to the other at once, when the glide ends: the bar above the list and the entry's own change over in
    // the same picture, without a call back to this thread.
    private static ScalarKeyFrameAnimation Switch(Compositor compositor, float from, float to)
    {
        ScalarKeyFrameAnimation change = compositor.CreateScalarKeyFrameAnimation();
        change.InsertKeyFrame(0, from);
        change.InsertKeyFrame(0.999f, from);
        change.InsertKeyFrame(1, to);
        change.Duration = TimeSpan.FromMilliseconds(SelectionGlide.Milliseconds);
        return change;
    }

    // The bar on its way, drawn above a list and cut off only where the list scrolls. Its ends stay round at any length.
    private sealed class Traveller
    {
        private const float Room = 120;
        private readonly ShapeVisual _visual;
        private readonly CompositionRoundedRectangleGeometry _shape;
        private readonly CompositionSpriteShape _bar;
        private readonly Compositor _compositor;

        public Traveller(ItemsRepeater list)
        {
            _compositor = ElementCompositionPreview.GetElementVisual(list).Compositor;
            _visual = _compositor.CreateShapeVisual();
            _shape = _compositor.CreateRoundedRectangleGeometry();
            _bar = _compositor.CreateSpriteShape(_shape);
            _visual.Shapes.Add(_bar);
            _visual.Opacity = 0;
            ElementCompositionPreview.SetElementChildVisual(list, _visual);
        }

        public void Hide()
        {
            _visual.StopAnimation("Opacity");
            _visual.Opacity = 0;
        }

        public void Go(Rectangle bar, Windows.Foundation.Point place, SelectionGlide glide)
        {
            var width = (float)bar.Width;
            _visual.Size = new Vector2(width, Room);
            _shape.CornerRadius = new Vector2((float)bar.RadiusX, (float)bar.RadiusY);
            if (bar.Fill is SolidColorBrush { Color: var color } brush)
                _bar.FillBrush = _compositor.CreateColorBrush(Windows.UI.Color.FromArgb((byte)(color.A * brush.Opacity), color.R, color.G, color.B));

            CompositionPropertySet way = _compositor.CreatePropertySet();
            way.InsertScalar("Progress", 0);
            way.InsertScalar("Length", 0);
            ExpressionAnimation length = Following("rest + more * (1 - way.Progress) + 4 * stretch * way.Progress * (1 - way.Progress)");
            length.SetScalarParameter("rest", (float)glide.RestLength);
            length.SetScalarParameter("more", (float)(glide.StartLength - glide.RestLength));
            length.SetScalarParameter("stretch", (float)glide.Stretch);
            way.StartAnimation("Length", length);
            ExpressionAnimation size = Following("Vector2(width, way.Length)"), middle = Following($"Vector2(0, ({Room} - way.Length) / 2)"), offset = Following("Vector3(left, top + start * (1 - way.Progress), 0)");
            size.SetScalarParameter("width", width);
            offset.SetScalarParameter("left", (float)place.X);
            offset.SetScalarParameter("top", (float)(place.Y + glide.RestLength / 2) - Room / 2);
            offset.SetScalarParameter("start", (float)glide.From);
            _shape.StartAnimation("Size", size);
            _shape.StartAnimation("Offset", middle);
            _visual.StartAnimation("Offset", offset);
            ScalarKeyFrameAnimation progress = _compositor.CreateScalarKeyFrameAnimation();
            (float x1, float y1, float x2, float y2) = SelectionGlide.Curve;
            progress.InsertKeyFrame(1, 1, _compositor.CreateCubicBezierEasingFunction(new Vector2(x1, y1), new Vector2(x2, y2)));
            progress.Duration = TimeSpan.FromMilliseconds(SelectionGlide.Milliseconds);
            way.StartAnimation("Progress", progress);
            _visual.StartAnimation("Opacity", Switch(_compositor, 1, 0));

            ExpressionAnimation Following(string expression)
            {
                ExpressionAnimation following = _compositor.CreateExpressionAnimation(expression);
                following.SetReferenceParameter("way", way);
                return following;
            }
        }
    }

    private static void Leave(Rectangle bar, float side) => Run(bar, 0, 140, 0, (1, 0), (0, side * 8), (1, 0.4f));

    private static void Arrive(Rectangle bar, float side) => Run(bar, 1, 280, 50, (0, 1), (side * 10, 0), (0.4f, 1));

    private static void Run(Rectangle bar, float end, int milliseconds, int delay, (float From, float To) opacity, (float From, float To) place, (float From, float To) length)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(bar);
        Compositor compositor = visual.Compositor;
        CompositionEasingFunction ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.22f, 0.61f), new Vector2(0.36f, 1f));
        visual.Opacity = end;
        foreach ((string property, (float from, float to)) in new[] { ("Opacity", opacity), ("Translation.Y", place), ("Scale.Y", length) })
        {
            ScalarKeyFrameAnimation animation = compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(0, from);
            animation.InsertKeyFrame(1, to, ease);
            animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
            animation.DelayTime = TimeSpan.FromMilliseconds(delay);
            animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            visual.StartAnimation(property, animation);
        }
    }

    private static void Rest(Rectangle bar, float opacity)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(bar);
        foreach (string property in new[] { "Opacity", "Translation.Y", "Scale.Y" }) visual.StopAnimation(property);
        visual.Opacity = opacity;
        visual.Scale = Vector3.One;
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }
}
