using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IntegratedModManager.UI.Tests;

// A small window a test starts as the overlay's target and closes again; keys sent to it go nowhere else.
internal sealed class TestTargetWindow : IDisposable
{
    public const string Title = "IMM overlay test target";
    private readonly Process _process;

    private TestTargetWindow(Process process) => _process = process;

    /// <summary>
    /// Opens the window; with <paramref name="keyLog"/>, each key it gets is written there, one per line. With
    /// <paramref name="picture"/>, it paints what that file names and repaints when the file changes: A is white on the
    /// left, B white at the top, the path of a picture that one, anything else a chequerboard. With <paramref name="client"/> its
    /// inside has that size. With <paramref name="hidePointer"/> the pointer is not
    /// shown over it, as in a game that turns the view with the mouse. <paramref name="program"/> is a copy of PowerShell with a
    /// game's name, for what looks at the game's process. With <paramref name="pullsPointer"/> it does with the pointer what
    /// Endfield does: once Alt was held, it is in the middle whenever Alt is up and once more when Alt is back, and F10 stops the
    /// window for a moment, as a reload does.
    /// </summary>
    public static TestTargetWindow Start(string? keyLog = null, string? picture = null, bool hidePointer = false, string? program = null, System.Drawing.Size? client = null, bool chords = false, bool pullsPointer = false)
    {
        string logKeys = keyLog is null ? string.Empty
            : $"$k = New-Object IO.StreamWriter (New-Object IO.FileStream ('{keyLog}', [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]'ReadWrite, Delete')); "
            + "$k.AutoFlush = $true; $f.KeyPreview = $true; $f.Add_KeyDown({ $k.WriteLine([string]$_.KeyCode) }); ";
        if (chords) logKeys = logKeys.Replace("[string]$_.KeyCode", "([string]$_.Modifiers + '/' + [string]$_.KeyCode)");
        // The synthetic Form has a system menu that eats the next chord after an Alt tap.
        // Leave the KeyDown log intact and suppress only the Forms menu on this game stand-in.
        if (chords) logKeys += "$f.Add_KeyDown({ if ($_.KeyCode -eq 'Menu') { $_.Handled = $true } }); $f.Add_KeyUp({ if ($_.KeyCode -eq 'Menu') { $_.Handled = $true } }); ";
        // F10 opens a plain window's menu, which then takes the next F10 for itself; a game has none.
        logKeys += "$f.KeyPreview = $true; $f.Add_KeyDown({ if ($_.KeyCode -eq 'F10') { $_.Handled = $true } }); $f.Add_KeyUp({ if ($_.KeyCode -eq 'F10') { $_.Handled = $true } }); ";
        string paint = picture is null ? string.Empty
            : $"$script:p = ''; $t = New-Object System.Windows.Forms.Timer; $t.Interval = 100; "
            + $"$t.Add_Tick({{ $n = ([string](Get-Content -LiteralPath '{picture}' -Raw -ErrorAction SilentlyContinue)).Trim(); if ($n -and $n -ne $script:p) {{ $script:p = $n; $f.Invalidate() }} }}); $t.Start(); "
            + "$f.Add_Paint({ $g = $_.Graphics; $w = $f.ClientSize.Width; $h = $f.ClientSize.Height; $k = [System.Drawing.Brushes]::Black; $l = [System.Drawing.Brushes]::White; "
            + "$x = [int]($w / 2); $y = [int]($h / 2); $g.FillRectangle($k, 0, 0, $w, $h); "
            + "if ($script:p -eq 'A') { $g.FillRectangle($l, 0, 0, $x, $h) } elseif ($script:p -eq 'B') { $g.FillRectangle($l, 0, 0, $w, $y) } "
            + "elseif ($script:p.EndsWith('.png')) { $i = [System.Drawing.Image]::FromFile($script:p); $g.DrawImage($i, 0, 0, $w, $h); $i.Dispose() } "
            + "else { $g.FillRectangle($l, 0, 0, $x, $y); $g.FillRectangle($l, $x, $y, $w, $h) } }); ";
        string inside = client is { } size ? $"$f.ClientSize = New-Object System.Drawing.Size({size.Width}, {size.Height}); " : string.Empty;
        string pointer = hidePointer ? "[System.Windows.Forms.Cursor]::Hide(); " : string.Empty;
        string pull = !pullsPointer ? string.Empty
            : "$f.Add_KeyDown({ if ($_.KeyCode -eq 'F10') { Start-Sleep -Milliseconds 400 } }); $script:held = 0; $script:last = 0; "
            + "$m = New-Object System.Windows.Forms.Timer; $m.Interval = 10; $m.Add_Tick({ $alt = ([System.Windows.Forms.Control]::ModifierKeys -band [System.Windows.Forms.Keys]::Alt) -ne 0; "
            + "if ($alt) { $script:held = 1 }; if ($script:held -and (-not $alt -or $script:last) -and [System.Windows.Forms.Form]::ActiveForm) { "
            + "[System.Windows.Forms.Cursor]::Position = $f.PointToScreen((New-Object System.Drawing.Point([int]($f.ClientSize.Width / 2), [int]($f.ClientSize.Height / 2)))) }; "
            + "$script:last = -not $alt }); $m.Start(); ";
        string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.Form; "
            + $"$f.Text = '{Title}'; $f.Width = 360; $f.Height = 240; {inside}{logKeys}{paint}{pointer}{pull}[System.Windows.Forms.Application]::Run($f)";
        var process = Process.Start(new ProcessStartInfo(program ?? "powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{script}\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        var window = new TestTargetWindow(process);
        var watch = Stopwatch.StartNew();
        while (FindWindowW(null, Title) == 0)
        {
            if (watch.ElapsedMilliseconds > 20000) { window.Dispose(); throw new TimeoutException("The test target window did not open."); }
            Thread.Sleep(200);
        }
        return window;
    }

    /// <summary>The keys written there so far, also while the window writes the next one.</summary>
    public static string[] KeysIn(string keyLog)
    {
        if (!File.Exists(keyLog)) return [];
        using var reader = new StreamReader(new FileStream(keyLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Puts the window there and brings it to the front with a click on its title.</summary>
    public static void BringToFront(int x, int y)
    {
        nint window = FindWindowW(null, Title);
        // Above every other window for the click: only the program in front may put a window above its own, so where the main
        // window fills the screen (as on the build server) the click would land on that instead.
        SetWindowPos(window, -1, x, y, 0, 0, 0x0001 | 0x0010);
        Thread.Sleep(150);
        FlaUI.Core.Input.Mouse.Click(new System.Drawing.Point(x + 90, y + 14));
        Thread.Sleep(150);
        SetWindowPos(window, -2, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    /// <summary>Where it is on the screen. It opens larger where Windows scales the display.</summary>
    public static System.Drawing.Rectangle Bounds
        => GetWindowRect(FindWindowW(null, Title), out System.Drawing.Rectangle box) ? System.Drawing.Rectangle.FromLTRB(box.X, box.Y, box.Width, box.Height) : default;

    public static bool IsInFront => GetForegroundWindow() == FindWindowW(null, Title);

    /// <summary>The window in front: its title, class and process, for a failed test's message.</summary>
    public static string InFront()
    {
        nint window = GetForegroundWindow();
        var title = new System.Text.StringBuilder(200);
        var kind = new System.Text.StringBuilder(200);
        GetWindowTextW(window, title, title.Capacity);
        GetClassNameW(window, kind, kind.Capacity);
        GetWindowThreadProcessId(window, out uint id);
        string process;
        try { using var owner = Process.GetProcessById((int)id); process = owner.ProcessName; }
        catch (ArgumentException) { process = "gone"; }
        return $"'{title}' ({kind}, {process})";
    }

    public void Dispose()
    {
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        _process.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? className, string title);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    // Gives left, top, right and bottom, in this order.
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out System.Drawing.Rectangle box);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint window, System.Text.StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, System.Text.StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
}
