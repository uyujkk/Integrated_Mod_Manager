using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// OV-24 and OV-33: a random Mod or outfit of a character, or a random slot of the shown Mod, from the overlay or a
// hotkey. Core ModShuffle picks, each kind in rounds of its own; switching to the pick is the overlay's own replace,
// outfit change or slot switch, with their checks. A slot changes values only and never deploys anything.
internal sealed partial class ShortcutPanelService
{
    private readonly ModShuffle _shuffle = new();
    // The pick on its way: it counts for its round when it was switched to, also after the user confirmed its check.
    private (RecentUseKind Kind, string Round, string Id, IReadOnlyList<string> Before)? _shufflePick;

    (ShortcutModOption? Mod, string? Reason) IShortcutOverlayActions.PickRandomMod(string character)
    {
        _shufflePick = null;
        if (_services.Repositories.Selected is not { } repository) return (null, T("Overlay.ShuffleNoMods", character));
        ShortcutModOption[] mods = [.. OverlayModGallery.Select(_shortcuts.ModOptions, option => option.Label, character, null)
            .Where(option => Directory.Exists(option.Path))];
        // In use: the character's enabled Mods. Where several may be enabled, a pick is only shown, so the shown one is it.
        bool switches = mods.Length > 0 && ((IShortcutOverlayActions)this).SwitchesOnStep(mods[0]);
        string[] current = switches ? [.. mods.Where(IsShortcutModDeployed).Select(option => option.Label)]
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
        if (switches) _shufflePick = (RecentUseKind.Mod, round, picked, current);
        else _shuffle.Count(round, picked, current);
        return (mods.First(option => option.Label == picked), null);
    }

    // Called where a use is recorded, after its change was committed.
    private void CountShuffled(RecentUseKind kind, string id)
    {
        if (_shufflePick is not { } pick || pick.Kind != kind) return;
        if (string.Equals(pick.Id, id, StringComparison.OrdinalIgnoreCase)) _shuffle.Count(pick.Round, pick.Id, pick.Before);
        _shufflePick = null;
    }

    (OverlayOutfit? Outfit, string? Reason) IShortcutOverlayActions.PickRandomOutfit(string character, string? shown)
    {
        _shufflePick = null;
        IReadOnlyList<OverlayOutfit> outfits = ((IShortcutOverlayActions)this).Outfits(character);
        string round = "outfit|" + ListRepository + "|" + character;
        string[] ids = [.. outfits.Select(outfit => outfit.Id)];
        string[]? starred = _shortcuts.ShuffleFavoritesOnly ? [.. outfits.Where(outfit => outfit.Favorite).Select(outfit => outfit.Id)] : null;
        // One with missing Mods cannot be worn, so it does not come.
        string[] missing = [.. outfits.Where(outfit => outfit.Missing > 0).Select(outfit => outfit.Id)];
        string[] worn = [.. outfits.Where(outfit => outfit.IsCurrent).Select(outfit => outfit.Id)];
        // Pressed again over a pick that is still only shown: another one, when there is another.
        (string? picked, ShuffleEmpty reason) = _shuffle.Pick(round, ids, starred, missing, shown is null ? worn : [.. worn, shown], Random.Shared.Next);
        if (picked is null && shown is not null) (picked, reason) = _shuffle.Pick(round, ids, starred, missing, worn, Random.Shared.Next);
        if (picked is null)
        {
            return (null, reason switch
            {
                ShuffleEmpty.NoFavorites => T("Outfits.ShuffleNoFavorites", character),
                ShuffleEmpty.AllExcluded => T("Outfits.ShuffleAllMissing", character),
                ShuffleEmpty.OnlyCurrent => T("Outfits.ShuffleOnlyWorn", character),
                _ => T("Outfits.ShuffleNone", character)
            });
        }
        _shufflePick = (RecentUseKind.Outfit, round, picked, worn);
        return (outfits.First(outfit => outfit.Id == picked), null);
    }

    // Only slots of the shown Mod come, and switching to one writes its values and refreshes the game, as a click on it.
    async Task IShortcutOverlayActions.SwitchRandomSlotAsync()
    {
        _shufflePick = null;
        ModPersistentSlot[] slots = _services.Slots.OverlaySlots(out string? modPath);
        string[] current = SlotService.CurrentPersistentSlot(slots) is { } now ? [now.Id] : [];
        string round = "slot|" + ListRepository + "|" + modPath;
        (string? picked, ShuffleEmpty reason) = _shuffle.Pick(round, [.. slots.Select(slot => slot.Id)], null, [], current, Random.Shared.Next);
        if (picked is null || modPath is null)
        {
            _shortcuts.ReportError(reason == ShuffleEmpty.OnlyCurrent ? T("Overlay.ShuffleOnlyCurrentSlot") : T("Overlay.ShuffleNoSlots"));
            return;
        }
        _shufflePick = (RecentUseKind.Slot, round, picked, current);
        await _services.Slots.SwitchSlotFromOverlayAsync(picked, modPath);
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

    private async Task RandomSlotByHotkeyAsync(OverlayHotkeyAction action)
    {
        ModPersistentSlot[] slots = _services.Slots.OverlaySlots(out _);
        if (slots.Length > 1 && _services.Slots.CanHotReloadLoader)
        {
            if (!await ShortcutInputService.WaitForModifiersReleasedAsync(TimeSpan.FromSeconds(2)))
            {
                _shortcuts.ReportError(T("ShortcutInput.ReleaseKeysFirst"));
                _overlay.Open();
                return;
            }
            await ((IShortcutOverlayActions)this).SwitchRandomSlotAsync();
            if (_shortcuts.HotApply is not { Stage: HotApplyStage.Failed } || _services.IsClosing) return;
        }
        else if (slots.Length > 0) _shortcuts.ReportError(slots.Length == 1 ? T("Overlay.ShuffleOnlyCurrentSlot") : T("HotReload.NotArmed"));
        await _overlay.ReviewAsync(action);
    }

    private async Task RandomOutfitByHotkeyAsync(OverlayHotkeyAction action)
    {
        if (_shortcuts.SelectedMod is not { } shown) return;
        string character = OverlayModGallery.CharacterOf(shown.Label);
        var overlay = (IShortcutOverlayActions)this;
        (OverlayOutfit? pick, string? reason) = overlay.PickRandomOutfit(character, null);
        if (pick is null)
        {
            await _overlay.ReviewAsync(action, reason);
            return;
        }
        await WearOrReviewAsync(character, pick);
    }

    // Nothing shared, no conflict and nothing in the way: changed at once. Otherwise its check is for the user.
    private async Task WearOrReviewAsync(string character, OverlayOutfit outfit)
    {
        OverlayModToggleCheck check = await ((IShortcutOverlayActions)this).CheckOutfitAsync(outfit.Id);
        if (!check.CanRun || !check.OnlyReplaces)
        {
            await _overlay.ReviewOutfitAsync(character, outfit);
            return;
        }
        ModToggleOutcome outcome = await RunModToggleCheckAsync(check);
        if (outcome.Succeeded || _services.IsClosing) return;
        _shortcuts.ReportError(outcome.Message ?? string.Empty);
        _overlay.Open();
    }
}
