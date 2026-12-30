using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Repository;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

/// <summary>
/// State slots (stage J finish, step 6, moved from the window unchanged): the saved slots of each Mod and their Default
/// slots, the relative paths and d3dx_user.ini they use, switching a slot from the overlay with the loader's reload key
/// (F10, sent through the window's shortcut input to the chosen game window only), and the loader's auto-save
/// interval. The workspace's slot card and the overlay show them; the window still owns their controls and dialogs.
/// </summary>
internal sealed partial class SlotService(AppServices services)
{
    private readonly AppServices _services = services;
    private Action<string, Exception> _log = (_, _) => { };
    private Action<string> _trace = _ => { };
    private Action _saveShellConfig = () => { };
    private Action _slotsChanged = () => { };
    private Action<string> _showStatus = _ => { };
    private ShortcutInputService _shortcutInput = null!;
    private Func<ShortcutOverlayController> _overlayAccess = () => null!;
    private Func<bool> _savingOverlayPreset = () => false;

    /// <summary>
    /// Called once by the window: the error log and startup trace, saving beta-shell.json, redrawing the slot card,
    /// the workspace status line, its shortcut input and overlay, and whether an overlay save is running (still in the
    /// window). Whether a combination preset is being restored comes from CombinationService.
    /// </summary>
    public void Attach(Action<string, Exception> log, Action<string> trace, Action saveShellConfig, Action slotsChanged, Action<string> showStatus,
        ShortcutInputService shortcutInput, Func<ShortcutOverlayController> overlay, Func<bool> savingOverlayPreset)
    {
        _log = log;
        _trace = trace;
        _saveShellConfig = saveShellConfig;
        _slotsChanged = slotsChanged;
        _showStatus = showStatus;
        _shortcutInput = shortcutInput;
        _overlayAccess = overlay;
        _savingOverlayPreset = savingOverlayPreset;
    }

    /// <summary>Every state slot, of every repository and Mod (saved in beta-shell.json).</summary>
    public List<ModPersistentSlot> Items { get; } = [];

    /// <summary>Repository id -> Mods (relative to the repository) already offered a Default slot.</summary>
    public Dictionary<string, HashSet<string>> DefaultSeeds { get; } = new(StringComparer.Ordinal);

    /// <summary>Repositories whose Mods have all been offered a Default slot, including Mods seen before Default slots existed.</summary>
    public HashSet<string> DefaultsBackfilled { get; } = new(StringComparer.Ordinal);

    /// <summary>The slot chosen on the workspace's slot card (the overlay selects a slot it just saved).</summary>
    public string? SelectedId { get; set; }

    /// <summary>A slot is being written to the loader (from the workspace or the overlay).</summary>
    public bool IsRestoring { get; set; }

    /// <summary>The loader auto-save intervals the user changed here, with their original values (saved in beta-shell.json).</summary>
    public Dictionary<string, int> LoaderAutoSaveOriginals { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A character of the repository was renamed (#108): its slots and Default slot seeds name the new folder.</summary>
    public void RenameCharacter(WorkspaceRepository repository, CharacterRenamePlan plan, ReferenceUndoLog log)
    {
        foreach (ModPersistentSlot slot in Items.Where(slot => slot.RepositoryId == repository.Id))
            log.Rewrite(() => slot.ModRelativePath, value => slot.ModRelativePath = value, plan.MapRelative);
        if (DefaultSeeds.TryGetValue(repository.Id, out HashSet<string>? seeds)) log.RewriteAll(seeds, plan.MapRelative);
    }

    private ShortcutPageViewModel _shortcuts => _services.Shortcuts;
    private ShortcutOverlayController _overlay => _overlayAccess();
    private bool _savingOverlaySinglePreset => _savingOverlayPreset();
    private bool _applyingCombinationProfile => _services.Combinations.IsApplying;

    private string T(string key, params object?[] values) => _services.Language.T(key, values);

    private WorkspaceRepository? GetSelectedRepository() => _services.Repositories.Selected;

    private void SaveShellConfig() => _saveShellConfig();

    private void LogApplicationIssue(string operation, Exception exception) => _log(operation, exception);

    private void TraceStartupStage(string stage) => _trace(stage);

    private void RefreshShortcutOverlay(bool bindingsChanged = false) => _services.Overlay.Refresh(bindingsChanged);

    /// <summary>The slot card shows the slots again (the window draws it).</summary>
    private void RefreshPersistentSlotControls() => _slotsChanged();

    private Task<bool> ShowConfirmAsync(string content, string title, string primaryText) => _services.Dialogs.ConfirmAsync(title, content, primaryText);

    // Repository id -> Mods (relative to the repository) already offered a default slot.
    // Repositories whose Mods have all been offered a default slot, including Mods seen before default slots existed.

    // Before the first preset of a Mod is saved. A scan normally got there first; this covers a Mod saved before it.
    internal async Task EnsureDefaultSlotAsync(WorkspaceRepository repository, string modPath, string relative)
    {
        bool known = DefaultSeeds.TryGetValue(repository.Id, out HashSet<string>? seen) && seen.Contains(relative);
        if (DefaultSlotPolicy.ModsNeedingDefault([relative], known ? [relative] : [], DefaultsBackfilled.Contains(repository.Id),
                DefaultSlotMods(repository)).Count == 0) return;
        try
        {
            IReadOnlyList<ModPersistentValue> values = await Task.Run(() =>
                ModPersistentPresetEngine.DeclaredDefaults(modPath, ModDeploymentLayout.DeployedName(modPath)));
            AddDefaultSlot(repository, relative, values);
            (DefaultSeeds.TryGetValue(repository.Id, out HashSet<string>? seeds) ? seeds
                : DefaultSeeds[repository.Id] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(relative);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LogApplicationIssue("Read Mod defaults for a default slot", ex);
        }
    }

    internal IEnumerable<string> DefaultSlotMods(WorkspaceRepository repository) => Items
        .Where(slot => slot.IsModDefault && slot.RepositoryId == repository.Id).Select(slot => slot.ModRelativePath);

    internal bool AddDefaultSlot(WorkspaceRepository repository, string relative, IReadOnlyList<ModPersistentValue> values)
    {
        if (values.Count == 0 || DefaultSlotMods(repository).Contains(relative, StringComparer.OrdinalIgnoreCase)) return false;
        Items.Add(new ModPersistentSlot
        {
            RepositoryId = repository.Id,
            ModRelativePath = relative,
            Name = T("PersistentSlots.DefaultSlotName"),
            IsModDefault = true,
            Values = [.. values]
        });
        return true;
    }

    // A default slot restores what the Mod declares now, so it follows a Mod update that changed its defaults.
    // Falls back to the stored values when the Mod cannot be read or declares nothing any more.
    internal IReadOnlyList<ModPersistentValue> ValuesToRestore(ModPersistentSlot slot, string modPath)
    {
        if (!slot.IsModDefault) return slot.Values;
        try
        {
            IReadOnlyList<ModPersistentValue> current = ModPersistentPresetEngine.DeclaredDefaults(modPath, ModDeploymentLayout.DeployedName(modPath));
            return current.Count > 0 ? current : slot.Values;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LogApplicationIssue("Read current Mod defaults", ex);
            return slot.Values;
        }
    }

    internal async Task SeedDefaultSlotsAsync(WorkspaceRepository repository, IReadOnlyList<FirstLevelFolderItem> characters)
    {
        try
        {
            string[] modPaths = characters.SelectMany(character => character.Children).Select(mod => mod.Path).ToArray();
            string[]? known = DefaultSeeds.TryGetValue(repository.Id, out HashSet<string>? seen) ? [.. seen] : null;
            bool backfilled = DefaultsBackfilled.Contains(repository.Id);
            string[] withDefault = [.. DefaultSlotMods(repository)];
            var found = await Task.Run(() =>
            {
                var mods = modPaths.Select(path => (Path: path, Relative: TryGetCurrentModRelativePath(repository, path)))
                    .Where(mod => mod.Relative is not null).ToArray();
                IReadOnlyList<string> fresh = DefaultSlotPolicy.ModsNeedingDefault(mods.Select(mod => mod.Relative!), known, backfilled, withDefault);
                var defaults = new List<(string Relative, IReadOnlyList<ModPersistentValue> Values)>();
                var unreadable = new List<string>();
                foreach (var mod in mods.Where(mod => fresh.Contains(mod.Relative!, StringComparer.OrdinalIgnoreCase)))
                {
                    try
                    {
                        var values = ModPersistentPresetEngine.DeclaredDefaults(mod.Path, ModDeploymentLayout.DeployedName(mod.Path));
                        if (values.Count > 0) defaults.Add((mod.Relative!, values));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        LogApplicationIssue("Read Mod defaults for a default slot", ex);
                        unreadable.Add(mod.Relative!);
                    }
                }
                return (All: DefaultSlotPolicy.Seen(mods.Select(mod => mod.Relative!), unreadable), Defaults: defaults);
            });
            if (_services.IsClosing || !ReferenceEquals(GetSelectedRepository(), repository)) return;

            bool firstScan = !DefaultSeeds.TryGetValue(repository.Id, out HashSet<string>? seeds) || DefaultsBackfilled.Add(repository.Id);
            seeds ??= DefaultSeeds[repository.Id] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int before = seeds.Count;
            seeds.UnionWith(found.All);
            int created = 0;
            DefaultsBackfilled.Add(repository.Id);
            foreach ((string relative, IReadOnlyList<ModPersistentValue> values) in found.Defaults)
            {
                if (AddDefaultSlot(repository, relative, values)) created++;
            }
            if (firstScan || seeds.Count != before || created > 0) SaveShellConfig();
            if (created > 0) RefreshPersistentSlotControls();
        }
        catch (Exception ex)
        {
            LogApplicationIssue("Create default slots", ex);
        }
    }

    // Called on a language change: untouched default slots take the new language's name.
    internal void RelabelDefaultSlots()
    {
        string[] names = UiText.Languages.Select(language => UiText.Get(language, "PersistentSlots.DefaultSlotName")).Distinct().ToArray();
        string wanted = T("PersistentSlots.DefaultSlotName");
        bool changed = false;
        foreach (ModPersistentSlot slot in Items.Where(slot => slot.IsModDefault))
        {
            var others = Items.Where(other => other != slot && other.RepositoryId == slot.RepositoryId
                && string.Equals(other.ModRelativePath, slot.ModRelativePath, StringComparison.OrdinalIgnoreCase)).Select(other => other.Name);
            if (DefaultSlotPolicy.Relabel(slot.Name, names, wanted, others) is { } name)
            {
                slot.Name = name;
                changed = true;
            }
        }
        if (changed) SaveShellConfig();
    }

    internal const ushort LoaderReloadKey = 0x79; // F10, the 3DMigoto/XXMI default reload_config key.
    internal bool CanHotReloadLoader => _shortcuts.InputEnabled && _shortcuts.SelectedTarget is ShortcutTarget;

    // Sends F10 with d3dx_user.ini kept read-only and describes the outcome.
    internal async Task<string> HotReloadLoaderAsync(string userIni, Action? keySent = null, LoaderStateWritten? written = null)
        => (await HotReloadLoaderWithResultAsync(userIni, keySent, written)).Text;

    /// <summary>
    /// One Mod's values for a slot saved or updated in the workspace, read as strictly as the overlay reads them
    /// (PR #200 re-check): the folder at the Mod's name must be this Mod, every declared value must be in
    /// d3dx_user.ini, two declarations may not share a runtime key, and the file may not change while it is read.
    /// </summary>
    internal async Task<IReadOnlyList<ModPersistentValue>> CaptureOneModStrictlyAsync(WorkspaceRepository repository, string modPath, string userIni)
    {
        await _services.Install.EnsureDeployedAsThisModAsync(repository, modPath);
        IReadOnlyList<ModPersistentSourceState> states = await Task.Run(() => ModPersistentPresetEngine.CaptureCombination(
            [(modPath, ModDeploymentLayout.DeployedName(modPath))], userIni));
        return states.Single().Values;
    }

    /// <summary>What a failed strict capture tells the user.</summary>
    internal string CaptureErrorText(Exception error) => error switch
    {
        _ when error.Data["MissingLoaderValue"] is string variable => T("ShortcutCapture.MissingValue", variable),
        _ when error.Data["DuplicateRuntimeKey"] is string key => T("PersistentSlots.DuplicateRuntimeKey", key),
        _ => error.Message
    };

    // Applied only when the key went out and the file kept the expected bytes throughout (review finding 17).
    internal async Task<(string Text, bool Applied)> HotReloadLoaderWithResultAsync(string userIni, Action? keySent, LoaderStateWritten? written)
        => await ReloadLoaderAsync(string.Empty, userIni, keySent, written) is { } reload
            ? (reload.Text, reload.Status.Stage == HotApplyStage.CheckInGame) : (T("HotReload.NotArmed"), false);

    // Null when no game window is armed: nothing was sent. EFF is asked its own way and answers in its log.
    private async Task<(HotApplyStatus Status, string Text)?> ReloadLoaderAsync(string subject, string userIni, Action? keySent, LoaderStateWritten? written)
    {
        if (EffStateEngine.Handles(userIni)) return await ReloadEffAsync(subject, userIni, keySent, written?.ModFiles ?? []);
        return await HotReloadLoaderResultAsync(userIni, keySent, written?.File) is { } result
            ? (HotApplyStatus.FromReload(subject, result), ReloadText(result)) : null;
    }

    private async Task<(HotApplyStatus Status, string Text)?> ReloadEffAsync(string subject, string settings, Action? keySent, IReadOnlyList<ModPersistentFileEdit> files)
    {
        if (!CanHotReloadLoader || _shortcuts.SelectedTarget is not ShortcutTarget target) return null;
        LoaderReloadKeySetting key = await Task.Run(() => LoaderReloadKeySetting.ReadBeside(settings));
        if (key.Plan is not { } plan)
        {
            string reason = T("Eff.ReloadKeyUnsupported", key.Expression ?? string.Empty);
            return (new(HotApplyStage.Failed, subject, HotApplyFailure.Error, reason), reason);
        }
        // Alt alone may stay down. Anything else is waited for before the Mod is taken out, so that it is not missing meanwhile.
        bool pointer = ShortcutInputService.HeldModifiers() == HotkeyChord.Alt;
        try { if (!pointer) await _shortcutInput.WaitForReleaseAsync(target, plan, _services.Language.Current); }
        catch (InvalidOperationException ex) { return (new(HotApplyStage.Failed, subject, HotApplyFailure.KeyNotSent, ex.Message), T("HotReload.KeyNotSent", ex.Message)); }
        EffReloadResult answer = await EffReload.ReadValuesAgainAsync(settings, files, async _ =>
        {
            long log = EffReload.LogLength(settings);
            await SendAsync(plan, () => EffReload.HasBegunAReload(settings, log));
            keySent?.Invoke();
        }, again: pointer ? TimeSpan.FromSeconds(1) : null, setKey: (arrived, _) => SendAsync(new([EffReload.ValueKey], []), arrived));

        async Task SendAsync(ShortcutKeyPlan keys, Func<bool> arrived)
        {
            await ShortcutInputService.WaitForPointerKeyOnlyAsync();
            await _shortcutInput.SendCompletelyAsync(target, keys, 120, _shortcuts.InputMode, _services.Language.Current, _shortcutInput.PointerWindow, arrived);
        }

        string text = EffReloadText(answer, key.Expression ?? string.Empty);
        return (answer.Status switch
        {
            EffReloadStatus.Confirmed => new(HotApplyStage.CheckInGame, subject),
            EffReloadStatus.KeyNotSent => new(HotApplyStage.Failed, subject, HotApplyFailure.KeyNotSent, answer.Detail),
            _ => new(HotApplyStage.Failed, subject, HotApplyFailure.Error, text)
        }, text);
    }

    /// <summary>What EFF answered to its reload key, with the Mods it left out and why.</summary>
    internal string EffReloadText(EffReloadResult answer, string key) => answer.Status switch
    {
        EffReloadStatus.Confirmed => T("Eff.ReloadConfirmed"),
        EffReloadStatus.Refused => T("Eff.ReloadRefused", answer.Detail ?? string.Empty),
        EffReloadStatus.KeyNotSent => T("HotReload.KeyNotSent", answer.Detail ?? string.Empty),
        EffReloadStatus.FolderInUse => T("Eff.ReloadFolderInUse", answer.Detail ?? string.Empty),
        _ => T("Eff.ReloadNoAnswer", key)
    } + (answer.Skipped.Count > 0 ? "\n" + T("Eff.ReloadSkipped", string.Join("\n", answer.Skipped)) : string.Empty);

    private string ReloadText(LoaderHotReloadResult result) => result switch
    {
        { Overwritten: true } => T("HotReload.OverwrittenBeforeReload"),
        { ReloadSent: false } => T("HotReload.KeyNotSent", result.SendError ?? string.Empty),
        { FileKept: false } => T("HotReload.FileOverwritten"),
        _ => T("HotReload.ReloadSent")
    };

    // Null when no game window is armed: nothing was sent.
    private async Task<LoaderHotReloadResult?> HotReloadLoaderResultAsync(string userIni, Action? keySent, byte[]? expected)
    {
        if (!CanHotReloadLoader || _shortcuts.SelectedTarget is not ShortcutTarget target)
        {
            return null;
        }

        var plan = new ShortcutKeyPlan([LoaderReloadKey], []);
        LoaderHotReloadResult result = await LoaderHotReload.ReloadAsync(userIni,
            async _ =>
            {
                // A key whose release Windows rejected is reported as not sent: the slot is not marked current
                // (external review P2-16).
                await _shortcutInput.SendCompletelyAsync(target, plan, 120, _shortcuts.InputMode, _services.Language.Current);
                keySent?.Invoke();
            },
            LoaderHotReload.DefaultHold, expected: expected);
        return result;
    }

    // The checkbox restore dialogs show next to "I have fully closed the game".
    internal ModPersistentSlot[] OverlaySlots(out string? modPath)
    {
        ModPersistentSlot[] saved = SavedSlots(out modPath);
        return _shortcuts.OverlaySlotSwitchEnabled ? saved : [];
    }

    // The overlay Mod's saved slots whether or not hot switching is on: the overlay offers to turn it on when there are
    // some (OV-02). Reading them sends nothing.
    internal ModPersistentSlot[] SavedSlots(out string? modPath)
    {
        modPath = _shortcuts.SelectedMod?.Path;
        return SlotsOf(modPath);
    }

    /// <summary>A Mod's saved slots, by name.</summary>
    internal ModPersistentSlot[] SlotsOf(string? modPath)
    {
        WorkspaceRepository? repository = GetSelectedRepository();
        string? relative = TryGetCurrentModRelativePath(repository, modPath);
        return repository is null || relative is null ? [] : Items
            .Where(slot => slot.RepositoryId == repository.Id && string.Equals(slot.ModRelativePath, relative, StringComparison.OrdinalIgnoreCase))
            .OrderBy(slot => slot.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    // In game, without dialogs: write the slot's keys into d3dx_user.ini, then reload with F10.
    internal async Task SwitchSlotFromOverlayAsync(string slotId, string modPath)
    {
        if (_savingOverlaySinglePreset || _applyingCombinationProfile) return;
        if (IsRestoring || _shortcuts.SendInProgress)
        {
            _shortcuts.StatusText = T("HotReload.StillApplying");
            RefreshShortcutOverlay(bindingsChanged: true);
            return;
        }
        WorkspaceRepository? repository = GetSelectedRepository();
        ModPersistentSlot? slot = Items.FirstOrDefault(item => item.Id == slotId);
        string? userIni = repository?.PersistentUserIniPath is { Length: > 0 } configured ? configured : TryGetDefaultPersistentIniPath(repository);
        if (repository is null || slot is null || userIni is null || !File.Exists(userIni))
        {
            _shortcuts.StatusText = T(_services.Repositories.Selected?.IsEff == true ? "Eff.NotReady" : "HotReload.SetTheUserIniFirst");
            RefreshShortcutOverlay(bindingsChanged: true);
            return;
        }
        if (!CanHotReloadLoader)
        {
            _shortcuts.StatusText = T("HotReload.NotArmed");
            RefreshShortcutOverlay(bindingsChanged: true);
            return;
        }

        IsRestoring = true;
        _shortcuts.SendInProgress = true;
        _reloadRetry = null;
        // Each stage shows in the overlay (OV-08): preparing, written, F10 sent, then "check in game" or why it stopped.
        _shortcuts.HotApply = new HotApplyStatus(HotApplyStage.Preparing, slot.Name);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string deployedName = ModDeploymentLayout.DeployedName(modPath);
            await _services.Install.EnsureDeployedAsThisModAsync(repository, modPath);
            IReadOnlyList<ModPersistentValue> values = await Task.Run(() => ValuesToRestore(slot, modPath));
            ModPersistentRuntimeRestorePlan plan = await Task.Run(() => ModPersistentPresetEngine.PlanRuntimeRestore(modPath, deployedName, userIni, values));
            slot.Values = [.. values];
            await Task.Run(() => ModPersistentPresetEngine.ApplyRuntimeRestore(plan));
            _shortcuts.HotApply = new HotApplyStatus(HotApplyStage.Written, slot.Name);
            TraceStartupStage($"Slot switch: values written {clock.ElapsedMilliseconds} ms");
            await ReloadWrittenSlotAsync(slot, userIni, plan.Written);
        }
        catch (Exception ex)
        {
            ReportOverlaySwitchFailure(slot, ex);
        }
        finally
        {
            EndOverlaySwitch();
        }
    }

    /// <summary>
    /// Moves switches of an enabled EFF Mod one step on, as their keys would, by writing their values and reloading: no key of
    /// the Mod reaches the game. Called with <see cref="ShortcutPageViewModel.SendInProgress"/> set. False when it failed.
    /// </summary>
    internal async Task<bool> StepSwitchesAsync(string modPath, IReadOnlyList<DetectedModShortcut> switches)
    {
        string subject = string.Join(", ", switches.Select(item => ModShortcutDescriptionFormatter.Describe(item, useEnglish: !_services.Language.IsChinese)).Distinct());
        WorkspaceRepository? repository = GetSelectedRepository();
        string? settings = repository?.PersistentUserIniPath is { Length: > 0 } configured ? configured : TryGetDefaultPersistentIniPath(repository);
        if (IsRestoring) { _shortcuts.StatusText = T("HotReload.StillApplying"); return false; }
        if (repository is not { IsEff: true } || settings is null || !File.Exists(settings)) { _shortcuts.ReportError(T("Eff.NotReady")); return false; }
        if (!CanHotReloadLoader) { _shortcuts.ReportError(T("ShortcutPanel.SelectATargetWindowAndEnable")); return false; }
        IsRestoring = true;
        _shortcuts.StatusText = $"{subject} · " + T("HotReload.Applying");
        try
        {
            await _services.Install.EnsureDeployedAsThisModAsync(repository, modPath);
            ModPersistentRuntimeRestorePlan? plan = await Task.Run(() =>
            {
                string deployed = ModDeploymentLayout.DeployedName(modPath);
                List<ModPersistentValue> now = [.. ModPersistentPresetEngine.Capture(modPath, deployed, settings)];
                var changed = new Dictionary<string, ModPersistentValue>(StringComparer.Ordinal);
                foreach (DetectedModShortcut item in switches)
                {
                    if (EffSwitch.Next(item.Cycle, now) is not { } next) return null;
                    foreach (ModPersistentValue value in next)
                    {
                        changed[value.RuntimeKey] = value;
                        now[now.FindIndex(old => old.RuntimeKey == value.RuntimeKey)] = value;
                    }
                }
                ModPersistentRuntimeRestorePlan made = ModPersistentPresetEngine.PlanRuntimeRestore(modPath, deployed, settings, [.. changed.Values]);
                ModPersistentPresetEngine.ApplyRuntimeRestore(made);
                return made;
            });
            if (plan is null) { _shortcuts.ReportError(T("Eff.SwitchUnknownValue", subject)); return false; }
            (HotApplyStatus Status, string Text)? result = await ReloadLoaderAsync(subject, settings, null, plan.Written);
            bool done = result?.Status.Stage == HotApplyStage.CheckInGame;
            string text = $"{subject} · " + (result?.Text ?? T("HotReload.NotArmed"));
            if (done) _shortcuts.StatusText = text;
            else _shortcuts.ReportError(text);
            return done;
        }
        catch (Exception ex)
        {
            LogApplicationIssue("Overlay switch by value", ex);
            _shortcuts.ReportError($"{subject} · {ex.Message}");
            return false;
        }
        finally { IsRestoring = false; }
    }

    // The values of the last overlay switch whose F10 did not go out: sending it again finishes that switch.
    private (string SlotId, string UserIni, LoaderStateWritten Written)? _reloadRetry;

    /// <summary>
    /// Sends F10 again for the last overlay switch whose key did not go out (OV-08). Nothing is deployed or written:
    /// the values are still in d3dx_user.ini, and if the loader saved over them meanwhile no key is sent.
    /// </summary>
    internal async Task RetryOverlayReloadAsync()
    {
        if (_savingOverlaySinglePreset || _applyingCombinationProfile) return;
        if (_reloadRetry is not { } retry || _shortcuts.HotApply is not { CanRetryReload: true }) return;
        if (IsRestoring || _shortcuts.SendInProgress)
        {
            _shortcuts.StatusText = T("HotReload.StillApplying");
            return;
        }
        if (Items.FirstOrDefault(item => item.Id == retry.SlotId) is not { } slot)
        {
            _reloadRetry = null;
            _shortcuts.HotApply = null;
            return;
        }
        if (!CanHotReloadLoader)
        {
            // The values stay written and the retry stays offered.
            _shortcuts.StatusText = T("HotReload.NotArmed");
            RefreshShortcutOverlay(bindingsChanged: true);
            return;
        }

        IsRestoring = true;
        _shortcuts.SendInProgress = true;
        _reloadRetry = null;
        _shortcuts.HotApply = new HotApplyStatus(HotApplyStage.Written, slot.Name);
        try
        {
            await ReloadWrittenSlotAsync(slot, retry.UserIni, retry.Written);
        }
        catch (Exception ex)
        {
            ReportOverlaySwitchFailure(slot, ex);
        }
        finally
        {
            EndOverlaySwitch();
        }
    }

    // F10 for values already written; the file stays read-only for a few seconds after the key, so the overlay shows
    // "sent" as soon as the key is out.
    private async Task ReloadWrittenSlotAsync(ModPersistentSlot slot, string userIni, LoaderStateWritten written)
    {
        (HotApplyStatus Status, string Text)? result = await ReloadLoaderAsync(slot.Name, userIni, () =>
        {
            _shortcuts.HotApply = new HotApplyStatus(HotApplyStage.ReloadSent, slot.Name);
            _shortcuts.StatusText = $"{slot.Name} · " + T("HotReload.Applying");
            _overlay.InvalidateSlots();
            RefreshShortcutOverlay(bindingsChanged: true);
        }, written);
        // Disarmed between the check and the key: the values are written, only F10 is missing.
        HotApplyStatus status = result?.Status
            ?? new HotApplyStatus(HotApplyStage.Failed, slot.Name, HotApplyFailure.KeyNotSent, T("HotReload.NotArmed"));
        _shortcuts.StatusText = $"{slot.Name} · " + (result?.Text ?? T("HotReload.KeyNotSent", T("HotReload.NotArmed")));
        _shortcuts.HotApply = status;
        if (status.CanRetryReload) _reloadRetry = (slot.Id, userIni, written);
        // Shown as the active slot only once the loader read its values (review finding 17).
        if (status.Stage == HotApplyStage.CheckInGame) slot.ActivatedAtUtc = DateTimeOffset.UtcNow;
        if (status.Stage == HotApplyStage.CheckInGame) _services.ShortcutPanel.RecordSlotUse(slot);
        SaveShellConfig();
    }

    // The overlay shows the failure in its apply bar (OV-08); the page and the status icon get the same text.
    private void ReportOverlaySwitchFailure(ModPersistentSlot slot, Exception ex)
    {
        LogApplicationIssue("Overlay slot switch", ex);
        _shortcuts.StatusText = T("HotReload.SwitchFailed", slot.Name) + ex.Message;
        _shortcuts.HotApply = new HotApplyStatus(HotApplyStage.Failed, slot.Name, HotApplyFailure.Error, ex.Message);
    }

    private void EndOverlaySwitch()
    {
        IsRestoring = false;
        _shortcuts.SendInProgress = false;
        _overlay.InvalidateSlots();
        if (!_services.IsClosing)
        {
            RefreshShortcutOverlay(bindingsChanged: true);
            RefreshPersistentSlotControls();
        }
    }


    // The portable prototype ships synthetic fixtures, never real user configuration.
    // Resolve paths at first run so moving/extracting the package remains safe.
    internal static WorkspaceRepository? TryCreatePersistentDemoRepository()
    {
        string demoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "TestData"));
        string source = Path.Combine(demoRoot, "ModRepository");
        string target = Path.Combine(demoRoot, "Loader", "Mods");
        string userIni = Path.Combine(demoRoot, "Loader", "d3dx_user.ini");
        if (!Directory.Exists(source) || !Directory.Exists(target) || !File.Exists(userIni)) return null;
        return new WorkspaceRepository
        {
            Id = "state-slots-offline-demo",
            Name = "状态槽位离线测试 / Offline Demo",
            SourcePath = source,
            TargetPath = target,
            PersistentUserIniPath = userIni,
            UseDirectoryLinks = false
        };
    }

    internal static string? TryGetCurrentModRelativePath(WorkspaceRepository? repository, string? modPath)
    {
        if (repository is null || string.IsNullOrWhiteSpace(modPath)
            || string.IsNullOrWhiteSpace(repository.SourcePath)
            || !Directory.Exists(modPath) || !Directory.Exists(repository.SourcePath)) return null;

        try
        {
            string full = Path.GetFullPath(modPath);
            string sourceRoot = Path.GetFullPath(repository.SourcePath);
            if (!OnlineDownloadService.IsPathInsideDirectory(full, sourceRoot)) return null;
            string relative = Path.GetRelativePath(sourceRoot, full);
            return relative is "." or ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                ? null : relative;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    internal static string? TryGetDefaultPersistentIniPath(WorkspaceRepository? repository)
    {
        if (string.IsNullOrWhiteSpace(repository?.TargetPath)) return null;
        try
        {
            string? parent = Path.GetDirectoryName(Path.GetFullPath(repository.TargetPath));
            if (parent is null) return null;
            string candidate = Path.Combine(parent, StateFileName(repository));
            return File.Exists(candidate) ? candidate : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>The file a repository's loader keeps its values in, or for EFF the one beside them. Neither takes the other's.</summary>
    internal static string StateFileName(WorkspaceRepository? repository) => repository?.IsEff == true ? EffStateEngine.AnchorFileName : "d3dx_user.ini";

    internal static bool IsStateFileOf(WorkspaceRepository? repository, string? path)
        => string.Equals(Path.GetFileName(path), StateFileName(repository), StringComparison.OrdinalIgnoreCase);

    internal static ModPersistentSlot? CurrentPersistentSlot(IEnumerable<ModPersistentSlot> slots)
        => slots.Where(slot => slot.ActivatedAtUtc is not null).MaxBy(slot => slot.ActivatedAtUtc);


    // The overlay cannot ask: it leaves menu state out and says how many.
    internal (IReadOnlyList<ModPersistentValue> Values, int Left) FilterSlotValues(IReadOnlyList<ModPersistentValue> values)
    {
        if (_shortcuts.KeepMenuStateVariables) return (values, 0);
        var (kept, transient) = TransientVariablePolicy.Split(values);
        return (kept, transient.Count);
    }

    internal string? LoaderSettingsPath(WorkspaceRepository? repository)
    {
        // EFF saves a value as it changes and compiles no shaders: neither setting exists there.
        if (repository?.IsEff == true) return null;
        string? userIni = repository?.PersistentUserIniPath is { Length: > 0 } configured ? configured : TryGetDefaultPersistentIniPath(repository);
        string? folder = string.IsNullOrWhiteSpace(userIni) ? null : Path.GetDirectoryName(userIni);
        return folder is null ? null : Path.Combine(folder, "d3dx.ini");
    }

    // The loader's auto-save interval in its d3dx.ini, shown on the Shortcuts page with the intervals to choose.
    internal void RefreshLoaderAutoSave()
    {
        string? path = LoaderSettingsPath(GetSelectedRepository());
        string? text = null;
        try { text = path is not null && File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LogApplicationIssue("Read the loader's settings", ex); }
        bool? caches = text is null ? null : LoaderShaderCacheSetting.Read(text);
        _shortcuts.LoaderShaderCacheNote = caches is null ? T("ShaderCache.Unavailable") : T("ShaderCache.Note", path!);
        _shortcuts.LoaderCachesShaders = caches;
        int? current = text is null ? null : LoaderAutoSaveSetting.Read(text);
        _shortcuts.LoaderAutoSaveNote = current is null ? T("SlotCapture.AutoSaveUnavailable") : T("SlotCapture.AutoSaveNote", path!);
        if (current is null)
        {
            _shortcuts.LoaderAutoSaveChoices = [];
            _shortcuts.LoaderAutoSaveSeconds = null;
            return;
        }
        var choices = LoaderAutoSaveSetting.Choices.Append(current.Value).Distinct().Order()
            .Select(seconds => new LoaderAutoSaveChoice(seconds, T("SlotCapture.Seconds", seconds))).ToList();
        if (LoaderAutoSaveOriginals.TryGetValue(path!, out int original) && original != current)
            choices.Add(new LoaderAutoSaveChoice(original, T("SlotCapture.RestoreOriginal", original)));
        _shortcuts.LoaderAutoSaveChoices = choices;
        _shortcuts.LoaderAutoSaveSeconds = current;
    }

    // Writes the chosen interval into d3dx.ini after the user confirms, keeping a backup and the original value.
    internal async Task SetLoaderAutoSaveAsync(int seconds)
    {
        string? path = LoaderSettingsPath(GetSelectedRepository());
        if (path is null || !File.Exists(path)) { RefreshLoaderAutoSave(); return; }
        string text = await File.ReadAllTextAsync(path);
        int? current = LoaderAutoSaveSetting.Read(text);
        if (current == seconds) return;
        if (current is null || LoaderAutoSaveSetting.Write(text, seconds) is not { } updated
            || !await ShowConfirmAsync(T("SlotCapture.ConfirmAutoSave", path, current, seconds), T("SlotCapture.AutoSaveInterval"), T("Dialogs.Change")))
        {
            RefreshLoaderAutoSave();
            return;
        }
        string backup = $"{path}.imm-autosave-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
        // Written only over the file the user was asked about: a change made while the question was open is kept, and
        // the interval is shown again as it is now (external review P2-18).
        if (!await Task.Run(() => LoaderAutoSaveSetting.ReplaceIfUnchanged(path, text, updated, backup)))
        {
            _showStatus(T("SlotCapture.AutoSaveFileChanged", path));
            RefreshLoaderAutoSave();
            return;
        }
        LoaderAutoSaveOriginals.TryAdd(path, current.Value);
        if (LoaderAutoSaveOriginals[path] == seconds) LoaderAutoSaveOriginals.Remove(path);
        SaveShellConfig();
        _showStatus(T("SlotCapture.AutoSaveChanged", seconds, backup));
        RefreshLoaderAutoSave();
    }

    // Whether the loader keeps the shaders it compiled for the Mods. Without that it compiles all of them on every reload,
    // which is most of the time a switch takes in the game. Turning it on asks first, as it puts files beside the Mods'.
    internal async Task SetLoaderShaderCacheAsync(bool keep)
    {
        try
        {
            string? path = LoaderSettingsPath(GetSelectedRepository());
            if (path is null || !File.Exists(path)) return;
            string text = await File.ReadAllTextAsync(path);
            if (LoaderShaderCacheSetting.Read(text) == keep || LoaderShaderCacheSetting.Write(text, keep) is null) return;
            if (keep && !await ShowConfirmAsync(T("ShaderCache.Confirm", path), T("ShaderCache.Title"), T("Dialogs.TurnOn"))) return;
            _showStatus((await WriteLoaderShaderCacheAsync(keep, path, text)).Text);
        }
        finally { RefreshLoaderAutoSave(); }
    }

    // The user agreed already. Only that number changes, with a backup, and only while the file is what they were asked about.
    /// <param name="seen">What the file held then; null for what it holds now.</param>
    internal async Task<(bool Done, string Text)> WriteLoaderShaderCacheAsync(bool keep, string? path = null, string? seen = null)
    {
        path ??= LoaderSettingsPath(GetSelectedRepository());
        try
        {
            if (path is null || !File.Exists(path)) return (false, T("ShaderCache.Unavailable"));
            seen ??= await File.ReadAllTextAsync(path);
            if (LoaderShaderCacheSetting.Write(seen, keep) is not { } updated) return (false, T("ShaderCache.Unavailable"));
            string backup = $"{path}.imm-shadercache-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
            return await Task.Run(() => LoaderAutoSaveSetting.ReplaceIfUnchanged(path, seen, updated, backup))
                ? (true, T(keep ? "ShaderCache.TurnedOn" : "ShaderCache.TurnedOff", backup)) : (false, T("ShaderCache.FileChanged", path));
        }
        finally { RefreshLoaderAutoSave(); }
    }
}
