using System.Runtime.InteropServices;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Presets;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace ModFolderCopier.WinUI;

internal sealed record RegionSelection(PixelRect Area, bool LockSize, bool UseAsDefault);
internal sealed record RegionSelectionText(string Hint, string LockSize, string UseAsDefault, string Capture, string Cancel);

/// <summary>A separate, non-activating desktop overlay; independent of main-window minimization.</summary>
internal sealed class ShortcutOverlayWindow : Window
{
    public const int MinimumOpacity = ShortcutPageViewModel.MinimumOverlayOpacity;
    // The title bar is the panel's own (40 DIP): drag area, Mod name, status dot, menu and close. The height follows the
    // content up to DefaultHeight; MinimumHeight keeps the title and one row visible.
    public const int TitleRowHeight = 40;
    private const int FadeMilliseconds = 90, MoveMilliseconds = 220;
    private readonly nint handle;
    private readonly SubclassProc callback;
    private bool keyboardInputEnabled;
    private bool hiddenForCapture;
    private readonly Grid rootGrid;
    private readonly UIElement panelContent;
    private readonly FrameworkElement titleBar;
    private readonly Func<IEnumerable<FrameworkElement>> titleBarControls;
    private double contentHeight;
    // The tallest the user made the panel (DIP); its content decides the height up to this.
    private double maxHeight = OverlayLayoutPolicy.DefaultMaxHeight;
    private bool sizing, resized;
    // One row only (OV-09). Going back to the whole panel near the bottom of the screen moves it up; the row's own place
    // is kept until the user moves the panel, so the row comes back to where it was.
    private bool toolbar;
    private int? toolbarTop;
    // While the slots show pictures the panel may be wider than the user made it: its own width (pixels), and how far
    // its own left edge is from the widened one, so moving it remembers its own place and size.
    private int? ownWidth;
    private int ownOffset;
    private readonly Brush textBrush;
    // The style's panel behind the title bar and content, and the blurred game behind it (OV-38); none in high contrast.
    private readonly OverlayLook look;
    private readonly OverlayPanelSkin? skin;
    private readonly OverlayGlassBackdrop? glass;
    private FrameworkElement? activeLayer;
    private RectInt32 boundsBeforeLayer;
    // Only the background carries the opacity; text and buttons stay fully opaque.
    private readonly SolidColorBrush background = new();
    // The panel's base colour in the app's theme (the AppElevatedBackgroundBrush token); the opacity is the user's.
    private Color baseColor;
    private bool dark;
    private int opacityPercent = 100;

    /// <param name="titleBar">The panel's title bar; the window makes it the drag area.</param>
    /// <param name="titleBarControls">The buttons in the title bar, which stay clickable instead of dragging.</param>
    /// <param name="placements">Where it was on each display, last used first (OverlayLayoutPolicy).</param>
    public ShortcutOverlayWindow(UIElement content, FrameworkElement titleBar, Func<IEnumerable<FrameworkElement>> titleBarControls,
        Brush textBrush, OverlayLook look, string title, Func<IReadOnlyList<OverlayPlacement>> placements, Func<nint> gameWindow,
        ElementTheme theme, Color themeBackground, bool toolbar)
    {
        this.toolbar = toolbar;
        this.placements = placements;
        this.gameWindow = gameWindow;
        // Keep the "IMM · " prefix in every language: it identifies the overlay in window lists.
        Title = "IMM · " + title;
        this.look = look;
        if (look.Style is OverlayStyle.Glass && OverlayGlassBackdrop.IsAvailable) glass = new OverlayGlassBackdrop();
        SystemBackdrop = glass is null ? new TransparentBackdrop() : glass;
        // No system caption: the panel draws its own title bar, whose close button hides the panel (with the hotkey
        // in its tooltip) instead of destroying it. A style draws from the window's first line on, which extending would keep.
        ExtendsContentIntoTitleBar = look.Style is null;
        titleBar.Height = TitleRowHeight;
        this.titleBar = titleBar;
        this.titleBarControls = titleBarControls;
        this.textBrush = textBrush;
        panelContent = content;
        dark = theme == ElementTheme.Dark;
        baseColor = themeBackground;
        background.Color = themeBackground;
        rootGrid = new Grid { Background = background, RequestedTheme = theme };
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow((FrameworkElement)content, 1);
        if (look.Style is not null)
        {
            // Glass fills the window up to its corners, which only Windows 11 rounds.
            skin = new OverlayPanelSkin(look, glass is null || RoundsWindows ? 8 : 0);
            skin.SetOneRow(toolbar);
            Grid.SetRowSpan(skin.Root, 2);
            rootGrid.Children.Add(skin.Root);
        }
        rootGrid.Children.Add(titleBar);
        rootGrid.Children.Add(content);
        // The window itself is dark in every theme, the panel in it has the app's: under a light one the system fills the
        // window with white first, and only black leaves the game to be seen through the background.
        Content = new Grid { RequestedTheme = ElementTheme.Dark, Children = { rootGrid } };
        handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        titleBar.SizeChanged += (_, _) => UpdateDragRegions();
        rootGrid.LayoutUpdated += (_, _) => UpdateDragRegions();
        MakeTransparent(this, handle);
        if (glass is not null)
            glass.BlursChanged += () =>
            {
                if (closed) return;
                SetBackgroundOpacity(opacityPercent);
                PaintFrame();
            };
        PaintFrame();
        // Caption buttons are drawn by the system over the content; keep them on the panel's colour.
        AppWindowTitleBar bar = AppWindow.TitleBar;
        bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Color.FromArgb(0, 0, 0, 0);
        bar.ButtonForegroundColor = bar.ButtonInactiveForegroundColor = Color.FromArgb(255, 230, 230, 230);
        bar.ButtonHoverBackgroundColor = Color.FromArgb(60, 255, 255, 255);
        bar.ButtonHoverForegroundColor = Color.FromArgb(255, 255, 255, 255);
        bar.ButtonPressedBackgroundColor = Color.FromArgb(90, 255, 255, 255);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.SetBorderAndTitleBar(true, false);
        }
        // Keep pointer interaction without taking keyboard focus from the game.
        // Expose the independent panel in window switching, while retaining no-activation clicks.
        SetWindowLongPtr(handle, -20, (GetWindowLongPtr(handle, -20) & ~(nint)0x80) | (nint)0x08040000);
        callback = OnMessage;
        if (!SetWindowSubclass(handle, callback, 79, 0)) throw new InvalidOperationException("Overlay window setup failed.");
        Closed += (_, _) =>
        {
            closed = true;
            RemoveWindowSubclass(handle, callback, 79);
        };
        // The frame is measured again, now with this window's own answer below.
        SetWindowPos(handle, 0, 0, 0, 0, 0, 0x0037); // No move, size, order or activation.
        // Where it was on a display that is still connected, else the top right of the game's display or the primary one.
        IReadOnlyList<ConnectedDisplay> displays = Displays();
        var (bounds, savedMaxHeight, _) = OverlayLayoutPolicy.Restore(placements(), displays.Select(display => display.Display).ToArray(), FallbackFor(displays),
            toolbar ? OverlayLayoutPolicy.ToolbarHeight : null);
        maxHeight = savedMaxHeight;
        AppWindow.MoveAndResize(new RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height));
    }

    // The frame around the content is not drawn by the system, and shows what is behind the window. Only glass needs the
    // system's, which rounds what is blurred behind it, as long as there is a blur.
    private bool OwnFrame => skin is not null && (glass is not { Blurs: true } || !RoundsWindows);

    // A style draws its own edge, so the system draws none. In the system's frame the window's first line has a title bar's
    // colour, even with nothing left of the title bar: it takes the panel's.
    private void PaintFrame()
    {
        if (skin is null) return;
        DwmSetWindowAttribute(handle, 2, OwnFrame ? 1u : 0u, 4); // DWMWA_NCRENDERING_POLICY: DWMNCRP_DISABLED, DWMNCRP_USEWINDOWSTYLE
        DwmSetWindowAttribute(handle, 34, 0xFFFFFFFE, 4); // DWMWA_BORDER_COLOR, DWMWA_COLOR_NONE
        DwmSetWindowAttribute(handle, 33, OwnFrame ? 1u : 2u, 4); // DWMWA_WINDOW_CORNER_PREFERENCE
        DwmSetWindowAttribute(handle, 35, (uint)(baseColor.R | baseColor.G << 8 | baseColor.B << 16), 4); // DWMWA_CAPTION_COLOR
        if (OwnFrame && ball is null) ClearFrame();
    }

    // Without the system's drawing the frame around the content, where the window is resized, is painted the old way, in white.
    // Black shows what is behind the window, as in the content.
    private void ClearFrame()
    {
        if (!GetWindowRect(handle, out Rect window) || CharacterScreenCapture.ClientScreenRect(handle) is not { } client) return;
        nint dc = GetWindowDC(handle);
        if (dc == 0) return;
        int left = client.X - window.Left, top = client.Y - window.Top;
        ExcludeClipRect(dc, left, top, left + client.Width, top + client.Height);
        FillRect(dc, new Rect { Right = window.Right - window.Left, Bottom = window.Bottom - window.Top }, GetStockObject(4)); // BLACK_BRUSH
        ReleaseDC(handle, dc);
    }

    private static bool RoundsWindows => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    /// <summary>What the content does not cover shows the game or the desktop; also for the wheel (OV-37).</summary>
    internal static void MakeTransparent(Window window, nint handle)
    {
        window.SystemBackdrop ??= new TransparentBackdrop();
        // Without this DWM composes transparent pixels over black. An empty blur region makes DWM
        // honour per-pixel alpha without blurring (verified: 10% background shows the desktop, text stays opaque).
        nint region = CreateRectRgn(-2, -2, -1, -1);
        DwmEnableBlurBehindWindow(handle, new BlurBehind { Flags = 3, Enable = true, Region = region });
        DeleteObject(region);
    }

    /// <summary>The display a point on the screen is on, else the nearest.</summary>
    internal static OverlayDisplay DisplayAt(int x, int y)
        => OverlayLayoutPolicy.DisplayOf(Displays().Select(display => display.Display).ToArray(), new WindowRect(x, y, 1, 1))
            ?? throw new InvalidOperationException("No display is connected.");

    private readonly Func<IReadOnlyList<OverlayPlacement>> placements;
    private readonly Func<nint> gameWindow;

    // With no saved display connected: the game's display (the chosen window), else the primary one (OV-11).
    private OverlayDisplay FallbackFor(IReadOnlyList<ConnectedDisplay> displays)
    {
        OverlayDisplay primary = displays.FirstOrDefault(display => display.IsPrimary)?.Display ?? Fallback();
        nint game = gameWindow();
        WindowRect? bounds = game != 0 && IsWindow(game) && GetWindowRect(game, out Rect rect)
            ? new WindowRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top) : null;
        return OverlayLayoutPolicy.FallbackDisplay(displays.Select(display => display.Display).ToArray(), bounds, primary);
    }

    /// <summary>
    /// Moves the panel back onto a connected display when its own was unplugged or its work area shrank (OV-11), so the
    /// title bar and its close button can be reached. A panel wholly inside a work area stays where the user put it.
    /// </summary>
    public void KeepReachable()
    {
        if (closed) return;
        IReadOnlyList<ConnectedDisplay> displays = Displays();
        if (displays.Count == 0) return;
        if (ball is not null)
        {
            PutBall(OverlayLayoutPolicy.BallBounds([], displays.Select(display => display.Display).ToArray(), ballPlace, ballPlace.Width, ballPlace.Height));
            return;
        }
        if (OverlayLayoutPolicy.KeepReachable(CurrentBounds(), displays.Select(display => display.Display).ToArray(), placements(), FallbackFor(displays)) is { } moved)
            AppWindow.MoveAndResize(new RectInt32(moved.X, moved.Y, moved.Width, toolbar ? CurrentBounds().Height : moved.Height)); // One row stays one.
    }

    /// <summary>The user moved or resized the panel: its place on that display, to remember (last used first).</summary>
    public event Action<WindowRect, OverlayDisplay, double>? PlacementChanged;

    private sealed record ConnectedDisplay(OverlayDisplay Display, bool IsPrimary);

    // The connected displays: device name and resolution as the key, the work area and the scale.
    private static IReadOnlyList<ConnectedDisplay> Displays()
    {
        var displays = new List<ConnectedDisplay>();
        EnumDisplayMonitors(0, 0, (nint monitor, nint hdc, ref Rect clip, nint data) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfoW(monitor, ref info)) return true;
            uint dpi = GetDpiForMonitor(monitor, 0, out uint dpiX, out _) == 0 && dpiX > 0 ? dpiX : 96;
            Rect bounds = info.Monitor, work = info.Work;
            string key = $"{info.Device}|{bounds.Right - bounds.Left}x{bounds.Bottom - bounds.Top}";
            displays.Add(new ConnectedDisplay(new OverlayDisplay(key, new WindowRect(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top), dpi / 96.0),
                (info.Flags & 1) != 0));
            return true;
        }, 0);
        return displays;
    }

    private OverlayDisplay Fallback()
    {
        RectInt32 area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        return new OverlayDisplay(string.Empty, new WindowRect(area.X, area.Y, area.Width, area.Height), GetDpiForWindow(handle) / 96.0);
    }

    private WindowRect CurrentBounds() => new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

    // The display the panel is mostly on now.
    private OverlayDisplay CurrentDisplay(WindowRect bounds)
        => OverlayLayoutPolicy.DisplayOf(Displays().Select(display => display.Display).ToArray(), bounds) ?? Fallback();

    // Showing and hiding fade the whole panel (background included) with a slight scale, on the compositor; a newer
    // show or hide ends the one under way, so pressing the hotkey twice quickly leaves the panel as last asked.
    private int visibilityVersion;
    // Closed (a language rebuild replaces the panel) while a hide was fading: the window is gone, nothing to hide.
    private bool closed;
    private const int ShowMilliseconds = 120, HideMilliseconds = 140;
    // The blurred game fills the window and does not shrink with the panel, so on glass the panel only fades.
    private float HiddenScale => glass is null ? .96f : 1;

    public void ShowPanel(bool animate = false)
    {
        // A display unplugged while the panel was hidden: it comes back where it can be reached.
        KeepReachable();
        visibilityVersion++;
        Visual visual = ElementCompositionPreview.GetElementVisual(rootGrid);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");
        if (!animate || rootGrid.ActualWidth <= 0)
        {
            visual.Opacity = 1;
            visual.Scale = System.Numerics.Vector3.One;
            AppWindow.Show(false);
            return;
        }
        visual.CenterPoint = new System.Numerics.Vector3((float)rootGrid.ActualWidth / 2, (float)rootGrid.ActualHeight / 2, 0);
        visual.Opacity = 0;
        visual.Scale = new System.Numerics.Vector3(HiddenScale, HiddenScale, 1);
        AppWindow.Show(false);
        AnimateVisibility(visual, 1, 1, ShowMilliseconds);
    }

    /// <summary>Fades the panel out, then hides it; false when a newer show came first.</summary>
    public async Task<bool> HidePanelAsync(bool animate)
    {
        int version = ++visibilityVersion;
        Visual visual = ElementCompositionPreview.GetElementVisual(rootGrid);
        if (animate && AppWindow.IsVisible && rootGrid.ActualWidth > 0)
        {
            visual.CenterPoint = new System.Numerics.Vector3((float)rootGrid.ActualWidth / 2, (float)rootGrid.ActualHeight / 2, 0);
            AnimateVisibility(visual, 0, HiddenScale, HideMilliseconds);
            await Task.Delay(HideMilliseconds);
            if (version != visibilityVersion || closed) return false;
        }
        if (closed) return false;
        AppWindow.Hide();
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");
        visual.Opacity = 1;
        visual.Scale = System.Numerics.Vector3.One;
        return true;
    }

    private static void AnimateVisibility(Visual visual, float opacity, float scale, int milliseconds)
    {
        Compositor compositor = visual.Compositor;
        CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(.1f, .9f), new System.Numerics.Vector2(.2f, 1f));
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, opacity, ease);
        fade.Duration = TimeSpan.FromMilliseconds(milliseconds);
        Vector3KeyFrameAnimation size = compositor.CreateVector3KeyFrameAnimation();
        size.InsertKeyFrame(1, new System.Numerics.Vector3(scale, scale, 1), ease);
        size.Duration = TimeSpan.FromMilliseconds(milliseconds);
        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Scale", size);
    }

    /// <summary>The overlay's tour draws over the whole panel, title bar included.</summary>
    public void AddGuideLayer(FrameworkElement layer)
    {
        Grid.SetRowSpan(layer, 2);
        rootGrid.Children.Add(layer);
    }

    public void RemoveGuideLayer(FrameworkElement layer) => rootGrid.Children.Remove(layer);

    /// <summary>The panel was laid out again (moved parts, a new size): the tour follows its parts.</summary>
    public event EventHandler<object>? RootLayoutUpdated
    {
        add => rootGrid.LayoutUpdated += value;
        remove => rootGrid.LayoutUpdated -= value;
    }

    // The tour's card needs this much room below the title bar (DIP) in a panel that is shorter; null when it is done.
    private double minimumContentHeight;

    public void SetMinimumContentHeight(double? dip)
    {
        double value = dip ?? 0;
        if (Math.Abs(value - minimumContentHeight) < 1) return;
        minimumContentHeight = value;
        if (contentHeight > 0) FitContentHeight(contentHeight);
    }

    // The title bar drags the window; its buttons stay buttons. Rects are in client pixels.
    private RectInt32[] lastCaption = [], lastPassthrough = [];

    private void UpdateDragRegions()
    {
        // The layout still changes while the window closes, and there is no window to tell any more: that ended the app while
        // it was closing, before the settings were saved.
        if (closed || AppWindow is not { } window) return;
        FrameworkElement shown = ball ?? titleBar;
        if (shown.XamlRoot is null || shown.ActualWidth <= 0) return;
        double scale = shown.XamlRoot.RasterizationScale;
        RectInt32 Bounds(FrameworkElement element)
        {
            Windows.Foundation.Rect rect = element.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
            return new RectInt32((int)Math.Round(rect.X * scale), (int)Math.Round(rect.Y * scale), (int)Math.Round(rect.Width * scale), (int)Math.Round(rect.Height * scale));
        }
        // The ball is all button: it moves with the pointer itself, so that a drag is no click (TrackBall).
        RectInt32[] caption = ball is null ? [Bounds(titleBar)] : [];
        RectInt32[] passthrough = ball is not null ? [Bounds(ball)] : titleBarControls().Where(control => control.Visibility == Visibility.Visible && control.ActualWidth > 0).Select(Bounds).ToArray();
        if (caption.SequenceEqual(lastCaption) && passthrough.SequenceEqual(lastPassthrough)) return;
        lastCaption = caption;
        lastPassthrough = passthrough;
        if (InputNonClientPointerSource.GetForWindowId(window.Id) is not { } source) return;
        if (caption.Length == 0) source.ClearRegionRects(NonClientRegionKind.Caption);
        else source.SetRegionRects(NonClientRegionKind.Caption, caption);
        source.SetRegionRects(NonClientRegionKind.Passthrough, passthrough);
    }

    /// <summary>
    /// The panel's height follows its content (DIP below the title bar): at least the title and a row, at most
    /// <see cref="DefaultHeight"/> and the screen; longer content scrolls.
    /// </summary>
    public void FitContentHeight(double contentDip)
    {
        if (toolbar || ball is not null || activeLayer is not null || double.IsNaN(contentDip) || contentDip <= 0) return;
        contentHeight = contentDip;
        contentDip = Math.Max(contentDip, minimumContentHeight);
        double scale = GetDpiForWindow(handle) / 96.0;
        RectInt32 area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        if (sizing) return;
        // The tour's card is shown whole, also where the user made the panel lower.
        int wanted = OverlayLayoutPolicy.FitHeight(TitleRowHeight + contentDip, Math.Max(maxHeight, TitleRowHeight + minimumContentHeight), scale, area.Height, Frame());
        if (Math.Abs(AppWindow.Size.Height - wanted) > 1) AppWindow.Resize(new SizeInt32(AppWindow.Size.Width, wanted));
        // Come from a row at the bottom of the screen, the panel grows upward.
        if (toolbarTop is not null) KeepReachable();
    }

    /// <summary>
    /// One row, the title bar with nothing below it (OV-09), or the whole panel again, whose height the next
    /// <see cref="FitContentHeight"/> sets.
    /// </summary>
    public void SetToolbar(bool on)
    {
        if (on == toolbar)
        {
            if (on) FitToolbar();
            return;
        }
        toolbar = on;
        skin?.SetOneRow(on);
        // Put away as a ball: how the panel looks is seen when it comes back.
        if (ball is not null) return;
        if (activeLayer is null) panelContent.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (!on)
        {
            toolbarTop = AppWindow.Position.Y;
            return;
        }
        FitToolbar();
        if (toolbarTop is { } top) AppWindow.Move(new PointInt32(AppWindow.Position.X, top));
        toolbarTop = null;
    }

    /// <summary>The window as high as the one row.</summary>
    public void FitToolbar()
    {
        if (!toolbar || ball is not null || activeLayer is not null || sizing) return;
        panelContent.Visibility = Visibility.Collapsed;
        int wanted = (int)Math.Round(OverlayLayoutPolicy.ToolbarHeight * GetDpiForWindow(handle) / 96.0) + Frame();
        if (Math.Abs(AppWindow.Size.Height - wanted) > 1) AppWindow.Resize(new SizeInt32(AppWindow.Size.Width, wanted));
    }

    // The window's size includes its resize frame; the content gets what the XAML root has.
    // Before the first layout the root has no size yet; a frame is only ever a few pixels.
    private int Frame()
    {
        int frame = rootGrid.XamlRoot is { Size.Height: > 0 } root ? AppWindow.Size.Height - (int)Math.Round(root.Size.Height * root.RasterizationScale) : 0;
        return frame is > 0 and < 32 ? frame : 0;
    }

    // The panel put away as a ball (OV-10): the window itself gets that small, so that the panel's page, size and place
    // are simply still there when it comes back, and everything that leaves the overlay out of a capture works for it too.
    private Button? ball;
    private RectInt32 boundsBeforeBall;
    private bool ballPressed, ballDragged;
    private Point pressedAt;
    // Where the ball's window was put last, and where that was when it was pressed. The window's own bounds are no help: they
    // can still be those before a move, and the system keeps the window a little wider than the ball.
    private WindowRect ballPlace, ballPressedAt;
    private uint ballDpi;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? ballFollow;
    // The click that comes with the end of a drag is over by then.
    private long ballClicksFrom;
    // While a game that runs as administrator is in front, Windows shows this app no key or mouse button as held: then the
    // button's own events have to say when it is let go.
    private bool ballHeldSeen, ballLetGo;

    public bool ShowsBall => ball is not null;

    /// <summary>The user moved the ball: its place on that display, to remember.</summary>
    public event Action<WindowRect, OverlayDisplay>? BallMoved;

    /// <summary>Puts the panel away as a ball: a click or the hotkey brings it back, dragging moves the ball.</summary>
    /// <param name="places">Where the ball was on each display (OverlayLayoutPolicy.BallBounds).</param>
    /// <param name="clicked">Clicked, or invoked from the keyboard or a screen reader; never at the end of a drag.</param>
    public void ShowBall(Button button, IReadOnlyList<OverlayPlacement> places, Action clicked)
    {
        if (ball is not null || activeLayer is not null || sizing) return;
        boundsBeforeBall = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        ball = button;
        ballPressed = ballDragged = false;
        titleBar.Visibility = panelContent.Visibility = Visibility.Collapsed;
        Grid.SetRowSpan(button, 2);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.VerticalAlignment = VerticalAlignment.Top;
        rootGrid.Children.Add(button);
        ShowSkin(false);
        background.Color = Color.FromArgb(0, 0, 0, 0);
        TrackBall(button, clicked);
        (int width, int height) = BallWindowSize();
        ballPlace = default;
        PutBall(OverlayLayoutPolicy.BallBounds(places, Displays().Select(display => display.Display).ToArray(), CurrentBounds(), width, height));
        FitBall();
    }

    /// <summary>The panel again, exactly where and as large as it was.</summary>
    public void HideBall()
    {
        if (ball is not { } button) return;
        ball = null;
        rootGrid.Children.Remove(button);
        SetWindowRgn(handle, 0, true);
        titleBar.Visibility = Visibility.Visible;
        panelContent.Visibility = toolbar ? Visibility.Collapsed : Visibility.Visible;
        ShowSkin(true);
        SetBackgroundOpacity(opacityPercent);
        AppWindow.MoveAndResize(boundsBeforeBall);
        // Back on a display with another scale, the system resized the window on its way.
        if (AppWindow.Size.Width != boundsBeforeBall.Width || AppWindow.Size.Height != boundsBeforeBall.Height) AppWindow.MoveAndResize(boundsBeforeBall);
        KeepReachable();
    }

    private int BallSide => (int)Math.Round(OverlayLayoutPolicy.BallSize * GetDpiForWindow(handle) / 96.0);

    // The ball's size in pixels with the window's invisible resize frame.
    private (int Width, int Height) BallWindowSize()
    {
        int side = BallSide;
        return CharacterScreenCapture.ClientScreenRect(handle) is { } client && GetWindowRect(handle, out Rect window)
            ? (side + window.Right - window.Left - client.Width, side + window.Bottom - window.Top - client.Height) : (side, side);
    }

    private void PutBall(WindowRect place)
    {
        if (place == ballPlace) return;
        ballPlace = place;
        AppWindow.MoveAndResize(new RectInt32(place.X, place.Y, place.Width, place.Height));
    }

    // The window as large as the ball at its display's scale, and round: outside the ball the game gets the mouse, and the
    // system draws no border and no shadow around the square.
    private void FitBall()
    {
        (int width, int height) = BallWindowSize();
        PutBall(ballPlace with { Width = width, Height = height });
        ballDpi = GetDpiForWindow(handle);
        if (CharacterScreenCapture.ClientScreenRect(handle) is not { } client || !GetWindowRect(handle, out Rect window)) return;
        int left = client.X - window.Left, top = client.Y - window.Top;
        // A little larger than the ball: a region's edge has no half-covered pixels, and would cut steps into the ball's own.
        // It belongs to the window from here on.
        SetWindowRgn(handle, CreateEllipticRgn(left - 3, top - 3, left + BallSide + 4, top + BallSide + 4), true);
    }

    // The button's own pointer events end when a fast pointer leaves the small window. So from the press on the pointer and
    // the mouse button themselves are looked at until it is let go.
    private void TrackBall(Button button, Action clicked)
    {
        if (ballFollow is null)
        {
            ballFollow = DispatcherQueue.CreateTimer();
            ballFollow.Interval = TimeSpan.FromMilliseconds(15);
            ballFollow.Tick += (_, _) => FollowBall();
        }
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            PointerPoint press = args.GetCurrentPoint(button);
            if (!press.Properties.IsLeftButtonPressed || CharacterScreenCapture.ClientScreenRect(handle) is not { } client) return;
            // Where it was pressed, not where the pointer is by now: a fast one is already further, and the ball would stay behind.
            double scale = GetDpiForWindow(handle) / 96.0;
            pressedAt = new Point { X = client.X + (int)Math.Round(press.Position.X * scale), Y = client.Y + (int)Math.Round(press.Position.Y * scale) };
            ballPressed = true;
            ballDragged = false;
            ballPressedAt = ballPlace;
            ballClicksFrom = 0;
            ballHeldSeen = ballLetGo = false;
            ballFollow.Start();
        }), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => ballLetGo = true), true);
        button.PointerCaptureLost += (_, _) => ballLetGo = true;
        button.Click += (_, _) =>
        {
            if (!ballDragged && Environment.TickCount64 >= ballClicksFrom) clicked();
        };
    }

    private void FollowBall()
    {
        if (closed || ball is null) ballPressed = false;
        // The button that is the left one for the user.
        bool down = ShortcutInputService.IsKeyDown(GetSystemMetrics(23) == 0 ? 1u : 2u);
        ballHeldSeen |= down;
        bool held = ballPressed && (ballHeldSeen ? down : !ballLetGo);
        // Let go before it was a drag: a click, however far the pointer is by now.
        if (held || ballDragged) DragBall();
        if (held) return;
        ballFollow?.Stop();
        DropBall();
    }

    // From the pointer's place on the screen: the window moves below it.
    private void DragBall()
    {
        if (!ballPressed || ball is null || !GetCursorPos(out Point at)) return;
        int x = at.X - pressedAt.X, y = at.Y - pressedAt.Y;
        if (!ballDragged && !OverlayLayoutPolicy.IsDrag(x, y, GetDpiForWindow(handle) / 96.0)) return;
        ballDragged = true;
        WindowRect moving = ballPlace with { X = ballPressedAt.X + x, Y = ballPressedAt.Y + y };
        PutBall(OverlayLayoutPolicy.Snap(moving, CurrentDisplay(moving)));
        if (GetDpiForWindow(handle) != ballDpi) FitBall();
    }

    private void DropBall()
    {
        if (!ballPressed) return;
        ballPressed = false;
        if (!ballDragged || ball is null) return;
        ballDragged = false;
        KeepReachable();
        BallMoved?.Invoke(ballPlace, CurrentDisplay(ballPlace));
        ballClicksFrom = Environment.TickCount64 + 300;
    }

    /// <summary>
    /// At least this wide (DIP) while the slots show pictures, growing toward the middle of the screen; null gives the
    /// panel its own width back. The extra width is never saved as the panel's size: moving the panel remembers its own
    /// width, and resizing it by hand makes the new size its own.
    /// </summary>
    public void SetPictureWidth(double? minimumDip)
    {
        if (ball is not null || activeLayer is not null || sizing) return;
        WindowRect bounds = CurrentBounds();
        WindowRect own = ownWidth is { } width ? bounds with { X = bounds.X + ownOffset, Width = width } : bounds;
        WindowRect wanted = own;
        if (minimumDip is { } dip)
        {
            double scale = GetDpiForWindow(handle) / 96.0;
            RectInt32 area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            wanted = OverlayLayoutPolicy.Widen(own, (int)Math.Round(dip * scale), new WindowRect(area.X, area.Y, area.Width, area.Height));
        }
        (ownWidth, ownOffset) = wanted == own ? ((int?)null, 0) : (own.Width, own.X - wanted.X);
        if (wanted != bounds) AppWindow.MoveAndResize(new RectInt32(wanted.X, wanted.Y, wanted.Width, wanted.Height));
    }

    /// <summary>The panel's width before <see cref="SetPictureWidth"/> widened it, in pixels; null when it is not widened.</summary>
    public int? OwnWidth => ownWidth;

    /// <summary>The content height last fitted, in DIP (for tests and the layout after a layer).</summary>
    public double ContentHeight => contentHeight;

    // Pointer input reaches whatever is behind the window. Windows only honours this on a layered window.
    public void SetClickThrough(bool enabled)
    {
        const nint transparent = 0x20, layered = 0x80000;
        nint style = GetWindowLongPtr(handle, -20);
        if (enabled)
        {
            SetWindowLongPtr(handle, -20, style | transparent | layered);
            SetLayeredWindowAttributes(handle, 0, 255, 2); // LWA_ALPHA: fully opaque, so the per-pixel background is unchanged.
        }
        else SetWindowLongPtr(handle, -20, style & ~(transparent | layered));
    }

    /// <summary>Turns the panel into an empty bordered frame the user moves and resizes. Returns the framed area on screen, or null when cancelled.</summary>
    public async Task<RegionSelection?> SelectRegionAsync(PixelRect start, RegionSelectionText text, bool lockSize, bool useAsDefault, bool animate)
    {
        var result = new TaskCompletionSource<RegionSelection?>();
        var lockBox = new CheckBox { Content = text.LockSize, Foreground = textBrush, IsChecked = lockSize, AllowFocusOnInteraction = false };
        var defaultBox = new CheckBox { Content = text.UseAsDefault, Foreground = textBrush, IsChecked = useAsDefault, AllowFocusOnInteraction = false };
        SetResizable(!lockSize);
        lockBox.Click += (_, _) => SetResizable(lockBox.IsChecked != true);
        Closed += (_, _) => result.TrySetResult(null);
        var captureButton = new Button { Content = text.Capture, Foreground = textBrush, AllowFocusOnInteraction = false };
        var cancelButton = new Button { Content = text.Cancel, Foreground = textBrush, AllowFocusOnInteraction = false };
        captureButton.Click += (_, _) =>
        {
            int title = TitleHeightInPixels;
            result.TrySetResult(CharacterScreenCapture.ClientScreenRect(handle) is { } client
                ? new RegionSelection(client with { Y = client.Y + title, Height = client.Height - title }, lockBox.IsChecked == true, defaultBox.IsChecked == true) : null);
        };
        cancelButton.Click += (_, _) => result.TrySetResult(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        buttons.Children.Add(captureButton);
        buttons.Children.Add(cancelButton);
        var bar = new StackPanel { Spacing = 6, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Bottom };
        bar.Children.Add(new Border
        {
            Background = look.ElementBrush, CornerRadius = look.Corner, Padding = new Thickness(6, 2, 6, 2),
            Child = new TextBlock { Text = text.Hint, FontSize = 12, Foreground = textBrush, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }
        });
        var options = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        options.Children.Add(lockBox);
        options.Children.Add(defaultBox);
        bar.Children.Add(new Border { Background = look.ElementBrush, CornerRadius = look.Corner, Padding = new Thickness(8, 0, 8, 0), Child = options });
        bar.Children.Add(buttons);
        var layer = new Grid();
        layer.Children.Add(new Border
        {
            BorderThickness = new Thickness(2), IsHitTestVisible = false,
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 255, 140, 90))
        });
        layer.Children.Add(bar);
        int titleHeight = TitleHeightInPixels;
        // Nearly invisible, but the frame still receives the pointer.
        await EnterLayerAsync(layer, new PixelRect(start.X, start.Y - titleHeight, start.Width, start.Height + titleHeight), Color.FromArgb(1, baseColor.R, baseColor.G, baseColor.B), animate);
        return await result.Task;
    }

    /// <summary>A rectangle of the given size in device-independent pixels, centred on this window's screen.</summary>
    public PixelRect CenteredOnScreen(int width, int height)
    {
        RectInt32 area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale = GetDpiForWindow(handle) / 96.0;
        int pixelWidth = Math.Min((int)(width * scale), area.Width), pixelHeight = Math.Min((int)(height * scale), area.Height);
        return new PixelRect(area.X + (area.Width - pixelWidth) / 2, area.Y + (area.Height - pixelHeight) / 2, pixelWidth, pixelHeight);
    }

    /// <summary>Fades the panel out, moves the window to the bounds and fades the layer in. Undone by <see cref="LeaveLayerAsync"/>.</summary>
    public async Task EnterLayerAsync(FrameworkElement layer, PixelRect bounds, Color? layerBackground, bool animate)
    {
        boundsBeforeLayer = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        await FadeAsync(panelContent, 0, animate);
        panelContent.Visibility = Visibility.Collapsed;
        if (layerBackground is { } color)
        {
            ShowSkin(false);
            background.Color = color;
        }
        await AnimateBoundsAsync(new RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height), animate);
        Grid.SetRow(layer, 1);
        activeLayer = layer;
        await FadeAsync(layer, 0, false);
        rootGrid.Children.Add(layer);
        await FadeAsync(layer, 1, animate);
    }

    public async Task LeaveLayerAsync(bool animate)
    {
        if (activeLayer is not { } layer) return;
        activeLayer = null;
        await FadeAsync(layer, 0, animate);
        rootGrid.Children.Remove(layer);
        ShowSkin(true);
        SetBackgroundOpacity(opacityPercent);
        SetResizable(true);
        await AnimateBoundsAsync(boundsBeforeLayer, animate);
        panelContent.Visibility = toolbar ? Visibility.Collapsed : Visibility.Visible;
        await FadeAsync(panelContent, 1, animate);
    }

    private void SetResizable(bool resizable)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsResizable = resizable;
    }

    private int TitleHeightInPixels => (int)(TitleRowHeight * GetDpiForWindow(handle) / 96.0);

    // Runs on the compositor, so the fade stays smooth while the window itself is being moved.
    private static async Task FadeAsync(UIElement element, float opacity, bool animate)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!animate)
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = opacity;
            return;
        }
        ScalarKeyFrameAnimation fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, opacity);
        fade.Duration = TimeSpan.FromMilliseconds(FadeMilliseconds);
        visual.StartAnimation("Opacity", fade);
        await Task.Delay(FadeMilliseconds);
    }

    // Driven by the render callback and elapsed time, not a fixed timer: each frame lands on a screen refresh
    // and a slow frame is skipped rather than stretching the animation. The panel is empty by now, so resizing is cheap.
    private Task AnimateBoundsAsync(RectInt32 to, bool animate)
    {
        if (!animate)
        {
            AppWindow.MoveAndResize(to);
            return Task.CompletedTask;
        }
        int fromX = AppWindow.Position.X, fromY = AppWindow.Position.Y, fromWidth = AppWindow.Size.Width, fromHeight = AppWindow.Size.Height;
        var done = new TaskCompletionSource();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        EventHandler<object>? frame = null;
        frame = (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / MoveMilliseconds), eased = 1 - Math.Pow(1 - t, 3);
            int Mix(int from, int target) => from + (int)Math.Round((target - from) * eased);
            AppWindow.MoveAndResize(new RectInt32(Mix(fromX, to.X), Mix(fromY, to.Y), Mix(fromWidth, to.Width), Mix(fromHeight, to.Height)));
            if (t < 1) return;
            CompositionTarget.Rendering -= frame;
            done.TrySetResult();
        };
        CompositionTarget.Rendering += frame;
        return done.Task;
    }

    /// <summary>Whether the window can be left out of a capture without hiding it from the user.</summary>
    public static bool CanExcludeFromCapture => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    public bool ShowsLayer => activeLayer is not null;

    public PixelRect? ClientArea => CharacterScreenCapture.ClientScreenRect(handle);

    // Only for the moment of a capture: a lasting exclusion would also hide the overlay from recordings and streams.
    public void BeginCaptureExclusion()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && SetWindowDisplayAffinity(handle, 0x11)) return; // WDA_EXCLUDEFROMCAPTURE
        hiddenForCapture = true;
        AppWindow.Hide();
    }

    public void EndCaptureExclusion()
    {
        if (!hiddenForCapture) { SetWindowDisplayAffinity(handle, 0); return; }
        hiddenForCapture = false;
        ShowPanel();
    }

    // Naming a preset needs real keyboard/IME focus; ordinary shortcut clicks must not take it.
    public void SetKeyboardInputEnabled(bool enabled)
    {
        keyboardInputEnabled = enabled;
        nint style = GetWindowLongPtr(handle, -20);
        SetWindowLongPtr(handle, -20, enabled ? style & ~(nint)0x08000000 : style | (nint)0x08000000);
        if (!enabled) return;
        Activate();
        // That alone leaves a window that did not take the click behind the game, which then got what was typed.
        ShortcutInputService.BringToFront(handle);
    }

    public void SetBackgroundOpacity(int percent)
    {
        opacityPercent = percent;
        if (activeLayer is not null || ball is not null) return;
        int shown = Math.Clamp(percent, MinimumOpacity, 100);
        background.Color = OverlayLook.Alpha(baseColor, skin is null ? shown * 2.55 : 0);
        skin?.Paint(dark, shown / 100.0, blurred: glass?.Blurs == true);
        glass?.Paint(dark, shown / 100.0);
    }

    /// <summary>Where the browsed Mod is in its list, 0 to 1, for a style that shows it; null when no list is shown.</summary>
    public void MarkPlace(double? place) => skin?.MarkPlace(place);

    // Away for the ball, and for a frame that the game has to be seen through.
    private void ShowSkin(bool on)
    {
        if (skin is null || skin.Root.Visibility == (on ? Visibility.Visible : Visibility.Collapsed)) return;
        skin.Root.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (glass is not null) SystemBackdrop = on ? glass : new TransparentBackdrop();
    }

    /// <summary>The app's theme changed: the controls follow it and the panel takes the theme's base colour.</summary>
    public void ApplyTheme(ElementTheme theme, Color themeBackground, int percent)
    {
        rootGrid.RequestedTheme = theme;
        dark = theme == ElementTheme.Dark;
        baseColor = themeBackground;
        PaintFrame();
        SetBackgroundOpacity(percent);
    }

    private nint OnMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        switch (message)
        {
            case 0x007E: // WM_DISPLAYCHANGE: a display was added, removed or changed its resolution
            case 0x001A when wParam == 0x002F: // WM_SETTINGCHANGE with SPI_SETWORKAREA: a taskbar moved or resized
                // After the system has finished moving windows itself.
                DispatcherQueue.TryEnqueue(KeepReachable);
                break;
            // A window with a region, as the ball's, has none of the system's drawing either.
            case 0x0085 when OwnFrame || ball is not null: // WM_NCPAINT
                ClearFrame();
                return 0;
            case 0x0086 when OwnFrame || ball is not null: // WM_NCACTIVATE, which paints it as well
                ClearFrame();
                return 1;
            case 0x0083 when skin is not null: // WM_NCCALCSIZE
            {
                // The system keeps the window's first line for its border. There is none in a style, and the line would be
                // white across the panel's cut or round corners.
                int top = Marshal.PtrToStructure<Rect>(lParam).Top;
                nint result = DefSubclassProc(hwnd, message, wParam, lParam);
                Marshal.WriteInt32(lParam, sizeof(int), top);
                return result;
            }
            case 0x0021 when !keyboardInputEnabled:
                return 3; // WM_MOUSEACTIVATE -> MA_NOACTIVATE, still deliver the click.
            case 0x0024 when activeLayer is null: // WM_GETMINMAXINFO: no smaller than the title bar and a row
            {
                nint result = DefSubclassProc(hwnd, message, wParam, lParam);
                double scale = GetDpiForWindow(hwnd) / 96.0;
                MinMaxInfo info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                info.MinTrackWidth = ball is not null ? 1 : (int)Math.Round(OverlayLayoutPolicy.MinimumWidth * scale);
                info.MinTrackHeight = ball is not null ? 1 : (int)Math.Round((toolbar ? OverlayLayoutPolicy.ToolbarHeight : OverlayLayoutPolicy.MinimumHeight) * scale);
                Marshal.StructureToPtr(info, lParam, false);
                return result;
            }
            case 0x0231: // WM_ENTERSIZEMOVE
                sizing = true;
                resized = false;
                break;
            case 0x0214: // WM_SIZING: the user drags an edge
                resized = true;
                break;
            case 0x0216 when activeLayer is null: // WM_MOVING: stick to the work area's edges
            {
                Rect rect = Marshal.PtrToStructure<Rect>(lParam);
                var moving = new WindowRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
                WindowRect snapped = OverlayLayoutPolicy.Snap(moving, CurrentDisplay(moving));
                if (snapped != moving)
                {
                    rect = new Rect { Left = snapped.X, Top = snapped.Y, Right = snapped.X + snapped.Width, Bottom = snapped.Y + snapped.Height };
                    Marshal.StructureToPtr(rect, lParam, false);
                    return 1;
                }
                break;
            }
            case 0x0232: // WM_EXITSIZEMOVE: remember where it is now, and how tall the user allows it to be
            {
                sizing = false;
                if (activeLayer is not null) break;
                toolbarTop = null;
                WindowRect bounds = CurrentBounds();
                OverlayDisplay display = CurrentDisplay(bounds);
                // Widened for pictures: a move keeps the panel's own size; a resize by hand makes the new width its own.
                if (ownWidth is { } own)
                {
                    if (resized) (ownWidth, ownOffset) = ((int?)null, 0);
                    else bounds = bounds with { X = bounds.X + ownOffset, Width = own };
                }
                if (resized && !toolbar) maxHeight = Math.Max(OverlayLayoutPolicy.MinimumHeight, bounds.Height / display.Scale);
                PlacementChanged?.Invoke(bounds, display, maxHeight);
                if (toolbar) FitToolbar();
                else if (resized && contentHeight > 0) FitContentHeight(contentHeight);
                break;
            }
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private static nint queueController;

    /// <summary>The system's compositor, which draws what is behind a window, needs a Windows.System dispatcher queue on this thread.</summary>
    internal static void EnsureSystemDispatcherQueue()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() is null && queueController == 0)
            CreateDispatcherQueueController(new() { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2, ApartmentType = 0 }, out queueController);
    }

    /// <summary>A fully transparent system backdrop, so the content's own brush alpha shows the desktop/game.</summary>
    private sealed class TransparentBackdrop : SystemBackdrop
    {
        private static Windows.UI.Composition.Compositor? compositor;

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);
            EnsureSystemDispatcherQueue();
            compositor ??= new Windows.UI.Composition.Compositor();
            connectedTarget.SystemBackdrop = compositor.CreateColorBrush(Color.FromArgb(0, 0, 0, 0));
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
        {
            disconnectedTarget.SystemBackdrop = null;
            base.OnTargetDisconnected(disconnectedTarget);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct BlurBehind
    { public uint Flags; [MarshalAs(UnmanagedType.Bool)] public bool Enable; public nint Region; [MarshalAs(UnmanagedType.Bool)] public bool Transition; }
    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(nint hwnd, in BlurBehind blur);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in uint value, int size);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint CreateEllipticRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);
    [DllImport("gdi32.dll")] private static extern int ExcludeClipRect(nint dc, int left, int top, int right, int bottom);
    [DllImport("user32.dll")] private static extern nint GetWindowDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern int FillRect(nint dc, in Rect box, nint brush);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [StructLayout(LayoutKind.Sequential)] private struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }
    [DllImport("CoreMessaging.dll")] private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
    private delegate nint SubclassProc(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo
    { public int ReservedX, ReservedY, MaxSizeX, MaxSizeY, MaxPositionX, MaxPositionY, MinTrackWidth, MinTrackHeight, MaxTrackWidth, MaxTrackHeight; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct MonitorInfoEx
    {
        public int Size; public Rect Monitor; public Rect Work; public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    private delegate bool MonitorEnumProc(nint monitor, nint hdc, ref Rect rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint hdc, nint clip, MonitorEnumProc callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfoEx info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nuint wParam, nint lParam);
}
