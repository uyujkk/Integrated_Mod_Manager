using System.Text.Json;
using IntegratedModManager.Core.Ai;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Plugins;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>
/// What an AI assistant on this computer may do for the conversion, off until the user turns it on: read errors, convert
/// again with other options, and change the switches of a converted Mod. It names Mods by their place in a library and
/// options by the plugin's own list, never a path or a command, and nothing is made or changed before the user agreed.
/// </summary>
internal sealed class AiToolsService(AppServices services)
{
    private const int Attempts = 3, MostListed = 100;
    // Shorter than an assistant's program waits for an answer.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(40);
    private static readonly string UserFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private sealed class Request(int id, string what)
    {
        public int Id { get; } = id;
        public string What { get; } = what;
        public string State { get; set; } = "waiting for the user";
        public object? Result { get; set; }
        public Task Work { get; set; } = Task.CompletedTask;
    }

    private DispatcherQueue _ui = null!;
    private CancellationTokenSource? _stop;
    private readonly List<Request> _requests = [];
    // The attempts left for a Mod the user agreed to.
    private readonly Dictionary<string, int> _allowed = new(StringComparer.OrdinalIgnoreCase);
    private ContentDialog? _asking;
    private int _lastRequest;

    public void Attach(DispatcherQueue ui) => _ui = ui;

    public bool Enabled { get; private set; }

    private string T(string key, params object?[] values) => services.Language.T(key, values);

    private static string Backups => Path.Combine(AppContext.BaseDirectory, "backups", "eff-tuning");

    public void Set(bool enabled)
    {
        if (enabled == Enabled) return;
        Enabled = enabled;
        if (enabled)
        {
            _stop = new CancellationTokenSource();
            CancellationToken stop = _stop.Token;
            _ = Task.Run(() => AiToolPipe.ServeAsync(AiToolPipe.NameFor(AppContext.BaseDirectory), AnswerAsync, stop), CancellationToken.None);
            return;
        }
        _stop?.Cancel();
        _allowed.Clear();
        // A question of a moment ago is not to be answered any more.
        if (_asking is { } dialog) services.Dialogs.Close(dialog);
    }

    /// <summary>The window closes: no more answers; the setting stays as it is.</summary>
    public void Shutdown() => _stop?.Cancel();

    /// <summary>What the assistant's program has to be told, in the form most of them take.</summary>
    public static string Configuration()
        => JsonSerializer.Serialize(new { mcpServers = new Dictionary<string, object> { ["integrated-mod-manager"] = new { command = Environment.ProcessPath, args = new[] { AiToolServer.Verb } } } },
            new JsonSerializerOptions(AiToolAnswer.Format) { WriteIndented = true });

    // Everything is looked at and decided on the UI thread, where the lists are kept.
    private Task<AiToolAnswer> AnswerAsync(string tool, JsonElement arguments, CancellationToken stop)
    {
        var answer = new TaskCompletionSource<AiToolAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_ui.TryEnqueue(async () =>
        {
            try { answer.TrySetResult(await RunAsync(tool, arguments, stop)); }
            catch (OperationCanceledException) { answer.TrySetCanceled(CancellationToken.None); }
            catch (Exception ex)
            {
                if (ex is not ArgumentException) AppLog.LogApplicationIssue("AI tool " + tool, ex);
                answer.TrySetResult(AiToolAnswer.Error(Clean(ex.Message)));
            }
        })) answer.TrySetResult(AiToolAnswer.Error("The Mod manager is closing."));
        return answer.Task;
    }

    private Task<AiToolAnswer> RunAsync(string tool, JsonElement arguments, CancellationToken stop) => services.IsClosing || !Enabled ? Task.FromResult(AiToolAnswer.Error("AI assistance is turned off."))
        : tool switch
        {
            "conversion_status" => Task.FromResult(Status()),
            "list_mods" => ListAsync(Text(arguments, "kind"), Text(arguments, "search")),
            "read_conversion" => ReadConversionAsync(arguments, stop),
            "convert_mod" => ConvertAsync(arguments, stop),
            "read_mod_settings" => ReadSettingsAsync(Text(arguments, "mod")),
            "change_mod_settings" => ChangeAsync(arguments, stop),
            "restore_mod_settings" => RestoreAsync(Text(arguments, "mod"), stop),
            _ => Task.FromResult(AiToolAnswer.Error("Unknown tool"))
        };

    // --- Reading ---

    private WorkspaceRepository? Source => services.Repositories.Items.Where(item => !item.IsEff && EffService.IsEndfield(item) && Directory.Exists(item.SourcePath))
        .OrderByDescending(item => item.Id == services.Repositories.SelectedId).FirstOrDefault();

    private (PluginInfo Plugin, PluginAction Action) Converter
        => services.Plugins.ActionsFor(Source).Select(found => ((PluginInfo, PluginAction)?)found).FirstOrDefault() ?? throw new ArgumentException("The converter plugin is not installed, or there is no library of EFMI Mods. The user does that in the manager.");

    private AiToolAnswer Status()
    {
        (PluginInfo plugin, PluginAction action) = Converter;
        PluginService plugins = services.Plugins;
        return AiToolAnswer.Of(new
        {
            converter = plugins.Text(plugin.Name), version = plugin.Version.ToString(),
            options = action.Options.Select(option => new
            {
                id = option.Id, name = plugins.Text(option.Name), about = plugins.Text(option.Text), onlyForRepair = option.Repair, available = !option.Unavailable, current = plugins.ChoiceOf(plugin, option),
                values = option.Choices.ToDictionary(choice => choice.Value, choice => plugins.Text(choice.Name))
            }),
            running = plugins.Job is { IsOver: false } job ? Brief(job) : null, waiting = plugins.Waiting.Select(Brief), ended = plugins.Ended.Take(20).Select(Brief),
            requests = _requests.TakeLast(10).Select(Told)
        });
    }

    private static object Told(Request request) => new { request = request.Id, what = request.What, state = request.State, result = request.Result };

    private static object Brief(PluginJob job) => new { job = job.Id, mod = job.Character + "/" + job.ModName, state = job.State.ToString(), text = Clean(job.Text) };

    private async Task<AiToolAnswer> ListAsync(string kind, string search)
    {
        bool eff = kind == "eff";
        WorkspaceRepository? repository = eff ? services.Eff.Repository : Source;
        if (repository is null) return AiToolAnswer.Error("There is no library of this kind.");
        string? converted = eff ? null : services.Eff.Repository?.SourcePath;
        (string Id, bool There)[] mods = await Task.Run(() => Mods(repository.SourcePath).Where(mod => EffModManifest.Read(mod.Path) is not null == eff && RepositoryWorkspacePolicy.MatchesQuery(mod.Name, mod.Character, search))
            .Select(mod => (mod.Character + "/" + mod.Name, converted is not null && PluginResults.Exists(converted, mod.Character, mod.Path))).ToArray());
        return AiToolAnswer.Of(eff ? new { count = mods.Length, mods = mods.Take(MostListed).Select(mod => (object)new { mod = mod.Id }) }
            : new { count = mods.Length, mods = mods.Take(MostListed).Select(mod => (object)new { mod = mod.Id, converted = mod.There }) });
    }

    // Character folders with the Mods in them, as the libraries are laid out; hidden ones and unfinished work are left out.
    private static IEnumerable<(string Path, string Character, string Name)> Mods(string library)
        => new DirectoryInfo(library).EnumerateDirectories().Where(Shown).SelectMany(character => character.EnumerateDirectories().Where(Shown).Select(mod => (mod.FullName, character.Name, mod.Name)));

    private static bool Shown(DirectoryInfo folder) => folder.Name[0] != '.' && (folder.Attributes & (FileAttributes.Hidden | FileAttributes.ReparsePoint)) == 0;

    // Only what the list names: an id is compared, never made into a path.
    private static Task<(string Path, string Character, string Name)> FindAsync(WorkspaceRepository? repository, string id, bool eff) => Task.Run(() =>
    {
        foreach ((string Path, string Character, string Name) mod in repository is null ? [] : Mods(repository.SourcePath))
            if (id.Equals(mod.Character + "/" + mod.Name, StringComparison.OrdinalIgnoreCase) && EffModManifest.Read(mod.Path) is not null == eff) return mod;
        throw new ArgumentException("There is no such Mod; use an id from list_mods.");
    });

    private async Task<AiToolAnswer> ReadConversionAsync(JsonElement arguments, CancellationToken stop)
    {
        int id = arguments.TryGetProperty("job", out JsonElement number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int value) ? value : 0;
        PluginService plugins = services.Plugins;
        PluginJob job = plugins.Waiting.Concat(plugins.Ended).Append(plugins.Job).FirstOrDefault(item => item?.Id == id) ?? throw new ArgumentException("There is no such conversion; see conversion_status.");
        for (DateTime end = DateTime.UtcNow + Patience; !job.IsOver && DateTime.UtcNow < end;) await Task.Delay(300, stop);
        return AiToolAnswer.Of(Report(job));
    }

    private static object Report(PluginJob job) => new
    {
        job = job.Id, mod = job.Character + "/" + job.ModName, finished = job.IsOver, state = job.State.ToString(), percent = job.Percent, text = Clean(job.Text),
        plugin = job.Plugin.Id + " " + job.Plugin.Version, options = job.Options, error = Clean(job.Detail), suggested = job.Hints,
        made = job.Folder.Length > 0 ? job.Character + "/" + Path.GetFileName(job.Folder) : null,
        converterOutput = Clean(job.Output), log = Clean(string.Join('\n', job.Log.TakeLast(80)))
    };

    /// <summary>The same for a user who asks an assistant by hand.</summary>
    public static string Diagnosis(PluginJob job) => JsonSerializer.Serialize(Report(job), new JsonSerializerOptions(AiToolAnswer.Format) { WriteIndented = true }).Replace("\\n", "\n");

    private static string Clean(string text) => AiToolServer.Clean(text, UserFolder);

    private async Task<AiToolAnswer> ReadSettingsAsync(string id)
    {
        (string path, _, _) = await FindAsync(services.Eff.Repository, id, eff: true);
        IReadOnlyList<EffModSwitch> switches = await Task.Run(() => EffModTuning.Read(path));
        return AiToolAnswer.Of(new { mod = id, switches = switches.Select(item => new Dictionary<string, object> { ["switch"] = item.Id, ["name"] = item.Name, ["key"] = item.Key, ["default"] = item.Default, ["values"] = item.Values }) });
    }

    // --- With the user's yes ---

    private async Task<AiToolAnswer> ConvertAsync(JsonElement arguments, CancellationToken stop)
    {
        (PluginInfo plugin, PluginAction action) = Converter;
        (string path, string character, string name) = await FindAsync(Source, Text(arguments, "mod"), eff: false);
        if (services.Plugins.Find(path) is { } busy) return AiToolAnswer.Of(Report(busy));
        if (services.Eff.Repository is not { } target || services.Eff.FindGameFolder() is not { } game) return AiToolAnswer.Error("The user has to set up an EFF repository in the manager first.");

        Dictionary<string, string> chosen = action.Options.ToDictionary(option => option.Id, option => services.Plugins.ChoiceOf(plugin, option));
        if (arguments.TryGetProperty("options", out JsonElement options) && options.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty given in options.EnumerateObject())
            {
                PluginOption option = action.Options.FirstOrDefault(item => item.Id == given.Name) ?? throw new ArgumentException($"There is no option {given.Name}.");
                if (option.Unavailable) throw new ArgumentException($"{given.Name} is not available at present.");
                string value = given.Value.ValueKind == JsonValueKind.String ? given.Value.GetString()! : string.Empty;
                if (option.Choices.All(choice => choice.Value != value)) throw new ArgumentException($"{given.Name} must be one of {string.Join(", ", option.Choices.Select(choice => choice.Value))}.");
                chosen[given.Name] = value;
            }
        (PluginOption Option, string Value)[] differ = [.. action.Options.Select(option => (option, chosen[option.Id])).Where(item => item.Item2 != item.option.Choices[0].Value)];
        PluginJob Start()
        {
            _allowed[path]--;
            var job = new PluginJob(plugin, action, path, character, target, game) { Options = [.. differ.Select(item => item.Option.Id + "=" + item.Value)] };
            services.Plugins.Add(job);
            return job;
        }
        if (_allowed.GetValueOrDefault(path) > 0) return AiToolAnswer.Of(Brief(Start()));

        string settings = differ.Length == 0 ? T("Ai.UsualOptions") : string.Join('\n', differ.Select(item => services.Plugins.Text(item.Option.Name) + T("Ai.Colon") + services.Plugins.Text(item.Option.Choices.First(choice => choice.Value == item.Value).Name)));
        return await AskAsync("convert " + character + "/" + name, T("Ai.ConvertTitle"), T("Ai.ConvertText", character + " · " + name, Attempts), settings, Reason(arguments), T("Ai.Allow"), () =>
        {
            _allowed[path] = Attempts;
            return Task.FromResult(Brief(Start()));
        }, stop);
    }

    private async Task<AiToolAnswer> ChangeAsync(JsonElement arguments, CancellationToken stop)
    {
        string id = Text(arguments, "mod");
        (string path, _, string name) = await FindAsync(services.Eff.Repository, id, eff: true);
        if (!arguments.TryGetProperty("changes", out JsonElement list) || list.ValueKind != JsonValueKind.Array) throw new ArgumentException("'changes' is missing.");
        string? Optional(JsonElement item, string key) => item.TryGetProperty(key, out JsonElement value) ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText() : null;
        EffSwitchChange[] changes = [.. list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).Select(item => new EffSwitchChange(Text(item, "switch"), Optional(item, "name"), Optional(item, "key"), Optional(item, "default")))];
        EffTuningPlan plan = await Task.Run(() => EffModTuning.Plan(path, changes));
        if (plan.Changed.Count == 0) return AiToolAnswer.Error("Nothing would change.");
        return await AskAsync("change " + id, T("Ai.ChangeTitle"), T("Ai.ChangeText", name, plan.Changed.Count), Lines(plan), Reason(arguments), T("Ai.Apply"), () => WriteAsync(path, () => EffModTuning.Apply(plan, Backups)), stop);
    }

    private async Task<AiToolAnswer> RestoreAsync(string id, CancellationToken stop)
    {
        (string path, _, string name) = await FindAsync(services.Eff.Repository, id, eff: true);
        if (await Task.Run(() => EffModTuning.Undo(path, Backups)) is not { } undo) return AiToolAnswer.Error("There is no change to undo.");
        return await AskAsync("restore " + id, T("Ai.RestoreTitle"), T("Ai.ChangeText", name, undo.Plan.Changed.Count), Lines(undo.Plan), string.Empty, T("Ai.Restore"), () => WriteAsync(path, () => EffModTuning.ApplyUndo(undo.Plan, undo.Backup)), stop);
    }

    // The change is made in the library; a copy that is enabled is made again from it.
    private async Task<object> WriteAsync(string path, Action write)
    {
        await Task.Run(write);
        bool selected = services.Repositories.Selected?.Id == services.Eff.Repository?.Id;
        bool? renewed = selected ? await services.ModToggle.RenewCopyAsync(services.Repositories.Selected!, path) : null;
        await services.ShortcutBindings.RebuildAutomaticAsync(path);
        if (selected) await services.Workspace.RefreshListsAsync();
        services.Status.Notify(T("Ai.Changed", Path.GetFileName(path)), InfoBarSeverity.Success);
        return new
        {
            changed = true,
            inTheGame = renewed switch
            {
                true => "The enabled copy was renewed; it shows after EFF reloads the Mods.",
                false => "The enabled copy could not be renewed; the user has to disable and enable the Mod.",
                null when selected => "The Mod is not enabled as a copy; nothing else is to be done.",
                _ => "If the Mod is enabled as a copy, the user has to disable and enable it."
            }
        };
    }

    private string Lines(EffTuningPlan plan)
    {
        var lines = new List<string>();
        foreach ((EffModSwitch before, EffModSwitch after) in plan.Changed)
        {
            if (before.Name != after.Name) lines.Add(T("Ai.LineName", before.Name, after.Name));
            if (before.Key != after.Key) lines.Add(T("Ai.LineKey", after.Name, before.Key, after.Key));
            if (before.Default != after.Default) lines.Add(T("Ai.LineDefault", after.Name, before.Default, after.Default));
        }
        return string.Join('\n', lines);
    }

    // One question at a time. The assistant hears within its own patience; the answer may come later and is then in the status.
    private async Task<AiToolAnswer> AskAsync(string what, string title, string text, string details, string reason, string yes, Func<Task<object>> run, CancellationToken stop)
    {
        if (_requests.FirstOrDefault(item => !item.Work.IsCompleted) is { } open) return AiToolAnswer.Error($"Request {open.Id} ({open.What}) still waits for the user. Ask them to answer it in the manager's window first.");
        var request = new Request(++_lastRequest, what);
        _requests.Add(request);
        if (_requests.Count > 50) _requests.RemoveAt(0);
        request.Work = DecideAsync();
        await Task.WhenAny(request.Work, Task.Delay(Patience, stop));
        return AiToolAnswer.Of(request.Work.IsCompleted ? Told(request) : new { request = request.Id, state = request.State, next = "Ask the user to answer in the manager's window, then call conversion_status." });

        async Task DecideAsync()
        {
            var content = new StackPanel { Spacing = 10, MinWidth = 380, MaxWidth = 520, Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } } };
            content.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["InsetBorderStyle"], Padding = new Thickness(10, 6, 2, 6),
                Child = new ScrollViewer { MaxHeight = 220, Padding = ScrollGutter.Right, HorizontalScrollMode = ScrollMode.Disabled, Content = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } }
            });
            if (reason.Length > 0) content.Children.Add(new TextBlock { Text = T("Ai.Reason", reason), Style = (Style)Application.Current.Resources["CaptionTextStyle"], TextWrapping = TextWrapping.Wrap });
            // Enter must not agree by accident: the dialog comes without the user having asked for it.
            _asking = new ContentDialog { Title = title, Content = content, PrimaryButtonText = yes, CloseButtonText = T("Ai.Decline"), DefaultButton = ContentDialogButton.Close };
            try
            {
                bool agreed = await services.Dialogs.ShowAsync(_asking) == ContentDialogResult.Primary;
                _asking = null;
                if (!agreed || !Enabled || services.IsClosing)
                {
                    request.State = "declined by the user";
                    return;
                }
                request.State = "approved, in progress";
                request.Result = await run();
                request.State = "approved and carried out";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                AppLog.LogApplicationIssue("AI request " + what, ex);
                (request.State, request.Result) = ("approved, but failed", new { error = Clean(ex.Message) });
                services.Status.Notify(T("Plugins.Failed", ex.Message), InfoBarSeverity.Warning);
            }
            finally { _asking = null; }
        }
    }

    // The assistant's own words: one short line, marked as its.
    private static string Reason(JsonElement arguments)
    {
        string reason = new([.. Text(arguments, "reason").Where(letter => !char.IsControl(letter))]);
        return reason.Length > 200 ? reason[..200] + "…" : reason;
    }

    private static string Text(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
}
