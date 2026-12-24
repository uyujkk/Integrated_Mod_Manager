using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// OV-14 and OV-15: enabling and disabling a Mod from the overlay, through the deploy service the main window uses.
internal sealed partial class ShortcutPanelService
{
    // Lines per kind of conflict; the main window's dialog shows the whole list.
    private const int OverlayConflictLines = 4;

    async Task<OverlayModToggleCheck> IShortcutOverlayActions.CheckModToggleAsync(string modPath)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(modPath));
        // OV-16: in a character that allows one Mod, its other Mods the manager deployed are replaced in the same change.
        ModToggleCheck check = await _services.ModToggle.CheckAsync(modPath, name, replaceSameCharacter: true);
        if (check.Plan is not { } plan)
            return new(true, T("Overlay.ToggleCheckEnable", name), [check.Refused ?? string.Empty], false, null);

        bool enable = plan.Kind == ModToggleKind.Install;
        bool replaces = enable && plan.SiblingLinks.Count > 0;
        string title = T(replaces ? "Overlay.ToggleCheckReplace" : enable ? "Overlay.ToggleCheckEnable" : "Overlay.ToggleCheckDisable", name);
        var lines = new List<string>();
        // A folder IMM did not make, or a link to somewhere else: the main window asks about it; the overlay never
        // removes it by default.
        if (plan.ExternalFolder) lines.Add(T("Overlay.ToggleExternalFolder", plan.TargetPath));
        else if (plan.ForeignLink) lines.Add(T("Overlay.ToggleForeignLink", plan.TargetPath, plan.ForeignLinkTo ?? "?"));
        if (plan.Problem is { } problem) lines.Add(problem);
        if (plan.NeedsMainWindow || plan.Problem is not null) return new(enable, title, lines, false, null);

        // What a replace disables is always shown before it runs, and what it cannot tell is IMM's stays and is named.
        if (plan.SiblingLinks.Count > 0)
            lines.Add(T("Overlay.ToggleReplacesSiblings", string.Join(T("Common.ListSeparator"), plan.SiblingLinks.Select(Path.GetFileName))));
        if (enable && plan.KeptSiblings.Count > 0)
            lines.Add(T("Overlay.ToggleKeepsSiblings", string.Join(T("Common.ListSeparator"), plan.KeptSiblings.Select(Path.GetFileName))));
        foreach ((string heading, IReadOnlyList<string> found) in _services.Install.ConflictSections(plan.FileConflicts,
                     plan.IniConflicts.Select(summary => ((string?)null, summary)).ToArray()))
        {
            lines.Add(heading);
            lines.AddRange(found.Take(OverlayConflictLines).Select(line => "• " + line));
            if (found.Count > OverlayConflictLines) lines.Add(T("Overlay.ToggleMore", found.Count - OverlayConflictLines));
        }
        return new(enable, title, lines, true, plan, replaces,
            NothingToDecide: !(enable && plan.KeptSiblings.Count > 0) && OnlySharedKeys(plan.FileConflicts, plan.IniConflicts),
            Note: SharedKeysNote(plan.IniConflicts));
    }

    // A key several Mods use changes nobody's look, and Mods of different characters share keys all the time.
    private static bool OnlySharedKeys(IReadOnlyList<string> files, IEnumerable<ModIniConflictSummary> ini)
        => files.Count == 0 && ini.All(conflict => conflict.Kind == ModIniConflictKind.Shortcut);

    private string? SharedKeysNote(IEnumerable<ModIniConflictSummary> ini)
    {
        string[] mods = [.. ini.Where(conflict => conflict.Kind == ModIniConflictKind.Shortcut).Select(conflict => conflict.InstalledModName).Distinct(StringComparer.OrdinalIgnoreCase)];
        return mods.Length == 0 ? null
            : T("Overlay.SharedKeysNote", string.Join(T("Common.ListSeparator"), mods.Take(OverlayConflictLines)) + (mods.Length > OverlayConflictLines ? "…" : string.Empty));
    }

    bool IShortcutOverlayActions.SwitchesOnStep(ShortcutModOption option)
        => _services.Repositories.Selected is { } repository
            && ModDeploymentLayout.CharacterFolder(repository.SourcePath, option.Path) is not null
            && !ModToggleService.AllowsMultipleMods(repository, option.Path);

    bool IShortcutOverlayActions.ReplacesOnEnable(ShortcutModOption option)
    {
        if (_shortcutDeployedMods is not { } deployed || deployed.Contains(option.Label)) return false;
        if (_services.Repositories.Selected is not { } repository
            || ModDeploymentLayout.CharacterFolder(repository.SourcePath, option.Path) is not { } character
            || ModToggleService.AllowsMultipleMods(repository, option.Path)) return false;
        return _shortcuts.ModOptions.Any(other => !ReferenceEquals(other, option) && deployed.Contains(other.Label)
            && string.Equals(ModDeploymentLayout.CharacterFolder(repository.SourcePath, other.Path), character, StringComparison.OrdinalIgnoreCase));
    }

    async Task<OverlayModToggleCheck> IShortcutOverlayActions.CheckRestoreOriginalAsync(string character)
    {
        string title = T("Overlay.RestoreCheckTitle", character);
        // The character's folder, from the Mods the overlay lists under that name.
        string? folder = _shortcuts.ModOptions
            .Where(option => string.Equals(OverlayModGallery.CharacterOf(option.Label), character, StringComparison.OrdinalIgnoreCase))
            .Select(option => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(option.Path)))
            .FirstOrDefault(path => path is not null);
        if (folder is null) return new(false, title, [T("Overlay.RestoreNothing", character)], false, null, Restores: true);
        RestoreOriginalCheck check = await _services.ModToggle.CheckRestoreOriginalAsync(folder);
        if (check.Plan is not { } plan) return new(false, title, [check.Refused ?? string.Empty], false, null, Restores: true);

        string separator = T("Common.ListSeparator");
        var lines = new List<string>();
        if (plan.Remove.Count > 0) lines.Add(T("Overlay.RestoreWillDisable", string.Join(separator, plan.Remove.Select(Path.GetFileName))));
        else lines.Add(T("Overlay.RestoreNothing", character));
        if (plan.Kept.Count > 0) lines.Add(T("Overlay.ToggleKeepsSiblings", string.Join(separator, plan.Kept.Select(Path.GetFileName))));
        if (plan.SharedWith.Count > 0) lines.Add(T("Overlay.RestoreShared", string.Join(separator, plan.SharedWith)));
        return new(false, title, lines, plan.Remove.Count > 0, plan, Restores: true);
    }

    async Task<OverlayModToggleCheck> IShortcutOverlayActions.CheckUndoLastAsync()
    {
        string title = T("Overlay.UndoCheckTitle");
        UndoLastCheck check = await _services.ModToggle.CheckUndoLastAsync();
        if (check.Plan is not { } plan) return new(false, title, [check.Refused ?? string.Empty], false, null, Undoes: true);
        return new(false, title,
            [
                T("Overlay.UndoWill", plan.Description, plan.When.ToLocalTime().ToString("t")),
                T("Overlay.UndoFolders", string.Join(T("Common.ListSeparator"), plan.Folders.Select(Path.GetFileName)))
            ], true, plan, Undoes: true);
    }

    async Task<(bool Succeeded, string Message)> IShortcutOverlayActions.RunModToggleAsync(OverlayModToggleCheck check)
    {
        ModToggleOutcome outcome = await RunModToggleCheckAsync(check);
        return (outcome.Succeeded, outcome.Message ?? string.Empty);
    }

    private async Task<ModToggleOutcome> RunModToggleCheckAsync(OverlayModToggleCheck check)
    {
        _gameRefresh.Begin();
        ModToggleOutcome outcome = new(false);
        try { return outcome = await ChangeModsAsync(check); }
        finally
        {
            int? ticket = _gameRefresh.End(outcome.Succeeded);
            // Restored values went to the game with the reload key already; another would make the loader save over them. And
            // at the manager's start there is no game to refresh. A change that failed leaves the refresh for the one before it.
            if (check.Plan is StartShufflePlan { GameRuns: false } || outcome.Succeeded && check.Plan is CombinationApplyPlan { WithValues: true }) _gameRefresh.Drop();
            else RefreshGameAfter(ticket, outcome.Succeeded ? outcome.Message : null);
            if (outcome.Succeeded)
            {
                if (!_shufflingByItself) OfferWheelAfterSwitches();
                _timed.Restart();
            }
        }
    }

    private async Task<ModToggleOutcome> ChangeModsAsync(OverlayModToggleCheck check)
    {
        if (check.Plan is OutfitApplyPlan outfit) return await RunOutfitAsync(outfit, check.Note);
        if (check.Plan is CombinationApplyPlan combination) return await RunCombinationAsync(combination);
        if (check.Plan is StartShufflePlan start) return await RunStartShuffleAsync(start);
        if (check.Plan is UndoLastPlan undo)
        {
            string? browsed = _shortcuts.SelectedMod?.Path;
            ModToggleOutcome undone = await _services.ModToggle.RunUndoLastAsync(undo);
            if (_services.IsClosing) return undone;
            if (browsed is not null && _shortcuts.SelectedMod is null
                && _shortcuts.ModOptions.FirstOrDefault(option => string.Equals(option.Path, browsed, StringComparison.OrdinalIgnoreCase)) is { } kept)
            {
                _shortcuts.SelectedMod = kept;
                await LoadShortcutSelectionAsync();
            }
            _shortcuts.StatusText = undone.Message ?? string.Empty;
            RefreshShortcutOverlay();
            return undone;
        }
        if (check.Plan is RestoreOriginalPlan restore)
        {
            string? browsed = _shortcuts.SelectedMod?.Path;
            ModToggleOutcome restored = await _services.ModToggle.RunRestoreOriginalAsync(restore);
            if (_services.IsClosing) return restored;
            // The overlay keeps showing the Mod it showed, now disabled, rather than none.
            if (browsed is not null && _shortcuts.SelectedMod is null
                && _shortcuts.ModOptions.FirstOrDefault(option => string.Equals(option.Path, browsed, StringComparison.OrdinalIgnoreCase)) is { } kept)
            {
                _shortcuts.SelectedMod = kept;
                await LoadShortcutSelectionAsync();
            }
            _shortcuts.StatusText = restored.Message ?? string.Empty;
            RefreshShortcutOverlay();
            return restored;
        }
        if (check.Plan is not ModTogglePlan plan) return new(false);
        ModToggleOutcome outcome = await _services.ModToggle.RunCheckedAsync(plan);
        if (outcome.Succeeded && check.Note is { } note) outcome = outcome with { Message = outcome.Message + "\n" + note };
        string text = outcome.Message ?? string.Empty;
        if (_services.IsClosing) return outcome;
        // The overlay keeps showing the Mod it changed, also once it is disabled; the window's own refresh moves on
        // to another enabled Mod of the character instead.
        if (!string.Equals(_shortcuts.SelectedMod?.Path, plan.ModPath, StringComparison.OrdinalIgnoreCase)
            && _shortcuts.ModOptions.FirstOrDefault(option => string.Equals(option.Path, plan.ModPath, StringComparison.OrdinalIgnoreCase)) is { } changed)
        {
            _shortcuts.SelectedMod = changed;
            await LoadShortcutSelectionAsync();
        }
        _shortcuts.StatusText = text;
        RefreshShortcutOverlay();
        return outcome;
    }
}
