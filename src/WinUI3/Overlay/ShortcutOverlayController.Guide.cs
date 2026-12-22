using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

// The overlay's tour: the first time the panel opens it points at its parts one by one, each marked as a core or a
// common part, with Next and Skip. It can be taken again from the panel's ⋯ menu. A part the panel does not show now
// (the compact view folds most of them away) is left out.
internal sealed partial class ShortcutOverlayController
{
    /// <summary>The automation ids of the tour card's title and its buttons, for UI tests (a border has no automation peer).</summary>
    public const string GuideCardId = "OverlayGuideCard", GuideNextId = "OverlayGuideNext", GuideSkipId = "OverlayGuideSkip";

    private sealed record GuideStep(Func<FrameworkElement?> Target, FeatureRank Rank, string Title, string Text);

    private Canvas? _guideLayer;
    private Border? _guideRing, _guideCard;
    private List<GuideStep> _guideSteps = [];
    private int _guideIndex = -1;
    private DropDownButton? _savePresetButton;
    private Button? _guideMenuButton;

    public bool IsGuiding => _guideIndex >= 0;

    // The parts in the order the eye meets them; the core ones are what sending a Mod's keys needs.
    private List<GuideStep> GuideSteps()
    {
        (string modifiers, string key) = _shortcuts.HotkeyLabel();
        string hotkey = _shortcuts.HotkeyEnabled ? $"{modifiers}+{key}" : T("OverlayGuide.NoHotkey");
        return
        [
            new(() => _modPicker, FeatureRank.Core, T("OverlayGuide.ModTitle"), T("OverlayGuide.ModText")),
            new(() => _targetPicker, FeatureRank.Core, T("OverlayGuide.WindowTitle"), T("OverlayGuide.WindowText")),
            new(() => _sendSwitch, FeatureRank.Core, T("OverlayGuide.SendTitle"), T("OverlayGuide.SendText")),
            new(() => _pageBar, FeatureRank.Core, T("OverlayGuide.PagesTitle"), T("OverlayGuide.PagesText")),
            new(() => _scroll, FeatureRank.Core, T("OverlayGuide.KeysTitle"), T("OverlayGuide.KeysText")),
            new(() => _followSwitch, FeatureRank.Common, T("OverlayGuide.FollowTitle"), T("OverlayGuide.FollowText")),
            new(() => _savePresetButton, FeatureRank.Common, T("OverlayGuide.SaveTitle"), T("OverlayGuide.SaveText")),
            new(() => _moreButton, FeatureRank.Common, T("OverlayGuide.MoreTitle"), T("OverlayGuide.MoreText")),
            new(() => _closeButton, FeatureRank.Common, T("OverlayGuide.CloseTitle"), T("OverlayGuide.CloseText", hotkey))
        ];
    }

    /// <summary>Starts the tour (again). The first open starts it once; the ⋯ menu starts it any time.</summary>
    public void StartGuide()
    {
        if (Window is null || !_shortcuts.OverlayVisible || _clickThrough || Window.ShowsLayer || BallShown) return;
        _actions.OverlayGuideSeen = true;
        // The tour points at the panel's parts.
        SuspendToolbar();
        _guideSteps = GuideSteps();
        _guideIndex = -1;
        if (_guideLayer is null)
        {
            // No background: only the card takes clicks, the panel underneath stays usable.
            _guideLayer = new Canvas();
            Canvas.SetZIndex(_guideLayer, 50);
            Window.AddGuideLayer(_guideLayer);
            Window.RootLayoutUpdated += OnGuideLayout;
        }
        ShowGuideStep(1);
    }

    public void EndGuide()
    {
        if (_guideIndex < 0 && _guideLayer is null) return;
        _guideIndex = -1;
        _guideRing = _guideCard = null;
        if (Window is not null)
        {
            Window.RootLayoutUpdated -= OnGuideLayout;
            if (_guideLayer is not null) Window.RemoveGuideLayer(_guideLayer);
            Window.SetMinimumContentHeight(null);
        }
        _guideLayer = null;
    }

    // Over or skipped by the user: the toolbar comes back, unless a check is waiting below the tour.
    private void FinishGuide()
    {
        EndGuide();
        if (_modToggleFor is null) ResumeToolbar();
    }

    // Next shown part from the current one, in the given direction; past the end the tour is over.
    private void ShowGuideStep(int direction)
    {
        for (int index = _guideIndex + direction; index >= 0 && index < _guideSteps.Count; index += direction)
        {
            if (_guideSteps[index].Target() is not { } target || !IsGuideTargetShown(target)) continue;
            _guideIndex = index;
            BuildGuideStep(_guideSteps[index], target);
            return;
        }
        FinishGuide();
    }

    private static bool IsGuideTargetShown(FrameworkElement element)
    {
        if (element.XamlRoot is null || element.ActualWidth <= 0 || element.ActualHeight <= 0) return false;
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is UIElement { Visibility: Visibility.Collapsed }) return false;
        return true;
    }

    private void BuildGuideStep(GuideStep step, FrameworkElement target)
    {
        if (_guideLayer is null) return;
        _guideLayer.Children.Clear();
        var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        _guideRing = new Border
        {
            BorderBrush = accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), IsHitTestVisible = false
        };
        _guideLayer.Children.Add(_guideRing);

        int shownCount = _guideSteps.Count(candidate => candidate.Target() is { } element && IsGuideTargetShown(element));
        int shownIndex = _guideSteps.Take(_guideIndex + 1).Count(candidate => candidate.Target() is { } element && IsGuideTargetShown(element));
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(FeatureRankBadge.Create(step.Rank, T));
        header.Children.Add(new TextBlock
        {
            Text = T("OverlayGuide.StepOf", shownIndex, shownCount), FontSize = 12, Opacity = .7, VerticalAlignment = VerticalAlignment.Center
        });
        var title = new TextBlock { Text = step.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(title, GuideCardId);
        var text = new TextBlock { Text = step.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap };
        bool last = shownIndex == shownCount;
        var skip = new Button { Content = T("OverlayGuide.Skip"), AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(skip, GuideSkipId);
        skip.Click += (_, _) => FinishGuide();
        var next = new Button
        {
            Content = last ? T("OverlayGuide.Done") : T("OverlayGuide.Next"), AllowFocusOnInteraction = false,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"]
        };
        AutomationProperties.SetAutomationId(next, GuideNextId);
        next.Click += (_, _) => ShowGuideStep(1);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (!last) buttons.Children.Add(skip);
        buttons.Children.Add(next);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(header);
        body.Children.Add(title);
        body.Children.Add(text);
        body.Children.Add(buttons);
        // Opaque in the app's theme: the panel itself may be almost transparent over a bright game.
        _guideCard = new Border
        {
            Child = body, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            BorderBrush = accent, Background = new SolidColorBrush(TokenColor("AppElevatedBackgroundBrush")), RequestedTheme = Theme
        };
        _guideLayer.Children.Add(_guideCard);
        PlaceGuide();
    }

    private void OnGuideLayout(object? sender, object e) => PlaceGuide();

    // The ring on the part, the card below it when it fits, else above; never over the title bar, where clicks drag.
    private void PlaceGuide()
    {
        if (Window is null || _guideLayer is null || _guideRing is null || _guideCard is null || _guideIndex < 0) return;
        if (_guideSteps[_guideIndex].Target() is not { } target || !IsGuideTargetShown(target))
        {
            ShowGuideStep(1);
            return;
        }
        double width = _guideLayer.ActualWidth, height = _guideLayer.ActualHeight;
        if (width <= 0 || height <= 0) return;
        Windows.Foundation.Rect bounds = target.TransformToVisual(_guideLayer)
            .TransformBounds(new Windows.Foundation.Rect(0, 0, target.ActualWidth, target.ActualHeight));
        const double gap = 3, margin = 8;
        double top = ShortcutOverlayWindow.TitleRowHeight;
        // A long list is taller than the window: ring what is on screen.
        double ringTop = Math.Max(top, bounds.Y - gap), ringBottom = Math.Min(height - 1, bounds.Bottom + gap);
        _guideRing.Width = Math.Max(0, Math.Min(width - 1, bounds.Right + gap) - Math.Max(1, bounds.X - gap));
        _guideRing.Height = Math.Max(0, ringBottom - ringTop);
        Canvas.SetLeft(_guideRing, Math.Max(1, bounds.X - gap));
        Canvas.SetTop(_guideRing, bounds.Y - gap < top && bounds.Bottom > top ? top : bounds.Y - gap);

        double cardWidth = Math.Max(160, width - 2 * margin);
        _guideCard.Width = cardWidth;
        _guideCard.Measure(new Windows.Foundation.Size(cardWidth, double.PositiveInfinity));
        double cardHeight = _guideCard.DesiredSize.Height;
        // A short panel (the compact view) grows while the tour shows, so the card fits under the title bar.
        Window.SetMinimumContentHeight(cardHeight + 2 * margin);
        double below = bounds.Bottom + gap + margin, above = bounds.Y - gap - margin - cardHeight;
        double cardTop = below + cardHeight <= height - margin ? below
            : above >= top + margin ? above
            : Math.Max(top + margin, height - margin - cardHeight);
        Canvas.SetLeft(_guideCard, margin);
        Canvas.SetTop(_guideCard, cardTop);
    }
}

/// <summary>Whether a feature is one of the app's core features, a commonly used one, or neither.</summary>
internal enum FeatureRank
{
    None,
    Common,
    Core
}

/// <summary>The small "Core" / "Common" label of a feature: in the search, on its tiles and in the overlay's tour.</summary>
internal static class FeatureRankBadge
{
    public const string AutomationIdPrefix = "FeatureRank";

    public static FrameworkElement Create(FeatureRank rank, Func<string, string> T)
    {
        bool core = rank == FeatureRank.Core;
        var text = new TextBlock
        {
            Text = T(core ? "Features.Rank.Core" : "Features.Rank.Common"), FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
        };
        var badge = new Border
        {
            Child = text, Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left
        };
        // Core: the accent fill; common: an outline. High contrast maps both brushes to system colours.
        if (core)
        {
            badge.Background = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            badge.BorderBrush = badge.Background;
            text.Foreground = (Brush)Application.Current.Resources["TextOnAccentFillColorPrimaryBrush"];
        }
        else
        {
            badge.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            text.Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"];
        }
        // On the text: a border has no automation peer.
        AutomationProperties.SetAutomationId(text, AutomationIdPrefix + rank);
        return badge;
    }
}
