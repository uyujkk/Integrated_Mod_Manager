using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Soft edges for a scrolling area: where more content goes on past an edge, the last few pixels fade out instead of
/// being cut off; an edge the content has reached stays sharp. The content is drawn through a composition mask: the
/// scroller's content presenter is rendered into a visual surface, masked with a gradient and shown on a layer between
/// the content and the scroll bars, so input, focus, scrolling and automation stay with the real controls and the scroll
/// bars are drawn as usual, never faded or flattened. Works for a ScrollViewer and for list controls with one.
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
        if (scroller is null || FindPresenter(scroller) is not { } presenter || VisualTreeHelper.GetParent(presenter) is not Panel panel)
            return false;
        if (Attached.TryGetValue(scroller, out _)) return true;
        Attached.Add(scroller, new Mask(scroller, presenter, panel));
        return true;
    }

    // The template's own presenter, not one inside the content.
    private static ScrollContentPresenter? FindPresenter(DependencyObject parent)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollContentPresenter presenter) return presenter;
            if (child is not ScrollViewer && FindPresenter(child) is { } found) return found;
        }
        return null;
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
        private readonly ScrollContentPresenter _presenter;
        private readonly Grid _layer;
        private readonly CompositionVisualSurface _surface;
        private readonly SpriteVisual _shown;
        private readonly CompositionColorGradientStop _startClear, _startSolid, _endSolid, _endClear;
        private readonly CompositionLinearGradientBrush _gradient;
        private bool _horizontal;

        public Mask(ScrollViewer scroller, ScrollContentPresenter presenter, Panel panel)
        {
            _scroller = scroller;
            _presenter = presenter;
            // A layer in the presenter's cell, drawn after it and before the scroll bars.
            _layer = new Grid { IsHitTestVisible = false, Margin = presenter.Margin };
            Grid.SetRow(_layer, Grid.GetRow(presenter));
            Grid.SetColumn(_layer, Grid.GetColumn(presenter));
            Grid.SetRowSpan(_layer, Grid.GetRowSpan(presenter));
            Grid.SetColumnSpan(_layer, Grid.GetColumnSpan(presenter));
            AutomationProperties.SetAccessibilityView(_layer, AccessibilityView.Raw);
            panel.Children.Insert(panel.Children.IndexOf(presenter) + 1, _layer);

            Visual source = ElementCompositionPreview.GetElementVisual(presenter);
            Compositor compositor = source.Compositor;

            // The content is drawn into a surface of the presenter's size (set in Update)...
            _surface = compositor.CreateVisualSurface();
            _surface.SourceVisual = source;

            // ...multiplied by a gradient that is clear at an edge the content goes on past...
            _gradient = compositor.CreateLinearGradientBrush();
            _gradient.MappingMode = CompositionMappingMode.Absolute;
            _startClear = compositor.CreateColorGradientStop(0, Colors.White);
            _startSolid = compositor.CreateColorGradientStop(0, Colors.White);
            _endSolid = compositor.CreateColorGradientStop(1, Colors.White);
            _endClear = compositor.CreateColorGradientStop(1, Colors.White);
            foreach (CompositionColorGradientStop stop in new[] { _startClear, _startSolid, _endSolid, _endClear }) _gradient.ColorStops.Add(stop);
            CompositionMaskBrush mask = compositor.CreateMaskBrush();
            // Drawn one to one, never stretched or resampled: resampling broke up the thin rounded outlines of controls.
            CompositionSurfaceBrush content = compositor.CreateSurfaceBrush(_surface);
            content.Stretch = CompositionStretch.None;
            content.HorizontalAlignmentRatio = 0;
            content.VerticalAlignmentRatio = 0;
            content.SnapToPixels = true;
            mask.Source = content;
            mask.Mask = _gradient;

            // ...and shown on the layer, while the presenter's own drawing is turned off. Hit testing, focus and automation
            // go by the XAML tree, so the real controls keep working underneath.
            _shown = compositor.CreateSpriteVisual();
            _shown.Brush = mask;
            ElementCompositionPreview.SetElementChildVisual(_layer, _shown);
            source.Opacity = 0;

            scroller.ViewChanged += (_, _) => Update();
            scroller.SizeChanged += (_, _) => Update();
            scroller.LayoutUpdated += (_, _) => Update();
            Update();
        }

        private void Update()
        {
            // The presenter's margin is the scroller's padding; the layer follows it if that changes.
            if (_layer.Margin != _presenter.Margin) _layer.Margin = _presenter.Margin;
            // A whole number of screen pixels: a surface a fraction of a pixel off is resampled when shown, which drew
            // seams into rounded corners.
            double scale = _presenter.XamlRoot?.RasterizationScale ?? 1;
            var size = new Vector2((float)(Math.Ceiling(_presenter.ActualWidth * scale - 0.01) / scale),
                (float)(Math.Ceiling(_presenter.ActualHeight * scale - 0.01) / scale));
            if (_surface.SourceSize != size)
            {
                _surface.SourceSize = size;
                _shown.Size = size;
            }
            _horizontal = _scroller.ScrollableHeight <= 0 && _scroller.ScrollableWidth > 0;
            float length = (float)(_horizontal ? _presenter.ActualWidth : _presenter.ActualHeight);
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
