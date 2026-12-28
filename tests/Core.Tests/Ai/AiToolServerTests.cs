using System.Text.Json;
using IntegratedModManager.Core.Ai;

namespace IntegratedModManager.Core.Tests.Ai;

public sealed class AiToolServerTests
{
    private static async Task<JsonElement[]> SayAsync(Func<string, string, CancellationToken, Task<AiToolAnswer>> call, params string[] lines)
    {
        var output = new StringWriter();
        // The input stays open until every call was answered, as a program's does.
        await AiToolServer.RunAsync(new StringReader(string.Join('\n', lines)), output, "5.1.0", call, CancellationToken.None);
        return [.. output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonDocument.Parse(line).RootElement)];
    }

    [Fact]
    public async Task ItIntroducesItselfListsItsToolsAndHandsCallsOn()
    {
        var asked = new List<string>();
        JsonElement[] said = await SayAsync((tool, arguments, _) => { asked.Add(tool + arguments); return Task.FromResult(AiToolAnswer.Of(new { mod = "诀" })); },
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26"}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":"two","method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"list_mods","arguments":{"kind":"eff"}}}""");
        Assert.Equal(3, said.Length);
        Assert.Equal("2025-03-26", said[0].GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal("two", said[1].GetProperty("id").GetString());
        Assert.Equal(AiToolServer.ToolNames, said[1].GetProperty("result").GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()!));
        Assert.Equal(["""list_mods{"kind":"eff"}"""], asked);
        Assert.False(said[2].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal("""{"mod":"诀"}""", said[2].GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task WhatItDoesNotKnowIsAnErrorAndDoesNotEndIt()
    {
        JsonElement[] said = await SayAsync((_, _, _) => throw new InvalidOperationException("not to be called"),
            "no json", "[1]", """{"id":1,"method":"tools/call","params":{"name":"delete_everything"}}""", """{"id":2,"method":"resources/list"}""", """{"id":3,"method":"ping"}""");
        Assert.Equal([-32700, -32700, -32602, -32601], said.Take(4).Select(line => line.GetProperty("error").GetProperty("code").GetInt32()));
        Assert.True(said[4].TryGetProperty("result", out _));
    }

    [Fact]
    public async Task ACallReachesTheAppThroughThePipeAndAMissingAppIsSaid()
    {
        string name = AiToolPipe.NameFor(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var stop = new CancellationTokenSource();
        Task serving = AiToolPipe.ServeAsync(name, (tool, arguments, _) => Task.FromResult(new AiToolAnswer(tool + " " + arguments.GetProperty("mod").GetString(), tool == "bad")), stop.Token);
        AiToolAnswer[] answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(number => AiToolPipe.CallAsync(name, number == 5 ? "bad" : "good", $$"""{"mod":"外套 {{number}}"}""", CancellationToken.None)));
        for (int number = 0; number < answers.Length; number++) Assert.Equal(new AiToolAnswer((number == 5 ? "bad" : "good") + " 外套 " + number, number == 5), answers[number]);
        await stop.CancelAsync();
        await serving.WaitAsync(TimeSpan.FromSeconds(5));
        AiToolAnswer none = await AiToolPipe.CallAsync(name, "good", "{}", CancellationToken.None);
        Assert.True(none.IsError);
        Assert.Contains("start it", none.Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACallThatGoesWrongIsAnsweredAndTheNextOnesStillAre()
    {
        string name = AiToolPipe.NameFor(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        using var stop = new CancellationTokenSource();
        Task serving = AiToolPipe.ServeAsync(name, (tool, _, _) => tool == "bad" ? throw new InvalidOperationException() : Task.FromResult(new AiToolAnswer("ok")), stop.Token);
        // More than there are connections.
        for (int number = 0; number < 10; number++) Assert.Contains("InvalidOperationException", (await AiToolPipe.CallAsync(name, "bad", "{}", CancellationToken.None)).Json, StringComparison.Ordinal);
        Assert.Equal("ok", (await AiToolPipe.CallAsync(name, "good", "{}", CancellationToken.None)).Json);
        await stop.CancelAsync();
        await serving.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void BeforeAnUpdateTheToolProgramsAreAskedToEnd()
    {
        string name = AiToolPipe.NameFor(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        AiToolPipe.AskToEnd(name);
        using var ended = new CountdownEvent(2);
        using (AiToolPipe.WhenAskedToEnd(name, () => ended.Signal()))
        using (AiToolPipe.WhenAskedToEnd(name, () => ended.Signal()))
        {
            Assert.False(ended.Wait(100));
            AiToolPipe.AskToEnd(name);
            Assert.True(ended.Wait(TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public void TheUsersFolderIsLeftOutAndTheEndOfALongTextKept()
    {
        Assert.Equal(@"%USERPROFILE%\Mods and %USERPROFILE%/x", AiToolServer.Clean(@"c:\users\Someone\Mods and C:/Users/someone/x", @"C:\Users\someone"));
        Assert.Equal("…end", AiToolServer.Clean("a long start, end", string.Empty, 3));
    }
}
