using System.Runtime.InteropServices;
using IntegratedModManager.Core.Ai;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Infrastructure;
using IntegratedModManager.Core.Shortcuts;
using IntegratedModManager.EndfieldLaunch;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ModFolderCopier.WinUI;

// Replaces the XAML-generated entry point (DISABLE_XAML_GENERATED_MAIN in the project)
// so a second launch from the same install directory activates the running window
// instead of starting another process that would write the same config, caches,
// SQLite index and download journal concurrently.
public static class Program
{
    private const uint CoWaitDefault = 0;
    private const uint RedirectTimeoutMilliseconds = 10_000;

    [STAThread]
    private static int Main(string[] args)
    {
        // Endfield launch requests run without any window, before XAML starts and without
        // taking the single-instance key, so they never interfere with the open manager.
        if (LaunchCommand.IsLaunchCommand(args))
        {
            return LaunchCommand.Run(args, EndfieldLaunchDataDirectory, Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ModFolderCopier.WinUI.exe"));
        }

        // The check of EFF Mods in a process of its own; like a launch request it shows no window.
        if (args.Length > 0 && args[0] == EffTools.CheckVerb) return EffTools.RunCheck(args);

        // The tools for an AI assistant: started by its program, without a window, and answered by the app that runs.
        if (args.Length > 0 && args[0] == AiToolServer.Verb) return RunAiTools();

        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        WaitForRestartedInstance(args);

        if (TryRedirectToRunningInstance())
        {
            return 0;
        }

        // Only once no other window of this copy runs: a second start brings that one forward and asks nothing.
        if (StartsAsAdministrator(args)) return 0;

        Application.Start(callbackParams =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }

    private static int RunAiTools()
    {
        var encoding = new System.Text.UTF8Encoding(false);
        using var input = new StreamReader(Console.OpenStandardInput(), encoding);
        using var output = new StreamWriter(Console.OpenStandardOutput(), encoding);
        string pipe = AiToolPipe.NameFor(AppContext.BaseDirectory);
        using IDisposable ending = AiToolPipe.WhenAskedToEnd(pipe, () => Environment.Exit(0));
        AiToolServer.RunAsync(input, output, typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0", (tool, arguments, stop) => AiToolPipe.CallAsync(pipe, tool, arguments, stop)).GetAwaiter().GetResult();
        return 0;
    }

    // Restore metadata lives with the other recovery data the updater and packager preserve.
    internal static string EndfieldLaunchDataDirectory => Path.Combine(AppContext.BaseDirectory, "backups", "endfield-launch");

    internal const string RestartAfterArgument = "--restart-after";

    // The user's choice in Settings. When Windows does not give the rights, the app opens without them.
    private static bool StartsAsAdministrator(string[] args)
    {
        if (!StartupElevation.IsNeeded(StartupElevation.IsChosen(Path.Combine(AppContext.BaseDirectory, "beta-shell.json")),
            ShortcutPrivilegePolicy.IsElevated(ShortcutProcessSecurity.Current.Integrity), args.Contains(RestartAfterArgument),
            Environment.GetEnvironmentVariable("IMM_UPDATE_TRIAL") is { Length: > 0 })) return false;
        // Windows shows its question only in the taskbar while the program that asks has no window in front.
        nint window = CreateWindowEx(0x80, "STATIC", null, 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
        try
        {
            if (window != 0)
            {
                ShowWindow(window, 5);
                SetForegroundWindow(window);
            }
            RestartElevated();
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled) { return false; }
        catch (Exception ex)
        {
            WriteStartupNote("Start as administrator failed", ex);
            return false;
        }
        finally { if (window != 0) DestroyWindow(window); }
    }

    internal const int ErrorCancelled = 1223;

    /// <summary>
    /// Starts the app as administrator; it waits for this process to end before it takes the single-instance key. Throws
    /// <see cref="ErrorCancelled"/> when the user declined.
    /// </summary>
    internal static void RestartElevated()
        => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(EndfieldBridgeService.LaunchExecutablePath, $"{RestartAfterArgument} {Environment.ProcessId}")
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory
        })?.Dispose();

    // A restart (for example, elevating for the shortcut panel) must not be redirected
    // back to the instance that is still shutting down and saving its config.
    private static void WaitForRestartedInstance(string[] args)
    {
        int index = Array.IndexOf(args, RestartAfterArgument);
        if (index < 0 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out int pid)) return;
        try
        {
            using var previous = System.Diagnostics.Process.GetProcessById(pid);
            if (!previous.WaitForExit(30_000)) WriteStartupNote("Restart wait timed out", new TimeoutException($"Process {pid} still running."));
        }
        catch (ArgumentException) { /* Already exited. */ }
        catch (Exception ex) { WriteStartupNote("Restart wait failed", ex); }
    }

    private static bool TryRedirectToRunningInstance()
    {
        AppInstance keyInstance;
        AppActivationArguments activation;
        try
        {
            activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            keyInstance = AppInstance.FindOrRegisterForKey(
                SingleInstancePolicy.CreateInstanceKey(AppContext.BaseDirectory));
        }
        catch (Exception ex)
        {
            // Never block startup because instance registration is unavailable.
            WriteStartupNote("Single-instance registration unavailable", ex);
            return false;
        }

        if (keyInstance.IsCurrent)
        {
            keyInstance.Activated += (_, _) => App.Instance?.OnExternalActivation();
            return false;
        }

        try
        {
            // This process was started by the user, so it may hand foreground rights to
            // the running instance; otherwise Windows only flashes its taskbar button.
            AllowSetForegroundWindow(keyInstance.ProcessId);
            // The handle is intentionally not closed: after a timeout the worker may still
            // signal it, and this process exits immediately afterwards anyway.
            nint redirected = CreateEvent(0, bManualReset: true, bInitialState: false, null);
            if (redirected == 0)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }

            _ = Task.Run(() =>
            {
                try
                {
                    keyInstance.RedirectActivationToAsync(activation).AsTask().Wait();
                }
                catch (Exception ex)
                {
                    WriteStartupNote("Redirect to running instance failed", ex);
                }
                finally
                {
                    SetEvent(redirected);
                }
            });
            // The STA thread must keep pumping COM while it waits for the redirect.
            _ = CoWaitForMultipleObjects(CoWaitDefault, RedirectTimeoutMilliseconds, 1, [redirected], out _);
        }
        catch (Exception ex)
        {
            WriteStartupNote("Redirect to running instance failed", ex);
        }

        // Even when the redirect could not be confirmed, another instance owns this
        // install directory: starting a second writer is the outcome to avoid.
        return true;
    }

    private static void WriteStartupNote(string operation, Exception exception)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "startup.log");
            File.AppendAllText(path,
                $"{DateTimeOffset.Now:O} {operation}: {exception.GetType().Name} (0x{exception.HResult:X8}) {exception.Message}{Environment.NewLine}");
        }
        catch
        {
            // Startup diagnostics must not change startup behaviour.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string? title, uint style, int x, int y, int width, int height,
        nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateEvent(nint lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetEvent(nint hEvent);

    [DllImport("ole32.dll")]
    private static extern uint CoWaitForMultipleObjects(uint dwFlags, uint dwMilliseconds, uint nHandles, nint[] pHandles, out uint dwIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);
}
