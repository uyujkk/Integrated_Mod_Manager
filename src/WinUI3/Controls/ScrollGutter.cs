using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Room for a scroll bar. WinUI draws it over the content, 12 wide once it is pointed at, so without room of its own it
/// covers what is at the edge: the last button of a row, or the lower part of a row that scrolls sideways.
/// </summary>
internal static class ScrollGutter
{
    /// <summary>The bar and a small gap. Pages that wrap keep it always: room that came and went would wrap the text anew.</summary>
    public const double Width = 14;

    private const double Bar = 12;

    /// <summary>As a ScrollViewer's or a list's padding, which the bar is outside of.</summary>
    public static Thickness Right => new(0, 0, Width, 0);

    /// <summary>Lists with rows of a fixed height give up the room only while they scroll.</summary>
    public static void Attach(params ListViewBase[] lists)
    {
        foreach (ListViewBase list in lists)
        {
            if (!TryAttach(list)) list.SizeChanged += OnFirstSize;
        }
    }

    /// <summary>A row that scrolls sideways gets the room under its content while it does.</summary>
    public static void AttachRow(ScrollViewer row)
    {
        void Update()
        {
            if (row.Content is FrameworkElement content)
                content.Margin = new Thickness(0, 0, 0, row.ScrollableWidth > 0 ? Bar : 0);
        }
        row.RegisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty, (_, _) => Update());
        Update();
    }

    /// <summary>The mouse wheel slides the row while there is more in that direction; then it moves the page around it.</summary>
    public static void SlideWithWheel(ScrollViewer row) => row.PointerWheelChanged += (_, e) =>
    {
        int turn = e.GetCurrentPoint(row).Properties.MouseWheelDelta;
        double to = Math.Clamp(row.HorizontalOffset - turn, 0, row.ScrollableWidth);
        if (Math.Abs(to - row.HorizontalOffset) < .5) return;
        row.ChangeView(to, null, null);
        e.Handled = true;
    };

    private static void OnFirstSize(object sender, SizeChangedEventArgs e)
    {
        var list = (ListViewBase)sender;
        if (TryAttach(list)) list.SizeChanged -= OnFirstSize;
    }

    private static bool TryAttach(ListViewBase list)
    {
        if (FindScroller(list) is not { } scroller) return false;
        Thickness own = list.Padding;
        void Update() => list.Padding = scroller.ScrollableHeight > 0 ? own with { Right = own.Right + Bar } : own;
        scroller.RegisterPropertyChangedCallback(ScrollViewer.ScrollableHeightProperty, (_, _) => Update());
        Update();
        return true;
    }

    private static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (int index = 0, count = VisualTreeHelper.GetChildrenCount(parent); index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollViewer scroller) return scroller;
            if (FindScroller(child) is { } found) return found;
        }
        return null;
    }
}
