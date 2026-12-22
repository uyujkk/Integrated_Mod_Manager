using IntegratedModManager.Core.Repository;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// The lists the overlay's Mods page keeps for each repository: starred Mods (OV-05) and what was switched to last
// (OV-06). Both only point at Mods and presets; the settings are saved by the action that changes a list, not by the
// property, so a character rename can move both lists with everything else and save once at its end.
internal sealed partial class ShortcutPanelService
{
    private string? ListRepository => _services.Repositories.Selected?.Id;

    IReadOnlyList<string> IShortcutOverlayActions.FavoriteMods() => OverlayFavorites.Of(_shortcuts.OverlayFavorites, ListRepository);

    void IShortcutOverlayActions.ToggleFavoriteMod(string relativePath)
    {
        if (ListRepository is not { } repository) return;
        _shortcuts.OverlayFavorites = OverlayFavorites.Toggle(_shortcuts.OverlayFavorites, repository, relativePath);
        _services.Configuration.SaveShell();
    }

    void IShortcutOverlayActions.RemoveFavoriteMod(string relativePath)
    {
        if (ListRepository is not { } repository) return;
        _shortcuts.OverlayFavorites = OverlayFavorites.Remove(_shortcuts.OverlayFavorites, repository, relativePath);
        _services.Configuration.SaveShell();
    }

    /// <summary>A Mod was enabled: called once the change is committed, so a cancelled or failed one is never listed.</summary>
    public void RecordModUse(WorkspaceRepository repository, string modPath)
    {
        string relative = Path.GetRelativePath(repository.SourcePath, modPath);
        if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal)) return;
        CountShuffled(RecentUseKind.Mod, relative);
        AddRecentUse(new RecentUse(repository.Id, RecentUseKind.Mod, relative, string.Empty, relative, DateTimeOffset.UtcNow));
        _services.Configuration.SaveShell();
    }

    /// <summary>A combination preset, or an outfit of <paramref name="character"/>, was restored and its deployment checked.</summary>
    public void RecordCombinationUse(WorkspaceRepository repository, string presetId, string name, string? character = null)
    {
        if (character is not null) CountShuffled(RecentUseKind.Outfit, presetId);
        AddRecentUse(new RecentUse(repository.Id, character is null ? RecentUseKind.Combination : RecentUseKind.Outfit, character ?? string.Empty,
            presetId, name, DateTimeOffset.UtcNow));
        _services.Configuration.SaveShell();
    }

    /// <summary>A state slot became the game's current one. The caller saves the settings, with the slot's own change.</summary>
    public void RecordSlotUse(ModPersistentSlot slot)
    {
        CountShuffled(RecentUseKind.Slot, slot.Id);
        AddRecentUse(new RecentUse(slot.RepositoryId, RecentUseKind.Slot, slot.ModRelativePath, slot.Id, slot.Name, DateTimeOffset.UtcNow));
    }

    private void AddRecentUse(RecentUse use) => _shortcuts.OverlayRecents = OverlayRecents.Add(_shortcuts.OverlayRecents, use);

    IReadOnlyList<OverlayRecentUse> IShortcutOverlayActions.RecentUses()
    {
        ShortcutModOption? Option(string path) => _shortcuts.ModOptions
            .FirstOrDefault(option => string.Equals(option.Label, path, StringComparison.OrdinalIgnoreCase));
        return OverlayRecents.Of(_shortcuts.OverlayRecents, ListRepository).Select(use =>
        {
            ShortcutModOption? mod = use.Kind is RecentUseKind.Mod or RecentUseKind.Slot ? Option(use.ModPath) : null;
            // The name a preset has now; its name then when it was deleted.
            string? preset = use.Kind switch
            {
                RecentUseKind.Slot => _services.Slots.Items.FirstOrDefault(slot => slot.Id == use.PresetId && slot.RepositoryId == use.RepositoryId)?.Name,
                RecentUseKind.Outfit => _services.Outfits.For(use.ModPath).FirstOrDefault(outfit => outfit.Id == use.PresetId)?.Name,
                RecentUseKind.Combination => _services.Combinations.CurrentRepositoryProfiles().FirstOrDefault(profile => profile.Id == use.PresetId)?.Name,
                _ => null
            };
            bool available = use.Kind switch
            {
                RecentUseKind.Mod => mod is not null,
                RecentUseKind.Slot => mod is not null && preset is not null,
                _ => preset is not null
            };
            return new OverlayRecentUse(use.Kind, use.Kind == RecentUseKind.Mod ? use.ModPath : preset ?? use.Name, use.ModPath, use.PresetId, mod, available);
        }).ToList();
    }

    void IShortcutOverlayActions.ClearRecentUses()
    {
        if (ListRepository is not { } repository) return;
        _shortcuts.OverlayRecents = OverlayRecents.Clear(_shortcuts.OverlayRecents, repository);
        _services.Configuration.SaveShell();
    }

    /// <summary>A character of the repository was renamed (#108): the lists name the new folder. The rename saves them.</summary>
    public void RenameCharacterInOverlayLists(WorkspaceRepository repository, CharacterRenamePlan plan, ReferenceUndoLog log)
    {
        IReadOnlyList<OverlayFavorite> favorites = _shortcuts.OverlayFavorites;
        IReadOnlyList<OverlayFavorite> excluded = _shortcuts.ShuffleExcluded;
        IReadOnlyList<RecentUse> recents = _shortcuts.OverlayRecents;
        _shortcuts.OverlayFavorites = OverlayFavorites.Rename(favorites, repository.Id, plan.MapRelative);
        _shortcuts.ShuffleExcluded = OverlayFavorites.Rename(excluded, repository.Id, plan.MapRelative);
        _shortcuts.OverlayRecents = OverlayRecents.Rename(recents, repository.Id, plan.MapRelative);
        log.Add(() =>
        {
            _shortcuts.OverlayFavorites = favorites;
            _shortcuts.ShuffleExcluded = excluded;
            _shortcuts.OverlayRecents = recents;
        });
    }
}
