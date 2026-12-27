using System.ComponentModel;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Plugins;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

internal enum PluginJobState { Asking, Question, Running, Done, Partly, Failed, Canceled }

/// <summary>One Mod a plugin works on. Changed on the UI thread only.</summary>
internal sealed class PluginJob(PluginInfo plugin, PluginAction action, string modPath, string character, WorkspaceRepository target, string gameFolder)
{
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
    public int? Percent { get; set; }
    /// <summary>The Mod it made.</summary>
    public string Folder { get; set; } = string.Empty;
    /// <summary>The same work once more.</summary>
    public PluginJob Again() => new(Plugin, Action, ModPath, Character, Target, GameFolder);
    public bool IsOver => State >= PluginJobState.Done;
}

/// <summary>
/// The optional plugins: installs them from the project's plugin repository and lets them work on one Mod at a time. A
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

    public void Attach(DispatcherQueue ui, HttpClient http) => (_ui, _http) = (ui, http);

    private string T(string key, params object?[] values) => services.Language.T(key, values);

    /// <summary>A text of a plugin in the app's language.</summary>
    public string Text(IReadOnlyDictionary<string, string> texts) => PluginInfo.Pick(texts, services.Language.Current);

    public IReadOnlyList<PluginInfo> Installed() => _store.Installed();

    public Task<IReadOnlyList<PluginOffer>> ListAsync() => PluginStore.ListAsync(_http);

    public Task InstallAsync(PluginOffer offer, Action<long, long?> progress, CancellationToken cancellationToken) => _store.InstallAsync(_http, offer, progress, cancellationToken);

    /// <summary>Where a plugin keeps what it downloaded.</summary>
    public string DataFolder(string id) => _store.DataFolder(id);

    public Task RemoveAsync(string id) => Task.Run(() => _store.Remove(id));

    /// <summary>How much a plugin takes with what it downloaded.</summary>
    public Task<long> DataBytesAsync(string id) => Task.Run(() => _store.DataBytes(id));

    /// <summary>Lets a plugin delete what it can make again.</summary>
    public Task<PluginAnswer> CleanAsync(PluginInfo plugin) => Task.Run(() => CallAsync(plugin, ["clean"], null, CancellationToken.None));

    // --- Working on a Mod ---

    /// <summary>The job that runs, or the last one.</summary>
    public PluginJob? Job { get; private set; }

    public bool IsRunning => Job is { IsOver: false };

    /// <summary>Raised on the UI thread when the job changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the job's dialog is open; otherwise its end is told by a notification.</summary>
    public bool IsShown { get; set; }

    /// <summary>Opens a repository on the Mod page; the window provides this.</summary>
    public Action<string> OpenRepository { get; set; } = _ => { };

    /// <summary>What the installed plugins can do with a Mod of this repository.</summary>
    public IEnumerable<(PluginInfo Plugin, PluginAction Action)> ActionsFor(WorkspaceRepository? repository)
        => repository is { IsEff: false } && EffService.IsEndfield(repository)
            ? Installed().SelectMany(plugin => plugin.Actions.Where(action => action is { From: "efmi", To: "eff" }).Select(action => (plugin, action))) : [];

    /// <summary>Asks the plugin whether it can start, and starts it unless the user has to agree to a download first.</summary>
    public void Begin(PluginJob job)
    {
        if (IsRunning) return;
        Job = job;
        _stop?.Dispose();
        _stop = new CancellationTokenSource();
        Set(job, PluginJobState.Asking, T("Plugins.Preparing"));
        CancellationToken stop = _stop.Token;
        _current = Task.Run(() => GuardAsync(job, async () =>
        {
            PluginAnswer answer = await CallAsync(job.Plugin, ["ask"], null, stop);
            if (answer.Ready == true) await WorkAsync(job, prepare: false, stop);
            else if (answer.Question.Length > 0) Tell(job, PluginJobState.Question, answer.Question);
            else Fail(job, answer);
        }), CancellationToken.None);
    }

    /// <summary>The user agreed to what the plugin has to download.</summary>
    public void Agree()
    {
        if (Job is not { State: PluginJobState.Question } job || _stop is null) return;
        Set(job, PluginJobState.Running, T("Plugins.Preparing"));
        CancellationToken stop = _stop.Token;
        _current = Task.Run(() => GuardAsync(job, () => WorkAsync(job, prepare: true, stop)), CancellationToken.None);
    }

    public void Cancel()
    {
        _stop?.Cancel();
        if (Job is { State: PluginJobState.Question } job) Set(job, PluginJobState.Canceled, T("Plugins.Canceled"));
    }

    /// <summary>The window closes: the plugin and what it started end with it.</summary>
    public void Shutdown()
    {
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
        void Show(PluginAnswer step)
        {
            if (step.Result.Length == 0) Tell(job, PluginJobState.Running, step.Text, step.Progress);
        }
        if (prepare && await CallAsync(job.Plugin, ["prepare"], Show, stop) is { Result: not PluginAnswer.Done } unprepared)
        {
            Fail(job, unprepared);
            return;
        }
        // Beside its later place, under a name the lists leave out: a Mod is never seen half there.
        string character = Path.Combine(job.Target.SourcePath, job.Character), staging = Path.Combine(character, ".imm-import-" + Guid.NewGuid().ToString("N"));
        bool newCharacter = !Directory.Exists(character);
        try
        {
            Directory.CreateDirectory(staging);
            PluginAnswer made = await CallAsync(job.Plugin, ["run", "--mod", job.ModPath, "--game", job.GameFolder, "--out", staging, "--library", job.Target.SourcePath], Show, stop);
            if (made.Result is not (PluginAnswer.Done or PluginAnswer.Partly))
            {
                Fail(job, made);
                return;
            }
            string folder = made.Folder.Length > 0 ? Path.GetFullPath(made.Folder) : string.Empty;
            if (!folder.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || EffModManifest.Read(folder) is null)
            {
                Fail(job, made with { Text = string.Empty, Detail = "no EFF Mod was made" });
                return;
            }
            string target = Path.Combine(character, job.ModName);
            for (int number = 2; Directory.Exists(target) || File.Exists(target); number++) target = Path.Combine(character, $"{job.ModName} ({number})");
            Directory.Move(folder, target);
            _ui.TryEnqueue(() => job.Folder = target);
            Tell(job, made.Result == PluginAnswer.Done ? PluginJobState.Done : PluginJobState.Partly, made.Text);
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
        Tell(job, PluginJobState.Failed, answer.Text.Length > 0 ? answer.Text : T("Plugins.Failed", answer.Detail));
    }

    private void Tell(PluginJob job, PluginJobState state, string text, int? percent = null) => _ui.TryEnqueue(() => Set(job, state, text, percent));

    private void Set(PluginJob job, PluginJobState state, string text, int? percent = null)
    {
        if (job.IsOver || services.IsClosing) return;
        (job.State, job.Text, job.Percent) = (state, text.Length > 0 ? text : job.Text, percent);
        Changed?.Invoke(this, EventArgs.Empty);
        services.Downloads.ShowPluginJob(job, Text(job.Action.Label) + " · " + job.ModName);
        if (state is not (PluginJobState.Done or PluginJobState.Partly or PluginJobState.Failed)) return;
        if (!IsShown) services.Status.Notify(T("Plugins.Finished", job.ModName, job.Text), state == PluginJobState.Done ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        if (state != PluginJobState.Failed && services.Repositories.Selected?.Id == job.Target.Id) _ = services.Workspace.RefreshListsAsync();
    }
}
