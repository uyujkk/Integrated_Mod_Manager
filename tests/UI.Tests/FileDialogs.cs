using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace IntegratedModManager.UI.Tests;

/// <summary>The system's file and folder dialogs, which the app opens for picking a path.</summary>
internal static class FileDialogs
{
    // The system's file dialog (IFileOpenDialog) the app opens for a folder or a file: the path goes into its name box.
    // The app shows it modally inside the click's handler. An automation Invoke would stay in progress until the dialog
    // closes and block every automation call to the app, so the button gets a real mouse click.
    public static void Choose(AppSession app, AutomationElement button, string path)
    {
        uint process = (uint)app.MainWindow.Properties.ProcessId.Value;
        app.MainWindow.SetForeground();
        AppSession.ScrollIntoView(button);
        WaitUntilSettled(button);
        button.Click();
        AutomationElement? dialog = null;
        // The first system dialog on a fresh CI machine can take much longer to open than later ones. A picture of the
        // screen is kept when it never opens, since the app's window does not answer automation from here on.
        WaitUntil(() => (dialog = FileDialog(app, process)) is not null, "the file dialog", seconds: 30,
            onTimeout: () => CaptureScreen("file-dialog-did-not-open"));
        Thread.Sleep(800);
        AutomationElement Box() => AppSession.FindIn(dialog!, cf => cf.ByAutomationId("1152").And(cf.ByControlType(ControlType.Edit))
            .Or(cf.ByAutomationId("1148").And(cf.ByControlType(ControlType.Edit))), "the file name box");
        // Open is a split button in the file dialog and a plain button in the folder dialog.
        AutomationElement Open() => AppSession.FindIn(dialog!, cf => cf.ByAutomationId("1")
            .And(cf.ByControlType(ControlType.Button).Or(cf.ByControlType(ControlType.SplitButton))), "the open button");
        Box().Patterns.Value.Pattern.SetValue(path);
        Thread.Sleep(300);
        Open().Click();
        // A folder path typed into the folder dialog first opens that folder; choosing again (with the box empty) picks it.
        Thread.Sleep(1500);
        if (FileDialog(app, process) is not null)
        {
            try
            {
                Box().Patterns.Value.Pattern.SetValue(string.Empty);
                Thread.Sleep(300);
                Open().Click();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && FileDialog(app, process) is null)
            {
                // It had the path already and was only slow to close.
            }
        }
        WaitUntil(() => FileDialog(app, process) is null, "the file dialog closed");
    }

    // The dialog is a top-level window of the app. While it is open the app's own window does not answer UI Automation
    // (its UI thread is inside the click), so it is found by its window class instead.
    private static AutomationElement? FileDialog(AppSession app, uint process)
    {
        nint found = 0;
        EnumWindows((window, _) =>
        {
            var name = new System.Text.StringBuilder(64);
            if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out uint owner) != 0 && owner == process
                && GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "#32770")
            {
                found = window;
                return false;
            }
            return true;
        }, 0);
        return found == 0 ? null : app.Automation.FromHandle(found);
    }

    private delegate bool EnumWindowsProc(nint window, nint parameter);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetClassName(nint window, System.Text.StringBuilder name, int capacity);

    // A button in a dialog that is still opening moves while it animates, and a click on it then can be lost: wait until
    // it stays in one place (at most a few seconds; the click decides the rest).
    private static void WaitUntilSettled(AutomationElement button)
    {
        System.Drawing.Rectangle last = System.Drawing.Rectangle.Empty;
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 3000)
        {
            System.Drawing.Rectangle now = button.BoundingRectangle;
            if (!now.IsEmpty && now == last && button.IsEnabled) return;
            last = now;
            Thread.Sleep(200);
        }
    }

    private static void CaptureScreen(string name)
    {
        try
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "screenshots");
            Directory.CreateDirectory(folder);
            FlaUI.Core.Capturing.Capture.Screen().ToFile(Path.Combine(folder, $"{name}-{DateTime.UtcNow:HHmmss}.png"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception or ArgumentException)
        {
            // A picture is a convenience; it never decides a test.
        }
    }

    private static void WaitUntil(Func<bool> condition, string what, int seconds = 15, Action? onTimeout = null)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000)
            {
                onTimeout?.Invoke();
                throw new TimeoutException(what);
            }
            Thread.Sleep(100);
        }
    }
}
