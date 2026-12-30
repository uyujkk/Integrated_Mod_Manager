using IntegratedModManager.Core.Deployment;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The composition root: the services the window and its pages share, created once at startup.
/// Pages get these instead of reaching into MainWindow (docs/development/UI-Structure-Plan.md, stage J1).
/// </summary>
internal sealed class AppServices
{
    public AppServices()
    {
        Dialogs = new(Language);
        OnlineSource = new(Language);
        CharacterCatalog = new(OnlineSource);
        Install = new(this);
        Eff = new(this);
        Plugins = new(this);
        Storage = new(this);
        AiTools = new(this);
        ModToggle = new(this);
        Tracking = new(Repositories);
        OnlineDownloads = new(this);
        OnlineCharacters = new(this);
        Slots = new(this);
        PresetPreviews = new(this);
        Combinations = new(this);
        CombinationRestore = new(this);
        Outfits = new(this);
        Workspace = new(this);
        Configuration = new(this);
        Launcher = new(this);
        ShortcutBindings = new(this);
        ShortcutPanel = new(this);
        AppUpdates = new(this);
        Tray = new(this);
        Diagnostics = new(this);
    }

    public LanguageService Language { get; } = new();
    public AppearanceService Appearance { get; } = new();
    public ShellConfigService ShellConfig { get; } = new(AppContext.BaseDirectory);
    public RepositoryService Repositories { get; } = new();
    public DialogService Dialogs { get; }
    public StatusService Status { get; } = new();
    public DeploymentService Deployment { get; } = new(AppContext.BaseDirectory);
    public DownloadService Downloads { get; } = new(AppContext.BaseDirectory);

    /// <summary>Mods installed from the Online page and tracked for updates (stage J finish, step 5).</summary>
    public ModTrackingService Tracking { get; }

    /// <summary>Downloading and installing Mods from the online source, with or without the Online page (stage J finish, step 5a).</summary>
    public OnlineDownloadService OnlineDownloads { get; }

    /// <summary>The current repository's character list, kept whether or not the Online page exists (stage J finish, step 5b).</summary>
    public OnlineCharacterOptionsService OnlineCharacters { get; }

    /// <summary>State slots, Default slots and switching them from the overlay (stage J finish, step 6).</summary>
    public SlotService Slots { get; }

    /// <summary>Pictures of presets and state slots (stage J finish, step 6).</summary>
    public PresetPreviewService PresetPreviews { get; }

    /// <summary>Combination presets: the saved presets, the selected one and capturing them (stage J finish, step 7).</summary>
    public CombinationService Combinations { get; }

    /// <summary>The workspace's characters and Mods, the repository scan, the status line and the path actions (stage J finish, step 7b).</summary>
    public WorkspaceService Workspace { get; }

    /// <summary>The shell's own saved settings (stage J finish, step 8a).</summary>
    public ShellSettings ShellSettings { get; } = new();

    /// <summary>Loading and saving beta-shell.json and config.ini (stage J finish, step 8a).</summary>
    public ConfigurationService Configuration { get; }

    /// <summary>Running the selected repository's launch and its settings (stage J finish, step 8a).</summary>
    public RepositoryLauncherService Launcher { get; }

    /// <summary>Diagnostic reports from Settings (stage J finish, step 8a).</summary>
    public DiagnosticsService Diagnostics { get; }
    public LaunchService Launch { get; } = new();

    /// <summary>Install transactions, conflict checks, archives and copy ownership records (stage J finish, step 4).</summary>
    public InstallService Install { get; }

    /// <summary>One change at a time per loader folder, from the window, the overlay or a shortcut (OV-13).</summary>
    public DeploymentGate DeploymentGate { get; } = new();

    /// <summary>Enables and disables one Mod for the window, the overlay and shortcuts alike (OV-12).</summary>
    public ModToggleService ModToggle { get; }

    /// <summary>EFF beside EFMI: which repository is whose, and one making way for the other.</summary>
    public EffService Eff { get; }
    public PluginService Plugins { get; }

    /// <summary>What the backups and caches take, and cleaning them up.</summary>
    public StorageService Storage { get; }

    public AiToolsService AiTools { get; }

    /// <summary>Restores a combination preset: preview, take-over, conflicts and the run, asking nothing (OV-25).</summary>
    public CombinationRestoreService CombinationRestore { get; }

    /// <summary>Outfits of single characters, for the workspace and the overlay (OV-30).</summary>
    public CharacterOutfitService Outfits { get; }

    /// <summary>The Settings page's state; the window writes results here and answers its requests.</summary>
    public SettingsViewModel Settings { get; } = new();

    /// <summary>The Updates page's state (stage J3).</summary>
    public UpdatesViewModel Updates { get; } = new();

    public ImageService Images { get; } = new();

    /// <summary>Which online source each repository uses (stage J finish, step 3).</summary>
    public OnlineSourceService OnlineSource { get; }

    /// <summary>The character catalog of each repository's game (stage J finish, step 3).</summary>
    public CharacterCatalogService CharacterCatalog { get; }

    /// <summary>The Mod categories of each repository's game (issue #129).</summary>
    public OnlineCategoryService OnlineCategories { get; } = new();

    /// <summary>The sign-in of the GameBanana page opened for likes (issue #129), which Settings can clear.</summary>
    public GameBananaWebSession GameBananaWeb { get; } = new();

    /// <summary>The Online page's view model and preferences (stage J finish, step 3).</summary>
    public OnlineState Online { get; } = new();

    /// <summary>The window is closing: background work stops updating the pages (set once, by the window).</summary>
    public bool IsClosing { get; set; }

    /// <summary>The dashboard's state (stage J4).</summary>
    public DashboardViewModel Dashboard { get; } = new();

    /// <summary>The current repository's paths as edited on the dashboard; the window reads them here.</summary>
    public RepositoryPathsViewModel Paths { get; } = new();

    /// <summary>The integrated Endfield launch, used by the dashboard and the Mod workspace.</summary>
    public EndfieldBridgeService EndfieldBridge { get; } = new();

    /// <summary>The Mods' shortcut bindings and links and their rules (stage J finish, step 8b).</summary>
    public ShortcutBindingService ShortcutBindings { get; }

    /// <summary>The Shortcuts page's and the overlay's work: Mods, targets, sending, presets and character follow (step 8b).</summary>
    public ShortcutPanelService ShortcutPanel { get; }

    /// <summary>The app's own updates: checks, local packages, downloads and the update agent (stage J finish, step 8c).</summary>
    public AppUpdateService AppUpdates { get; }

    /// <summary>The notification area icon and minimizing to it (stage J finish, step 8c).</summary>
    public TrayService Tray { get; }

    /// <summary>The Shortcuts page and overlay state (stage J5).</summary>
    public ShortcutPageViewModel Shortcuts { get; } = new();

    /// <summary>The Shortcuts overlay; the window attaches it at startup.</summary>
    public IShortcutOverlay Overlay { get; set; } = null!;
}
