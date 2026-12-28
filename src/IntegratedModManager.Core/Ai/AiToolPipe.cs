using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IntegratedModManager.Core.Ai;

/// <summary>
/// The way from <see cref="AiToolServer"/> to the running app: a named pipe of this computer that only the same user may
/// open. One call a connection, one line each way.
/// </summary>
public static class AiToolPipe
{
    private const int MostCharacters = 1024 * 1024, MostConnections = 8;

    private sealed record Call(string Tool, string Arguments);

    /// <summary>Its own for each copy of the app.</summary>
    public static string NameFor(string appFolder)
        => "IMM-AI-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder)).ToUpperInvariant())))[..24];

    /// <summary>
    /// Runs <paramref name="end"/> once the app asks its tool programs to end; dispose it to stop listening. They run the
    /// app's own file, which an update has to replace, for as long as the assistant's program is open.
    /// </summary>
    public static IDisposable WhenAskedToEnd(string name, Action end)
    {
        var asked = new EventWaitHandle(false, EventResetMode.ManualReset, EndName(name));
        RegisteredWaitHandle waiting = ThreadPool.RegisterWaitForSingleObject(asked, (_, _) => end(), null, Timeout.Infinite, executeOnlyOnce: true);
        return new Listening(asked, waiting);
    }

    /// <summary>Asks the tool programs that run to end.</summary>
    public static void AskToEnd(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(EndName(name), out EventWaitHandle? asked)) return;
        using (asked) asked.Set();
    }

    private static string EndName(string name) => @"Local\" + name + "-end";

    private sealed class Listening(EventWaitHandle asked, RegisteredWaitHandle waiting) : IDisposable
    {
        public void Dispose()
        {
            waiting.Unregister(null);
            asked.Dispose();
        }
    }

    /// <summary>Answers calls until it is stopped.</summary>
    public static Task ServeAsync(string name, Func<string, JsonElement, CancellationToken, Task<AiToolAnswer>> answer, CancellationToken stop)
        => Task.WhenAll(Enumerable.Range(0, MostConnections).Select(_ => ServeOneAsync(name, answer, stop)));

    private static async Task ServeOneAsync(string name, Func<string, JsonElement, CancellationToken, Task<AiToolAnswer>> answer, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, MostConnections, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop);
                AiToolAnswer said;
                try
                {
                    Call call = JsonSerializer.Deserialize<Call>(await ReadAsync(pipe, stop)) ?? throw new JsonException();
                    using JsonDocument arguments = JsonDocument.Parse(call.Arguments);
                    said = await answer(call.Tool, arguments.RootElement, stop);
                }
                catch (JsonException) { said = AiToolAnswer.Error("The call could not be read."); }
                // One call that goes wrong must not end this connection's turn for all later ones.
                catch (Exception ex) when (ex is not (OperationCanceledException or IOException)) { said = AiToolAnswer.Error("The Mod manager failed: " + ex.GetType().Name); }
                await WriteAsync(pipe, JsonSerializer.Serialize(said), stop);
                pipe.WaitForPipeDrain();
            }
            catch (OperationCanceledException) { return; }
            // The other side went away, or the pipe is taken for a moment.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { await Task.Delay(500, stop); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <summary>Hands one call to the running app.</summary>
    public static async Task<AiToolAnswer> CallAsync(string name, string tool, string arguments, CancellationToken stop)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(3000, stop);
            await WriteAsync(pipe, JsonSerializer.Serialize(new Call(tool, arguments)), stop);
            return JsonSerializer.Deserialize<AiToolAnswer>(await ReadAsync(pipe, stop)) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or JsonException)
        {
            return AiToolAnswer.Error("The Mod manager does not answer. Ask the user to start it and to turn on AI assistance on its Convert page.");
        }
        catch (UnauthorizedAccessException)
        {
            return AiToolAnswer.Error("The Mod manager runs with other rights than this program. Ask the user to start both the same way, without administrator rights.");
        }
    }

    private static async Task WriteAsync(Stream pipe, string text, CancellationToken stop)
    {
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(text + "\n"), stop);
        await pipe.FlushAsync(stop);
    }

    // A line and no more: neither side may fill the other's memory.
    private static async Task<string> ReadAsync(Stream pipe, CancellationToken stop)
    {
        using var all = new MemoryStream();
        byte[] part = new byte[8192];
        while (await pipe.ReadAsync(part, stop) is > 0 and var got)
        {
            int end = Array.IndexOf(part, (byte)'\n', 0, got);
            all.Write(part, 0, end >= 0 ? end : got);
            if (end >= 0) return Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
            if (all.Length > MostCharacters) throw new IOException("Too long");
        }
        throw new IOException("The other side ended.");
    }
}
