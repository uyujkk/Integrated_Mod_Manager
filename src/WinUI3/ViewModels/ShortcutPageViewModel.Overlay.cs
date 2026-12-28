using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Presets;

namespace ModFolderCopier.WinUI;

/// <summary>One choice of the loader's auto-save interval: the seconds and how the list shows them.</summary>
public sealed record LoaderAutoSaveChoice(int Seconds, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The overlay's pages (OV-03): the Mods, the presets (state slots) and the keys, below the controls.</summary>
internal enum OverlayPage
{
    Mods,
    Presets,
    Keys,
    Performance
}

/// <summary>A portrait in the game's squad bar that has no name yet, and its picture to ask with.</summary>
/// <param name="Portrait">What it is recognised by (SquadBar).</param>
/// <param name="Bgra">The picture's pixels.</param>
/// <param name="Place">Where it stood, 1 for the leftmost.</param>
public sealed record UnnamedCharacter(byte[] Portrait, byte[] Bgra, int Width, int Height, int Place);

/// <summary>
/// Stage J5b: the overlay's look and behaviour, character follow and slot capture as page settings. The page shows
/// and edits them; the window applies them (to the overlay, the loader files, the capture) and saves them.
/// </summary>
public sealed partial class ShortcutPageViewModel
{
    private int _overlayElementOpacity = OverlayAppearancePolicy.DefaultElementOpacity;
    private OverlayStyle _overlayStyle = OverlayStyles.Default;
    private string _overlayTextColor = "#FFFFFF";
    private bool _overlayCompactView;
    private bool _overlayToolbar;
    private IReadOnlyList<OverlayPlacement> _overlayBallPlacements = [];
    private IReadOnlyList<OverlayPlacement> _overlayPlacements = [];
    private IReadOnlyList<IntegratedModManager.Core.Shortcuts.OverlayFavorite> _overlayFavorites = [];
    private IReadOnlyList<IntegratedModManager.Core.Shortcuts.OverlayFavorite> _shuffleExcluded = [];
    private bool _shuffleFavoritesOnly;
    private IReadOnlyList<IntegratedModManager.Core.Shortcuts.RecentUse> _overlayRecents = [];
    private int _overlayCompactFontSize = OverlayLayoutPolicy.DefaultCompactFontSize;
    private bool _overlayAutoContrast;
    private bool _overlaySlotSwitchEnabled;
    private bool _overlayCompactSlots;
    private HotApplyStatus? _hotApply;
    private bool _refreshAfterSwitch, _canRefreshAfterSwitch, _offersRefreshAfterSwitch, _offersWheel, _offersShaderCache;
    private int? _timedShuffleSeconds;
    private bool _timedShufflePaused;
    private string _timedShuffleText = string.Empty;
    private OverlayPage _overlayPage = OverlayPage.Keys;
    private bool _capturePresetPreviews;
    private bool _keepMenuStateVariables;
    private bool _characterFollowEnabled;
    private bool _characterFollowLocked;
    private string _characterFollowStatus = string.Empty;
    private string _characterFollowSummary = string.Empty;
    private bool _canFollowSquadBar, _followsSquadBar;
    private UnnamedCharacter? _unnamedCharacter;
    private int _wheelOpacity = 100;
    private IReadOnlyList<LoaderAutoSaveChoice> _loaderAutoSaveChoices = [];
    private int? _loaderAutoSaveSeconds;
    private string _loaderAutoSaveNote = string.Empty;
    private bool? _loaderCachesShaders;
    private string _loaderShaderCacheNote = string.Empty;

    /// <summary>Backing opacity of the overlay's buttons and labels, in percent.</summary>
    public int OverlayElementOpacity { get => _overlayElementOpacity; set => SetProperty(ref _overlayElementOpacity, OverlayAppearancePolicy.ClampElementOpacity(value)); }

    /// <summary>How much of the wheel's ground covers the game, in percent; its pictures and texts stay as they are.</summary>
    public int WheelOpacity { get => _wheelOpacity; set => SetProperty(ref _wheelOpacity, Math.Clamp(value, MinimumOverlayOpacity, 100)); }

    /// <summary>How the overlay, its ball and the wheel are drawn (OV-38).</summary>
    public OverlayStyle OverlayStyle { get => _overlayStyle; set => SetProperty(ref _overlayStyle, value); }

    /// <summary>The user's overlay text colour as #RRGGBB (automatic contrast may show another for a while).</summary>
    public string OverlayTextColor { get => _overlayTextColor; set => SetProperty(ref _overlayTextColor, value ?? "#FFFFFF"); }

    /// <summary>The text size of the keys in the compact view (OverlayLayoutPolicy.CompactFontSizes).</summary>
    public int OverlayCompactFontSize { get => _overlayCompactFontSize; set => SetProperty(ref _overlayCompactFontSize, OverlayLayoutPolicy.CompactFontSize(value)); }

    /// <summary>Where the overlay was on each display, last used first (OverlayLayoutPolicy).</summary>
    public IReadOnlyList<OverlayPlacement> OverlayPlacements { get => _overlayPlacements; set => SetProperty(ref _overlayPlacements, value ?? []); }

    /// <summary>Where the overlay was on each display while put away as a ball (OV-10); only the place counts.</summary>
    public IReadOnlyList<OverlayPlacement> OverlayBallPlacements { get => _overlayBallPlacements; set => SetProperty(ref _overlayBallPlacements, value ?? []); }

    /// <summary>The Mods starred on the overlay's Mods page, by repository and path (OV-05).</summary>
    public IReadOnlyList<IntegratedModManager.Core.Shortcuts.OverlayFavorite> OverlayFavorites
    {
        get => _overlayFavorites;
        set => SetProperty(ref _overlayFavorites, value ?? []);
    }

    /// <summary>The Mods that never come at random, by repository and path (OV-24).</summary>
    public IReadOnlyList<IntegratedModManager.Core.Shortcuts.OverlayFavorite> ShuffleExcluded
    {
        get => _shuffleExcluded;
        set => SetProperty(ref _shuffleExcluded, value ?? []);
    }

    /// <summary>Only starred Mods come at random (OV-24).</summary>
    public bool ShuffleFavoritesOnly { get => _shuffleFavoritesOnly; set => SetProperty(ref _shuffleFavoritesOnly, value); }

    /// <summary>A random Mod comes this often in the selected repository's game (OV-34); null: never.</summary>
    public int? TimedShuffleSeconds { get => _timedShuffleSeconds; set => SetProperty(ref _timedShuffleSeconds, value); }

    /// <summary>The user paused the timed shuffle.</summary>
    public bool TimedShufflePaused { get => _timedShufflePaused; set => SetProperty(ref _timedShufflePaused, value); }

    /// <summary>When the next one comes, or why none does now; empty while it is off.</summary>
    public string TimedShuffleText { get => _timedShuffleText; set => SetProperty(ref _timedShuffleText, value ?? string.Empty); }

    /// <summary>The Mods and presets switched to last, newest first, of every repository (OV-06).</summary>
    public IReadOnlyList<IntegratedModManager.Core.Shortcuts.RecentUse> OverlayRecents
    {
        get => _overlayRecents;
        set => SetProperty(ref _overlayRecents, value ?? []);
    }

    /// <summary>The overlay shows only the Mod picker, the view row and the bindings.</summary>
    public bool OverlayCompactView { get => _overlayCompactView; set => SetProperty(ref _overlayCompactView, value); }

    /// <summary>The overlay is one row: character, position, previous and next, and the way back (OV-09).</summary>
    public bool OverlayToolbar { get => _overlayToolbar; set => SetProperty(ref _overlayToolbar, value); }

    /// <summary>The page the overlay shows; the keys for settings saved before it was remembered.</summary>
    internal OverlayPage OverlayPage { get => _overlayPage; set => SetProperty(ref _overlayPage, Enum.IsDefined(value) ? value : OverlayPage.Keys); }

    /// <summary>The overlay text turns dark over bright scenes.</summary>
    public bool OverlayAutoContrast { get => _overlayAutoContrast; set => SetProperty(ref _overlayAutoContrast, value); }

    /// <summary>The overlay lists the selected Mod's state slots and switches them in game (F10).</summary>
    public bool OverlaySlotSwitchEnabled { get => _overlaySlotSwitchEnabled; set => SetProperty(ref _overlaySlotSwitchEnabled, value); }

    /// <summary>The overlay's slots are text only, without their pictures.</summary>
    public bool OverlayCompactSlots { get => _overlayCompactSlots; set => SetProperty(ref _overlayCompactSlots, value); }

    /// <summary>Where the last slot switch from the overlay stands (OV-08); null once dismissed.</summary>
    public HotApplyStatus? HotApply { get => _hotApply; set => SetProperty(ref _hotApply, value); }

    /// <summary>After a Mod is switched from the overlay, the game is told to read the Mods again (OV-21); the selected repository's.</summary>
    public bool RefreshAfterSwitch { get => _refreshAfterSwitch; set => SetProperty(ref _refreshAfterSwitch, value); }

    /// <summary>The selected repository's game was seen to show switched Mods on the loader's reload key.</summary>
    public bool CanRefreshAfterSwitch { get => _canRefreshAfterSwitch; set => SetProperty(ref _canRefreshAfterSwitch, value); }

    /// <summary>A Mod was switched and the user was never asked whether the game should follow by itself: the overlay asks.</summary>
    public bool OffersRefreshAfterSwitch { get => _offersRefreshAfterSwitch; set => SetProperty(ref _offersRefreshAfterSwitch, value); }

    /// <summary>Several Mods were switched on the overlay and the wheel has no hotkey: the overlay offers one, once.</summary>
    public bool OffersWheel { get => _offersWheel; set => SetProperty(ref _offersWheel, value); }

    /// <summary>The game was refreshed by a loader that compiles every shader again: the overlay offers its cache, once.</summary>
    public bool OffersShaderCache { get => _offersShaderCache; set => SetProperty(ref _offersShaderCache, value); }

    /// <summary>Presets saved from the overlay get a game screenshot; the user agreed to the privacy notice.</summary>
    public bool CapturePresetPreviews { get => _capturePresetPreviews; set => SetProperty(ref _capturePresetPreviews, value); }

    /// <summary>A captured slot keeps menu-state variables instead of leaving them out.</summary>
    public bool KeepMenuStateVariables { get => _keepMenuStateVariables; set => SetProperty(ref _keepMenuStateVariables, value); }

    /// <summary>The Mod follows the character on screen; the window turns it back off when it is not set up.</summary>
    public bool CharacterFollowEnabled { get => _characterFollowEnabled; set => SetProperty(ref _characterFollowEnabled, value); }

    /// <summary>Following goes on, but the view stays on its character until this is turned off (OV-07).</summary>
    public bool CharacterFollowLocked { get => _characterFollowLocked; set => SetProperty(ref _characterFollowLocked, value); }

    /// <summary>What character follow is doing or why it cannot.</summary>
    public string CharacterFollowStatus { get => _characterFollowStatus; set => SetProperty(ref _characterFollowStatus, value ?? string.Empty); }

    /// <summary>The repository's game shows a squad bar that says who is controlled (Arknights: Endfield).</summary>
    public bool CanFollowSquadBar { get => _canFollowSquadBar; set => SetProperty(ref _canFollowSquadBar, value); }

    /// <summary>That bar is followed instead of a region the user drew.</summary>
    public bool FollowsSquadBar { get => _followsSquadBar; set => SetProperty(ref _followsSquadBar, value); }

    /// <summary>The controlled character's portrait when nobody knows it yet; the overlay asks who it is.</summary>
    public UnnamedCharacter? UnnamedCharacter { get => _unnamedCharacter; set => SetProperty(ref _unnamedCharacter, value); }

    /// <summary>One line for the folded character follow row.</summary>
    public string CharacterFollowSummary { get => _characterFollowSummary; set => SetProperty(ref _characterFollowSummary, value ?? string.Empty); }

    /// <summary>The loader's auto-save intervals to choose from; empty when its d3dx.ini cannot be read.</summary>
    public IReadOnlyList<LoaderAutoSaveChoice> LoaderAutoSaveChoices { get => _loaderAutoSaveChoices; set => SetProperty(ref _loaderAutoSaveChoices, value ?? []); }

    /// <summary>The interval now in the loader's d3dx.ini, or null when unknown.</summary>
    public int? LoaderAutoSaveSeconds { get => _loaderAutoSaveSeconds; set => SetProperty(ref _loaderAutoSaveSeconds, value); }

    /// <summary>Which d3dx.ini that is, or why the interval cannot be changed.</summary>
    public string LoaderAutoSaveNote { get => _loaderAutoSaveNote; set => SetProperty(ref _loaderAutoSaveNote, value ?? string.Empty); }

    /// <summary>Whether the loader keeps the shaders it compiled for the Mods; null when its d3dx.ini does not say.</summary>
    public bool? LoaderCachesShaders { get => _loaderCachesShaders; set => SetProperty(ref _loaderCachesShaders, value); }

    /// <summary>What it does and which d3dx.ini that is, or why it cannot be changed.</summary>
    public string LoaderShaderCacheNote { get => _loaderShaderCacheNote; set => SetProperty(ref _loaderShaderCacheNote, value ?? string.Empty); }

    /// <summary>A preset of background opacity, element opacity and compact view.</summary>
    public void ApplyOverlayPreset(OverlayAppearancePreset preset)
    {
        OverlayOpacity = preset.BackgroundOpacity;
        OverlayElementOpacity = preset.ElementOpacity;
        OverlayCompactView = preset.CompactView;
    }
}
