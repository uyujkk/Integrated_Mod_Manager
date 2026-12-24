// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Integrated Mod Manager contributors.
using System.Diagnostics;

namespace IntegratedModManager.EndfieldLaunch.Tests;

// An XXMI whose process outlived its window could not be closed by the user and stopped every new start.
public sealed class XxmiLeftoverTests : IDisposable
{
    private readonly LaunchFixture _fixture = new();
    private readonly List<LaunchText> _log = [];
    private readonly List<Process> _started = [];

    public void Dispose()
    {
        foreach (Process process in _started)
        {
            if (!process.HasExited) process.Kill();
            process.WaitForExit(5000);
            process.Dispose();
        }

        _fixture.Dispose();
    }

    // Stands for XXMI: a console program under its name, without a window, that waits for input.
    private (Process Process, XxmiLeftover Leftover) StartWithoutWindow()
    {
        string path = Path.Combine(_fixture.Root, XxmiLeftover.ProcessName + ".exe");
        if (!File.Exists(path)) File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), path);
        Process process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        _started.Add(process);
        return (process, new XxmiLeftover(process.Id, process.StartTime.ToUniversalTime()));
    }

    [Theory]
    [InlineData(false, 31, true)]
    [InlineData(false, 29, false)]
    [InlineData(true, 3600, false)]
    public void OnlyAnXxmiWithoutAWindowThatHadTimeToStartIsLeftOver(bool hasWindow, int secondsAgo, bool expected)
    {
        DateTime now = DateTime.UtcNow;
        var process = new XxmiLeftover(1, now.AddSeconds(-secondsAgo));

        Assert.Equal(expected ? [process] : [], XxmiLeftover.Choose([(process, hasWindow)], now));
        // Another one with a window is the one in use: nothing is offered then.
        Assert.Empty(XxmiLeftover.Choose([(process, hasWindow), (new XxmiLeftover(2, now.AddHours(-1)), true)], now));
        Assert.Empty(XxmiLeftover.Choose([], now));
    }

    [Fact]
    public void EndStopsOnlyThisVeryProcess()
    {
        (Process process, XxmiLeftover leftover) = StartWithoutWindow();
        // The id was given to another program since: nothing is ended.
        Assert.True((leftover with { StartedAtUtc = leftover.StartedAtUtc.AddMinutes(-5) }).End());
        // Another program, whatever its start time.
        using Process self = Process.GetCurrentProcess();
        Assert.True(new XxmiLeftover(self.Id, self.StartTime.ToUniversalTime()).End());
        Assert.False(process.HasExited);
        Assert.True(leftover.IsRunning());

        Assert.True(leftover.End());

        Assert.True(process.WaitForExit(5000));
        Assert.False(leftover.IsRunning());
        Assert.True(leftover.End());
    }

    [Fact]
    public void TheElevatedCommandEndsTheNamedProcesses()
    {
        (Process first, XxmiLeftover one) = StartWithoutWindow();
        (Process second, XxmiLeftover two) = StartWithoutWindow();
        string[] arguments = LaunchCommand.EndXxmiArguments([one, two]).Split(' ');
        Assert.True(LaunchCommand.IsLaunchCommand(arguments));

        Assert.Equal(0, LaunchCommand.Run(arguments, _fixture.Store.DataDirectory, _fixture.ManagerExecutable));

        Assert.True(first.WaitForExit(5000) && second.WaitForExit(5000));
        // It is no launch: the last launch's status is left alone.
        Assert.Null(_fixture.Store.ReadStatus());
    }

    [Theory]
    [InlineData]
    [InlineData("4")]
    [InlineData("4:x")]
    [InlineData("-4:5")]
    [InlineData("4:9223372036854775807")]
    public void TheElevatedCommandRefusesWhatItCannotRead(params string[] rest) =>
        Assert.Equal(1, LaunchCommand.Run([LaunchCommand.EndXxmiVerb, .. rest], _fixture.Store.DataDirectory, _fixture.ManagerExecutable));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALaunchFirstEndsWhatTheUserAgreedTo(bool ends)
    {
        LaunchProfile profile = _fixture.CreateXxmi("{\"Importers\":{\"EFMI\":{\"Importer\":{\"xxmi_dll_inject_mode\":\"DIRECT\"}}}}");
        var integration = new XxmiIntegration(_fixture.ManagerExecutable, _fixture.Store, _ => false);
        integration.Apply(profile);
        var leftover = new XxmiLeftover(4, new DateTime(2026, 12, 24, 5, 33, 23, DateTimeKind.Utc));
        profile.EndFirst = [leftover];
        // As the elevated launch process gets it.
        _fixture.Store.SaveProfile(profile);
        profile = _fixture.Store.LoadProfile();
        var asked = new List<XxmiLeftover>();
        bool runs = true;
        var launcher = new EndfieldLauncher(_fixture.Store, _log.Add, name => runs && name == XxmiLeftover.ProcessName, item =>
        {
            asked.Add(item);
            runs = !ends;
            return ends;
        });

        Exception stopped = Assert.ThrowsAny<Exception>(() => launcher.LaunchThroughXxmi(profile, integration));

        Assert.Equal([leftover], asked);
        // Ended, the launch goes on to start XXMI, here a file that is no program; otherwise it says what to do.
        if (ends) Assert.IsNotType<EndfieldLaunchException>(stopped);
        else Assert.Contains("任务管理器", Assert.IsType<EndfieldLaunchException>(stopped).Text.Zh);
    }

    [Fact]
    public void WithoutALeftoverTheProfileSaysNothingOfIt()
    {
        _fixture.Store.SaveProfile(new LaunchProfile { Game = _fixture.Game });
        Assert.DoesNotContain(nameof(LaunchProfile.EndFirst), File.ReadAllText(_fixture.Store.ProfilePath));
        Assert.Null(_fixture.Store.LoadProfile().EndFirst);
    }
}
