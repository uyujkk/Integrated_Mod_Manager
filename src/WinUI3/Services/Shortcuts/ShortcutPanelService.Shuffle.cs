using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// OV-24: a random Mod of a character, from the overlay or a hotkey. Core ModShuffle picks; switching to the pick is the
// overlay's own replace, with its checks, backup and undo.
internal sealed partial class ShortcutPanelService
{
    private readonly ModShuffle _shuffle = new();
    // The pick on its way: it counts for the round when it is enabled, also after the user confirmed its check.
    private (string Round, string Mod)? _shufflePick;

    (ShortcutModOption? Mod, string? Reason) IShortcutOverlayActions.PickRandomMod(string character)
    {
        _shufflePick = null;
        if (_services.Repositories.Selected is not { } repository) return (null, T("Overlay.ShuffleNoMods", character));
        ShortcutModOption[] mods = [.. OverlayModGallery.Select(_shortcuts.ModOptions, option => option.Label, character, null)
            .Where(option => Directory.Exists(option.Path))];
        // In use: the character's enabled Mods. Where several may be enabled, a pick is only shown, so the shown one is it.
        bool switches = mods.Length > 0 && ((IShortcutOverlayActions)this).SwitchesOnStep(mods[0]);
        IEnumerable<string> current = switches ? mods.Where(IsShortcutModDeployed).Select(option => option.Label)
            : _shortcuts.SelectedMod is { } shown ? [shown.Label] : [];
        string round = repository.Id + "|" + character;
        (string? picked, ShuffleEmpty reason) = _shuffle.Pick(round, [.. mods.Select(option => option.Label)],
            _shortcuts.ShuffleFavoritesOnly ? OverlayFavorites.Of(_shortcuts.OverlayFavorites, repository.Id) : null,
            OverlayFavorites.Of(_shortcuts.ShuffleExcluded, repository.Id), current, Random.Shared.Next);
        if (picked is null)
        {
            return (null, reason switch
            {
                ShuffleEmpty.NoFavorites => T("Overlay.ShuffleNoFavorites", character),
                ShuffleEmpty.AllExcluded => T("Overlay.ShuffleAllExcluded", character),
                ShuffleEmpty.OnlyCurrent => T("Overlay.ShuffleOnlyCurrent", character),
                _ => T("Overlay.ShuffleNoMods", character)
            });
        }
        // Only shown, nothing can fail: it has come.
        if (switches) _shufflePick = (round, picked);
        else _shuffle.Count(round, picked);
        return (mods.First(option => option.Label == picked), null);
    }

    // Called where an enabled Mod is recorded as used, after its change was committed.
    private void CountShuffled(string relativePath)
    {
        if (_shufflePick is { } pick && string.Equals(pick.Mod, relativePath, StringComparison.OrdinalIgnoreCase)) _shuffle.Count(pick.Round, pick.Mod);
        _shufflePick = null;
    }

    bool IShortcutOverlayActions.IsShuffleExcluded(string relativePath)
        => OverlayFavorites.Contains(_shortcuts.ShuffleExcluded, ListRepository, relativePath);

    void IShortcutOverlayActions.ToggleShuffleExcluded(string relativePath)
    {
        if (ListRepository is not { } repository) return;
        _shortcuts.ShuffleExcluded = OverlayFavorites.Toggle(_shortcuts.ShuffleExcluded, repository, relativePath);
        _services.Configuration.SaveShell();
    }

    void IShortcutOverlayActions.SetShuffleFavoritesOnly(bool value)
    {
        if (_shortcuts.ShuffleFavoritesOnly == value) return;
        _shortcuts.ShuffleFavoritesOnly = value;
        _services.Configuration.SaveShell();
    }

    private async Task ShuffleByHotkeyAsync(OverlayHotkeyAction action)
    {
        if (_shortcuts.SelectedMod is not { } shown) return;
        var overlay = (IShortcutOverlayActions)this;
        (ShortcutModOption? pick, string? reason) = overlay.PickRandomMod(OverlayModGallery.CharacterOf(shown.Label));
        if (pick is null)
        {
            await _overlay.ReviewAsync(action, reason);
            return;
        }
        _shortcuts.SelectedMod = pick;
        if (!overlay.SwitchesOnStep(pick)) return;
        OverlayModToggleCheck check = await overlay.CheckModToggleAsync(pick.Path);
        await RunOrReviewAsync(action, check, check.Lines.Count == 0 || check.OnlyReplaces);
    }
}
