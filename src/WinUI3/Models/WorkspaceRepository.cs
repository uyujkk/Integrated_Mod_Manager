using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModFolderCopier.WinUI;

public sealed class WorkspaceRepository
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "新建仓库";

    /// <summary>
    /// Made up by the app because the saved repository list was missing, unreadable, empty or without a usable ID,
    /// and not confirmed by the user since. Tracked Mods in it are never dropped as duplicates (PR #190 re-check, R3).
    /// Cleared when the user saves the repository in the editor. Not written while false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Provisional { get; set; }

    public string SourcePath { get; set; } = string.Empty;

    public string TargetPath { get; set; } = string.Empty;

    /// <summary>Mods are linked into the loader's folder instead of copied. For EFF only when it can follow links: see EffLinks.</summary>
    public bool UseDirectoryLinks { get; set; }

    /// <summary>
    /// "eff" when EFF (Endfield Framework) loads this repository's Mods; not written for the 3DMigoto loaders. Everything
    /// the app keeps is kept by repository, so the two of one game share nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModLoader { get; set; }

    [JsonIgnore]
    public bool IsEff => string.Equals(ModLoader, EffLoader, StringComparison.OrdinalIgnoreCase);

    public const string EffLoader = "eff";

    /// <summary>Enabling a Mod takes out the character's other one, unless the character keeps several.</summary>
    [JsonIgnore]
    public bool ReplacesSameCharacter => UseDirectoryLinks || IsEff;

    /// <summary>
    /// The Mods that were enabled when Endfield's other loader took over, to enable them again; null when none wait.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? PausedMods { get; set; }

    public string LauncherPath { get; set; } = string.Empty;

    /// <summary>XXMI importer to start through, such as GIMI; empty follows the game preset.</summary>
    public string? XxmiImporter { get; set; }

    /// <summary>Use the integrated Endfield launch instead of running LauncherPath directly.</summary>
    public bool UseEndfieldBridge { get; set; }

    public bool EndfieldRiskAccepted { get; set; }

    public string EndfieldGamePath { get; set; } = string.Empty;

    /// <summary>Optional explicit official Games.exe; empty means discover and verify it.</summary>
    public string EndfieldParentPath { get; set; } = string.Empty;

    public string EndfieldGameArguments { get; set; } = "-force-d3d11";

    public bool EndfieldUseMods { get; set; }

    /// <summary>The integrated launch goes through XXMI. Never for EFF, which the game loads by itself.</summary>
    [JsonIgnore]
    public bool StartsThroughXxmi => EndfieldUseMods && !IsEff;

    public string PersistentUserIniPath { get; set; } = string.Empty;

    public string OnlineSourceSite { get; set; } = string.Empty;

    public string OnlineGameName { get; set; } = string.Empty;

    public string OnlineCategoryId { get; set; } = string.Empty;

    public string WikiUrl { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public Dictionary<string, string> CharacterCategoryMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// After a Mod is switched from the overlay, the game window gets the loader's reload key (OV-21). Null until the user
    /// was asked; not written then.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RefreshAfterSwitch { get; set; }

    /// <summary>A random Mod of the shown character comes this often while the game is played (OV-34); null: never.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TimedShuffleSeconds { get; set; }

    /// <summary>Random Mods for every character that wears one, when the manager or the game starts (OV-35).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShuffleAtManagerStart { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShuffleAtGameStart { get; set; }

    /// <summary>A random Mod for a character that comes into the field, of those the user chose (OV-36).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShuffleOnEntrance { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? EntranceCharacters { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? EntranceCooldownSeconds { get; set; }

    // By default each character folder has one Mod enabled as a link at a time; enabling
    // another replaces it. These settings let character folders keep several enabled.
    public bool AllowMultipleModsPerCharacter { get; set; }

    // Character folder name -> allows several Mods, where it differs from the default.
    public Dictionary<string, bool> CharacterSelectionOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Character folder name -> catalog character key, for folders whose name does not match a character.
    public Dictionary<string, string> CharacterAvatarBindings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
