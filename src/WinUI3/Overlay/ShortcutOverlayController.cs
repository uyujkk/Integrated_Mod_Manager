using System.ComponentModel;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Numerics;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The Shortcuts overlay (stage J5b, docs/development/UI-Structure-Plan.md): its window, its content and how it
/// looks. It shows <see cref="ShortcutPageViewModel"/>, and everything that reaches the game, the loader files or
/// the presets goes through <see cref="IShortcutOverlayActions"/>; it never calls the main window. The window still
/// uses <see cref="Window"/> for captures and layers that must exclude or cover the overlay.
/// Keeps overlay text readable when the window background is very transparent: each control and label has its own
/// backing, free-standing text gets a shadow while the background is below 60%, and optionally the text turns dark
/// over bright scenes (automatic contrast).
/// </summary>
internal sealed partial class ShortcutOverlayController : IShortcutOverlay
{
    private static readonly Color AutoDarkText = Color.FromArgb(255, 32, 32, 32), AutoLightText = Color.FromArgb(255, 245, 245, 245);

    private readonly ShortcutPageViewModel _shortcuts;
    private readonly LanguageService _language;
    private readonly AppearanceService _appearance;
    private StackPanel? _moreMenu;
    private InfoBar? _statusBar, _hotApplyBar, _refreshOffer, _wheelOffer, _shaderCacheOffer;
    private ToggleSwitch? _refreshAfterSwitch;
    private Button? _retryReloadButton;
    private Button? _statusButton;
    private FontIcon? _statusIcon;
    private TextBlock? _statusDetails;
    private readonly IShortcutOverlayActions _actions;
    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<DetectedModShortcut, Button> _bindingControls = new();
    private readonly List<(SpriteVisual Visual, DropShadow Shadow)> _textShadows = [];
    private OverlayLook? _look;
    private Slider? _opacitySlider, _wheelOpacitySlider;
    // The question who a portrait is: built once and only filled anew, and the portrait its list was opened for.
    private StackPanel? _unnamedPanel, _unnamedLikely;
    private Border? _unnamedPicture;
    private ScrollViewer? _unnamedLikelyRow;
    private ComboBox? _unnamedOthers;
    private UnnamedCharacter? _unnamedChoosing;
    private bool _opacitySyncing;
    private ComboBox? _modPicker, _targetPicker;
    private ToggleSwitch? _sendSwitch, _followSwitch;
    private ToggleButton? _followLock;
    private TextBlock? _followStatus;
    // The title bar: status dot, the Mod's name and close (hide).
    private Grid? _titleBar;
    private Shape? _stateDot;
    private TextBlock? _titleText;
    private Button? _closeButton;
    private Button? _refreshTargets;
    private Border? _emptyLabel;
    private TextBlock? _emptyText;
    private Grid? _contentRoot;
    private StackPanel? _headerPanel;
    private FrameworkElement? _footer;
    private bool _fitQueued;
    // Green when keys go to the game, amber when a window is chosen but sending is off, grey without a window.
    private static readonly Color SendingColor = Color.FromArgb(255, 76, 175, 80), ReadyColor = Color.FromArgb(255, 230, 162, 60),
        NoTargetColor = Color.FromArgb(255, 140, 140, 140);
    private bool _syncing;
    private ShortcutModOption[] _modOptions = [];
    private object? _modOptionsSource;
    private StackPanel? _buttonList;
    private ScrollViewer? _scroll;
    private DetectedModShortcut[] _bindings = [];
    private ToggleSwitch? _compactToggle;
    private Button? _moreButton;
    private Flyout? _moreFlyout;
    private Button? _clickThroughButton;
    private FrameworkElement[] _detailRows = [];
    private bool _clickThrough;
    // Slots of the overlay's Mod, switched in game when hot switching is on.
    private StackPanel? _slotList;
    private ScrollViewer? _slotScroll;
    // Left and right of the content; the scroll bar has the right one.
    private double PanelMargin => Look.Style is OverlayStyle.Heavy ? 14 : 12;
    private TextBlock? _slotHeader;
    private Grid? _slotHeaderRow;
    private Button? _frameButton, _galleryButton, _slotSwitchOnButton;
    private Button? _slotShuffleButton;
    private Grid? _slotActions;
    private string _slotSignature = string.Empty;
    // Automatic contrast: the user's colour comes back as soon as the condition ends.
    private Color _userTextColor = Color.FromArgb(255, 255, 255, 255);
    private Color? _autoTextColor;
    private DispatcherQueueTimer? _contrastTimer;

    public ShortcutOverlayController(ShortcutPageViewModel shortcuts, LanguageService language, AppearanceService appearance,
        IShortcutOverlayActions actions, DispatcherQueue dispatcher)
    {
        _shortcuts = shortcuts;
        _language = language;
        _appearance = appearance;
        // The overlay follows the app's light or dark theme, like the main window.
        _appearance.ThemeChanged += (_, _) => ApplyTheme();
        _actions = actions;
        _dispatcher = dispatcher;
        _shortcuts.PropertyChanged += OnSettingChanged;
    }

    /// <summary>The overlay window while it exists (shown or hidden).</summary>
    public ShortcutOverlayWindow? Window { get; private set; }

    /// <summary>One shared brush: changing its colour recolours every overlay text at once.</summary>
    public SolidColorBrush TextBrush { get; } = new(Color.FromArgb(255, 255, 255, 255));

    public Brush ElementBrush => Look.ElementBrush;

    // The chosen style (OV-38); a change of it builds the overlay again.
    private OverlayLook Look => _look ??= new OverlayLook(_appearance.IsHighContrast ? null : _shortcuts.OverlayStyle);

    /// <summary>The state slot the overlay marks as current.</summary>
    public string? CurrentSlotId { get; private set; }

    public bool IsVisible => _shortcuts.OverlayVisible;

    public bool IsClickThrough => _clickThrough;

    private string T(string key) => _language.T(key);

    private ElementTheme Theme => _appearance.IsDark ? ElementTheme.Dark : ElementTheme.Light;

    // A colour of the shared design tokens (Themes/Tokens.xaml) in the app's current theme.
    private Color TokenColor(string key)
    {
        static Color? Find(ResourceDictionary dictionary, string theme, string key)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(theme, out object? themed) && themed is ResourceDictionary themeDictionary
                && themeDictionary.TryGetValue(key, out object? value) && value is SolidColorBrush brush)
                return brush.Color;
            foreach (ResourceDictionary merged in dictionary.MergedDictionaries)
                if (Find(merged, theme, key) is { } color) return color;
            return null;
        }
        return Find(Application.Current.Resources, _appearance.IsDark ? "Dark" : "Light", key)
            ?? (_appearance.IsDark ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(228, 0, 0, 0));
    }

    // The default text colour (#FFFFFF, as saved before themes) means "the theme's text"; any other is the user's own.
    private Color UserTextColor()
    {
        string? saved = _shortcuts.OverlayTextColor;
        return string.IsNullOrEmpty(saved) || string.Equals(saved, "#FFFFFF", StringComparison.OrdinalIgnoreCase)
            ? Opaque(TokenColor("AppSecondaryDefaultForegroundBrush")) : ParseTextColor(saved);
    }

    // Text drawn over a translucent panel needs a solid colour; the token's alpha only softens it on an opaque surface.
    private static Color Opaque(Color color) => color.A == 255 ? color
        : Color.FromArgb(255, (byte)(255 - color.A + color.R * color.A / 255), (byte)(255 - color.A + color.G * color.A / 255), (byte)(255 - color.A + color.B * color.A / 255));

    private void ApplyTheme()
    {
        // High contrast has no style: its parts are other ones, not only other colours.
        if (_look is not null && (_look.Style is null) != _appearance.IsHighContrast)
        {
            _userTextColor = UserTextColor();
            if (_autoTextColor is null) TextBrush.Color = _userTextColor;
            Rebuild();
            return;
        }
        ElementTheme theme = Theme;
        if (_titleBar is not null) _titleBar.RequestedTheme = theme;
        if (_contentRoot is not null) _contentRoot.RequestedTheme = theme;
        if (_moreMenu is not null) _moreMenu.RequestedTheme = theme;
        Window?.ApplyTheme(theme, TokenColor("AppElevatedBackgroundBrush"), _shortcuts.OverlayOpacity);
        _userTextColor = UserTextColor();
        if (_autoTextColor is null) TextBrush.Color = _userTextColor;
        ApplyAppearance();
    }

    private string T(string key, params object?[] values) => _language.T(key, values);

    internal static Color ParseTextColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' && uint.TryParse(value[1..], System.Globalization.NumberStyles.HexNumber, null, out uint rgb)
            ? Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : Color.FromArgb(255, 255, 255, 255);

    internal static string FormatTextColor(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public void Open()
    {
        try
        {
            if (Window is null)
            {
                UIElement content = BuildContent();
                var overlay = new ShortcutOverlayWindow(content, _titleBar!, TitleBarControls, TextBrush, Look, T("Common.ModShortcuts"),
                    () => _shortcuts.OverlayPlacements, () => _shortcuts.SelectedTarget?.Handle ?? 0, Theme, TokenColor("AppElevatedBackgroundBrush"), ToolbarShown);
                // Moved or resized by the user: remembered for that display (saved with the settings).
                overlay.PlacementChanged += (bounds, display, maxHeight) =>
                    _shortcuts.OverlayPlacements = OverlayLayoutPolicy.Remember(_shortcuts.OverlayPlacements, bounds, display, maxHeight);
                overlay.BallMoved += (bounds, display) =>
                    _shortcuts.OverlayBallPlacements = OverlayLayoutPolicy.Remember(_shortcuts.OverlayBallPlacements, bounds, display, 0);
                Window = overlay;
                Window.Closed += (_, _) =>
                {
                    // A language rebuild may already have opened a replacement overlay.
                    if (!ReferenceEquals(Window, overlay)) return;
                    Window = null; _shortcuts.OverlayVisible = false; _clickThrough = false;
                    _guideMotion?.Stop(); _guideMotion = null;
                    _guideLayer = null; _guideIndex = -1; _firstGuide = false;
                    _buttonList = null; _scroll = null; _bindings = []; _opacitySlider = _wheelOpacitySlider = null;
                    _pages.Clear(); _pageOffsets.Clear(); _modsPanel = null; _pageBar = null; _modPictures.Clear();
                };
                Window.SetBackgroundOpacity(_shortcuts.OverlayOpacity);
                ApplyToolbar();
            }
            // The first time it opens on the Mods, which is what it is for.
            bool first = !_actions.OverlayGuideSeen;
            if (first) ShowPage(OverlayPage.Mods);
            // Whoever opens the overlay wants the panel, not the ball.
            LeaveBall();
            // Opened again, the row is back although a check was left open.
            if (!_shortcuts.OverlayVisible) ResumeToolbar();
            // The game may have started after the window list was read.
            if (_shortcuts.SelectedTarget is not ShortcutTarget) _actions.RefreshTargets();
            Window.ShowPanel(Animate);
            _shortcuts.OverlayVisible = true;
            Refresh(bindingsChanged: true);
            // Once it is as tall as it will be: EFF's small performance window lies above every other and lets clicks through.
            if (_actions.UsesEff) _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => Window?.StayClearOfEffMonitor());
            // The first time the panel opens, a short tour of what switching a Mod takes (once the parts are laid out).
            if (first) _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, StartFirstGuide);
            // Mods may have been enabled or disabled since the list was read.
            _ = _actions.RefreshDeployedModsAsync();
        }
        catch (Exception ex) { _actions.ReportFailure("OpenShortcutOverlay", ex); }
    }

    public void Hide()
    {
        EndGuide();
        _shortcuts.OverlayVisible = false;
        if (Window is { } window) _ = window.HidePanelAsync(Animate);
    }

    // The app's reduce-motion setting and the system's animation setting both turn the fades off.
    private bool Animate => !_actions.ReduceMotion && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

    public async void Toggle()
    {
        try
        {
            if (_actions.IsClosing || _actions.IsSavingFromOverlay) return;
            // The hotkey is the only way back once the overlay ignores the mouse: first press restores it.
            if (_clickThrough)
            {
                SetClickThrough(false);
                return;
            }
            if (BallShown && _shortcuts.OverlayVisible)
            {
                LeaveBall();
                return;
            }
            if (_shortcuts.OverlayVisible)
            {
                Hide();
                return;
            }
            await _actions.EnsureShortcutsReadAsync();
            if (_actions.IsClosing) return;
            Open();
        }
        catch (Exception ex) { _actions.LogIssue("Toggle shortcut overlay", ex); }
    }

    /// <summary>
    /// Opens the overlay with the check of a hotkey's action (OV-23): something is for the user to decide or to know, so
    /// the action did not run. Slots are shown on their page, where switching is turned on and says what is missing.
    /// </summary>
    /// <param name="reason">Why the action has nothing to do, shown as it is.</param>
    public async Task ReviewAsync(OverlayHotkeyAction action, string? reason = null)
    {
        if (_clickThrough) SetClickThrough(false);
        if (!_shortcuts.OverlayVisible || BallShown) Open();
        if (Window is null) return;
        SuspendToolbar();
        bool slots = action is OverlayHotkeyAction.NextSlot or OverlayHotkeyAction.PreviousSlot or OverlayHotkeyAction.RandomSlot;
        ShowPage(slots ? OverlayPage.Presets : OverlayPage.Mods);
        Refresh(bindingsChanged: true);
        if (reason is not null)
        {
            ShowModCheck(ShuffleKey, [reason], null);
            return;
        }
        switch (action)
        {
            case OverlayHotkeyAction.NextMod or OverlayHotkeyAction.PreviousMod or OverlayHotkeyAction.RandomMod or OverlayHotkeyAction.Wheel: await BeginModToggleAsync(_shortcuts.SelectedMod, stepping: true); break;
            case OverlayHotkeyAction.OriginalLook: await BeginRestoreOriginalAsync(); break;
            case OverlayHotkeyAction.UndoLast: await BeginUndoLastAsync(); break;
        }
    }

    /// <summary>Opens the overlay with the check of an outfit a hotkey picked (OV-33).</summary>
    public async Task ReviewOutfitAsync(string character, OverlayOutfit outfit)
    {
        await ReviewAsync(OverlayHotkeyAction.RandomOutfit);
        if (Window is not null) await BeginOutfitAsync(character, outfit);
    }

    public void Refresh(bool bindingsChanged = false)
    {
        if (Window is not null && _shortcuts.OverlayVisible) UpdateControls(bindingsChanged);
    }

    /// <summary>The overlay is built with localized text; a language switch rebuilds it, open again if it was.</summary>
    public void RebuildForLanguage() => Rebuild();

    // Anew in the same state: open or not, as a ball, and with the mouse going through it.
    private void Rebuild()
    {
        bool visible = _shortcuts.OverlayVisible, ball = BallShown, through = _clickThrough;
        ShortcutOverlayWindow? old = Window;
        EndGuide();
        _look = null;
        _clickThrough = false;
        Window = null; _shortcuts.OverlayVisible = false;
        _buttonList = null; _scroll = null; _bindings = []; _opacitySlider = _wheelOpacitySlider = null;
        _pages.Clear(); _pageOffsets.Clear(); _modsPanel = null; _pageBar = null; _modPictures.Clear();
        old?.Close();
        _bindingControls.Clear();
        if (!visible) return;
        Open();
        if (ball) ShowBall();
        else if (through) SetClickThrough(true);
    }

    public void Close()
    {
        Window?.Close();
        Window = null;
        _contrastTimer?.Stop();
    }

    /// <summary>The slot row is rebuilt on the next refresh even when the slots look the same.</summary>
    public void InvalidateSlots() => _slotSignature = string.Empty;

    /// <summary>The Mod list is filtered again on the next refresh (enabled Mods changed).</summary>
    public void InvalidateModOptions() => _modOptionsSource = null;

    /// <summary>The Mod chosen on the overlay: the page's Mod when it is enabled in game, else none (slots and presets
    /// from the overlay only ever use an enabled Mod).</summary>
    public ShortcutModOption? ModOnOverlay => _modPicker?.SelectedItem is OverlayModChoice { Enabled: true } choice ? choice.Option : null;

    /// <summary>A Mod in the overlay's list: the page's Mod is always there, marked when it is not enabled in game.</summary>
    private sealed record OverlayModChoice(ShortcutModOption Option, string Label, bool Enabled)
    {
        public override string ToString() => Label;
    }

    // The page's settings, applied to the open overlay; the window saves them.
    private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShortcutPageViewModel.OverlayOpacity):
                _opacitySyncing = true;
                try { if (_opacitySlider is not null) _opacitySlider.Value = _shortcuts.OverlayOpacity; }
                finally { _opacitySyncing = false; }
                Window?.SetBackgroundOpacity(_shortcuts.OverlayOpacity);
                ApplyAppearance();
                break;
            case nameof(ShortcutPageViewModel.OverlayElementOpacity):
                ApplyAppearance();
                break;
            case nameof(ShortcutPageViewModel.WheelOpacity):
                _opacitySyncing = true;
                try { if (_wheelOpacitySlider is not null) _wheelOpacitySlider.Value = _shortcuts.WheelOpacity; }
                finally { _opacitySyncing = false; }
                break;
            case nameof(ShortcutPageViewModel.UnnamedCharacter):
                UpdateUnnamed();
                break;
            case nameof(ShortcutPageViewModel.OverlayStyle):
                Rebuild();
                break;
            case nameof(ShortcutPageViewModel.OverlayTextColor):
                _userTextColor = UserTextColor();
                _autoTextColor = null;
                TextBrush.Color = _userTextColor;
                ApplyAppearance();
                break;
            case nameof(ShortcutPageViewModel.OverlayCompactFontSize):
                ApplyKeyFontSize();
                break;
            case nameof(ShortcutPageViewModel.OverlayCompactView):
                ApplyCompactView();
                if (_compactToggle is not null) _compactToggle.IsOn = _shortcuts.OverlayCompactView;
                break;
            case nameof(ShortcutPageViewModel.OverlayAutoContrast):
                UpdateContrastTimer();
                if (!_shortcuts.OverlayAutoContrast) RestoreTextColor();
                break;
            case nameof(ShortcutPageViewModel.OverlayToolbar):
                _toolbarSuspended = false;
                ApplyToolbar();
                break;
            case nameof(ShortcutPageViewModel.OverlaySlotSwitchEnabled):
            case nameof(ShortcutPageViewModel.OverlayCompactSlots):
                InvalidateSlots();
                Refresh(bindingsChanged: true);
                break;
            // The window list, the chosen window and sending show in the overlay as they change on the page.
            case nameof(ShortcutPageViewModel.Targets):
            case nameof(ShortcutPageViewModel.SelectedTarget):
            case nameof(ShortcutPageViewModel.InputEnabled):
                Refresh();
                break;
            case nameof(ShortcutPageViewModel.StatusText):
            case nameof(ShortcutPageViewModel.StatusIsError):
                UpdateStatus();
                break;
            case nameof(ShortcutPageViewModel.HotApply):
                UpdateHotApply();
                break;
            case nameof(ShortcutPageViewModel.RefreshAfterSwitch):
            case nameof(ShortcutPageViewModel.CanRefreshAfterSwitch):
            case nameof(ShortcutPageViewModel.OffersRefreshAfterSwitch):
                UpdateRefreshAfterSwitch();
                break;
            case nameof(ShortcutPageViewModel.TimedShuffleText):
            case nameof(ShortcutPageViewModel.TimedShufflePaused):
                UpdateTimedShuffle();
                break;
            case nameof(ShortcutPageViewModel.OffersShaderCache):
                UpdateShaderCacheOffer();
                break;
            case nameof(ShortcutPageViewModel.OffersWheel):
                UpdateWheelOffer();
                break;
            case nameof(ShortcutPageViewModel.CharacterFollowEnabled):
            case nameof(ShortcutPageViewModel.CharacterFollowLocked):
            case nameof(ShortcutPageViewModel.CharacterFollowStatus):
            case nameof(ShortcutPageViewModel.FollowsSquadBar):
                UpdateFollow();
                break;
            case nameof(ShortcutPageViewModel.HotkeyEnabled):
            case nameof(ShortcutPageViewModel.HotkeyModifiers):
            case nameof(ShortcutPageViewModel.HotkeyKey):
                UpdateCloseTooltip();
                break;
        }
    }

    // The panel's own title bar: status dot, the Mod's name, close. The window makes it the drag area.
    private Grid BuildTitleBar()
    {
        // The heavy look's title is below the notch in its bar.
        _titleBar = new Grid { Padding = Look.Style is OverlayStyle.Heavy ? new Thickness(14, 2, 6, 0) : new Thickness(12, 0, 4, 0), ColumnSpacing = 8, RequestedTheme = Theme };
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _stateDot = Look.Style switch
        {
            OverlayStyle.Industrial => new Rectangle { Width = 9, Height = 9, RenderTransform = new RotateTransform { Angle = 45, CenterX = 4.5, CenterY = 4.5 } },
            OverlayStyle.Heavy => new Rectangle { Width = 9, Height = 9 },
            _ => new Ellipse { Width = 10, Height = 10 }
        };
        _stateDot.VerticalAlignment = VerticalAlignment.Center;
        _stateDot.Fill = new SolidColorBrush(NoTargetColor);
        AutomationProperties.SetAutomationId(_stateDot, "OverlayStateDot");
        _titleText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextStyle"], VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush
        };
        if (Look.Style is OverlayStyle.Heavy) _titleText.FontFamily = OverlayConsole.Lettering;
        AutomationProperties.SetAutomationId(_titleText, "OverlayTitleText");
        _closeButton = new Button
        {
            Content = new FontIcon { Glyph = "\uE8BB", FontSize = 10 }, Width = 40, Height = 32, Padding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)), BorderThickness = new Thickness(0),
            Foreground = TextBrush, AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center
        };
        // Its hover area keeps clear of the panel's cut corner.
        if (Look.Style is OverlayStyle.Industrial) _closeButton.CornerRadius = new CornerRadius(0, 14, 0, 0);
        AutomationProperties.SetAutomationId(_closeButton, "OverlayCloseButton");
        _closeButton.Click += (_, _) => Hide();
        UpdateCloseTooltip();
        _moreButton = new Button
        {
            Content = new FontIcon { Glyph = "\uE712", FontSize = 16 }, Width = 40, Height = 32, Padding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)), BorderThickness = new Thickness(0),
            Foreground = TextBrush, AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center,
            Flyout = BuildMoreFlyout()
        };
        // The last read or send result as a small icon: hovering or focusing it shows the text, clicking it pins the text open.
        // Failures stay in view in the footer instead (UpdateStatus).
        _statusIcon = new FontIcon { Glyph = "\uE946", FontSize = 14 };
        _statusDetails = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 280 };
        _statusButton = new Button
        {
            Content = _statusIcon, Width = 36, Height = 32, Padding = new Thickness(0),
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)), BorderThickness = new Thickness(0),
            Foreground = TextBrush, AllowFocusOnInteraction = false, VerticalAlignment = VerticalAlignment.Center,
            Flyout = new Flyout { Content = _statusDetails, Placement = FlyoutPlacementMode.Bottom, ShouldConstrainToRootBounds = false }
        };
        AutomationProperties.SetAutomationId(_statusButton, "OverlayStatusButton");
        AutomationProperties.SetAutomationId(_moreButton, "OverlayMoreButton");
        AutomationProperties.SetName(_moreButton, T("Dashboard.MoreActions"));
        ToolTipService.SetToolTip(_moreButton, T("Dashboard.MoreActions"));
        Grid.SetColumn(_titleText, 1);
        Grid.SetColumn(_statusButton, 2);
        Grid.SetColumn(_moreButton, 3);
        Button restore = BuildToolbarRestoreButton();
        Grid.SetColumn(restore, 4);
        Button ball = BuildBallButton();
        Grid.SetColumn(ball, 5);
        Grid.SetColumn(_closeButton, 6);
        _titleBar.Children.Add(_stateDot);
        _titleHost = WithTextShadow(_titleText);
        Grid.SetColumn(_titleHost, 1);
        _titleBar.Children.Add(_titleHost);
        Grid toolbar = BuildToolbar();
        Grid.SetColumn(toolbar, 1);
        _titleBar.Children.Add(toolbar);
        _titleBar.Children.Add(_statusButton);
        _titleBar.Children.Add(_moreButton);
        _titleBar.Children.Add(restore);
        _titleBar.Children.Add(ball);
        _titleBar.Children.Add(_closeButton);
        _titleBar.SizeChanged += (_, _) => ArrangeToolbar();
        return _titleBar;
    }

    private IEnumerable<FrameworkElement> TitleBarControls()
    {
        if (_statusButton is not null) yield return _statusButton;
        if (ToolbarShown)
            foreach (Button? button in new[] { _toolbarPrevious, _toolbarNext, _toolbarShuffle, _toolbarUndo, _toolbarRestore })
                if (button is not null) yield return button;
        if (_moreButton is not null) yield return _moreButton;
        if (_ballButton is not null) yield return _ballButton;
        if (_closeButton is not null) yield return _closeButton;
    }

    // The settings used now and then: compact view, click-through, background opacity, reading the files again.
    private Flyout BuildMoreFlyout()
    {
        var menu = new StackPanel { Spacing = 8, Width = 280, RequestedTheme = Theme };
        _moreMenu = menu;
        _compactToggle = new ToggleSwitch
        {
            Header = T("OverlayView.Compact"), IsOn = _shortcuts.OverlayCompactView, OnContent = T("Common.On"), OffContent = T("Common.Off")
        };
        ToolTipService.SetToolTip(_compactToggle, T("OverlayView.CompactHint"));
        AutomationProperties.SetAutomationId(_compactToggle, "OverlayCompactButton");
        AutomationProperties.SetName(_compactToggle, T("OverlayView.Compact"));
        _compactToggle.Toggled += (_, _) => _shortcuts.OverlayCompactView = _compactToggle.IsOn;
        menu.Children.Add(_compactToggle);
        menu.Children.Add(BuildToolbarToggle());
        // The keys' text size in the compact view, where the panel is small and the text should still read well.
        var fontSize = new ComboBox { Header = T("Overlay.CompactFontSize"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (int size in OverlayLayoutPolicy.CompactFontSizes) fontSize.Items.Add(size);
        fontSize.SelectedItem = _shortcuts.OverlayCompactFontSize;
        AutomationProperties.SetAutomationId(fontSize, "OverlayCompactFontSize");
        AutomationProperties.SetName(fontSize, T("Overlay.CompactFontSize"));
        fontSize.SelectionChanged += (_, _) =>
        {
            if (fontSize.SelectedItem is int size) _shortcuts.OverlayCompactFontSize = size;
        };
        menu.Children.Add(fontSize);
        _clickThroughButton = new Button
        {
            Content = T("OverlayView.ClickThrough"), HorizontalAlignment = HorizontalAlignment.Stretch, AllowFocusOnInteraction = false,
            Style = MenuButton
        };
        ToolTipService.SetToolTip(_clickThroughButton, T("OverlayView.ClickThroughHint"));
        AutomationProperties.SetAutomationId(_clickThroughButton, "OverlayClickThroughButton");
        _clickThroughButton.Click += (_, _) =>
        {
            _moreFlyout?.Hide();
            SetClickThrough(true);
        };
        menu.Children.Add(_clickThroughButton);
        _opacitySlider = CreateOpacitySlider(() => _shortcuts.OverlayOpacity, value => _shortcuts.OverlayOpacity = value);
        _opacitySlider.Header = T("ShortcutPanel.Opacity");
        AutomationProperties.SetAutomationId(_opacitySlider, "OverlayOpacitySlider");
        ToolTipService.SetToolTip(_opacitySlider, T("ShortcutPanel.OverlayBackgroundOpacity"));
        menu.Children.Add(_opacitySlider);
        _wheelOpacitySlider = CreateOpacitySlider(() => _shortcuts.WheelOpacity, value => _shortcuts.WheelOpacity = value);
        _wheelOpacitySlider.Header = T("ShortcutPanel.WheelOpacity");
        AutomationProperties.SetAutomationId(_wheelOpacitySlider, "OverlayWheelOpacitySlider");
        ToolTipService.SetToolTip(_wheelOpacitySlider, T("ShortcutPanel.WheelOpacityHint"));
        menu.Children.Add(_wheelOpacitySlider);
        var refresh = new Button { Content = T("ShortcutPanel.ReloadINI"), HorizontalAlignment = HorizontalAlignment.Stretch, AllowFocusOnInteraction = false, Style = MenuButton };
        AutomationProperties.SetAutomationId(refresh, "OverlayRefreshButton");
        refresh.Click += (_, _) =>
        {
            _moreFlyout?.Hide();
            _ = _actions.RunAsync("Refresh overlay", _actions.RefreshFromDiskAsync);
        };
        ToolTipService.SetToolTip(refresh, T("Overlay.ReloadIniHint"));
        menu.Children.Add(refresh);
        // OV-20: the game refresh is its own button, apart from reading the INI again in the app.
        var refreshGame = new Button { Content = T("Overlay.RefreshGame"), HorizontalAlignment = HorizontalAlignment.Stretch, AllowFocusOnInteraction = false, Style = MenuButton };
        AutomationProperties.SetAutomationId(refreshGame, "OverlayRefreshGameButton");
        ToolTipService.SetToolTip(refreshGame, T("Overlay.RefreshGameHint"));
        refreshGame.Click += (_, _) =>
        {
            _moreFlyout?.Hide();
            _ = _actions.RunAsync("Refresh game", _actions.RefreshGameAsync);
        };
        menu.Children.Add(refreshGame);
        // OV-21: only for a game that was seen to follow.
        _refreshAfterSwitch = new ToggleSwitch { Header = T("RefreshAfterSwitch.Title"), OnContent = T("Common.On"), OffContent = T("Common.Off") };
        AutomationProperties.SetAutomationId(_refreshAfterSwitch, "OverlayRefreshAfterSwitch");
        AutomationProperties.SetName(_refreshAfterSwitch, T("RefreshAfterSwitch.Title"));
        ToolTipService.SetToolTip(_refreshAfterSwitch, T("RefreshAfterSwitch.Hint"));
        UpdateRefreshAfterSwitch();
        _refreshAfterSwitch.Toggled += (_, _) => _shortcuts.RefreshAfterSwitch = _refreshAfterSwitch.IsOn;
        menu.Children.Add(_refreshAfterSwitch);
        // The tour of the panel's parts, shown once on the first open; here it can be taken again.
        _guideMenuButton = new Button { Content = T("OverlayGuide.Start"), HorizontalAlignment = HorizontalAlignment.Stretch, AllowFocusOnInteraction = false, Style = MenuButton };
        AutomationProperties.SetAutomationId(_guideMenuButton, "OverlayGuideButton");
        _guideMenuButton.Click += (_, _) =>
        {
            _moreFlyout?.Hide();
            StartGuide();
        };
        menu.Children.Add(_guideMenuButton);
        // Outside the window as well: the toolbar is one row high.
        _moreFlyout = new Flyout { Content = menu, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight, ShouldConstrainToRootBounds = false };
        return _moreFlyout;
    }

    // Close only hides the panel; the hotkey brings it back, so the tooltip says which one.
    private void UpdateCloseTooltip()
    {
        if (_closeButton is null) return;
        (string modifiers, string key) = _shortcuts.HotkeyLabel();
        string text = _shortcuts.HotkeyEnabled ? $"{T("ShortcutPanel.ShowHideOverlay")} ({modifiers}+{key})" : T("ShortcutPanel.ShowHideOverlay");
        ToolTipService.SetToolTip(_closeButton, text);
        AutomationProperties.SetName(_closeButton, text);
    }

    // Three parts below the title bar: the controls (Mod, window, sending), the main area (state slots and keys, which
    // scrolls) and the footer (status and one "Save preset" button for both kinds of preset).
    private UIElement BuildContent()
    {
        // A closed window still owns its controls. Never reparent cached buttons into a new XamlRoot.
        _bindingControls.Clear();
        _textShadows.Clear();
        BuildTitleBar();
        // The overlay window draws the (translucent) background; this content stays transparent.
        // Spacing on the 4/8/12 grid of the J1T tokens (docs/development/UI-Fluent-Design-Plan.md).
        // The heavy look has a line under its title and a scale along the bottom.
        var root = new Grid { Padding = Look.Style is OverlayStyle.Heavy ? new Thickness(PanelMargin, 13, PanelMargin, 25) : new Thickness(PanelMargin, 0, PanelMargin, 12), RowSpacing = 12, RequestedTheme = Theme };
        _contentRoot = root;
        ApplyElementResources(root);
        ApplyElementResources(_titleBar!);
        ApplyAppearance();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ---- Controls: only in-game-safe actions live here: switching Mod and window and arming input. Restoring
        // presets needs the game closed and stays in the main window.
        var panel = new StackPanel { Spacing = 8 };
        _headerPanel = panel;
        _modPicker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = TextBrush,
            PlaceholderText = T("ShortcutPanel.SelectAMod") };
        AutomationProperties.SetAutomationId(_modPicker, "OverlayModPicker");
        ToolTipService.SetToolTip(_modPicker, T("ShortcutPanel.SwitchTheModWhoseShortcutsAre"));
        _modPicker.SelectionChanged += (_, _) =>
        {
            if (_syncing || _modPicker.SelectedItem is not OverlayModChoice chosen) return;
            if (!ReferenceEquals(_shortcuts.SelectedMod, chosen.Option)) _shortcuts.SelectedMod = chosen.Option;
        };
        panel.Children.Add(_modPicker);
        // The window keys go to, chosen here like on the Shortcuts page, with the list read again on demand.
        var targetRow = new Grid { ColumnSpacing = 8 };
        targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _targetPicker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = TextBrush, DisplayMemberPath = nameof(ShortcutTarget.Label),
            PlaceholderText = T("ShortcutPanel.SelectAWindow")
        };
        AutomationProperties.SetAutomationId(_targetPicker, "OverlayTargetPicker");
        AutomationProperties.SetName(_targetPicker, T("ShortcutPanel.TargetGameWindow"));
        ToolTipService.SetToolTip(_targetPicker, T("ShortcutPanel.TargetGameWindow"));
        _targetPicker.SelectionChanged += (_, _) =>
        {
            if (_syncing || _targetPicker.SelectedItem is not ShortcutTarget target || ReferenceEquals(target, _shortcuts.SelectedTarget)) return;
            _shortcuts.SelectedTarget = target;
        };
        _refreshTargets = new Button
        {
            Content = new FontIcon { Glyph = "\uE72C", FontSize = 14 }, Width = 36, Height = 32, Padding = new Thickness(0),
            Foreground = TextBrush, AllowFocusOnInteraction = false, Style = SecondaryButton
        };
        AutomationProperties.SetAutomationId(_refreshTargets, "OverlayRefreshTargetsButton");
        AutomationProperties.SetName(_refreshTargets, T("ShortcutPanel.RefreshWindows"));
        ToolTipService.SetToolTip(_refreshTargets, T("ShortcutPanel.RefreshWindows"));
        _refreshTargets.Click += (_, _) => { _actions.RefreshTargets(); Refresh(); };
        Grid.SetColumn(_refreshTargets, 1);
        targetRow.Children.Add(_targetPicker); targetRow.Children.Add(_refreshTargets);
        panel.Children.Add(targetRow);
        // Sending is a switch: on (green) the keys go to the chosen window, off they go nowhere.
        _sendSwitch = new ToggleSwitch
        {
            OnContent = T("ShortcutPanel.InputOn"), OffContent = T("ShortcutPanel.InputOff"), Foreground = TextBrush,
            MinWidth = 0, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(_sendSwitch, "OverlaySendSwitch");
        AutomationProperties.SetName(_sendSwitch, T("ShortcutPanel.EnableInputToSelectedWindow"));
        ToolTipService.SetToolTip(_sendSwitch, T("ShortcutPanel.ArmOrPauseInputToThe"));
        var sending = new SolidColorBrush(SendingColor);
        foreach (string key in new[] { "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed", "ToggleSwitchStrokeOn" })
            _sendSwitch.Resources[key] = sending;
        _sendSwitch.Toggled += (_, _) =>
        {
            if (_syncing || _sendSwitch.IsOn == _shortcuts.InputEnabled) return;
            _actions.SetInputEnabled(_sendSwitch.IsOn);
            Refresh();
        };
        var sendRow = new Grid();
        sendRow.Children.Add(_sendSwitch);
        panel.Children.Add(sendRow);
        var followRow = BuildFollowRow();
        panel.Children.Add(followRow);
        panel.Children.Add(BuildPageBar());

        // ---- The pages (OV-03), one at a time, each scrolling on its own.
        var pages = new Grid();
        Grid.SetRow(pages, 1);
        // Mods: the Mods of a character as a gallery, to choose which one the overlay shows (OV-04).
        AddPage(pages, OverlayPage.Mods, BuildModsPage(), "OverlayModsScroll");
        // Presets: the state slots, where a switch stands, the repository's combination presets (OV-26) and saving a preset.
        var presets = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Top };
        AddSlotSection(presets);
        AddHotApplyBar(presets);
        AddCombinationSection(presets);
        var savePreset = _savePresetButton = new DropDownButton
        {
            Content = T("ShortcutPanel.SavePreset"), Foreground = TextBrush, HorizontalAlignment = HorizontalAlignment.Stretch,
            AllowFocusOnInteraction = false
        };
        AutomationProperties.SetAutomationId(savePreset, "OverlaySavePresetButton");
        var saveMenu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft };
        var saveCombination = new MenuFlyoutItem { Text = T("Overlay.SaveCombinationPreset") };
        ToolTipService.SetToolTip(saveCombination, T("ShortcutPanel.SaveTheEnabledModCombinationAnd"));
        saveCombination.Click += (_, _) => _ = _actions.SaveCombinationPresetAsync();
        var saveSingle = new MenuFlyoutItem { Text = T("ShortcutPanel.SaveSingleModPreset") };
        saveSingle.Click += (_, _) => _ = _actions.SaveSingleModPresetAsync();
        saveMenu.Items.Add(saveCombination);
        saveMenu.Items.Add(saveSingle);
        savePreset.Flyout = saveMenu;
        presets.Children.Add(savePreset);
        AddPage(pages, OverlayPage.Presets, presets, "OverlayPresetsScroll");
        // Keys: the Mod's bindings (or what to do next when there are none).
        var main = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Top };
        _emptyText = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush };
        AutomationProperties.SetAutomationId(_emptyText, "OverlayEmptyText");
        _emptyLabel = Label(_emptyText);
        _emptyLabel.Padding = new Thickness(12, 10, 12, 10);
        _buttonList = new StackPanel { Spacing = 6 };
        main.Children.Add(_buttonList);
        _scroll = AddPage(pages, OverlayPage.Keys, main, "OverlayMainScroll");
        AddPage(pages, OverlayPage.Performance, BuildPerformancePage(), "OverlayPerformanceScroll");
        if (Page == OverlayPage.Performance && !_actions.UsesEff) ShowPage(OverlayPage.Mods);
        SelectPageItem();

        // ---- Footer: a failure the user should act on, on every page.
        // The status as an InfoBar, like the Shortcuts page's; a warning while no window is chosen.
        _statusBar = new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Error };
        AutomationProperties.SetAutomationId(_statusBar, "OverlayStatusBar");
        var footer = new StackPanel { Spacing = 8 };
        footer.Children.Add(_statusBar);
        footer.Children.Add(BuildRefreshOffer());
        footer.Children.Add(BuildShaderCacheOffer());
        footer.Children.Add(BuildWheelOffer());
        _footer = footer;
        Grid.SetRow(footer, 2);

        _detailRows = [targetRow, sendRow, followRow, footer, savePreset];
        ApplyCompactView();
        root.Children.Add(panel); root.Children.Add(pages); root.Children.Add(footer);
        // The window's height follows these (ShortcutOverlayWindow.FitContentHeight).
        panel.SizeChanged += (_, _) => QueueFit();
        footer.SizeChanged += (_, _) => QueueFit();
        _bindings = [];
        _listSignature = string.Empty;
        _modOptionsSource = null;
        UpdateControls();
        return root;
    }

    // After a layout pass: the three parts and the spacing between them, so the panel is as tall as what it shows.
    private void QueueFit()
    {
        if (_fitQueued) return;
        _fitQueued = true;
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _fitQueued = false;
            if (ToolbarShown)
            {
                Window?.FitToolbar();
                return;
            }
            if (Window is null || _contentRoot is null || _headerPanel is null || ShownPageContent is not { } page || _footer is null) return;
            // The grid keeps the spacing between its three rows even when a row is empty or collapsed (the compact view).
            double height = _contentRoot.Padding.Top + _headerPanel.ActualHeight + page.ActualHeight
                + 2 * _contentRoot.RowSpacing + _contentRoot.Padding.Bottom;
            if (_footer.Visibility == Visibility.Visible) height += _footer.ActualHeight;
            Window.FitContentHeight(height);
        });
    }

    // The main window's secondary button (Styles/Controls.xaml) in the overlay's style, whose backing colour applies on top.
    private Style SecondaryButton => Look.ButtonStyle;

    // The menus beside the panel look like the app's.
    private static Style MenuButton => (Style)Application.Current.Resources["SecondaryButtonStyle"];

    private Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Style = SecondaryButton };
        button.Click += (_, _) => action();
        return button;
    }

    private Slider CreateOpacitySlider(Func<int> read, Action<int> write)
    {
        var slider = new Slider
        {
            Minimum = ShortcutOverlayWindow.MinimumOpacity, Maximum = 100, StepFrequency = 5,
            SmallChange = 5, Value = read()
        };
        // WinUI raises ValueChanged while the template loads (observed resetting to the minimum);
        // only react to changes after the slider is live, and restore the saved value first.
        bool live = false;
        slider.Loaded += (_, _) =>
        {
            if (live) return;
            slider.Value = read();
            live = true;
        };
        slider.ValueChanged += (_, e) =>
        {
            if (!live || _opacitySyncing || (int)Math.Round(e.NewValue) == read()) return;
            write((int)Math.Round(e.NewValue));
        };
        return slider;
    }

    private void UpdateControls(bool bindingsChanged = true)
    {
        if (_buttonList is null) return;
        ShortcutModOption? current = _shortcuts.SelectedMod;
        bool currentEnabled = current is not null && _actions.IsModDeployed(current);
        _syncing = true;
        try
        {
            // The overlay shows the same Mod as the page. In game only enabled Mods do anything, so the list holds those,
            // plus the page's Mod marked "not enabled" when it is not (its keys are shown but cannot be sent).
            object? source = _shortcuts.ModOptions;
            ShortcutModOption[] all = source as ShortcutModOption[] ?? [];
            if (!ReferenceEquals(_modOptionsSource, source) || (current is not null && !_modOptions.Contains(current)))
            {
                _modOptionsSource = source;
                _modOptions = all.Where(_actions.IsModDeployed).ToArray();
                var choices = _modOptions.Select(option => new OverlayModChoice(option, option.Label, true)).ToList();
                if (current is not null && !currentEnabled)
                    choices.Insert(0, new OverlayModChoice(current, T("Overlay.NotEnabledSuffix", current.Label), false));
                _modPicker!.ItemsSource = choices;
            }
            _modPicker!.SelectedItem = (_modPicker.ItemsSource as List<OverlayModChoice>)?.FirstOrDefault(choice => ReferenceEquals(choice.Option, current));
            _modPicker.PlaceholderText = _modOptions.Length == 0 ? T("ShortcutPanel.NoEnabledMods") : T("ShortcutPanel.SelectAMod");
            if (!ReferenceEquals(_targetPicker!.ItemsSource, _shortcuts.Targets)) _targetPicker.ItemsSource = _shortcuts.Targets;
            _targetPicker.SelectedItem = _shortcuts.SelectedTarget is { } target ? _shortcuts.Targets.FirstOrDefault(item => ReferenceEquals(item, target)) : null;
            _sendSwitch!.IsOn = _shortcuts.InputEnabled;
            _followSwitch!.IsOn = _shortcuts.CharacterFollowEnabled;
        }
        finally { _syncing = false; }
        UpdateTitle(current);
        UpdatePerformanceTab();
        UpdateStatus();
        UpdateHotApply();
        UpdateModsPage(_shortcuts.ModOptions as ShortcutModOption[] ?? [], current);
        UpdateCombinationSection();
        // Status-only updates never enumerate bindings or rebuild slots.
        if (!bindingsChanged) return;
        UpdateSlotSection();
        DetectedModShortcut[] visible = current is null ? [] : _shortcuts.VisibleShortcuts();
        string? empty = current is null ? (_modOptions.Length == 0 ? T("Overlay.EmptyNoEnabledMods") : T("ShortcutPanel.SelectAMod"))
            : !currentEnabled ? T("Overlay.ModNotEnabled", current.Label)
            : visible.Length > 0 ? null
            : _shortcuts.Detected.Count > 0 ? T("ShortcutPanel.BindingsThatCannotBeSentAre", _shortcuts.Detected.Count) : T("ShortcutPanel.NoBindingsTitle");
        _emptyText!.Text = empty ?? string.Empty;
        string listSignature = $"{currentEnabled}|{empty}";
        if (_bindings.SequenceEqual(visible) && listSignature == _listSignature) return;
        _bindings = visible;
        _listSignature = listSignature;
        _buttonList.Children.Clear();
        if (empty is not null) _buttonList.Children.Add(_emptyLabel!);
        if (currentEnabled && _bindings.Any(shortcut => shortcut.Cycle.Length > 0)) _buttonList.Children.Add(WorldKeysNote());
        foreach (var shortcut in _bindings)
        {
            if (!_bindingControls.TryGetValue(shortcut, out Button? control))
                _bindingControls[shortcut] = control = CreateBindingButton(shortcut);
            // A Mod that is not enabled shows its keys, but they cannot be sent.
            control.IsEnabled = currentEnabled && ShortcutKeyPlan.Explain(shortcut.RawKey) == ShortcutUnsupportedReason.None;
            _buttonList.Children.Add(control);
        }
        if (_bindingControls.Count > 768) _bindingControls.Clear();
        _scroll?.ChangeView(null, 0, null, true);
        QueueFit();
    }

    // Above the switches of an EFF Mod. One converted from a Mod with a menu got keys nobody chose for the open world.
    private FrameworkElement WorldKeysNote()
    {
        var text = new TextBlock { Text = T("Eff.WorldKeysNote"), FontSize = 12, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(text, "OverlayWorldKeysNote");
        return Label(text);
    }

    private string _listSignature = string.Empty;

    // The Mod's name in the title bar and the dot: green sending, amber a window but not sending, grey no window.
    private void UpdateTitle(ShortcutModOption? current)
    {
        if (_titleText is null || _stateDot is null) return;
        _titleText.Text = current?.Label ?? T("ShortcutPanel.SelectAMod");
        // In the Shortcuts page's words: the target game window and whether input is on.
        string input = _shortcuts.InputEnabled ? T("ShortcutPanel.InputOn") : T("ShortcutPanel.InputOff");
        (Color color, string state) = _shortcuts.SelectedTarget is not { } target
            ? (NoTargetColor, $"{T("ShortcutPanel.TargetGameWindow")}: {T("ShortcutPanel.NoTargetYet")} · {input}")
            : (_shortcuts.InputEnabled ? SendingColor : ReadyColor, $"{T("ShortcutPanel.TargetGameWindow")}: {target.Label} · {input}");
        ((SolidColorBrush)_stateDot.Fill).Color = color;
        ToolTipService.SetToolTip(_stateDot, state);
        AutomationProperties.SetName(_stateDot, state);
    }

    // A binding on the overlay: its keys as key caps (as on the Shortcuts page) beside what it does; the row sends it.
    private Button CreateBindingButton(DetectedModShortcut shortcut)
    {
        ShortcutUnsupportedReason reason = ShortcutKeyPlan.Explain(shortcut.RawKey);
        bool supported = reason == ShortcutUnsupportedReason.None;
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var keys = new KeyVisual { Keys = shortcut.Shortcut, VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var description = new TextBlock { Text = ModShortcutDescriptionFormatter.Describe(shortcut, useEnglish: !_language.IsChinese), TextWrapping = TextWrapping.Wrap };
        string source = $"{shortcut.SourceFile} · [{shortcut.Section}]";
        if (shortcut.Condition.Length > 0) source += " · " + T("ShortcutPanel.Condition") + shortcut.Condition;
        if (shortcut.Behavior.Equals("hold", StringComparison.OrdinalIgnoreCase)) source += " · " + T("ShortcutPanel.HoldForConfiguredDuration");
        var sourceText = new TextBlock { Text = source, FontSize = 12, Opacity = .65, TextWrapping = TextWrapping.Wrap };
        description.Foreground = sourceText.Foreground = TextBrush;
        text.Children.Add(WithTextShadow(description));
        text.Children.Add(sourceText);
        if (!supported)
            text.Children.Add(new TextBlock
            {
                Text = T("ShortcutPanel.CannotSend") + UnsupportedReasonText(reason) + T("ShortcutPanel.Key", shortcut.RawKey),
                FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 230, 150, 60))
            });
        Grid.SetColumn(text, 1);
        row.Children.Add(keys);
        row.Children.Add(text);
        var button = new Button
        {
            Content = row, IsEnabled = supported, HorizontalAlignment = HorizontalAlignment.Stretch, Style = SecondaryButton,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 8),
            AllowFocusOnInteraction = false
        };
        Look.MarkRow(button, chosen: false);
        AutomationProperties.SetName(button, shortcut.Shortcut + " · " + description.Text);
        button.Click += async (_, _) => await _actions.RunAsync("Send shortcut", () => _actions.SendShortcutAsync(shortcut));
        button.FontSize = _shortcuts.OverlayCompactView ? _shortcuts.OverlayCompactFontSize : 14;
        return button;
    }

    private string UnsupportedReasonText(ShortcutUnsupportedReason reason) => reason switch
    {
        ShortcutUnsupportedReason.Mouse => T("ShortcutPanel.MouseButtonAModMenuClick"),
        ShortcutUnsupportedReason.Controller => T("ShortcutPanel.ControllerButtonKeyboardInputCannotEmulate"),
        ShortcutUnsupportedReason.UnknownKey => T("ShortcutPanel.ContainsAnUnrecognizedKeyName"),
        ShortcutUnsupportedReason.Contradictory => T("ShortcutPanel.ContradictoryKeyConstraints"),
        ShortcutUnsupportedReason.TooManyKeys => T("ShortcutPanel.TooManyKeysHeldAtOnce"),
        ShortcutUnsupportedReason.SystemShortcut => T("ShortcutPanel.WouldTriggerASystemActionSuch"),
        _ => T("ShortcutPanel.NoKeyToPress")
    };

    // ---- Appearance: backings, shadows, compact view and click-through ----

    private bool UsesLightBacking => OverlayAppearancePolicy.UsesLightBacking(TextBrush.Color.R, TextBrush.Color.G, TextBrush.Color.B);

    // The brushes are shared, so changing them restyles everything in the open overlay.
    private void ApplyAppearance()
    {
        bool light = UsesLightBacking;
        Look.PaintElements(_appearance.IsDark, light, _shortcuts.OverlayElementOpacity);
        bool show = OverlayAppearancePolicy.ShowTextShadow(_shortcuts.OverlayOpacity);
        Color shadowColor = light ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 0, 0, 0);
        foreach ((SpriteVisual visual, DropShadow shadow) in _textShadows)
        {
            visual.IsVisible = show;
            shadow.Color = shadowColor;
        }
    }

    // Lightweight styling: the controls' own templates pick these up in every visual state. Also for the layers
    // the window shows inside the overlay (the slot gallery).
    public void ApplyElementResources(FrameworkElement root) => Look.ApplyTo(root, TextBrush);

    /// <summary>A text on its own backing, readable over any scene.</summary>
    public Border Label(TextBlock text) => new()
    {
        Child = WithTextShadow(text), Background = ElementBrush, CornerRadius = Look.Corner,
        Padding = new Thickness(8, 2, 8, 2), VerticalAlignment = text.VerticalAlignment
    };

    private FrameworkElement WithTextShadow(TextBlock text)
    {
        var anchor = new Canvas { IsHitTestVisible = false };
        var host = new Grid { VerticalAlignment = text.VerticalAlignment };
        host.Children.Add(anchor);
        host.Children.Add(text);
        Compositor compositor = ElementCompositionPreview.GetElementVisual(anchor).Compositor;
        DropShadow shadow = compositor.CreateDropShadow();
        shadow.BlurRadius = 3;
        shadow.Offset = new Vector3(1, 1, 0);
        shadow.Opacity = .95f;
        SpriteVisual visual = compositor.CreateSpriteVisual();
        visual.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(anchor, visual);
        // The mask is a snapshot of the text, so it must follow text and size changes.
        void Refresh()
        {
            if (text.ActualWidth <= 0 || text.ActualHeight <= 0) return;
            visual.Size = new Vector2((float)text.ActualWidth, (float)text.ActualHeight);
            shadow.Mask = text.GetAlphaMask();
        }
        text.SizeChanged += (_, _) => Refresh();
        text.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Refresh());
        _textShadows.Add((visual, shadow));
        visual.IsVisible = OverlayAppearancePolicy.ShowTextShadow(_shortcuts.OverlayOpacity);
        shadow.Color = UsesLightBacking ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 0, 0, 0);
        return host;
    }

    // Read results and hints sit behind the title-row icon (a warning icon while no window is chosen); a failure
    // the user should act on is shown in full above the save button until the next result replaces it.
    private void UpdateStatus()
    {
        if (_statusBar is null || _statusButton is null || _statusIcon is null || _statusDetails is null) return;
        string text = _shortcuts.StatusText;
        bool error = _shortcuts.StatusIsError && text.Length > 0;
        _statusBar.Message = text;
        _statusBar.Visibility = error ? Visibility.Visible : Visibility.Collapsed;
        bool warning = _shortcuts.SelectedTarget is null;
        _statusIcon.Glyph = warning ? "\uE7BA" : "\uE946";
        // The toolbar has no footer: a failure is behind the icon there, and only that is.
        _statusButton.Visibility = text.Length > 0 && error == ToolbarShown ? Visibility.Visible : Visibility.Collapsed;
        if (ToolbarShown && error) _statusIcon.Glyph = ((char)0xE7BA).ToString();
        _statusDetails.Text = text;
        ToolTipService.SetToolTip(_statusButton, text);
        string name = T("Overlay.Status");
        AutomationProperties.SetName(_statusButton, name);
        AutomationProperties.SetHelpText(_statusButton, text);
        ArrangeToolbar();
        QueueFit();
    }

    // OV-08: where the last slot switch stands, in the body so the compact view shows it too. The loader sends no
    // receipt, so the best it says is "check in game", never that the game shows the slot. Only a missing F10 offers
    // a retry, which sends F10 again without deploying or writing.
    private void AddHotApplyBar(StackPanel panel)
    {
        _retryReloadButton = new Button { Content = T("Overlay.RetryReload"), AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(_retryReloadButton, "OverlayRetryReloadButton");
        _retryReloadButton.Click += (_, _) => _ = _actions.RunAsync("Overlay reload retry", _actions.RetryReloadAsync);
        _hotApplyBar = new InfoBar { IsOpen = false, IsClosable = true, ActionButton = _retryReloadButton };
        AutomationProperties.SetAutomationId(_hotApplyBar, "OverlayHotApplyBar");
        _hotApplyBar.CloseButtonClick += (_, _) =>
        {
            if (_shortcuts.HotApply is { IsBusy: false }) _shortcuts.HotApply = null;
        };
        panel.Children.Add(_hotApplyBar);
    }

    private void UpdateHotApply()
    {
        if (_hotApplyBar is null || _retryReloadButton is null) return;
        HotApplyStatus? status = _shortcuts.HotApply;
        _hotApplyBar.IsOpen = status is not null;
        if (status is not null)
        {
            string title = status.Subject + " · " + status.Stage switch
            {
                HotApplyStage.Preparing => T("Overlay.HotApplyPreparing"),
                HotApplyStage.Written => T("Overlay.HotApplyWritten"),
                HotApplyStage.ReloadSent => T("Overlay.HotApplyReloadSent"),
                HotApplyStage.CheckInGame => T("Overlay.HotApplyCheckInGame"),
                _ => T("Overlay.HotApplyFailed")
            };
            string message = HotApplyMessage(status);
            _hotApplyBar.Title = title;
            _hotApplyBar.Message = message;
            _hotApplyBar.Severity = status switch
            {
                { Stage: HotApplyStage.Failed, Failure: HotApplyFailure.KeyNotSent or HotApplyFailure.FileOverwritten } => InfoBarSeverity.Warning,
                { Stage: HotApplyStage.Failed } => InfoBarSeverity.Error,
                _ => InfoBarSeverity.Informational
            };
            _hotApplyBar.IsClosable = !status.IsBusy;
            _retryReloadButton.Visibility = status.CanRetryReload ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(_hotApplyBar, title);
            AutomationProperties.SetHelpText(_hotApplyBar, message);
        }
        QueueFit();
    }

    private string HotApplyMessage(HotApplyStatus status) => status switch
    {
        { Stage: HotApplyStage.Preparing } => T("Overlay.HotApplyPreparingText"),
        { Stage: HotApplyStage.Written } => T("Overlay.HotApplyWrittenText"),
        { Stage: HotApplyStage.ReloadSent } => T("HotReload.Applying"),
        { Stage: HotApplyStage.CheckInGame } => T("Overlay.HotApplyCheckInGameText"),
        { Failure: HotApplyFailure.KeyNotSent } => T("HotReload.KeyNotSent", status.Detail ?? string.Empty),
        { Failure: HotApplyFailure.OverwrittenBeforeReload } => T("HotReload.OverwrittenBeforeReload"),
        { Failure: HotApplyFailure.FileOverwritten } => T("HotReload.FileOverwritten"),
        _ => T("HotReload.SwitchFailed", status.Subject) + status.Detail
    };

    // OV-21: asked once, at the moment it matters: a Mod was just switched and the game still shows the old one. Yes also
    // refreshes the game now; closing the question is a no, and the ⋯ menu and the Shortcuts page keep the switch.
    private InfoBar BuildRefreshOffer()
    {
        var yes = new Button { Content = T("RefreshAfterSwitch.Yes"), AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(yes, "OverlayRefreshOfferYes");
        yes.Click += (_, _) =>
        {
            _shortcuts.RefreshAfterSwitch = true;
            _ = _actions.RunAsync("Refresh game", _actions.RefreshGameAsync);
        };
        _refreshOffer = new InfoBar { Title = T("RefreshAfterSwitch.OfferTitle"), Message = T("RefreshAfterSwitch.Offer"), ActionButton = yes, IsClosable = true };
        AutomationProperties.SetAutomationId(_refreshOffer, "OverlayRefreshOffer");
        AutomationProperties.SetName(_refreshOffer, T("RefreshAfterSwitch.OfferTitle"));
        _refreshOffer.CloseButtonClick += (_, _) => _actions.DeclineRefreshAfterSwitch();
        UpdateRefreshAfterSwitch();
        return _refreshOffer;
    }

    // The user is waiting for the game just now. It says what is written, as yes writes it at once.
    private InfoBar BuildShaderCacheOffer()
    {
        var yes = new Button { Content = T("ShaderCache.Yes"), AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(yes, "OverlayShaderCacheOfferYes");
        yes.Click += (_, _) => _ = _actions.RunAsync("Keep the loader's compiled shaders", _actions.TurnOnShaderCacheAsync);
        _shaderCacheOffer = new InfoBar { Title = T("ShaderCache.OfferTitle"), Message = T("ShaderCache.Offer"), ActionButton = yes, IsClosable = true };
        AutomationProperties.SetAutomationId(_shaderCacheOffer, "OverlayShaderCacheOffer");
        AutomationProperties.SetName(_shaderCacheOffer, T("ShaderCache.OfferTitle"));
        _shaderCacheOffer.CloseButtonClick += (_, _) => _actions.DeclineShaderCache();
        UpdateShaderCacheOffer();
        return _shaderCacheOffer;
    }

    private void UpdateShaderCacheOffer()
    {
        if (_shaderCacheOffer is not null) _shaderCacheOffer.IsOpen = _shortcuts.OffersShaderCache;
        QueueFit();
    }

    // Offered at the moment it helps: after several switches on the panel, and only once.
    private InfoBar BuildWheelOffer()
    {
        var yes = new Button { Content = T("ActionHotkeys.Suggest"), AllowFocusOnInteraction = false };
        AutomationProperties.SetAutomationId(yes, "OverlayWheelOfferYes");
        ToolTipService.SetToolTip(yes, T("ActionHotkeys.SuggestHint"));
        yes.Click += (_, _) => _ = _actions.RunAsync("Suggest a wheel hotkey", _actions.SuggestWheelHotkeyAsync);
        _wheelOffer = new InfoBar { Title = T("Wheel.OfferTitle"), Message = T("Wheel.Offer"), ActionButton = yes, IsClosable = true };
        AutomationProperties.SetAutomationId(_wheelOffer, "OverlayWheelOffer");
        AutomationProperties.SetName(_wheelOffer, T("Wheel.OfferTitle"));
        _wheelOffer.CloseButtonClick += (_, _) => _actions.DeclineWheel();
        UpdateWheelOffer();
        return _wheelOffer;
    }

    private void UpdateWheelOffer()
    {
        if (_wheelOffer is not null) _wheelOffer.IsOpen = _shortcuts.OffersWheel;
        QueueFit();
    }

    private void UpdateRefreshAfterSwitch()
    {
        if (_refreshAfterSwitch is not null)
        {
            _refreshAfterSwitch.IsOn = _shortcuts.RefreshAfterSwitch;
            _refreshAfterSwitch.Visibility = _shortcuts.CanRefreshAfterSwitch ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_refreshOffer is not null) _refreshOffer.IsOpen = _shortcuts.OffersRefreshAfterSwitch;
        QueueFit();
    }

    private void ApplyCompactView()
    {
        Visibility visibility = _shortcuts.OverlayCompactView ? Visibility.Collapsed : Visibility.Visible;
        foreach (FrameworkElement row in _detailRows) row.Visibility = visibility;
        ApplyKeyFontSize();
        QueueFit();
    }

    // The compact view uses the chosen text size for the keys; the full view the body size.
    private void ApplyKeyFontSize()
    {
        double size = _shortcuts.OverlayCompactView ? _shortcuts.OverlayCompactFontSize : 14;
        foreach (Button key in _bindingControls.Values) key.FontSize = size;
    }

    private void SetClickThrough(bool enabled)
    {
        if (Window is null) return;
        // Without the hotkey the user could not get the mouse back, short of closing the app.
        if (enabled && (!_shortcuts.HotkeyEnabled || !_actions.HotkeyAvailable))
        {
            _shortcuts.ReportError(T("OverlayView.ClickThroughNeedsHotkey"));
            if (_shortcuts.OverlayCompactView) _shortcuts.OverlayCompactView = false;
            Refresh(bindingsChanged: true);
            return;
        }
        // The mouse could not reach the tour's buttons any more.
        if (enabled && IsGuiding) FinishGuide();
        _clickThrough = enabled;
        Window.SetClickThrough(enabled);
        // The status row is hidden in the compact view, and this is the one thing that must stay visible.
        _clickThroughButton!.Content = enabled ? T("OverlayView.ClickThroughActive") : T("OverlayView.ClickThrough");
        _shortcuts.StatusText = enabled ? T("OverlayView.ClickThroughOn") : T("OverlayView.ClickThroughOff");
        Refresh(bindingsChanged: true);
    }

    // ---- Automatic contrast ----

    // While the overlay is very transparent, look at what is behind it every couple of seconds and use dark or
    // light text to match.
    private void UpdateContrastTimer()
    {
        bool wanted = _shortcuts.OverlayAutoContrast && ShortcutOverlayWindow.CanExcludeFromCapture;
        if (wanted && _contrastTimer is null)
        {
            _contrastTimer = _dispatcher.CreateTimer();
            _contrastTimer.Interval = TimeSpan.FromSeconds(1.5);
            _contrastTimer.Tick += (_, _) => CheckContrast();
        }
        if (wanted) _contrastTimer!.Start();
        else _contrastTimer?.Stop();
    }

    private void CheckContrast()
    {
        // Only when the scene shows through and nothing else is going on in the overlay.
        if (Window is not { } overlay || !_shortcuts.OverlayVisible || overlay.ShowsLayer || overlay.ShowsBall || _actions.IsSavingFromOverlay
            || !OverlayAppearancePolicy.ShowTextShadow(_shortcuts.OverlayOpacity) || overlay.ClientArea is not { } area)
        {
            RestoreTextColor();
            return;
        }
        byte[]? pixels;
        overlay.BeginCaptureExclusion();
        try { pixels = CharacterScreenCapture.CaptureScreenArea(area); }
        finally { overlay.EndCaptureExclusion(); }
        if (pixels is null) return;
        bool darkNow = _autoTextColor == AutoDarkText;
        Color wanted = OverlayAppearancePolicy.PrefersDarkText(OverlayAppearancePolicy.AverageLuminance(pixels), darkNow) ? AutoDarkText : AutoLightText;
        if (_autoTextColor == wanted) return;
        if (_autoTextColor is null) _userTextColor = TextBrush.Color;
        _autoTextColor = wanted;
        TextBrush.Color = wanted;
        ApplyAppearance();
    }

    private void RestoreTextColor()
    {
        if (_autoTextColor is null) return;
        _autoTextColor = null;
        TextBrush.Color = _userTextColor;
        ApplyAppearance();
    }

    // ---- Character recognition: the Shortcuts page's character follow, switched and taught from here ----

    // On: the Mod follows the character the game shows (ShortcutPanelService.CharacterFollow). "Remember" saves what the
    // game shows now as one more reference of the chosen Mod's character, then turns recognition on.
    private Button? _rememberButton;

    private Grid BuildFollowRow()
    {
        _followSwitch = new ToggleSwitch
        {
            OnContent = T("Overlay.RecognizeCharacter"), OffContent = T("Overlay.RecognizeCharacter"), Foreground = TextBrush,
            MinWidth = 0, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAutomationId(_followSwitch, "OverlayFollowSwitch");
        AutomationProperties.SetName(_followSwitch, T("CharacterFollow.AutomaticallyFollowCharacterShortcuts"));
        _followSwitch.Toggled += (_, _) =>
        {
            if (_syncing || _followSwitch.IsOn == _shortcuts.CharacterFollowEnabled) return;
            _shortcuts.CharacterFollowEnabled = _followSwitch.IsOn;
            UpdateFollow();
        };
        var remember = ActionButton(T("Overlay.RememberCharacter"), () => _ = _actions.RunAsync("Remember character", _actions.RememberCharacterAsync));
        remember.Foreground = TextBrush;
        remember.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(remember, "OverlayRememberCharacterButton");
        _rememberButton = remember;
        // The view stays on its character while recognition goes on (OV-07); the icon takes the toggle's own colour.
        var followLock = _followLock = new ToggleButton
        {
            Content = new FontIcon { Glyph = "\uE72E", FontSize = 12 }, Foreground = TextBrush, AllowFocusOnInteraction = false,
            Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetAutomationId(followLock, "OverlayFollowLock");
        AutomationProperties.SetName(followLock, T("CharacterFollow.Lock"));
        AutomationProperties.SetHelpText(followLock, T("CharacterFollow.LockHint"));
        ToolTipService.SetToolTip(followLock, T("CharacterFollow.Lock") + "\n" + T("CharacterFollow.LockHint"));
        followLock.Checked += (_, _) => SetFollowLock(true);
        followLock.Unchecked += (_, _) => SetFollowLock(false);
        _followStatus = new TextBlock { FontSize = 12, Foreground = TextBrush, Opacity = .8, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(_followStatus, "OverlayFollowStatus");
        var row = new Grid { ColumnSpacing = 8, RowSpacing = 2 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(remember, 1);
        // The lock stands beside the line that says where the view is locked; above, it would cut the switch's words.
        var state = new Grid { ColumnSpacing = 6 };
        state.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        state.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        state.Children.Add(Label(_followStatus));
        Grid.SetColumn(followLock, 1);
        state.Children.Add(followLock);
        Grid.SetRow(state, 1);
        Grid.SetColumnSpan(state, 2);
        row.Children.Add(_followSwitch); row.Children.Add(remember); row.Children.Add(state);
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _unnamedPanel = CreateUnnamedPanel();
        Grid.SetRow(_unnamedPanel, 2);
        Grid.SetColumnSpan(_unnamedPanel, 2);
        row.Children.Add(_unnamedPanel);
        UpdateFollow();
        UpdateUnnamed();
        return row;
    }

    private void SetFollowLock(bool locked)
    {
        if (_syncing || _shortcuts.CharacterFollowLocked == locked) return;
        _shortcuts.CharacterFollowLocked = locked;
        UpdateFollow();
    }

    private void UpdateFollow()
    {
        if (_followSwitch is null || _followStatus is null) return;
        bool syncing = _syncing;
        _syncing = true;
        try
        {
            _followSwitch.IsOn = _shortcuts.CharacterFollowEnabled;
            if (_followLock is not null)
            {
                _followLock.IsEnabled = _shortcuts.CharacterFollowEnabled;
                _followLock.IsChecked = _shortcuts.CharacterFollowLocked;
            }
        }
        finally { _syncing = syncing; }
        _followStatus.Text = _shortcuts.CharacterFollowStatus;
        ToolTipService.SetToolTip(_followSwitch, _shortcuts.FollowsSquadBar ? T("SquadBar.Hint") : T("Overlay.RecognizeCharacterHint"));
        if (_rememberButton is not null) ToolTipService.SetToolTip(_rememberButton, _shortcuts.FollowsSquadBar ? T("SquadBar.RememberHint") : T("Overlay.RememberCharacterHint"));
    }

    // A portrait of the squad bar nobody knows yet: its picture and the characters, one click to name it. Those with an enabled
    // Mod are buttons, being the likely ones; the others are in a list. Nothing has to be answered: the view just stays.
    // The parts stay for as long as the panel does: taking a list away that has just been used ended the app.
    private StackPanel CreateUnnamedPanel()
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(panel, "OverlayUnnamed");
        var ignore = ActionButton(T("SquadBar.Ignore"), () => Name(_shortcuts.UnnamedCharacter, null));
        ignore.Foreground = TextBrush;
        AutomationProperties.SetAutomationId(ignore, "OverlayUnnamedIgnore");
        ToolTipService.SetToolTip(ignore, T("SquadBar.IgnoreHint"));
        var question = new TextBlock { Text = T("SquadBar.Who"), FontSize = 12, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(question, "OverlayUnnamedText");
        var head = new Grid { ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _unnamedPicture = new Border { Width = 52, Height = 48, CornerRadius = Look.PictureCorner, VerticalAlignment = VerticalAlignment.Center };
        Border words = Label(question);
        words.VerticalAlignment = ignore.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(words, 1);
        Grid.SetColumn(ignore, 2);
        head.Children.Add(_unnamedPicture);
        head.Children.Add(words);
        head.Children.Add(ignore);
        panel.Children.Add(head);

        _unnamedLikely = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _unnamedLikelyRow = new ScrollViewer
        {
            Content = _unnamedLikely, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        ScrollGutter.AttachRow(_unnamedLikelyRow);
        panel.Children.Add(_unnamedLikelyRow);

        ComboBox others = _unnamedOthers = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(others, "OverlayUnnamedOthers");
        AutomationProperties.SetName(others, T("SquadBar.Others"));
        // The portrait it was opened for: another one may be controlled by the time a name is chosen.
        others.DropDownOpened += (_, _) => _unnamedChoosing = _shortcuts.UnnamedCharacter;
        others.DropDownClosed += (_, _) =>
        {
            (UnnamedCharacter? asked, _unnamedChoosing) = (_unnamedChoosing, null);
            string? role = others.SelectedItem as string;
            others.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (role is not null) Name(asked, role);
                UpdateUnnamed();
            });
        };
        panel.Children.Add(others);
        return panel;

        void Name(UnnamedCharacter? unnamed, string? role) { if (unnamed is not null) _actions.NameCharacter(unnamed, role); }
    }

    private void UpdateUnnamed()
    {
        // Not while a name is being chosen.
        if (_unnamedPanel is not { } panel || _unnamedPicture is null || _unnamedLikely is null || _unnamedLikelyRow is null || _unnamedOthers is not { IsDropDownOpen: false }) return;
        panel.Visibility = _shortcuts.UnnamedCharacter is null ? Visibility.Collapsed : Visibility.Visible;
        if (_shortcuts.UnnamedCharacter is { } unnamed)
        {
            var bitmap = new WriteableBitmap(unnamed.Width, unnamed.Height);
            using (Stream pixels = bitmap.PixelBuffer.AsStream()) pixels.Write(unnamed.Bgra, 0, unnamed.Bgra.Length);
            _unnamedPicture.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };

            IReadOnlyList<(string Role, bool Enabled)> roles = _actions.CharactersToName();
            _unnamedLikely.Children.Clear();
            foreach ((string role, _) in roles.Where(item => item.Enabled))
            {
                var button = ActionButton(role, () => _actions.NameCharacter(unnamed, role));
                button.Foreground = TextBrush;
                AutomationProperties.SetAutomationId(button, "OverlayUnnamedRole");
                _unnamedLikely.Children.Add(button);
            }
            _unnamedLikelyRow.Visibility = _unnamedLikely.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            string[] others = [.. roles.Where(item => !item.Enabled).Select(item => item.Role)];
            _unnamedOthers.SelectedIndex = -1;
            _unnamedOthers.ItemsSource = others;
            _unnamedOthers.PlaceholderText = _unnamedLikely.Children.Count > 0 ? T("SquadBar.Others") : T("SquadBar.All");
            _unnamedOthers.Visibility = others.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        QueueFit();
    }

    // ---- State slots (hot switching) ----

    private void AddSlotSection(StackPanel panel)
    {
        _slotHeader = new TextBlock { FontSize = 12, Foreground = TextBrush, Opacity = .8, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(_slotHeader, "OverlaySlotHeader");
        _slotList = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        _slotScroll = new ScrollViewer
        {
            Content = _slotList, MinHeight = 40,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled
        };
        // A random slot (OV-33), beside the header: a third button in the row below left the other two no room for their
        // text in a narrow panel. Values only: which Mods are enabled does not change.
        _slotShuffleButton = ActionButton(string.Empty, () => _ = _actions.RunAsync("Overlay random slot", _actions.SwitchRandomSlotAsync));
        _slotShuffleButton.Content = new FontIcon { Glyph = "\uE8B1", FontSize = 12 };
        _slotShuffleButton.Foreground = TextBrush;
        _slotShuffleButton.Padding = new Thickness(10, 4, 10, 5);
        _slotShuffleButton.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(_slotShuffleButton, "OverlaySlotShuffle");
        AutomationProperties.SetName(_slotShuffleButton, T("Overlay.ShuffleSlot"));
        ToolTipService.SetToolTip(_slotShuffleButton, T("Overlay.ShuffleSlot") + "\n" + T("Overlay.ShuffleSlotHint"));
        _slotHeaderRow = new Grid { ColumnSpacing = 8 };
        _slotHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _slotHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_slotShuffleButton, 1);
        _slotHeaderRow.Children.Add(Label(_slotHeader));
        _slotHeaderRow.Children.Add(_slotShuffleButton);
        panel.Children.Add(_slotHeaderRow);
        // With slots saved and hot switching off, one click turns it on: the same setting as on the Shortcuts page,
        // saved with the others. Turning it on only lists the slots; nothing is written or sent until one is clicked.
        _slotSwitchOnButton = ActionButton(T("Overlay.TurnOnSlotSwitching"), () => _shortcuts.OverlaySlotSwitchEnabled = true);
        _slotSwitchOnButton.Foreground = TextBrush;
        _slotSwitchOnButton.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(_slotSwitchOnButton, "OverlaySlotSwitchOnButton");
        panel.Children.Add(_slotSwitchOnButton);
        ScrollGutter.AttachRow(_slotScroll);
        ScrollGutter.SlideWithWheel(_slotScroll);
        panel.Children.Add(_slotScroll);
        _galleryButton = ActionButton(T("PresetPreview.PickByPicture"), () => _ = _actions.RunAsync("Overlay slot gallery", _actions.ShowSlotGalleryAsync));
        _frameButton = ActionButton(T("PresetPreview.FrameCharacter"), () => _ = _actions.RunAsync("Frame slot preview", _actions.FrameCurrentSlotPictureAsync));
        ToolTipService.SetToolTip(_frameButton, T("PresetPreview.FrameCharacterHint"));
        _slotActions = new Grid { ColumnSpacing = 8 };
        _slotActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _slotActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_frameButton, 1);
        foreach (Button action in new[] { _galleryButton, _frameButton })
        {
            action.Foreground = TextBrush;
            action.HorizontalAlignment = HorizontalAlignment.Stretch;
            _slotActions.Children.Add(action);
        }
        StackWhenNarrow(_slotActions, _galleryButton, _frameButton);
        panel.Children.Add(_slotActions);
        _slotSignature = string.Empty;
    }

    // Slot pictures in the overlay: portrait cards, since a framed character is taller than wide. The panel stays as wide as
    // on its other pages, and the row of cards slides sideways.
    internal const double SlotPictureWidth = 150, SlotPictureHeight = 200;

    // Slots of the Mod chosen in the overlay; rebuilt only when they change.
    private void UpdateSlotSection()
    {
        if (_slotList is null || _slotHeader is null || _slotScroll is null) return;
        bool switching = _shortcuts.OverlaySlotSwitchEnabled, compactSlots = _shortcuts.OverlayCompactSlots;
        ModPersistentSlot[] saved = _actions.SavedSlots(out string? modPath);
        ModPersistentSlot[] slots = switching ? saved : [];
        string? relative = _actions.ModRelativePath(modPath);
        ModPersistentSlot? current = _actions.CurrentSlot(slots);
        string signature = $"{switching}|{compactSlots}|{relative}|{current?.Id}|{saved.Length}|" + string.Join(",", slots.Select(slot => slot.Id + slot.Name + slot.PreviewFile));
        if (signature == _slotSignature) return;
        _slotSignature = signature;
        CurrentSlotId = current?.Id;

        // Three cases say what to do next (OV-02): no Mod chosen, no slots saved for it, or slots saved with switching
        // off. With switching off and no Mod chosen there is nothing to say.
        bool listed = switching && slots.Length > 0;
        _slotHeaderRow!.Visibility = switching || relative is not null ? Visibility.Visible : Visibility.Collapsed;
        _slotSwitchOnButton!.Visibility = !switching && relative is not null && saved.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _slotScroll.Visibility = listed ? Visibility.Visible : Visibility.Collapsed;
        _slotActions!.Visibility = listed ? Visibility.Visible : Visibility.Collapsed;
        _galleryButton!.IsEnabled = slots.Length > 0;
        _slotShuffleButton!.Visibility = slots.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        _frameButton!.IsEnabled = current is not null;
        _slotHeader.Text = relative is null ? T("Overlay.SlotsChooseAMod")
            : saved.Length == 0 ? T("Overlay.SlotsSaveOneFirst", T("ShortcutPanel.SavePreset"), T("ShortcutPanel.SaveSingleModPreset"))
            : !switching ? T("Overlay.SlotsSwitchingOff", saved.Length)
            : T("HotReload.StateSlotsHotSwitch");
        _slotList.Children.Clear();
        bool anyPreview = false;
        foreach (ModPersistentSlot slot in slots)
        {
            string label = ReferenceEquals(slot, current) ? "● " + slot.Name : slot.Name;
            var button = new Button
            {
                Content = label, Style = SecondaryButton,
                Foreground = TextBrush, AllowFocusOnInteraction = false, Padding = new Thickness(10, 4, 10, 5), FontSize = 13,
                VerticalAlignment = VerticalAlignment.Top
            };
            if (switching && !compactSlots && _actions.CreatePresetPreviewImage(slot.PreviewFile, SlotPictureWidth, SlotPictureHeight) is { } thumbnail)
            {
                anyPreview = true;
                thumbnail.HorizontalAlignment = HorizontalAlignment.Center;
                var card = new StackPanel { Spacing = 3, Width = SlotPictureWidth };
                card.Children.Add(new Border { Height = SlotPictureHeight, Child = thumbnail });
                card.Children.Add(new TextBlock { Text = label, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                button.Content = card;
                AutomationProperties.SetName(button, slot.Name);
                ToolTipService.SetToolTip(button, _actions.CreatePresetPreviewImage(slot.PreviewFile, 320, 320));
            }
            button.Click += async (_, _) => await _actions.RunAsync("Overlay slot switch", () => _actions.SwitchSlotAsync(slot.Id, modPath!));
            _slotList.Children.Add(button);
        }
        _slotScroll.MinHeight = anyPreview ? SlotPictureHeight + 60 : 40;
    }
}
