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
        ModToggleCheck check = await _services.ModToggle.CheckAsync(modPath, name);
        if (check.Plan is not { } plan)
            return new(true, T("Overlay.ToggleCheckEnable", name), [check.Refused ?? string.Empty], false, null);

        bool enable = plan.Kind == ModToggleKind.Install;
        string title = T(enable ? "Overlay.ToggleCheckEnable" : "Overlay.ToggleCheckDisable", name);
        var lines = new List<string>();
        // A folder IMM did not make, or a link to somewhere else: the main window asks about it; the overlay never
        // removes it by default.
        if (plan.ExternalFolder) lines.Add(T("Overlay.ToggleExternalFolder", plan.TargetPath));
        else if (plan.ForeignLink) lines.Add(T("Overlay.ToggleForeignLink", plan.TargetPath, plan.ForeignLinkTo ?? "?"));
        if (plan.Problem is { } problem) lines.Add(problem);
        if (plan.NeedsMainWindow || plan.Problem is not null) return new(enable, title, lines, false, null);

        if (plan.SiblingLinks.Count > 0)
            lines.Add(T("Overlay.ToggleReplacesSiblings", string.Join(T("Common.ListSeparator"), plan.SiblingLinks.Select(Path.GetFileName))));
        foreach ((string heading, IReadOnlyList<string> found) in _services.Install.ConflictSections(plan.FileConflicts,
                     plan.IniConflicts.Select(summary => ((string?)null, summary)).ToArray()))
        {
            lines.Add(heading);
            lines.AddRange(found.Take(OverlayConflictLines).Select(line => "• " + line));
            if (found.Count > OverlayConflictLines) lines.Add(T("Overlay.ToggleMore", found.Count - OverlayConflictLines));
        }
        return new(enable, title, lines, true, plan);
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
