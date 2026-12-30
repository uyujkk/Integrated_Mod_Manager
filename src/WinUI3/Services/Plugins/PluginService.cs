using System.ComponentModel;
using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Plugins;
using IntegratedModManager.Core.Updates;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

internal enum PluginJobState { Waiting, Asking, Question, Running, Done, Partly, Failed, Canceled }

/// <summary>What happens with a Mod of which there is a result already.</summary>
internal enum PluginRepeat { Skip, Replace, Another, Ask }

/// <summary>One Mod a plugin works on. Changed on the UI thread only.</summary>
internal sealed class PluginJob(PluginInfo plugin, PluginAction action, string modPath, string character, WorkspaceRepository target, string gameFolder)
{
    private static int _lastId;
    /// <summary>Its number since the app was started.</summary>
    public int Id { get; } = ++_lastId;
    public PluginInfo Plugin { get; } = plugin;
    public PluginAction Action { get; } = action;
    public string ModPath { get; } = modPath;
    public string ModName { get; } = Path.GetFileName(modPath);
    public string Character { get; } = character;
    public WorkspaceRepository Target { get; } = target;
    public string GameFolder { get; } = gameFolder;
    public PluginJobState State { get; set; }
    /// <summary>The step, the question, or what became of the Mod.</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>How far the whole work is. It only grows, whatever the plugin counts anew.</summary>
    public int? Percent { get; set; }
    /// <summary>The steps and the key lines of what works, the newest last.</summary>
    public List<string> Log { get; } = [];
    public DateTime? StartedUtc { get; set; }
    public DateTime? EndedUtc { get; set; }
    /// <summary>What was chosen for it, as "id=value"; only what differs from the plugin's own choice.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];
    /// <summary>The new Mod takes the place of the one that was made before, where there is one.</summary>
    public bool Replaces { get; init; }
    /// <summary>The reason in technical words and the converter's last lines, when it failed.</summary>
    public string Detail { get; set; } = string.Empty;
    public string Output { get; set; } = string.Empty;
    /// <summary>Choices the plugin suggests after a failure, as "id=value", which were not tried with it.</summary>
    public IReadOnlyList<string> Hints { get; set; } = [];
    /// <summary>The same work once more, with other choices.</summary>
    public PluginJob With(string choice)
        => new(Plugin, Action, ModPath, Character, Target, GameFolder) { Replaces = Replaces, Options = [.. Options.Where(option => option.Split('=')[0] != choice.Split('=')[0]), choice] };
    /// <summary>The Mod it made.</summary>
    public string Folder { get; set; } = string.Empty;
    /// <summary>The same work once more.</summary>
    public PluginJob Again() => new(Plugin, Action, ModPath, Character, Target, GameFolder) { Replaces = Replaces, Options = Options };
    public bool IsOver => State >= PluginJobState.Done;
}

/// <summary>
/// The optional plugins: installs them from the project's plugin repository and lets them work on Mods, one at a time. A
/// plugin is a program of its own; what it makes gets into a library only once it is whole, and is not enabled.
/// </summary>
internal sealed class PluginService(AppServices services)
{
    // The second folder is for UI tests, which must not touch the user's own.
    private readonly PluginStore _store = new(Path.Combine(AppContext.BaseDirectory, "cache", "plugins"), Environment.GetEnvironmentVariable("IMM_PLUGIN_DATA") is { Length: > 0 } test ? [test]
        : PluginStore.DataRoots(AppContext.BaseDirectory, Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
    private DispatcherQueue _ui = null!;
    private HttpClient _http = null!;
    private CancellationTokenSource? _stop;
    private Task _current = Task.CompletedTask;
    // Those that wait for their turn, and all since there was last nothing to do: several end with one summary.
    private readonly List<PluginJob> _waiting = [], _round = [];
    // What came to an end since the app was started, the newest first.
    private readonly List<PluginJob> _ended = [];
    private const int MostEnded = 50, MostLines = 400;
    private (DateTime LoadedUtc, IReadOnlyList<PluginOffer> List)? _offers;
    // Whether the waiting ones are among the downloads: not before the user agreed to what has to be downloaded first.
    private bool _listed;

    public void Attach(DispatcherQueue ui, HttpClient http) => (_ui, _http) = (ui, http);

    private string T(string key, params object?[] values) => services.Language.T(key, values);

    /// <summary>A text of a plugin in the app's language.</summary>
    public string Text(IReadOnlyDictionary<string, string> texts) => PluginInfo.Pick(texts, services.Language.Current);

    public IReadOnlyList<PluginInfo> Installed() => _store.Installed();

    /// <summary>The plugins there are, asked for once an hour or when <paramref name="now"/> is set.</summary>
    public async Task<IReadOnlyList<PluginOffer>> ListAsync(bool now = false)
    {
        if (!now && _offers is { } known && DateTime.UtcNow - known.LoadedUtc < TimeSpan.FromHours(1)) return known.List;
        IReadOnlyList<PluginOffer> list = await PluginStore.ListAsync(_http);
        _offers = (DateTime.UtcNow, list);
        return list;
    }

    /// <summary>
    /// The programs a plugin works with and their versions; null when the plugin is too old to say. A plugin looks for newer
    /// ones now and then; with <paramref name="now"/> at once.
    /// </summary>
    public async Task<IReadOnlyList<PluginModule>?> ModulesAsync(PluginInfo plugin, bool now = false)
        => (await Task.Run(() => CallAsync(plugin, now ? ["state", "--fresh"] : ["state"], null, CancellationToken.None))).Modules;

    /// <summary>Gets what a plugin still needs, or newer versions of it. <paramref name="progress"/> is called on the UI thread.</summary>
    public Task<PluginAnswer> PrepareAsync(PluginInfo plugin, Action<PluginAnswer> progress)
        => Task.Run(() => CallAsync(plugin, ["prepare"], answer => _ui.TryEnqueue(() => progress(answer)), CancellationToken.None));

    public async Task InstallAsync(PluginOffer offer, Action<long, long?> progress, CancellationToken cancellationToken)
    {
        await _store.InstallAsync(_http, offer, progress, cancellationToken);
        InstalledChanges();
    }

    /// <summary>Raised on the UI thread after a plugin was installed, updated or removed.</summary>
    public event EventHandler? InstalledChanged;

    private void InstalledChanges() => _ui.TryEnqueue(() =>
    {
        _hasConverter = null;
        InstalledChanged?.Invoke(this, EventArgs.Empty);
    });

    // Asked for with every page that is shown, so the folder is not read each time.
    private bool? _hasConverter;

    /// <summary>A plugin that turns EFMI Mods into EFF ones is installed.</summary>
    public bool HasConverter => _hasConverter ??= Installed().Any(plugin => plugin.Actions.Any(IsConversion));

    private static bool IsConversion(PluginAction action) => action is { From: "efmi", To: "eff" };

    /// <summary>What turns an EFMI Mod into an EFF one; null without a plugin for it.</summary>
    public (PluginInfo Plugin, PluginAction Action)? Converter
        => Installed().SelectMany(plugin => plugin.Actions.Where(IsConversion).Select(action => ((PluginInfo, PluginAction)?)(plugin, action))).FirstOrDefault();

    /// <summary>
    /// Whether the Convert page has something to do while this repository is the current one: its game has both kinds of
    /// Mods, there is a library of the one to convert, and the plugin for it is installed.
    /// </summary>
    public bool CanConvertIn(WorkspaceRepository? repository)
        => EffService.IsEndfield(repository) && services.Repositories.Items.Any(item => !item.IsEff && EffService.IsEndfield(item)) && HasConverter;

    /// <summary>What the user chose for the plugins' actions, by "plugin/option"; saved with the settings.</summary>
    public Dictionary<string, string> Choices { get; } = new(StringComparer.Ordinal);

    /// <summary>The value chosen for an option, else the plugin's own.</summary>
    public string ChoiceOf(PluginInfo plugin, PluginOption option)
        => !option.Unavailable && Choices.TryGetValue(plugin.Id + "/" + option.Id, out string? value) && option.Choices.Any(choice => choice.Value == value) ? value : option.Choices[0].Value;

    private string[] ChosenFor(PluginInfo plugin, PluginAction action)
        => [.. action.Options.Select(option => (option, Value: ChoiceOf(plugin, option))).Where(chosen => chosen.Value != chosen.option.Choices[0].Value).Select(chosen => chosen.option.Id + "=" + chosen.Value)];

    /// <summary>Where a plugin keeps what it downloaded.</summary>
    public string DataFolder(string id) => _store.DataFolder(id);

    public async Task RemoveAsync(string id)
    {
        try { await Task.Run(() => _store.Remove(id)); }
        finally { InstalledChanges(); }
    }

    /// <summary>How much a plugin takes with what it downloaded.</summary>
    public Task<long> DataBytesAsync(string id) => Task.Run(() => _store.DataBytes(id));

    /// <summary>Lets a plugin delete what it can make again.</summary>
    public Task<PluginAnswer> CleanAsync(PluginInfo plugin) => Task.Run(() => CallAsync(plugin, ["clean"], null, CancellationToken.None));

    // --- Working on a Mod ---

    /// <summary>The job that runs, or the last one.</summary>
    public PluginJob? Job { get; private set; }

    public bool IsRunning => Job is { IsOver: false };

    public int WaitingCount => _waiting.Count;

    /// <summary>Those that wait for their turn, the next one first.</summary>
    public IReadOnlyList<PluginJob> Waiting => _waiting;

    /// <summary>What was done since the app was started, the newest first.</summary>
    public IReadOnlyList<PluginJob> Ended => _ended;

    /// <summary>The job for this Mod that is not over yet.</summary>
    public PluginJob? Find(string modPath) => _waiting.Prepend(Job).FirstOrDefault(job => job is { IsOver: false } && string.Equals(job.ModPath, modPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>Raised on the UI thread when the job changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the job's dialog is open; otherwise its end is told by a notification.</summary>
    public bool IsShown { get; set; }

    /// <summary>Opens a repository on the Mod page; the window provides this.</summary>
    public Action<string> OpenRepository { get; set; } = _ => { };

    /// <summary>What the installed plugins can do with a Mod of this repository.</summary>
    public IEnumerable<(PluginInfo Plugin, PluginAction Action)> ActionsFor(WorkspaceRepository? repository)
        => repository is { IsEff: false } && EffService.IsEndfield(repository)
            ? Installed().SelectMany(plugin => plugin.Actions.Where(IsConversion).Select(action => (plugin, action))) : [];

    /// <summary>
    /// Lets a plugin work on these Mods of any characters. Asks for a repository to put the results in when there is none
    /// yet, and says why when nothing is to be done.
    /// </summary>
    public async Task QueueAsync(PluginInfo plugin, PluginAction action, IReadOnlyList<(string Path, string Character)> mods, PluginRepeat repeat)
    {
        if (await FindTargetAsync(action) is not var (game, target)) return;
        if (repeat is PluginRepeat.Replace or PluginRepeat.Ask)
        {
            int replaced = await Task.Run(() => mods.Sum(mod => PluginResults.Find(target.SourcePath, mod.Character, mod.Path).Count(folder => PluginResults.IsMadeBy(folder, action))));
            if (replaced == 0) repeat = PluginRepeat.Another;
            else if (await AskToReplaceAsync(action, target, replaced, mayKeep: repeat == PluginRepeat.Ask) is { } answer) repeat = answer;
            else return;
        }
        PluginJob[] jobs = [.. mods.Where(mod => repeat != PluginRepeat.Skip || !PluginResults.Exists(target.SourcePath, mod.Character, mod.Path))
            .Select(mod => new PluginJob(plugin, action, mod.Path, mod.Character, target, game) { Options = ChosenFor(plugin, action), Replaces = repeat == PluginRepeat.Replace })];
        if (jobs.Length == 0)
        {
            await services.Dialogs.MessageAsync(Text(action.Label), T("Plugins.AllThere"));
            return;
        }
        Add(jobs);
        if (jobs.Length < mods.Count) services.Workspace.Status = T("Plugins.Skipped", mods.Count - jobs.Length);
    }

    private async Task<PluginRepeat?> AskToReplaceAsync(PluginAction action, WorkspaceRepository target, int count, bool mayKeep)
    {
        var dialog = new ContentDialog
        {
            Title = T("Plugins.ReplaceTitle", count), Content = new TextBlock { Text = T("Plugins.ReplaceText", BackupsOf(target)), TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap, MaxWidth = 460 },
            PrimaryButtonText = T("Plugins.Replace"), SecondaryButtonText = mayKeep ? T("Plugins.KeepBoth") : string.Empty, CloseButtonText = T("Common.Cancel"), DefaultButton = ContentDialogButton.Primary
        };
        return await services.Dialogs.ShowAsync(dialog) switch { ContentDialogResult.Primary => PluginRepeat.Replace, ContentDialogResult.Secondary => PluginRepeat.Another, _ => null };
    }

    private static string BackupsOf(WorkspaceRepository repository)
        => ModUpdateBackups.FolderFor(repository.SourcePath) ?? throw new IOException("There is no place for a backup beside " + repository.SourcePath);

    /// <summary>
    /// The game's folder and the repository for the results, which the user is asked to make when there is none; null, and
    /// the reason said, when one is missing.
    /// </summary>
    public async Task<(string Game, WorkspaceRepository Target)?> FindTargetAsync(PluginAction action)
    {
        if (services.Eff.FindGameFolder() is not { } game)
        {
            await services.Dialogs.MessageAsync(Text(action.Label), T("Plugins.NoGame"));
            return null;
        }
        return (services.Eff.Repository ?? await services.Eff.CreateRepositoryAsync()) is { } target ? (game, target) : null;
    }

    /// <summary>Lets plugins work on these Mods, one after another; the first one starts at once when nothing runs.</summary>
    public void Add(params PluginJob[] jobs)
    {
        PluginJob[] added = [.. jobs.DistinctBy(job => job.ModPath, StringComparer.OrdinalIgnoreCase).Where(job => Find(job.ModPath) is null)];
        if (added.Length == 0) return;
        foreach (PluginJob job in added) job.Text = T("Plugins.Waiting");
        _waiting.AddRange(added);
        _round.AddRange(added);
        if (!IsRunning) Next();
        else if (_listed || Job is { State: PluginJobState.Running }) ShowWaiting(added.Length);
    }

    // Asks the plugin whether it can start, and starts it unless the user has to agree to a download first.
    private void Next()
    {
        if (_waiting.Count == 0)
        {
            EndRound();
            return;
        }
        PluginJob job = _waiting[0];
        _waiting.RemoveAt(0);
        Job = job;
        _stop?.Dispose();
        _stop = new CancellationTokenSource();
        Set(job, PluginJobState.Asking, T("Plugins.Preparing"));
        CancellationToken stop = _stop.Token;
        // The one before may still be putting its working files away.
        Task before = _current;
        _current = Task.Run(async () =>
        {
            await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await GuardAsync(job, async () =>
            {
                PluginAnswer answer = await CallAsync(job.Plugin, ["ask"], null, stop);
                if (answer.Ready == true) await WorkAsync(job, prepare: false, stop);
                else if (answer.Question.Length > 0) Tell(job, PluginJobState.Question, answer.Question);
                else Fail(job, answer);
            });
        }, CancellationToken.None);
    }

    // One notification for several Mods, however they ended.
    private void EndRound()
    {
        int Count(PluginJobState state) => _round.Count(job => job.State == state);
        (int done, int partly, int failed, int canceled, int all) = (Count(PluginJobState.Done), Count(PluginJobState.Partly), Count(PluginJobState.Failed), Count(PluginJobState.Canceled), _round.Count);
        _round.Clear();
        _listed = false;
        if (all < 2 || canceled == all) return;
        string text = string.Join(T("Common.ListSeparator"), new[]
        {
            done > 0 ? T("Plugins.RoundDone", done) : null, partly > 0 ? T("Plugins.RoundPartly", partly) : null,
            failed > 0 ? T("Plugins.RoundFailed", failed) : null, canceled > 0 ? T("Plugins.RoundCanceled", canceled) : null
        }.Where(part => part is not null));
        services.Status.Notify(T("Plugins.RoundOver", text), done == all ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private void ShowWaiting(int added)
    {
        _listed = true;
        foreach (PluginJob job in _waiting) Show(job);
        services.Status.Notify(T("Plugins.Queued", added), InfoBarSeverity.Informational);
    }

    private void Show(PluginJob job) => services.Downloads.ShowPluginJob(job, Text(job.Action.Label) + " · " + job.ModName);

    /// <summary>The user agreed to what the plugin has to download.</summary>
    public void Agree()
    {
        if (Job is not { State: PluginJobState.Question } job || _stop is null) return;
        Set(job, PluginJobState.Running, T("Plugins.Preparing"));
        CancellationToken stop = _stop.Token;
        _current = Task.Run(() => GuardAsync(job, () => WorkAsync(job, prepare: true, stop)), CancellationToken.None);
    }

    public void Cancel(PluginJob job)
    {
        if (_waiting.Remove(job)) Set(job, PluginJobState.Canceled, T("Plugins.Canceled"));
        else if (job == Job)
        {
            _stop?.Cancel();
            // The answer may already be waiting on the dispatcher. Dismiss it before it can ask again.
            if (job.State is PluginJobState.Asking or PluginJobState.Question) Set(job, PluginJobState.Canceled, T("Plugins.Canceled"));
        }
    }

    public void CancelAll()
    {
        DropWaiting(PluginJobState.Canceled, T("Plugins.Canceled"));
        if (Job is { IsOver: false } job) Cancel(job);
    }

    private void DropWaiting(PluginJobState state, string text, string? pluginId = null)
    {
        bool Matches(PluginJob job) => pluginId is null || job.Plugin.Id == pluginId;
        PluginJob[] dropped = [.. _waiting.Where(Matches)];
        _waiting.RemoveAll(Matches);
        foreach (PluginJob job in dropped) Set(job, state, text);
    }

    /// <summary>The window closes: the plugin and what it started end with it.</summary>
    public void Shutdown()
    {
        _waiting.Clear();
        _stop?.Cancel();
        try { _current.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { }
    }

    private async Task GuardAsync(PluginJob job, Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { Tell(job, PluginJobState.Canceled, T("Plugins.Canceled")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            AppLog.LogApplicationIssue("Plugin " + job.Plugin.Id, ex);
            Tell(job, PluginJobState.Failed, T("Plugins.Failed", ex.Message));
        }
    }

    private async Task WorkAsync(PluginJob job, bool prepare, CancellationToken stop)
    {
        Tell(job, PluginJobState.Running, T("Plugins.Preparing"));
        // The download, where one is needed first, is the first half.
        int half = prepare ? 50 : 0;
        if (prepare && await CallAsync(job.Plugin, ["prepare"], step => Move(job, step, 0, half), stop) is { Result: not PluginAnswer.Done } unprepared)
        {
            // The same missing tool blocks this plugin, but other plugins can still run.
            string reason = FailureOf(unprepared);
            _ui.TryEnqueue(() => DropWaiting(PluginJobState.Failed, reason, job.Plugin.Id));
            Fail(job, unprepared);
            return;
        }
        // What the user changed in the old one is taken over; without reading it that would be lost.
        if (job.Replaces && PluginResults.Find(job.Target.SourcePath, job.Character, job.ModPath).Any(folder => PluginResults.IsMadeBy(folder, job.Action) && EffModManifest.Read(folder) is null))
        {
            Tell(job, PluginJobState.Failed, T("Plugins.OldUnreadable"));
            return;
        }
        // A conversion that computes on the game's graphics card has hung the game. Unless the plugin leaves that card alone, it
        // waits until the game is closed, and one that the game is started over begins again after it.
        // Nor is a Mod replaced that the game has loaded.
        if (job.Action.RunsBesideGame(job.Options) && !ReplacesLoaded(job))
        {
            await MakeAsync(job, half, stop);
            return;
        }
        while (true)
        {
            if (IsGameRunning(job))
            {
                Again(T("Plugins.WaitingForGame"));
                while (IsGameRunning(job)) await Task.Delay(GameLook, stop);
                Again(T("Plugins.Preparing"));
            }
            using var paused = CancellationTokenSource.CreateLinkedTokenSource(stop);
            Task watching = StopForGameAsync(job, paused);
            try
            {
                await MakeAsync(job, half, paused.Token);
                return;
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
            finally
            {
                await paused.CancelAsync();
                await watching;
            }
        }

        void Again(string text) => _ui.TryEnqueue(() =>
        {
            if (job.IsOver) return;
            (job.StartedUtc, job.Percent) = (DateTime.UtcNow, half > 0 ? half : null);
            Write(job, "▸ " + text);
            Set(job, PluginJobState.Running, text);
        });
    }

    private static bool ReplacesLoaded(PluginJob job)
        => job.Replaces && PluginResults.Find(job.Target.SourcePath, job.Character, job.ModPath).Any(folder => Directory.Exists(ModDeploymentLayout.DeployedPath(job.Target.TargetPath, folder)));

    private static readonly TimeSpan GameLook = TimeSpan.FromSeconds(2);

    private bool IsGameRunning(PluginJob job) => services.ShortcutPanel.IsGameRunning(job.Target);

    // The keys come from the new files, and a copy at the loader is made again; a link shows the new files by itself. False
    // when an old copy is still in use.
    private Task<bool> RenewAsync(WorkspaceRepository repository, IReadOnlyList<string> replaced)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (replaced.Count == 0 || !_ui.TryEnqueue(async () =>
        {
            bool all = true;
            try
            {
                foreach (string folder in replaced)
                {
                    await services.ShortcutBindings.RebuildAutomaticAsync(folder);
                    all &= await services.ModToggle.RenewCopyAsync(repository, folder) ?? true;
                }
            }
            catch (Exception ex)
            {
                AppLog.LogApplicationIssue("After a converted Mod was replaced", ex);
                all = false;
            }
            done.SetResult(all);
        })) done.SetResult(true);
        return done.Task;
    }

    private async Task StopForGameAsync(PluginJob job, CancellationTokenSource paused)
    {
        try
        {
            while (!IsGameRunning(job)) await Task.Delay(GameLook, paused.Token);
            await paused.CancelAsync();
        }
        catch (OperationCanceledException) { }
    }

    private async Task MakeAsync(PluginJob job, int half, CancellationToken stop)
    {
        // Beside its later place, under a name the lists leave out: a Mod is never seen half there.
        string character = Path.Combine(job.Target.SourcePath, job.Character), staging = Path.Combine(character, ".imm-import-" + Guid.NewGuid().ToString("N"));
        bool newCharacter = !Directory.Exists(character);
        try
        {
            Directory.CreateDirectory(staging);
            PluginAnswer made = await CallAsync(job.Plugin, ["run", "--mod", job.ModPath, "--game", job.GameFolder, "--out", staging, "--library", job.Target.SourcePath, "--several", .. job.Options.SelectMany(option => new[] { "--option", option })], step => Move(job, step, half, 100), stop);
            if (made.Result is not (PluginAnswer.Done or PluginAnswer.Partly))
            {
                Fail(job, made);
                return;
            }
            PluginMod[] mods = [.. (made.Mods.Count > 0 ? made.Mods : [new(string.Empty, made.Folder)]).Select(mod => mod with { Folder = mod.Folder.Length > 0 ? Path.GetFullPath(mod.Folder) : string.Empty })];
            if (mods.Any(mod => !mod.Folder.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || EffModManifest.Read(mod.Folder) is null))
            {
                Fail(job, made with { Text = string.Empty, Detail = "no EFF Mod was made" });
                return;
            }
            stop.ThrowIfCancellationRequested();
            List<string> replaced = [], lost = [];
            foreach (PluginMod mod in mods)
            {
                PluginResults.WriteStamp(mod.Folder, new(job.Plugin.Id, job.Plugin.Version.ToString(), job.Options));
                string? old = job.Replaces ? PluginResults.Replaceable(character, job.ModName, mod.Name, job.Action) : null;
                string target = old ?? PluginResults.Place(character, job.ModName, mod.Name);
                if (old is null) Directory.Move(mod.Folder, target);
                else
                {
                    ModUpdateSnapshot before = ModUpdateReplacement.Capture(job.Target.SourcePath, old);
                    lost.AddRange(EffModCarryOver.Into(old, mod.Folder));
                    ModUpdateReplacement.Replace(before, mod.Folder, BackupsOf(job.Target), string.Empty, CancellationToken.None, keepEffState: true);
                    replaced.Add(old);
                }
                _ui.TryEnqueue(() => job.Folder = job.Folder.Length > 0 ? job.Folder : target);
            }
            string text = made.Text;
            if (replaced.Count > 0) text = T("Plugins.And", text, T("Plugins.Replaced"));
            if (lost.Count > 0) text = T("Plugins.And", text, T("Plugins.SettingsLost", string.Join(T("Common.ListSeparator"), lost.Distinct())));
            if (!await RenewAsync(job.Target, replaced)) text = T("Plugins.And", text, T("CopiedSettings.CopyNotRenewed"));
            if (replaced.Count > 0) services.Storage.PruneOldMods();
            Tell(job, made.Result == PluginAnswer.Done && lost.Count == 0 ? PluginJobState.Done : PluginJobState.Partly, text);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                if (newCharacter && Directory.Exists(character) && !Directory.EnumerateFileSystemEntries(character).Any()) Directory.Delete(character);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.LogApplicationIssue("Remove a plugin's working files", ex); }
        }
    }

    private Task<PluginAnswer> CallAsync(PluginInfo plugin, string[] arguments, Action<PluginAnswer>? progress, CancellationToken stop)
    {
        (NetworkProxyMode mode, Uri? address) = NetworkProxySettings.Effective(services.ShellSettings.NetworkProxy, services.ShellSettings.NetworkProxyAddress);
        // The question comes before anything is made on the disk.
        string data = arguments[0] == "ask" ? _store.DataFolder(plugin.Id) : _store.MakeDataFolder(plugin.Id);
        return PluginProgram.CallAsync(Path.Combine(_store.ProgramFolder(plugin.Id), plugin.Program), [.. arguments, "--data", data, "--language", services.Language.Current],
            mode == NetworkProxyMode.Manual ? address : null, progress, stop);
    }

    // The plugin's own sentence is for the user; the reason in technical words goes into the log.
    private void Fail(PluginJob job, PluginAnswer answer)
    {
        if (answer.Detail.Length > 0) AppLog.LogApplicationIssue("Plugin " + job.Plugin.Id, new InvalidOperationException(answer.Detail));
        _ui.TryEnqueue(() =>
        {
            (job.Detail, job.Output, job.Hints) = (answer.Detail, answer.Output, [.. answer.Hints.Where(hint => IsNew(job, hint))]);
            Write(job, answer.Detail);
        });
        Tell(job, PluginJobState.Failed, FailureOf(answer));
    }

    // Known, and not what the job was done with already.
    private static bool IsNew(PluginJob job, string choice)
        => choice.Split('=', 2) is [var id, var value] && job.Action.Options.FirstOrDefault(option => option.Id == id) is { } known && known.Choices.Any(item => item.Value == value)
            && (job.Options.FirstOrDefault(option => option.StartsWith(id + "=", StringComparison.Ordinal)) ?? id + "=" + known.Choices[0].Value) != choice;

    /// <summary>A choice ("id=value") in the plugin's own words; null when it has none like it.</summary>
    public (string Option, string Value)? NameOf(PluginAction action, string choice)
    {
        string[] parts = choice.Split('=', 2);
        if (parts.Length < 2 || action.Options.FirstOrDefault(option => option.Id == parts[0]) is not { } option) return null;
        foreach ((string value, IReadOnlyDictionary<string, string> name) in option.Choices)
            if (value == parts[1]) return (Text(option.Name), Text(name));
        return null;
    }

    private string FailureOf(PluginAnswer answer) => answer.Text.Length > 0 ? answer.Text : T("Plugins.Failed", answer.Detail);

    private void Tell(PluginJob job, PluginJobState state, string text) => _ui.TryEnqueue(() => Set(job, state, text));

    // Where the plugin is, as a part of the whole work.
    private void Move(PluginJob job, PluginAnswer step, int from, int to)
    {
        if (step.Result.Length > 0) return;
        _ui.TryEnqueue(() =>
        {
            if (step.Progress is { } percent) job.Percent = Math.Max(job.Percent ?? 0, from + (to - from) * percent / 100);
            string text = step.Text.Length == 0 ? job.Text : step.Steps > 0 ? T("Plugins.StepOf", step.Step, step.Steps, step.Text) : step.Text;
            Write(job, text == job.Text ? string.Empty : "▸ " + text);
            Write(job, step.Log);
            Set(job, PluginJobState.Running, text);
        });
    }

    private static void Write(PluginJob job, string line)
    {
        if (line.Length == 0) return;
        job.Log.Add(line);
        if (job.Log.Count > MostLines) job.Log.RemoveRange(0, MostLines / 4);
    }

    private void Set(PluginJob job, PluginJobState state, string text)
    {
        if (job.IsOver || services.IsClosing) return;
        (job.State, job.Text) = (state, text.Length > 0 ? text : job.Text);
        if (state == PluginJobState.Running) job.StartedUtc ??= DateTime.UtcNow;
        if (job.IsOver)
        {
            job.EndedUtc = DateTime.UtcNow;
            Write(job, "▸ " + job.Text);
            _ended.Insert(0, job);
            if (_ended.Count > MostEnded) _ended.RemoveAt(MostEnded);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        Show(job);
        if (state == PluginJobState.Running && !_listed && _waiting.Count > 0) ShowWaiting(_waiting.Count + 1);
        // Several Mods start without a dialog; the question needs one.
        if (state == PluginJobState.Question && !IsShown) _ = PluginJobDialog.ShowAsync(services);
        if (!job.IsOver) return;
        if (!IsShown && _round.Count == 1 && state != PluginJobState.Canceled) services.Status.Notify(T("Plugins.Finished", job.ModName, job.Text), state == PluginJobState.Done ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        if (state is PluginJobState.Done or PluginJobState.Partly && services.Repositories.Selected?.Id == job.Target.Id) _ = services.Workspace.RefreshListsAsync();
        if (job == Job) Next();
    }
}
