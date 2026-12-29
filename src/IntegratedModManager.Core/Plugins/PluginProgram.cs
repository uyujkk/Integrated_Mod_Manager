using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using IntegratedModManager.Core.Deployment;

namespace IntegratedModManager.Core.Plugins;

/// <summary>A program a plugin works with.</summary>
/// <param name="Version">The one that is there, or words for it; empty when there is none yet.</param>
/// <param name="Newest">A newer one, or the one to get; empty when nothing is to be done.</param>
public sealed record PluginModule(string Name, string Version, string Newest);

/// <summary>One of several Mods that were made of one folder.</summary>
public sealed record PluginMod(string Name, string Folder);

/// <summary>One line of a plugin's answer.</summary>
/// <param name="Text">One plain sentence, in the language it was asked in.</param>
/// <param name="Detail">The reason in technical words, for the log.</param>
/// <param name="Ready">The answer to "ask": whether it can work now.</param>
/// <param name="Question">What the user has to agree to before it can.</param>
public sealed record PluginAnswer(int? Progress, string Text, string Result, string Detail, string Folder, bool? Ready, string Question)
{
    public const string Done = "done", Partly = "partly", Failed = "failed";

    /// <summary>Which step this is, from 1, and of how many; 0 when the plugin does not say.</summary>
    public int Step { get; init; }

    public int Steps { get; init; }

    /// <summary>A line for the log the user can watch.</summary>
    public string Log { get; init; } = string.Empty;

    /// <summary>The last lines of the program it works with, when that failed.</summary>
    public string Output { get; init; } = string.Empty;

    /// <summary>Choices ("option=value") that may help, when it failed.</summary>
    public IReadOnlyList<string> Hints { get; init; } = [];

    /// <summary>The new Mods when the folder held several; empty when there is only the one in <see cref="Folder"/>.</summary>
    public IReadOnlyList<PluginMod> Mods { get; init; } = [];

    /// <summary>The answer to "state": the programs it works with. Null when the plugin does not know the question.</summary>
    public IReadOnlyList<PluginModule>? Modules { get; init; }

    /// <summary>Null when the line is no answer.</summary>
    public static PluginAnswer? Parse(string line)
    {
        if (!line.StartsWith('{')) return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            string Value(string name) => PluginInfo.String(root, name);
            int? progress = root.TryGetProperty("progress", out JsonElement number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int value) && value is >= 0 and <= 100 ? value : null;
            bool? ready = root.TryGetProperty("ready", out JsonElement state) && state.ValueKind is JsonValueKind.True or JsonValueKind.False ? state.GetBoolean() : null;
            int Number(string name) => root.TryGetProperty(name, out JsonElement found) && found.ValueKind == JsonValueKind.Number && found.TryGetInt32(out int count) && count is > 0 and < 100 ? count : 0;
            (int step, int steps) = (Number("step"), Number("steps"));
            return new(progress, Value("text"), Value("result"), Value("detail"), Value("folder"), ready, Value("question"))
            {
                Step = step <= steps ? step : 0, Steps = step <= steps ? steps : 0, Log = Value("log"), Output = Value("output"),
                Hints = [.. Value("hints").Split(' ', StringSplitOptions.RemoveEmptyEntries)],
                // A name is a folder's name, not a way to another place.
                Mods = root.TryGetProperty("mods", out JsonElement mods) && mods.ValueKind == JsonValueKind.Array
                    ? [.. PluginInfo.Items(root, "mods").Select(mod => new PluginMod(PluginInfo.String(mod, "name"), PluginInfo.String(mod, "folder"))).Where(mod => mod.Folder.Length > 0 && CharacterFolderPlanner.IsSafeFolderName(mod.Name))] : [],
                Modules = root.TryGetProperty("modules", out JsonElement modules) && modules.ValueKind == JsonValueKind.Array
                    ? [.. PluginInfo.Items(root, "modules").Select(module => new PluginModule(PluginInfo.String(module, "name"), PluginInfo.String(module, "version"), PluginInfo.String(module, "newest"))).Where(module => module.Name.Length > 0)] : null
            };
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>Calls a plugin's program and reads its answers. It runs on its own: whatever it does cannot take the app with it.</summary>
public static class PluginProgram
{
    /// <summary>Runs one call and returns its last answer; cancelling ends the program and everything it started.</summary>
    /// <param name="proxy">The proxy the user set in the app, for what the plugin downloads.</param>
    public static async Task<PluginAnswer> CallAsync(string program, IEnumerable<string> arguments, Uri? proxy, Action<PluginAnswer>? progress, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(program)
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        if (proxy is not null) start.Environment["HTTPS_PROXY"] = start.Environment["HTTP_PROXY"] = proxy.ToString();
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The plugin did not start.");
        process.StandardInput.Close();
        PluginAnswer? last = null;
        string error = string.Empty;
        async Task ReadAsync()
        {
            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (PluginAnswer.Parse(line) is not { } answer) continue;
                last = answer;
                progress?.Invoke(answer);
            }
        }
        async Task ReadErrorsAsync()
        {
            while (await process.StandardError.ReadLineAsync(cancellationToken) is { } line)
                if (line.Trim().Length > 0) error = line.Trim();
        }
        try
        {
            await Task.WhenAll(ReadAsync(), ReadErrorsAsync(), process.WaitForExitAsync(cancellationToken));
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException or TimeoutException) { }
            throw;
        }
        // Ended without a word: a crash.
        return last is { } said && (said.Result.Length > 0 || said.Ready is not null) ? said
            : new(null, string.Empty, PluginAnswer.Failed, error.Length > 0 ? error : "exit code " + process.ExitCode, string.Empty, null, string.Empty);
    }
}
