using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Soft edges for a scrolling area: where more content goes on past an edge, the last few pixels fade out instead of
/// being cut off; an edge the content has reached stays sharp. The area is drawn through a composition mask: its own
/// template root is rendered into a visual surface, masked with a gradient and shown in its place, so input, focus,
/// scrolling and automation stay with the real controls. Works for a ScrollViewer and for list controls with one.
/// </summary>
internal static class EdgeFade
{
    /// <summary>How far content fades out at an edge it continues past.</summary>
    public const float FadeLength = 28;

    // One mask per scroller for its whole life; a list's content unloading and loading again keeps it.
    private static readonly ConditionalWeakTable<ScrollViewer, object> Attached = [];

    /// <summary>
    /// Gives each ScrollViewer, or each list control's own ScrollViewer, soft edges. Elements that are not drawn yet
    /// (collapsed, or their template not applied) get them the first time they are laid out.
    /// </summary>
    public static void Attach(params FrameworkElement[] elements)
    {
        foreach (FrameworkElement element in elements)
        {
            if (!TryAttach(element)) element.SizeChanged += OnFirstSize;
        }
    }

    private static void OnFirstSize(object sender, SizeChangedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if (TryAttach(element)) element.SizeChanged -= OnFirstSize;
    }

    private static bool TryAttach(FrameworkElement element)
    {
        ScrollViewer? scroller = element as ScrollViewer ?? FindScrollViewer(element);
        if (scroller is null || VisualTreeHelper.GetChildrenCount(scroller) == 0 || VisualTreeHelper.GetChild(scroller, 0) is not UIElement root)
            return false;
        if (Attached.TryGetValue(scroller, out _)) return true;
        Attached.Add(scroller, new Mask(scroller, root));
        return true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollViewer scroller) return scroller;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }

    private sealed class Mask
    {
        private readonly ScrollViewer _scroller;
        private readonly CompositionColorGradientStop _startClear, _startSolid, _endSolid, _endClear;
        private readonly CompositionLinearGradientBrush _gradient;
        private bool _horizontal;

        public Mask(ScrollViewer scroller, UIElement root)
        {
            _scroller = scroller;
            Visual source = ElementCompositionPreview.GetElementVisual(root);
            Compositor compositor = source.Compositor;
            Visual host = ElementCompositionPreview.GetElementVisual(scroller);

            // The template root is drawn into a surface of the scroller's size...
            CompositionVisualSurface surface = compositor.CreateVisualSurface();
            surface.SourceVisual = source;
            ExpressionAnimation size = compositor.CreateExpressionAnimation("host.Size");
            size.SetReferenceParameter("host", host);
            surface.StartAnimation(nameof(CompositionVisualSurface.SourceSize), size);

            // ...multiplied by a gradient that is clear at an edge the content goes on past...
            _gradient = compositor.CreateLinearGradientBrush();
            _gradient.MappingMode = CompositionMappingMode.Absolute;
            _startClear = compositor.CreateColorGradientStop(0, Colors.White);
            _startSolid = compositor.CreateColorGradientStop(0, Colors.White);
            _endSolid = compositor.CreateColorGradientStop(1, Colors.White);
            _endClear = compositor.CreateColorGradientStop(1, Colors.White);
            foreach (CompositionColorGradientStop stop in new[] { _startClear, _startSolid, _endSolid, _endClear }) _gradient.ColorStops.Add(stop);
            CompositionMaskBrush mask = compositor.CreateMaskBrush();
            mask.Source = compositor.CreateSurfaceBrush(surface);
            mask.Mask = _gradient;

            // ...and shown on top of the scroller, whose own drawing is turned off. Hit testing, focus and automation go
            // by the XAML tree, so the real controls keep working underneath.
            SpriteVisual shown = compositor.CreateSpriteVisual();
            shown.Brush = mask;
            shown.StartAnimation(nameof(Visual.Size), size);
            ElementCompositionPreview.SetElementChildVisual(scroller, shown);
            source.Opacity = 0;

            scroller.ViewChanged += (_, _) => Update();
            scroller.SizeChanged += (_, _) => Update();
            scroller.LayoutUpdated += (_, _) => Update();
            Update();
        }

        private void Update()
        {
            _horizontal = _scroller.ScrollableHeight <= 0 && _scroller.ScrollableWidth > 0;
            float length = (float)(_horizontal ? _scroller.ActualWidth : _scroller.ActualHeight);
            if (length <= 0) return;
            double offset = _horizontal ? _scroller.HorizontalOffset : _scroller.VerticalOffset;
            double scrollable = _horizontal ? _scroller.ScrollableWidth : _scroller.ScrollableHeight;
            bool fadeStart = offset > 0.5, fadeEnd = offset < scrollable - 0.5;
            float fade = Math.Min(FadeLength, length / 4) / length;
            _gradient.StartPoint = Vector2.Zero;
            _gradient.EndPoint = _horizontal ? new Vector2(length, 0) : new Vector2(0, length);
            _startClear.Color = fadeStart ? Colors.Transparent : Colors.White;
            _startSolid.Offset = fade;
            _endSolid.Offset = 1 - fade;
            _endClear.Color = fadeEnd ? Colors.Transparent : Colors.White;
        }
    }
}
