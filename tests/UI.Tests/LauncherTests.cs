using System.Diagnostics;

namespace IntegratedModManager.UI.Tests;

// Running the repository's launcher, written before stage J finish step 8a moves the launch code out of the window. The
// test repository has no launcher, is not an Endfield repository and names no XXMI importer, so nothing is started.
public sealed class LauncherTests
{
    // The workspace's toolbar button runs the launch, which only says that no launcher is set.
    [Fact]
    public void RunLauncher_WithoutALauncherSaysSoAndStartsNothing()
    {
        using AppSession app = AppSession.Configured((shell, _) => shell["CurrentPrimarySection"] = "repository").Start();
        AppSession.Invoke(app.Find("RunLauncherButton", TimeSpan.FromSeconds(10)));
        app.FindByName(app.Text("EndfieldBridge.LauncherNotSet"), TimeSpan.FromSeconds(10));
        app.FindByName(app.Text("EndfieldBridge.NoValidDefaultXXMIPathWas"));
        AppSession.Invoke(app.Find("CloseButton"));
        Assert.True(app.IsRunning);
        app.AssertNoErrors();
    }

    // The dashboard's quick action waits for a launcher.
    [Fact]
    public void Dashboard_RunLauncherIsOffWithoutALauncher()
    {
        using AppSession app = AppSession.Configured().Start();
        Assert.False(app.Find("DashboardRunLauncherButton", TimeSpan.FromSeconds(10)).IsEnabled);
        app.AssertNoErrors();
    }

    // XXMI's process can outlive its window: the user cannot see it, and a new start would do nothing. The launch says so
    // and ends it only when told to. A console program under XXMI's name, started without a window, stands for it.
    [Fact]
    public void RunLauncher_OffersToEndAnXxmiWithoutAWindow()
    {
        string launcher = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            launcher = Path.Combine(session.Root, "XXMI", "XXMI Launcher.exe");
            shell["CurrentPrimarySection"] = "repository";
            shell["Repositories"]![0]!["LauncherPath"] = launcher;
        });
        Directory.CreateDirectory(Path.GetDirectoryName(launcher)!);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), launcher);
        using Process leftover = Process.Start(new ProcessStartInfo(launcher) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
        var since = Stopwatch.StartNew();
        try
        {
            app.Start();
            // Younger than 30 seconds it may only be starting, and is not called left over.
            Thread.Sleep(TimeSpan.FromSeconds(Math.Max(0, 32 - since.Elapsed.TotalSeconds)));

            AppSession.Invoke(app.Find("RunLauncherButton", TimeSpan.FromSeconds(10)));
            app.FindByName(app.Text("XxmiLaunch.LeftoverTitle"), TimeSpan.FromSeconds(10));
            AppSession.Invoke(app.Find("CloseButton"));
            Thread.Sleep(1000);
            Assert.False(leftover.HasExited);
            Assert.Empty(Started(launcher, leftover.Id));

            AppSession.Invoke(app.Find("RunLauncherButton", TimeSpan.FromSeconds(10)));
            AppSession.Invoke(app.FindByName(app.Text("XxmiLaunch.EndAndStart"), TimeSpan.FromSeconds(10)));
            Assert.True(leftover.WaitForExit(10000));
            var watch = Stopwatch.StartNew();
            while (Started(launcher, leftover.Id).Count == 0)
            {
                if (watch.ElapsedMilliseconds > 10000) throw new TimeoutException("the launcher started again");
                Thread.Sleep(200);
            }
            app.AssertNoErrors();
        }
        finally
        {
            if (!leftover.HasExited) leftover.Kill();
            foreach (int id in Started(launcher, leftover.Id))
            {
                using Process process = Process.GetProcessById(id);
                process.Kill();
                process.WaitForExit(5000);
            }
        }
    }

    private static List<int> Started(string path, int except)
    {
        var found = new List<int>();
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
        {
            using (process)
            {
                if (process.Id != except && string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) found.Add(process.Id);
            }
        }
        return found;
    }
}
