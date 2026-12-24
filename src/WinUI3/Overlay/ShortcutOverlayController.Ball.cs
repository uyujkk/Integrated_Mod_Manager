using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace ModFolderCopier.WinUI;

// OV-10: the overlay put away as a ball with the character's avatar. Its window only gets small, so the page, the Mod, the
// size and the place are there again after a click or the show/hide hotkey; dragging moves the ball and is no click.
internal sealed partial class ShortcutOverlayController
{
    private Button? _ballButton, _ball;
    private Ellipse? _ballPicture;
    private ImageSource? _appIcon;
    private bool _appIconAsked;

    /// <summary>The overlay is on screen as a ball.</summary>
    public bool BallShown => Window?.ShowsBall == true;

    // In the title bar, beside close.
    private Button BuildBallButton()
    {
        _ballButton = new Button
        {
            Content = new FontIcon { Glyph = ((char)0xE921).ToString(), FontSize = 10 }, Width = 32, Height = 32, Padding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)), BorderThickness = new Thickness(0),
            Foreground = TextBrush, AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(_ballButton, "OverlayBallButton");
        AutomationProperties.SetName(_ballButton, T("OverlayView.Ball"));
        AutomationProperties.SetHelpText(_ballButton, T("OverlayView.BallHint"));
        ToolTipService.SetToolTip(_ballButton, T("OverlayView.Ball") + "\n" + T("OverlayView.BallHint"));
        _ballButton.Click += (_, _) => ShowBall();
        return _ballButton;
    }

    private void ShowBall()
    {
        // While a preset is saved or a slot picture is chosen the panel has something to finish.
        if (Window is null || BallShown || Window.ShowsLayer || _actions.IsSavingFromOverlay) return;
        EndGuide();
        EndGallerySearch();
        _moreFlyout?.Hide();
        // A new one each time: a removed control keeps the pressed look it had.
        _ballPicture = new Ellipse { Margin = new Thickness(2) };
        _ball = new Button
        {
            Content = _ballPicture, Width = OverlayLayoutPolicy.BallSize, Height = OverlayLayoutPolicy.BallSize, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(OverlayLayoutPolicy.BallSize / 2), Background = new SolidColorBrush(TokenColor("AppElevatedBackgroundBrush")),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            RequestedTheme = Theme, AllowFocusOnInteraction = false
        };
        AutomationProperties.SetAutomationId(_ball, "OverlayBall");
        if (Look.Style is { } style) DrawBall(_ball, _ballPicture, style);
        UpdateBall();
        Window.ShowBall(_ball, _shortcuts.OverlayBallPlacements, LeaveBall);
    }

    // The style's own ball, in whole units, so that no ring lies between two pixels. A soft dark line outside a light ring
    // keeps it apart from any scene; under the pointer the ring takes the accent.
    private void DrawBall(Button ball, Ellipse picture, OverlayStyle style)
    {
        bool dark = _appearance.IsDark;
        Color accent = Look.Accent(dark), light = OverlayLook.Rgb(255, 255, 255), ink = dark ? light : OverlayLook.Rgb(0, 0, 0);
        (Color top, Color bottom) = Look.Panel(dark);
        const double size = OverlayLayoutPolicy.BallSize;
        Brush ringBrush = style switch
        {
            OverlayStyle.Industrial => new SolidColorBrush(OverlayLook.Alpha(ink, dark ? 90 : 70)),
            OverlayStyle.Glass => OverlayLook.Gradient(OverlayLook.Alpha(light, 235), OverlayLook.Alpha(light, dark ? 70 : 150)),
            _ => OverlayLook.Gradient(OverlayLook.Mix(accent, light, dark ? .45 : .1), OverlayLook.Mix(bottom, accent, .35))
        };
        var accentBrush = new SolidColorBrush(accent);
        var ring = new Ellipse { Margin = new Thickness(2), StrokeThickness = 2, Stroke = ringBrush };
        picture.Margin = new Thickness(style is OverlayStyle.Industrial ? 6 : 4);
        var layers = new Grid();
        layers.Children.Add(new Ellipse { Margin = new Thickness(1), Fill = OverlayLook.Gradient(top, bottom), Stroke = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), StrokeThickness = 1 });
        layers.Children.Add(picture);
        if (style is OverlayStyle.Glass)
        {
            // Light from above on the glass.
            layers.Children.Add(new Ellipse
            {
                Margin = picture.Margin,
                Fill = OverlayLook.Gradient(new GradientStop { Color = OverlayLook.Alpha(light, 110), Offset = 0 }, new GradientStop { Color = OverlayLook.Alpha(light, 0), Offset = .55 }, down: true)
            });
        }
        layers.Children.Add(ring);
        if (style is OverlayStyle.Industrial)
        {
            layers.Children.Add(new Path
            {
                Data = OverlayLook.Arc(size / 2, size / 2, size / 2 - 3.5, from: 200, to: 320), Stroke = accentBrush, StrokeThickness = 3
            });
        }
        ball.Content = layers;
        ball.BorderThickness = new Thickness(0);
        ball.Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        foreach (string key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) ball.Resources[key] = ball.Background;
        ball.PointerEntered += (_, _) => ring.Stroke = accentBrush;
        ball.PointerExited += (_, _) => ring.Stroke = ringBrush;
    }

    private void LeaveBall()
    {
        if (!BallShown) return;
        Window!.HideBall();
        _ball = null;
        _ballPicture = null;
        // What was asked of the panel meanwhile.
        ApplyToolbar();
        QueueFit();
    }

    // The character's avatar, else the app's icon; the name for the tooltip and screen readers.
    private void UpdateBall()
    {
        if (_ball is null || _ballPicture is null) return;
        string? character = _galleryCurrent is { } current ? OverlayModGallery.CharacterOf(current.Label) : _galleryCharacter;
        ImageSource? picture = (character is null ? null : _actions.CharacterPicture(character)) ?? _appIcon;
        if (picture is null)
        {
            // Never the character before this one.
            _ballPicture.Fill = null;
            if (!_appIconAsked) _ = LoadAppIconAsync();
        }
        else if ((_ballPicture.Fill as ImageBrush)?.ImageSource != picture)
        {
            _ballPicture.Fill = new ImageBrush { ImageSource = picture, Stretch = Stretch.UniformToFill };
        }
        string name = T("OverlayView.BallRestore") + (character is null ? string.Empty : " · " + character);
        (string modifiers, string key) = _shortcuts.HotkeyLabel();
        string hint = T("OverlayView.BallRestoreHint") + (_shortcuts.HotkeyEnabled ? $" ({modifiers}+{key})" : string.Empty);
        AutomationProperties.SetName(_ball, name);
        AutomationProperties.SetHelpText(_ball, hint);
        ToolTipService.SetToolTip(_ball, name + "\n" + hint);
    }

    private async Task LoadAppIconAsync()
    {
        _appIconAsked = true;
        try
        {
            _appIcon = await ImageService.LoadLocalBitmapAsync(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png"), (int)OverlayLayoutPolicy.BallSize * 2);
            UpdateBall();
        }
        catch (Exception exception) { _actions.LogIssue("Overlay ball icon", exception); }
    }
}
