using System.Diagnostics;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Presets;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Dispatching;

namespace ModFolderCopier.WinUI;

/// <summary>The random Mods of a start, one for each character that wears one (OV-35), as one change with one backup.</summary>
internal sealed record StartShufflePlan(CombinationRestorePlan Restore, IReadOnlyList<(string Round, string Mod, IReadOnlyList<string> Before)> Picks, bool GameRuns);

// Random Mods that come by themselves, besides the timed ones (OV-34): when the manager or the game starts (OV-35), and when
// a character comes into the field (OV-36). Each is the repository's own choice, off until the user turns it on. Nothing is
// asked: a Mod with something to decide does not come, and what happened last is said where they are turned on.
internal sealed partial class ShortcutPanelService
{
    // The loader reads the Mods while the game starts; nothing is changed under it.
    private static readonly TimeSpan GameSettles = TimeSpan.FromSeconds(15);
    private readonly GameStarts _gameStarts = new();
    private readonly CharacterEntrance _entrance = new();
    private DispatcherQueueTimer? _gameStartTimer;
    private bool _lookingForGame;
    private string? _watchedGame;
    // The game was started and its Mods are not changed yet.
    private DateTimeOffset? _gameStarted;
    private (string Repository, string Text)? _lastAutomaticShuffle;

    OverlayAutomaticShuffle IShortcutOverlayActions.AutomaticShuffle(string? character)
    {
        WorkspaceRepository? repository = _services.Repositories.Selected;
        return new(repository?.ShuffleAtManagerStart == true, repository?.ShuffleAtGameStart == true, repository?.ShuffleOnEntrance == true,
            character is not null && repository?.EntranceCharacters?.Contains(character, StringComparer.OrdinalIgnoreCase) == true,
            repository?.EntranceCooldownSeconds ?? CharacterEntrance.DefaultCooldownSeconds,
            _lastAutomaticShuffle is { } last && last.Repository == repository?.Id ? last.Text : null);
    }

    void IShortcutOverlayActions.SetAutomaticShuffle(OverlayAutomaticShuffle choice, string? character)
    {
        if (_services.Repositories.Selected is not { } repository) return;
        repository.ShuffleAtManagerStart = choice.ManagerStart;
        repository.ShuffleAtGameStart = choice.GameStart && _shortcuts.CanRefreshAfterSwitch;
        bool entrance = choice.Entrance && _shortcuts.CanRefreshAfterSwitch;
        // Turned on while a character is shown: that one takes part, so that it does something at all.
        bool takesPart = choice.CharacterTakesPart || (entrance && !repository.ShuffleOnEntrance && repository.EntranceCharacters is null or []);
        repository.ShuffleOnEntrance = entrance;
        repository.EntranceCooldownSeconds = choice.CooldownSeconds;
        if (character is not null)
        {
            repository.EntranceCharacters = [.. (repository.EntranceCharacters ?? []).Where(name => !name.Equals(character, StringComparison.OrdinalIgnoreCase))];
            if (takesPart) repository.EntranceCharacters.Add(character);
        }
        // Without it a switched Mod would not show until the user presses the key.
        if (repository.ShuffleAtGameStart || repository.ShuffleOnEntrance) _shortcuts.RefreshAfterSwitch = true;
        _services.Configuration.SaveShell();
        WatchGameStarts();
    }

    private void Remember(WorkspaceRepository repository, string text)
        => _lastAutomaticShuffle = (repository.Id, T("AutomaticShuffle.Last", DateTime.Now.ToString("t"), text));

    /// <summary>The manager has started: random Mods when the user wants them then, and the game's starts are watched. Returns what to tell the user.</summary>
    public async Task<string?> OnManagerStartedAsync()
    {
        WatchGameStarts();
        if (_services.Repositories.Selected is not { ShuffleAtManagerStart: true } repository) return null;
        string text;
        if (await Task.Run(() => RunningGame(repository)) is { Count: > 0 }) text = T("AutomaticShuffle.GameRuns");
        else
        {
            // By itself, as the others: it is no switch of the user's, which would bring up what they are offered then.
            _shufflingByItself = true;
            try { text = await ShuffleEveryoneAsync(repository, null); }
            finally { _shufflingByItself = false; }
        }
        if (_services.IsClosing) return null;
        Remember(repository, text);
        return T("AutomaticShuffle.AtManagerStart", text);
    }

    // Looked at every few seconds, and only while the selected repository wants it.
    private void WatchGameStarts()
    {
        if (_gameStartTimer is null)
        {
            if (!_services.Repositories.Items.Any(repository => repository.ShuffleAtGameStart)) return;
            _gameStartTimer = _dispatcher.CreateTimer();
            _gameStartTimer.Interval = TimeSpan.FromSeconds(3);
            _gameStartTimer.Tick += (_, _) => _ = _runUiAction("Look for the game's start", LookForGameStartAsync);
        }
        _gameStartTimer.Start();
        _ = _runUiAction("Look for the game's start", LookForGameStartAsync);
    }

    // The game's processes; an empty time where Windows does not tell it, as for a game that runs as administrator.
    private List<(int Id, long Started)> RunningGame(WorkspaceRepository repository)
    {
        var running = new List<(int, long)>();
        foreach (Process process in PreferredGameProcesses(repository).SelectMany(Process.GetProcessesByName))
        {
            using (process)
            {
                long started = 0;
                try { started = process.StartTime.ToUniversalTime().Ticks; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                running.Add((process.Id, started));
            }
        }
        return running;
    }

    /// <summary>Whether the repository's game runs; false when the game is not one the manager knows.</summary>
    internal bool IsGameRunning(WorkspaceRepository repository) => RunningGame(repository).Count > 0;

    private async Task LookForGameStartAsync()
    {
        if (_services.IsClosing) { _gameStartTimer?.Stop(); return; }
        if (_lookingForGame) return;
        if (_services.Repositories.Selected is not { ShuffleAtGameStart: true } repository || !_services.OnlineSource.IsEndfield(repository))
        {
            (_watchedGame, _gameStarted) = (null, null);
            return;
        }
        _lookingForGame = true;
        try
        {
            if (_watchedGame != repository.Id)
            {
                (_watchedGame, _gameStarted) = (repository.Id, null);
                _gameStarts.Reset();
            }
            List<(int Id, long Started)> running = await Task.Run(() => RunningGame(repository));
            if (_services.IsClosing || !ReferenceEquals(repository, _services.Repositories.Selected)) return;
            if (_gameStarts.Look(DateTimeOffset.Now, running)) _gameStarted = DateTimeOffset.Now;
            if (_gameStarted is not { } started || DateTimeOffset.Now - started < GameSettles) return;
            // Closed again before anything was changed; the next start is another one.
            if (running.Count == 0) { _gameStarted = null; return; }
            await ((IShortcutOverlayActions)this).EnsureShortcutsReadAsync();
            if (_shortcuts.SelectedTarget is not { } target || !ShortcutInputService.IsRunning(target)) RefreshShortcutTargets();
            // The rest needs the game in front, for the refresh after it.
            if (!CanShuffleByItself || BusyWithMods) return;
            _gameStarted = null;
            _shufflingByItself = true;
            string text;
            try { text = await ShuffleEveryoneAsync(repository, () => CanShuffleByItself && repository.ShuffleAtGameStart); }
            finally { _shufflingByItself = false; }
            if (_services.IsClosing) return;
            Remember(repository, text);
            _shortcuts.StatusText = T("AutomaticShuffle.AtGameStart", text);
        }
        catch
        {
            // Said once, not every few seconds. The next start of the manager watches again.
            _gameStarted = null;
            _gameStartTimer?.Stop();
            throw;
        }
        finally { _lookingForGame = false; }
    }

    // Another Mod for each character that wears exactly one, all in one change. Who wears none stays in the original look,
    // and where several may be worn there is none to replace.
    /// <param name="still">With the game running: whether it may still be changed. Null before the game runs.</param>
    private async Task<string> ShuffleEveryoneAsync(WorkspaceRepository repository, Func<bool>? still)
    {
        if (!Directory.Exists(repository.SourcePath) || !Directory.Exists(repository.TargetPath)) return T("AutomaticShuffle.NotReady");
        var overlay = (IShortcutOverlayActions)this;
        await overlay.EnsureShortcutsReadAsync();
        await RefreshDeployedModsAsync();
        if (_services.IsClosing || !ReferenceEquals(repository, _services.Repositories.Selected) || !_shortcuts.ModsRead || _shortcutDeployedMods is null)
            return T("AutomaticShuffle.NotReady");

        var picks = new List<(string Round, string Mod, IReadOnlyList<string> Before)>();
        foreach (var worn in _shortcuts.ModOptions.Where(IsShortcutModDeployed).GroupBy(option => OverlayModGallery.CharacterOf(option.Label), StringComparer.OrdinalIgnoreCase).ToArray())
        {
            if (worn.Count() != 1 || !overlay.SwitchesOnStep(worn.First())) continue;
            for (int tried = 0; tried < QuietPicks; tried++)
            {
                if (overlay.PickRandomMod(worn.Key).Mod is not { } pick || _shufflePick is not { } counted) break;
                _shufflePick = null;
                OverlayModToggleCheck check = await overlay.CheckModToggleAsync(pick.Path);
                if (_services.IsClosing || !ReferenceEquals(repository, _services.Repositories.Selected)) return T("AutomaticShuffle.NotReady");
                if (!check.CanRun || (check.Lines.Count > 0 && !check.NothingToDecide)) continue;
                picks.Add((counted.Round, counted.Id, counted.Before));
                break;
            }
        }
        if (picks.Count == 0) return T("AutomaticShuffle.Nobody");

        IReadOnlyList<string> enabled = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(repository.SourcePath, repository.TargetPath, _services.Install.OwnsCopy(repository)));
        CombinationRestorePlan plan = await _services.CombinationRestore.PrepareAsync(new ModConfigurationProfile
        {
            RepositoryId = repository.Id, Name = T("AutomaticShuffle.Name"),
            ModRelativePaths = [.. enabled.Except(picks.SelectMany(pick => pick.Before), StringComparer.OrdinalIgnoreCase), .. picks.Select(pick => pick.Mod)]
        }, repository, string.Empty, CombinationRestoreMode.ModsOnly);
        if (!plan.Preview.CanRestore)
            return T("AutomaticShuffle.Stopped", string.Join(T("Common.ListSeparator"), plan.Preview.Issues.Select(issue => CombinationRestoreDialog.IssueText(_services, issue.Code))));
        if (_services.ShellSettings.EnableConflictDetection)
        {
            // Each was looked at alone; what two of them share shows only now.
            CombinationConflicts conflicts = await _services.CombinationRestore.FindConflictsAsync(plan);
            if (!OnlySharedKeys(conflicts.Files, conflicts.Ini.Select(item => item.Summary))) return T("AutomaticShuffle.Conflicts");
        }
        if (still?.Invoke() == false || IsChanging) return T("AutomaticShuffle.Left");
        ModToggleOutcome outcome = await RunModToggleCheckAsync(new(true, plan.ProfileName, [], true, new StartShufflePlan(plan, picks, still is not null)));
        return outcome.Message ?? string.Empty;
    }

    private async Task<ModToggleOutcome> RunStartShuffleAsync(StartShufflePlan plan)
    {
        WorkspaceRepository repository = plan.Restore.Repository;
        if (_services.Combinations.IsApplying || _services.Slots.IsRestoring
            || _services.DeploymentGate.TryEnter(new DeploymentContext("start shuffle", repository.Id, repository.TargetPath)) is not { } lease)
            return new(false, Message: T("Overlay.ToggleBusy"));
        using (lease)
        {
            _services.Combinations.SetBusy(true);
            try
            {
                CombinationRestoreOutcome outcome = await _services.CombinationRestore.RunAsync(plan.Restore with { IsSaved = false });
                bool changed = outcome.Errors.Count == 0;
                if (changed) foreach ((string round, string mod, IReadOnlyList<string> before) in plan.Picks) _shuffle.Count(round, mod, before);
                string text = changed ? T("AutomaticShuffle.Changed", plan.Picks.Count) + (outcome.RecordsNote.Length > 0 ? "\n" + outcome.RecordsNote : string.Empty)
                    : T("AutomaticShuffle.Stopped", string.Join("\n", outcome.Errors));
                // The workspace's lists read the loader folder again.
                _services.ModToggle.NotifyDeployedElsewhere(repository.TargetPath);
                return new(outcome.Started, Message: text, Undone: changed);
            }
            finally
            {
                if (!_services.IsClosing)
                {
                    _services.Combinations.SetBusy(false);
                    RefreshShortcutOverlay();
                }
            }
        }
    }

    // OV-36: each look of character follow. Following alone only moves the view; this is a choice of its own.
    private void LookForEntrance(string? recognized)
    {
        if (!RefreshesAfterSwitch || _services.Repositories.Selected is not { ShuffleOnEntrance: true } repository)
        {
            _entrance.Reset();
            return;
        }
        TimeSpan cooldown = TimeSpan.FromSeconds(repository.EntranceCooldownSeconds ?? CharacterEntrance.DefaultCooldownSeconds);
        if (_entrance.Look(DateTimeOffset.Now, recognized, cooldown, character => TakesPart(repository, character) && !BusyWithMods) is { } entered)
            _ = _runUiAction("Shuffle on entrance", () => ShuffleOnEntranceAsync(repository, entered));
    }

    // The lock comes first: who holds the view on another character does not want this one's Mods changed.
    private bool TakesPart(WorkspaceRepository repository, string character)
        => CanShuffleByItself && ReferenceEquals(repository, _services.Repositories.Selected) && repository.ShuffleOnEntrance && !_followView.Locked
            && _shortcuts.CharacterFollowEnabled && repository.EntranceCharacters?.Contains(character, StringComparer.OrdinalIgnoreCase) == true;

    private async Task ShuffleOnEntranceAsync(WorkspaceRepository repository, string character)
    {
        (ModToggleOutcome? outcome, string? skipped) = await ShuffleQuietlyAsync(character,
            () => TakesPart(repository, character) && string.Equals(_followView.Recognized, character, StringComparison.OrdinalIgnoreCase));
        if (_services.IsClosing) return;
        if (skipped is not null) Remember(repository, T("TimedShuffle.Skipped", skipped));
        if (outcome is null) return;
        // Also after a failure, so that it is not tried at every change of the character.
        _entrance.Changed(DateTimeOffset.Now);
        Remember(repository, outcome.Succeeded ? T("AutomaticShuffle.Entered", character) : T("AutomaticShuffle.Stopped", outcome.Message));
        if (!outcome.Succeeded) _shortcuts.ReportError(T("AutomaticShuffle.EntranceFailed", character) + "\n" + outcome.Message);
    }
}
