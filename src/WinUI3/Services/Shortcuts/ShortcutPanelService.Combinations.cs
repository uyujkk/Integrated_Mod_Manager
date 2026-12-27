using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;

namespace ModFolderCopier.WinUI;

/// <summary>A combination preset as the overlay's check showed it, with or without its values.</summary>
internal sealed record CombinationApplyPlan(CombinationRestorePlan Restore, bool WithValues);

// OV-29: applying a combination preset from the overlay, with the main window's restore: the same checks, one backup, and
// everything put back when a step fails. A running loader keeps its values in memory and writes them over its file, so the
// values are restored here only where the reload key was seen to take up switched Mods (Endfield) and can be sent now, the
// way state slots are switched. Elsewhere the Mods alone change, and the overlay says what is left for the main window.
internal sealed partial class ShortcutPanelService
{
    private ModConfigurationProfile? CombinationById(string id)
        => _services.Combinations.CurrentRepositoryProfiles().FirstOrDefault(profile => profile.Id == id);

    // Why the preset's values cannot be restored here now; null when they can.
    private string? CombinationValuesBlocked(string? userIni)
        => !_shortcuts.CanRefreshAfterSwitch ? T("Overlay.CombinationValuesUnchecked")
            : userIni is null || !File.Exists(userIni) ? T(_services.Repositories.Selected?.IsEff == true ? "Eff.NotReady" : "Overlay.CombinationValuesNoFile")
            : !_services.Slots.CanHotReloadLoader ? T("Overlay.CombinationValuesNotArmed")
            : null;

    async Task<OverlayCombinationCheck> IShortcutOverlayActions.CheckCombinationAsync(string presetId)
    {
        if (CombinationById(presetId) is not { } profile || _services.Repositories.Selected is not { } repository)
            return new([T("Overlay.ToggleContextChanged")], null, null, false);
        string? userIni = repository.PersistentUserIniPath is { Length: > 0 } configured ? configured : SlotService.TryGetDefaultPersistentIniPath(repository);
        int values = profile.IncludesPersistentState ? profile.PersistentStates.Sum(state => state.Values.Count) : 0;
        string? valuesBlocked = values == 0 ? null : CombinationValuesBlocked(userIni);

        CombinationRestorePlan mods = await _services.CombinationRestore.PrepareAsync(profile, repository, userIni ?? string.Empty, CombinationRestoreMode.ModsOnly);
        CombinationRestorePlan? whole = values > 0 && valuesBlocked is null && mods.Preview.CanRestore
            ? await _services.CombinationRestore.PrepareAsync(profile, repository, userIni!, CombinationRestoreMode.Full) : null;
        if (whole is { Preview.CanRestore: false })
        {
            valuesBlocked = T("Overlay.CombinationValuesCannot", string.Join(T("Common.ListSeparator"), whole.Preview.Issues.Select(IssueLine)));
            whole = null;
        }

        var lines = new List<string>();
        if (mods.Preview.Deployment is not { } deployment || !mods.Preview.CanRestore)
        {
            lines.Add(T("Overlay.CombinationCannot"));
            lines.AddRange(mods.Preview.Issues.Take(OverlayConflictLines).Select(issue => "• " + IssueLine(issue)));
            if (mods.Preview.Issues.Count > OverlayConflictLines) lines.Add(T("Overlay.ToggleMore", mods.Preview.Issues.Count - OverlayConflictLines));
            return new(lines, null, null, true);
        }

        bool changesMods = deployment.InstallSources.Count > 0 || deployment.RemoveTargets.Count > 0;
        lines.Add(changesMods ? T("Overlay.CombinationWill", deployment.InstallSources.Count, deployment.RemoveTargets.Count) : T("Overlay.CombinationModsAlready"));
        if (changesMods && repository.ReplacesSameCharacter)
        {
            IReadOnlyList<string> several = CharacterSelectionPolicy.SingleSelectionViolations(repository.SourcePath, deployment.DesiredSources,
                repository.AllowMultipleModsPerCharacter, repository.CharacterSelectionOverrides);
            if (several.Count > 0) lines.Add(T("Overlay.CombinationSeveral", string.Join(T("Common.ListSeparator"), several)));
        }
        if (changesMods && _services.ShellSettings.EnableConflictDetection)
        {
            CombinationConflicts conflicts = await _services.CombinationRestore.FindConflictsAsync(mods);
            foreach ((string heading, IReadOnlyList<string> found) in _services.Install.ConflictSections(conflicts.Files, conflicts.Ini))
            {
                lines.Add(heading);
                lines.AddRange(found.Take(OverlayConflictLines).Select(line => "• " + line));
                if (found.Count > OverlayConflictLines) lines.Add(T("Overlay.ToggleMore", found.Count - OverlayConflictLines));
            }
        }
        if (whole is not null) lines.Add(T("Overlay.CombinationValuesWill", values));
        else if (valuesBlocked is not null) lines.Add(valuesBlocked);
        return new(lines, whole is null ? null : Runs(new(whole, WithValues: true)), changesMods ? Runs(new(mods, WithValues: false)) : null, valuesBlocked is not null);

        static OverlayModToggleCheck Runs(CombinationApplyPlan plan) => new(true, plan.Restore.ProfileName, [], true, plan);
        string IssueLine(CombinationPreviewIssue issue)
            => CombinationRestoreDialog.IssueText(_services, issue.Code) + (issue.Subject.Length > 0 ? " · " + issue.Subject : string.Empty);
    }

    void IShortcutOverlayActions.OpenCombinationInMainWindow(string presetId)
    {
        if (CombinationById(presetId) is null) return;
        _services.Combinations.SelectedId = presetId;
        _services.Configuration.SaveShell();
        _activate();
        _openCombinations();
    }

    private async Task<ModToggleOutcome> RunCombinationAsync(CombinationApplyPlan plan)
    {
        WorkspaceRepository repository = plan.Restore.Repository;
        if (_services.Combinations.IsApplying || _services.Slots.IsRestoring || (plan.WithValues && _shortcuts.SendInProgress)
            || _services.DeploymentGate.TryEnter(new DeploymentContext("combination", repository.Id, repository.TargetPath)) is not { } lease)
            return new(false, Message: T("Overlay.ToggleBusy"));
        using (lease)
        {
            // Values the game cannot be told about would be written over by the loader: nothing starts then.
            if (plan.WithValues && !_services.Slots.CanHotReloadLoader) return new(false, Message: T("Overlay.CombinationValuesNotArmed"));
            _services.Combinations.SetBusy(true);
            if (plan.WithValues) _shortcuts.SendInProgress = true;
            try
            {
                CombinationRestoreOutcome outcome = await _services.CombinationRestore.RunAsync(plan.Restore);
                bool restored = outcome.Errors.Count == 0, applied = true;
                string text = restored && plan.WithValues ? T("Overlay.CombinationAppliedValues", plan.Restore.ProfileName, outcome.Mods, outcome.Values)
                    : restored ? T(RefreshesAfterSwitch ? "Overlay.CombinationApplied" : "Overlay.CombinationAppliedInGame", plan.Restore.ProfileName, outcome.Mods)
                    // The first is why it stopped; more follow only when something could not be put back.
                    : T(!outcome.Started ? "Overlay.CombinationNotStarted" : outcome.Errors.Count == 1 ? "Overlay.CombinationPutBack" : "Overlay.CombinationNotPutBack")
                        + "\n" + string.Join("\n", outcome.Errors);
                if (outcome.RecordsNote.Length > 0) text += "\n" + outcome.RecordsNote;
                if (restored && outcome.WrittenState is { } written)
                {
                    (string reload, applied) = await _services.Slots.HotReloadLoaderWithResultAsync(plan.Restore.Request.UserIniPath, null, written);
                    text += "\n" + reload + (applied ? string.Empty : "\n" + T("Overlay.CombinationAgain"));
                }
                if (!_services.IsClosing)
                {
                    if (restored && applied) _shortcuts.StatusText = text;
                    else _shortcuts.ReportError(text);
                }
                // The workspace's lists read the loader folder again.
                _services.ModToggle.NotifyDeployedElsewhere(repository.TargetPath);
                return new(true, Message: text, Undone: restored);
            }
            finally
            {
                if (plan.WithValues) _shortcuts.SendInProgress = false;
                if (!_services.IsClosing)
                {
                    _services.Combinations.SetBusy(false);
                    RefreshShortcutOverlay();
                }
            }
        }
    }
}
