using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace ModFolderCopier.WinUI;

// OV-37: the wheel in the overlay's style, colours and language. It is a window of its own, there only while its hotkey is held, so
// it works with the overlay closed and changes nothing about it.
internal sealed partial class ShortcutOverlayController
{
    private Storyboard? _guideMotion;

    /// <param name="empty">What an empty wheel says.</param>
    /// <param name="bounds">Its place on the screen (OverlayWheel.Bounds).</param>
    public OverlayWheelWindow ShowWheel(IReadOnlyList<OverlayWheelEntry> entries, string empty, WindowRect bounds) => new(entries, WheelTexts(empty),
        WheelDrawing(), Theme, Animate, WheelPictureAsync, preset => _actions.LoadPresetPictureAsync(preset.PreviewFile, OverlayWheel.StackWidth, OverlayWheel.StackHeight, fill: true), bounds);

    /// <param name="mod">The Mod whose presets the wheel shows; null for the Mods. Before the pointer moves, letting go uses it as it is.</param>
    /// <param name="more">How many presets have no place on the wheel.</param>
    public OverlayWheelTexts WheelTexts(string empty, OverlayWheelEntry? mod = null, int more = 0) => new(T("Wheel.Title"), T("Wheel.Cancel"), T("Wheel.Current"), T("Wheel.Outfit"), empty, count => T("Wheel.StayForPresets", count),
            mod is null ? null : (mod.Name, T("Wheel.ModOnly") + (more > 0 ? "\n" + T("Wheel.MorePresets", more) : string.Empty)),
            mod is null ? string.Empty : T("Wheel.StayToGoBack"));

    private OverlayWheelDrawing WheelDrawing()
        => new(Look, _appearance.IsDark, TokenColor("AppElevatedBackgroundBrush"), TokenColor("AppSecondaryDefaultBrush"), UserTextColor(), _shortcuts.WheelOpacity);

    // A small wheel for the tour, which cannot point at the real one: the light goes from Mod to Mod, or it stays on one with
    // presets, whose time is running.
    private Viewbox WheelSample(bool presets)
    {
        const int Count = 6, Chosen = 1;
        const double Middle = OverlayWheel.Size / 2, Side = 2 * OverlayWheel.DeadZone, Shown = 168;
        OverlayWheelDrawing drawing = WheelDrawing();
        var wheel = new Canvas { Width = OverlayWheel.Size, Height = OverlayWheel.Size, IsHitTestVisible = false };
        foreach (UIElement part in drawing.Disc(empty: false).Concat(drawing.Divisions(Count))) wheel.Children.Add(part);
        var turn = new RotateTransform { CenterX = Middle, CenterY = Middle, Angle = 360.0 * Chosen / Count };
        UIElement? light = drawing.Sector(Count);
        if (light is not null)
        {
            light.Opacity = 1;
            wheel.Children.Add(new Canvas { RenderTransform = turn, Children = { light } });
        }
        for (int index = 0; index < Count; index++)
        {
            for (int preset = presets && index == Chosen ? 2 : -1; preset >= 0; preset--)
            {
                // Larger than on the wheel itself: they are what this step is about.
                const double Larger = 1.5;
                Border small = drawing.Small(preset == 0, new FontIcon { Glyph = OverlayWheelWindow.PictureGlyph, FontSize = 9, Foreground = drawing.Text });
                small.RenderTransform = new ScaleTransform { ScaleX = Larger, ScaleY = Larger, CenterX = OverlayWheel.StackWidth / 2, CenterY = OverlayWheel.StackHeight / 2 };
                Place(small, OverlayWheel.StackPlace(index, Count, preset, 3, Larger * OverlayWheel.StackChosenStep), OverlayWheel.StackWidth, OverlayWheel.StackHeight);
            }
            var card = new Grid { Width = OverlayWheel.EntryWidth, Height = OverlayWheel.EntryHeight };
            (UIElement[] back, UIElement[] lit) = drawing.Card();
            foreach (UIElement part in presets && index == Chosen ? back.Concat(lit) : back) card.Children.Add(part);
            card.Children.Add(new FontIcon { Glyph = OverlayWheelWindow.PictureGlyph, FontSize = 26, Foreground = drawing.Text, Opacity = .7 });
            Place(card, OverlayWheel.Place(index, Count), OverlayWheel.EntryWidth, OverlayWheel.EntryHeight);
        }
        Place(drawing.Hub(Side, Side, round: true), (0, 0), Side, Side);
        if (presets)
        {
            (Microsoft.UI.Xaml.Shapes.Path rim, ArcSegment arc) = drawing.Timer();
            OverlayWheelDrawing.Fill(arc, .65);
            rim.Visibility = Visibility.Visible;
            rim.StrokeThickness = 8;
            wheel.Children.Add(rim);
        }
        else if (Animate && light is not null)
        {
            var turns = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            double at = 0;
            foreach (int index in new[] { 1, 2, 4, 5, 7 })
            {
                turns.KeyFrames.Add(new EasingDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(at += .25), Value = 360.0 * index / Count, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                turns.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.FromSeconds(at += .75), Value = 360.0 * index / Count });
            }
            Storyboard.SetTarget(turns, turn);
            Storyboard.SetTargetProperty(turns, nameof(RotateTransform.Angle));
            _guideMotion = new Storyboard { Children = { turns } };
            _guideMotion.Begin();
        }
        return new Viewbox { Child = wheel, Width = Shown, Height = Shown, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };

        void Place(FrameworkElement part, (double X, double Y) at, double width, double height)
        {
            Canvas.SetLeft(part, Middle + at.X - width / 2);
            Canvas.SetTop(part, Middle + at.Y - height / 2);
            wheel.Children.Add(part);
        }
    }

    private async Task<ImageSource?> WheelPictureAsync(OverlayWheelEntry entry)
    {
        const int Width = (int)OverlayWheel.EntryWidth;
        // A preset without a picture keeps the icon: the Mod's own would make them all look alike.
        if (entry.Preset is { } preset) return await _actions.LoadPresetPictureAsync(preset.PreviewFile, Width, OverlayWheel.EntryHeight, fill: false);
        if (entry.Outfit is { } outfit) return await _actions.LoadPresetPictureAsync(outfit.PreviewFile, Width, OverlayWheel.EntryHeight, fill: false);
        if (entry.Mod is not { } mod) return null;
        if (_modPictures.TryGetValue(mod.Path, out ImageSource? known)) return known;
        return await _actions.LoadModPictureAsync(mod.Path, Width * 2);
    }
}
