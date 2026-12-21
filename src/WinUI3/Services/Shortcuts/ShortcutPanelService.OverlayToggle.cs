using IntegratedModManager.Core.Deployment;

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
        return new(enable, title, lines, true, plan, replaces);
    }

    bool IShortcutOverlayActions.ReplacesOnEnable(ShortcutModOption option)
    {
        if (_shortcutDeployedMods is not { } deployed || deployed.Contains(option.Label)) return false;
        if (_services.Repositories.Selected is not { } repository
            || ModDeploymentLayout.CharacterFolder(repository.SourcePath, option.Path) is not { } character
            || ModToggleService.AllowsMultipleMods(repository, option.Path)) return false;
        return _shortcuts.ModOptions.Any(other => !ReferenceEquals(other, option) && deployed.Contains(other.Label)
            && string.Equals(ModDeploymentLayout.CharacterFolder(repository.SourcePath, other.Path), character, StringComparison.OrdinalIgnoreCase));
    }

    async Task<string> IShortcutOverlayActions.RunModToggleAsync(OverlayModToggleCheck check)
    {
        if (check.Plan is not ModTogglePlan plan) return string.Empty;
        ModToggleOutcome outcome = await _services.ModToggle.RunCheckedAsync(plan);
        string text = outcome.Message ?? string.Empty;
        if (_services.IsClosing) return text;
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
        return text;
    }
}
