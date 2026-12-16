using System.Text.Json;
using System.Text.Json.Serialization;
using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Repository;

namespace ModFolderCopier.WinUI;

public sealed class BetaShellConfig
{
    public uint ShortcutPanelHotkeyModifiers { get; set; } = 3;
    public uint ShortcutPanelHotkeyKey { get; set; } = 0x4B;
    public bool ShortcutPanelHotkeyEnabled { get; set; } = true;
    public string? ShortcutInputMode { get; set; }
    public int? ShortcutOverlayOpacity { get; set; }
    public int? ShortcutOverlayElementOpacity { get; set; }
    public bool? ShortcutHideUnsupported { get; set; }
    public string? ShortcutOverlayTextColor { get; set; }
    public bool? OverlaySlotSwitchEnabled { get; set; }
    public bool CapturePresetPreviews { get; set; }
    public bool OverlayCompactSlots { get; set; }
    public bool OverlayCompactView { get; set; }
    /// <summary>The text size of the overlay's keys in its compact view.</summary>
    public int? OverlayCompactFontSize { get; set; }
    /// <summary>The overlay's place and size on each display, last used first.</summary>
    public List<IntegratedModManager.Core.Layout.OverlayPlacement>? OverlayPlacements { get; set; }
    public bool OverlayAutoContrast { get; set; }
    /// <summary>Save menu-state variables in slots as well (see TransientVariablePolicy). Off by default.</summary>
    public bool KeepMenuStateVariables { get; set; }
    /// <summary>d3dx.ini path -> its settings_auto_save_interval before the manager first changed it.</summary>
    public Dictionary<string, int>? LoaderAutoSaveOriginals { get; set; }
    public bool PresetPreviewFrameLocked { get; set; }
    public CharacterScreenRegion? PresetPreviewDefaultRegion { get; set; }
    public Dictionary<string, LocalLibraryState>? LocalLibraries { get; set; }
    public OnlineWorkspacePreferences? OnlinePreferences { get; set; }

    public string RepositoryWorkspaceView { get; set; } = "list";

    /// <summary>The Mod workspace's character column and details pane widths, as last dragged (null: the default).</summary>
    public double? WorkspaceCharacterWidth { get; set; }

    public double? WorkspaceDetailWidth { get; set; }

    /// <summary>The Updates page's view: "mods", "downloads" or "recovery".</summary>
    public string? UpdatesView { get; set; }
    public string? CurrentPrimarySection { get; set; }

    public string? SelectedRepositoryId { get; set; }

    public string? UpdateCheckInterval { get; set; }

    public string? LastUpdateCheckUtc { get; set; }

    public string? ModUpdateCheckInterval { get; set; }

    public string? LastModUpdateCheckUtc { get; set; }

    public string? LatestReleaseTag { get; set; }

    public string? LatestReleaseTitle { get; set; }

    public string? LatestReleaseBody { get; set; }

    public string? LatestReleasePublishedAt { get; set; }

    public string? LatestReleaseUrl { get; set; }

    public string? LatestReleasePackageUrl { get; set; }

    public string? LatestReleaseSha256Url { get; set; }

    public bool? CheckAppUpdatesOnStartup { get; set; }

    public double? InstallBackupLimitGb { get; set; }

    public bool ReduceMotion { get; set; }

    /// <summary>"system", "light" or "dark"; missing in older configs, which use config.ini's DarkTheme.</summary>
    public string? ThemePreference { get; set; }

    public bool MinimizeToTray { get; set; }

    /// <summary>Whether the title bar shows the search box; null (configs from before the setting) shows it.</summary>
    public bool? ShowTitleBarSearch { get; set; }

    /// <summary>
    /// "detailed" (the default, also for configs from before the setting): the search lists every feature with where
    /// it is before anything is typed; "brief": it lists pages and commands, and features only as matches.
    /// </summary>
    public string? SearchStyle { get; set; }

    /// <summary>
    /// Issue #169: "system" (the default, also for configs from before the setting), "manual" or "none". See
    /// NetworkProxySettings for how a manual proxy without a valid address is used.
    /// </summary>
    public string? NetworkProxy { get; set; }

    /// <summary>The manual proxy, <c>http://host:port</c> or <c>socks5://host:port</c>; kept when another mode is chosen.</summary>
    public string? NetworkProxyAddress { get; set; }

    /// <summary>The one-time page hints the user closed, by page ("repository", "online", ...).</summary>
    public List<string>? ClosedPageHints { get; set; }

    /// <summary>
    /// Features already picked once from the search. The first time, picking a feature shows where it is; after that it
    /// is used directly (a button is pressed, a group opened, a list unfolded).
    /// </summary>
    public List<string>? GuidedFeatures { get; set; }

    /// <summary>The overlay's tour of its parts was shown once; its ⋯ menu shows it again.</summary>
    public bool OverlayGuideSeen { get; set; }

    /// <summary>The search was opened at least once (a "First steps" task).</summary>
    public bool SearchUsed { get; set; }

    /// <summary>The Shortcuts page was opened at least once (a "First steps" task).</summary>
    public bool ShortcutsVisited { get; set; }

    public bool NavigationCollapsed { get; set; }

    public string? InterfaceDensity { get; set; }

    public string? OnlineCardLayout { get; set; }

    public string? SelectedConfigurationProfileId { get; set; }

    public bool? EnableConflictDetection { get; set; }

    public string? LastInstallTransactionPath { get; set; }

    public List<ModConfigurationProfile> ConfigurationProfiles { get; set; } = [];

    public List<ModPersistentSlot> ModPersistentSlots { get; set; } = [];

    /// <summary>Mod folders the manager copied into loader folders (issue #107); see CopyDeploymentLedger.</summary>
    public List<IntegratedModManager.Core.Deployment.CopyDeploymentRecord> CopyDeployments { get; set; } = [];

    /// <summary>Per repository id, the Mods (relative paths) already offered a default slot. Missing for a repository not scanned yet.</summary>
    public Dictionary<string, List<string>>? DefaultSlotSeeds { get; set; }

    /// <summary>Repository ids whose Mods have all been offered a default slot. Missing in configs from before the back-fill.</summary>
    public List<string>? DefaultSlotsBackfilled { get; set; }

    public int? WindowX { get; set; }

    public int? WindowY { get; set; }

    public int? WindowWidth { get; set; }
    public bool? WindowMaximized { get; set; }
    public string? WhatsNewSeenVersion { get; set; }

    public int? WindowHeight { get; set; }

    public List<WorkspaceRepository> Repositories { get; set; } = [];

    /// <summary>False in configs from before an empty game meant "no game" (see <see cref="RepositoryGameMigration"/>).</summary>
    public bool RepositoryGamesExplicit { get; set; }

    /// <summary>
    /// True while the dashboard shows the "First steps" card: from a first install, or after asking for it in the search,
    /// until it is closed. The name is from the step-by-step tips the card replaced.
    /// </summary>
    public bool GettingStartedTipsPending { get; set; }

    // Fields written by a newer version survive being saved by this one, so going back and forth loses nothing.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>
    /// Validator for beta-shell.json and its backups: the text must read as this class, and the lists the app relies
    /// on must have no empty entries. Unknown fields are fine (<see cref="ExtensionData"/>). Before, any JSON object
    /// passed, so a field of the wrong type made loading fail later and the app start with a default repository while
    /// a good backup was there (core review of c11cd84, finding 13).
    /// </summary>
    public static bool IsValidText(string text)
    {
        if (!ConfigurationFileStore.IsJsonObject(text)) return false;
        BetaShellConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<BetaShellConfig>(text);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or FormatException)
        {
            return false;
        }

        return config is not null
            && config.Repositories?.Contains(null!) != true
            && config.ConfigurationProfiles?.Contains(null!) != true
            && config.ModPersistentSlots?.All(slot => slot is not null && slot.Values?.Contains(null!) != true) != false
            && config.CopyDeployments?.Contains(null!) != true
            && config.LocalLibraries?.Values.Contains(null!) != true;
    }
}
