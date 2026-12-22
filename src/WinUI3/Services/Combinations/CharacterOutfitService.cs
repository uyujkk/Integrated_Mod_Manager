using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Repository;

namespace ModFolderCopier.WinUI;

/// <summary>An outfit ready to apply: what it changes for its character, and the combination restore that does it.</summary>
internal sealed record OutfitApplyPlan(ModConfigurationProfile Outfit, CharacterOutfitChange Change, CombinationRestorePlan Restore);

/// <summary>
/// Outfits of one character (OV-30), saved beside the combination presets and shared by the workspace and the overlay: the
/// character's Mods and what goes with them from other folders, with their loader values. Applying one is a combination
/// restore of everything enabled now with only this character's part exchanged (Core <see cref="CharacterOutfits"/>), so it
/// has the same preview, checks, backup and rollback, and no other character changes.
/// </summary>
internal sealed class CharacterOutfitService(AppServices services)
{
    private readonly AppServices _services = services;

    /// <summary>Every outfit, of every repository (saved in beta-shell.json).</summary>
    public List<ModConfigurationProfile> Items { get; } = [];

    /// <summary>The character's outfits in the selected repository: the starred ones first, each part by name.</summary>
    public IReadOnlyList<ModConfigurationProfile> For(string? character) => character is null ? [] : [.. InRepository(_services.Repositories.SelectedId)
        .Where(outfit => string.Equals(outfit.Character, character, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(outfit => outfit.Favorite).ThenBy(outfit => outfit.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Two characters may have outfits of one name; one character may not.</summary>
    public bool IsNameTaken(string character, string name, string? exceptId = null)
        => For(character).Any(outfit => outfit.Id != exceptId && string.Equals(outfit.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The name, or the name with " (2)", " (3)" and so on when the character has an outfit of it.</summary>
    public string UniqueName(string character, string name)
    {
        string wanted = name.Trim();
        if (!IsNameTaken(character, wanted)) return wanted;
        for (int i = 2; ; i++) if (!IsNameTaken(character, $"{wanted} ({i})")) return $"{wanted} ({i})";
    }

    /// <summary>
    /// Adds an outfit read from a file (OV-32), also with Mods the repository does not have yet: it then says they are missing
    /// and can be applied once they are there. Never replaces one; saved strictly, else it is not added and this throws.
    /// </summary>
    public ModConfigurationProfile Import(WorkspaceRepository repository, string character, string name, OutfitShareFile file, OutfitSharePreview preview)
    {
        var outfit = new ModConfigurationProfile
        {
            RepositoryId = repository.Id, Character = character, Name = UniqueName(character, name), IncludesPersistentState = file.IncludesPersistentState,
            ModRelativePaths = [.. preview.Mods.Select(mod => mod.RelativePath.Replace('/', '\\'))],
            PersistentStates = !file.IncludesPersistentState ? [] : [.. preview.Mods.Select(mod => new ModConfigurationPersistentState
            {
                ModRelativePath = mod.RelativePath.Replace('/', '\\'), Values = [.. mod.Values]
            })]
        };
        Items.Add(outfit);
        try { _services.Configuration.SaveShell(throwOnError: true); }
        catch (Exception ex)
        {
            Items.Remove(outfit);
            throw new IOException(_services.Language.T("CombinationPresets.PresetNotSavedSettings", ex.Message), ex);
        }
        return outfit;
    }

    /// <summary>What applying the outfit would change with these Mods enabled. Reads only whether its Mods exist.</summary>
    public CharacterOutfitChange Compare(ModConfigurationProfile outfit, WorkspaceRepository repository, IEnumerable<string> enabled)
        => CharacterOutfits.Change(Mods(outfit), InRepository(repository.Id).Select(Mods), enabled,
            relative => !Path.IsPathRooted(relative) && !relative.Split('\\', '/').Contains("..") && Directory.Exists(Path.Combine(repository.SourcePath, relative)));

    /// <summary>
    /// The preview of applying the outfit. Its restore is given every Mod that stays enabled as well, so one enabled or
    /// disabled by anything else before the run stops it like any other change since the preview.
    /// </summary>
    public async Task<OutfitApplyPlan> PrepareAsync(ModConfigurationProfile outfit, WorkspaceRepository repository, string userIni, CombinationRestoreMode mode)
    {
        IReadOnlyList<string> enabled = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(repository.SourcePath, repository.TargetPath, _services.Install.OwnsCopy(repository)));
        CharacterOutfitChange change = Compare(outfit, repository, enabled);
        // The others take part with no values: theirs are not touched.
        var states = outfit.PersistentStates.ToDictionary(state => state.ModRelativePath.Replace('/', '\\'), state => state.Values, StringComparer.OrdinalIgnoreCase);
        var whole = new ModConfigurationProfile
        {
            Id = outfit.Id, RepositoryId = repository.Id, Character = outfit.Character, Name = outfit.Character + " · " + outfit.Name,
            ModRelativePaths = [.. change.After], IncludesPersistentState = outfit.IncludesPersistentState,
            PersistentStates = !outfit.IncludesPersistentState ? [] : [.. change.After.Select(relative => new ModConfigurationPersistentState
            {
                ModRelativePath = relative, Values = states.TryGetValue(relative, out List<ModPersistentValue>? values) ? [.. values] : []
            })]
        };
        return new(outfit, change, await _services.CombinationRestore.PrepareAsync(whole, repository, userIni, mode));
    }

    /// <summary>
    /// Saves the Mods as an outfit of the character, or replaces what <paramref name="existing"/> holds. They must be
    /// enabled now, as their values are read from the loader's file. Saved strictly: when the settings cannot be written,
    /// everything goes back and it throws.
    /// </summary>
    public async Task<ModConfigurationProfile> SaveAsync(WorkspaceRepository repository, string character, string name, IReadOnlyList<string> mods,
        bool includeState, string userIni, ModConfigurationProfile? existing = null)
    {
        IReadOnlyList<ModPersistentSourceState> captured = includeState && mods.Count > 0
            ? await _services.Combinations.CaptureStatesAsync(repository, mods, userIni) : [];
        IReadOnlyList<string> enabled = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(repository.SourcePath, repository.TargetPath, _services.Install.OwnsCopy(repository)));
        if (mods.Except(enabled, StringComparer.OrdinalIgnoreCase).Any())
            throw new IOException(_services.Language.T("CombinationPresets.DeploymentChangedDuringCaptureTheCombination"));

        ModConfigurationProfile outfit = existing ?? new ModConfigurationProfile { RepositoryId = repository.Id, Character = character };
        var before = (outfit.Name, outfit.ModRelativePaths, outfit.IncludesPersistentState, outfit.PersistentStates, outfit.UpdatedAtUtc);
        string? userIniBefore = repository.PersistentUserIniPath;
        outfit.Name = name.Trim();
        outfit.ModRelativePaths = [.. mods];
        outfit.IncludesPersistentState = includeState;
        outfit.PersistentStates = [.. captured.Select(state => new ModConfigurationPersistentState
        {
            ModRelativePath = Path.GetRelativePath(repository.SourcePath, state.ModDirectory), Values = [.. state.Values]
        })];
        outfit.UpdatedAtUtc = DateTimeOffset.UtcNow;
        if (existing is null) Items.Add(outfit);
        if (includeState) repository.PersistentUserIniPath = userIni;
        try { _services.Configuration.SaveShell(throwOnError: true); }
        catch (Exception ex)
        {
            if (existing is null) Items.Remove(outfit);
            (outfit.Name, outfit.ModRelativePaths, outfit.IncludesPersistentState, outfit.PersistentStates, outfit.UpdatedAtUtc) = before;
            repository.PersistentUserIniPath = userIniBefore;
            throw new IOException(_services.Language.T("CombinationPresets.PresetNotSavedSettings", ex.Message), ex);
        }
        return outfit;
    }

    /// <summary>Stars the outfit, or takes its star away (OV-31).</summary>
    public void ToggleFavorite(ModConfigurationProfile outfit)
    {
        outfit.Favorite = !outfit.Favorite;
        _services.Configuration.SaveShell();
    }

    /// <summary>Forgets the outfit and the manager's copy of its picture; no Mod changes.</summary>
    public void Delete(ModConfigurationProfile outfit)
    {
        int index = Items.IndexOf(outfit);
        if (index < 0) return;
        Items.RemoveAt(index);
        try { _services.Configuration.SaveShell(throwOnError: true); }
        catch { Items.Insert(index, outfit); throw; }
        _services.PresetPreviews.DeletePresetPreview(outfit.PreviewFile);
    }

    /// <summary>A character of the repository was renamed (#108): its outfits, and the Mods other outfits have from it.</summary>
    public void RenameCharacter(WorkspaceRepository repository, CharacterRenamePlan plan, ReferenceUndoLog log)
    {
        foreach (ModConfigurationProfile outfit in InRepository(repository.Id))
        {
            log.Rewrite(() => outfit.Character ?? string.Empty, value => outfit.Character = value, plan.MapName);
            log.RewriteAll(outfit.ModRelativePaths, plan.MapRelative);
            foreach (ModConfigurationPersistentState state in outfit.PersistentStates)
                log.Rewrite(() => state.ModRelativePath, value => state.ModRelativePath = value, plan.MapRelative);
        }
    }

    private IEnumerable<ModConfigurationProfile> InRepository(string? repositoryId)
        => Items.Where(outfit => string.Equals(outfit.RepositoryId, repositoryId, StringComparison.Ordinal));

    private static CharacterOutfitMods Mods(ModConfigurationProfile outfit) => new(outfit.Character ?? string.Empty, outfit.ModRelativePaths);
}
