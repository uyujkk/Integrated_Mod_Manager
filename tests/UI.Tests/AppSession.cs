using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace IntegratedModManager.UI.Tests;

/// <summary>
/// A private copy of the built application in a temporary folder, with the synthetic TestData beside it,
/// so a test never touches a real installation or another test's settings.
/// </summary>
public sealed class AppSession : IDisposable
{
    private static readonly Lazy<string> RepositoryRoot = new(FindRepositoryRoot);
    private static readonly Lazy<Dictionary<string, string>> ChineseText = new(() => LoadText("zh-CN"));
    // A first install picks Chinese on a Chinese system and English elsewhere, such as a CI runner.
    private static readonly Lazy<Dictionary<string, string>> FirstInstallText = new(() => LoadText(
        System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en-US"));
    private Lazy<Dictionary<string, string>> _text = ChineseText;
    // The app shows its what's-new dialog once per feature set; a configured session has seen it.
    private static readonly Lazy<string> WhatsNewFeatureSet = new(() => System.Text.RegularExpressions.Regex.Match(
        File.ReadAllText(Path.Combine(RepositoryRoot.Value, "src", "WinUI3", "MainWindow.WhatsNew.cs")), "WhatsNewFeatureSet = \"([^\"]+)\"").Groups[1].Value);
    // By default a window whose thread is busy for 2 seconds fails the query that reaches it first; a slow runner needs longer.
    private readonly UIA3Automation _automation = new() { ConnectionTimeout = TimeSpan.FromSeconds(20) };
    private Application? _application;

    // UI Automation gives screen positions in physical pixels. On a display scaled above 100 % a DPI-unaware test process
    // moves the cursor in scaled pixels instead, so a real click lands beside its target. Per-monitor awareness keeps the
    // two in step; at 100 % (as on the CI runners) nothing changes.
    // The CI runners have Windows' animations off, and a transition that failed for every user passed there: they are
    // turned on for this session only (nothing is saved), as they are on users' PCs.
    static AppSession()
    {
        SetProcessDpiAwarenessContext(-4);
        SystemParametersInfoW(0x1043 /* SPI_SETCLIENTAREAANIMATION */, 0, 1, 0);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, nint value, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(nint value);

    public string Root { get; }
    public string AppFolder => Path.Combine(Root, "WinUI3");
    public string TestData => Path.Combine(Root, "TestData");
    public Window MainWindow { get; private set; } = null!;
    public UIA3Automation Automation => _automation;

    private AppSession()
    {
        Root = Path.Combine(Path.GetTempPath(), "imm-ui-" + Guid.NewGuid().ToString("N")[..12]);
        CopyDirectory(Path.Combine(ApplicationSource(), "WinUI3"), AppFolder);
        CopyDirectory(Path.Combine(RepositoryRoot.Value, "tests", "TestData"), TestData);
    }

    /// <summary>A copy that has never run: the next start is a first install.</summary>
    public static AppSession FirstInstall() => new() { _text = FirstInstallText };

    /// <summary>A copy that already has settings, so no first-run dialog appears.</summary>
    public static AppSession Configured(Action<JsonObject, AppSession>? configure = null)
    {
        var session = new AppSession();
        string mods = Path.Combine(session.TestData, "ModRepository"), target = Path.Combine(session.TestData, "Loader", "Mods");
        var shell = new JsonObject
        {
            ["SelectedRepositoryId"] = "ui-repository",
            ["CurrentPrimarySection"] = "dashboard",
            ["CheckAppUpdatesOnStartup"] = false,
            ["WhatsNewSeenVersion"] = WhatsNewFeatureSet.Value,
            ["RepositoryGamesExplicit"] = true,
            ["ShortcutPanelHotkeyEnabled"] = true,
            ["ShortcutPanelHotkeyModifiers"] = 3,
            ["ShortcutPanelHotkeyKey"] = 0x78,
            // The one-time page hints are closed, so the pages lay out as before; DiscoverabilityTests opens them.
            // So is the overlay's offer of a wheel hotkey after several switches; OverlayTwoKeysTests takes it.
            ["ClosedPageHints"] = new JsonArray("repository", "online", "updates", "shortcuts", "overlay-wheel"),
            // Likewise the overlay's first-open tour; ShortcutActionTests takes it.
            ["OverlayGuideSeen"] = true,
            ["OverlayPage"] = "keys",
            ["Repositories"] = new JsonArray(new JsonObject
            {
                ["Id"] = "ui-repository", ["Name"] = "UI repository", ["SourcePath"] = mods, ["TargetPath"] = target,
                ["PersistentUserIniPath"] = Path.Combine(session.TestData, "Loader", "d3dx_user.ini"), ["OnlineSourceSite"] = "GameBanana"
            })
        };
        configure?.Invoke(shell, session);
        File.WriteAllText(Path.Combine(session.AppFolder, "beta-shell.json"), shell.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        // language=zh keeps the window text in step with ChineseText; the value is base64 like the app writes it.
        static string Encode(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
        File.WriteAllLines(Path.Combine(session.AppFolder, "config.ini"),
            [$"source_dir={Encode(mods)}", $"target_dir={Encode(target)}", "launcher_path=", $"theme={Encode("dark")}", $"language={Encode("zh")}"]);
        return session;
    }

    public AppSession Start()
    {
        _application = Application.Launch(new ProcessStartInfo(Path.Combine(AppFolder, "ModFolderCopier.WinUI.exe")) { WorkingDirectory = AppFolder });
        try
        {
            // The first start on a fresh runner can be slow enough that a single window lookup times out.
            MainWindow = Retry.WhileNull(() => _application.GetMainWindow(_automation, TimeSpan.FromSeconds(2)),
                TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(500), throwOnTimeout: true, ignoreException: true).Result!;
        }
        catch
        {
            // "using var app = ...Start()" never disposes a session whose Start threw. Close the app here, or it
            // keeps the global overlay hotkey and the later hotkey tests fail too.
            Dispose();
            throw;
        }
        BringForward();
        // Startup work (scans, the shell rendering) finishes after the window appears.
        Thread.Sleep(3000);
        return this;
    }

    // Another program's window can lie over the app's. While one that runs as administrator is the active window, Windows
    // drops every key press of the tests, and may refuse to make another window the active one. A click still does that, so
    // the window is put above the others, not kept there, and clicked on its empty title bar if asking was not enough.
    private void BringForward()
    {
        nint window = MainWindow.Properties.NativeWindowHandle.ValueOrDefault;
        if (window == 0 || !IsWindowVisible(window) || IsIconic(window)) return;
        const uint KeepPlaceAndSize = 0x0013;
        SetWindowPos(window, -1, 0, 0, 0, 0, KeepPlaceAndSize);
        SetWindowPos(window, -2, 0, 0, 0, 0, KeepPlaceAndSize);
        for (int attempt = 0; attempt < 5 && GetForegroundWindow() != window; attempt++)
        {
            MainWindow.Focus();
            Thread.Sleep(200);
        }
        if (GetForegroundWindow() == window) return;
        System.Drawing.Rectangle bounds = MainWindow.BoundingRectangle;
        var titleBar = new System.Drawing.Point(bounds.Left + bounds.Width / 4, bounds.Top + (int)(14 * GetDpiForWindow(window) / 96.0));
        // Only ever this window: what lies there may be another program's.
        const uint RootWindow = 2;
        if (GetAncestor(WindowFromPoint(titleBar), RootWindow) != window) return;
        Mouse.Click(titleBar);
        Thread.Sleep(300);
    }

    /// <summary>
    /// Closes the app the way a user does (so it saves its settings) and starts the same copy again, after
    /// <paramref name="whileClosed"/>.
    /// </summary>
    public AppSession Restart(Action? whileClosed = null)
    {
        if (_application is { HasExited: false })
        {
            using Process process = Process.GetProcessById(_application.ProcessId);
            _application.Close();
            if (!process.WaitForExit(15000)) throw new InvalidOperationException("The app did not close for the restart.");
            string[] crash = [.. Errors().Where(line => line.Contains("Unhandled", StringComparison.Ordinal))];
            Assert.True(crash.Length == 0, "The app ended with an error while closing:\n" + string.Join("\n", crash));
        }
        _application?.Dispose();
        _application = null;
        whileClosed?.Invoke();
        return Start();
    }

    public bool IsRunning => _application is { HasExited: false };

    /// <summary>For a failure's message: whether the app still runs, else how it ended and what it wrote last.</summary>
    public string Ending => _application is not { HasExited: true } ended ? "running"
        : $"ended with {ended.ExitCode:X8}: {string.Join(" | ", Errors().TakeLast(12))}";

    // Text in the language this session's app shows: Chinese once configured, the system's choice on a first install.
    public string Text(string key) => _text.Value.TryGetValue(key, out string? text) ? text : throw new KeyNotFoundException(key);

    // Text from another language file, for tests that switch the language.
    public static string TextIn(string language, string key) => LoadText(language)[key];

    public static IEnumerable<string> LanguageFiles() =>
        Directory.EnumerateFiles(Path.Combine(RepositoryRoot.Value, "src", "WinUI3", "Strings"), "*.json").Select(Path.GetFileNameWithoutExtension)!;

    public AutomationElement Find(string automationId, TimeSpan? timeout = null)
        => CaptureOnFailure(() => FindIn(MainWindow, cf => cf.ByAutomationId(automationId), automationId, timeout), automationId);

    public AutomationElement FindByName(string name, TimeSpan? timeout = null)
        => CaptureOnFailure(() => FindIn(MainWindow, cf => cf.ByName(name), name, timeout), name);

    private int _searchPresses;

    // A lookup that times out leaves a picture of the window (screenshots\NotFound-*.png, kept with the CI test results).
    private AutomationElement CaptureOnFailure(Func<AutomationElement> find, string what)
    {
        try
        {
            return find();
        }
        catch (InvalidOperationException ex)
        {
            string name = new(what.Select(c => char.IsLetterOrDigit(c) ? c : '_').Take(60).ToArray());
            Capture($"NotFound-{name}-{DateTime.Now:HHmmss}");
            if (_searchPresses > 1) throw new InvalidOperationException($"{ex.Message} (Ctrl+K was pressed {_searchPresses} times)", ex);
            throw;
        }
    }

    /// <summary>
    /// Opens the search with Ctrl+K and returns its search box. Right after the window appears the key press sometimes
    /// arrives before the window has the keyboard, so it is pressed again (with the window focused) if nothing opened. When
    /// the first press was only slow to show, the second one closes the search: after a second press it has to stay open.
    /// </summary>
    public AutomationElement OpenSearch()
    {
        string placeholder = Text("CommandPalette.Placeholder");
        for (_searchPresses = 1; ; _searchPresses++)
        {
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_K);
            try
            {
                AutomationElement box = FindIn(MainWindow, cf => cf.ByName(placeholder), placeholder, TimeSpan.FromSeconds(3));
                if (_searchPresses == 1) return box;
                // Nothing asks the window anything meanwhile, so that it gets to the keys it still has waiting.
                Thread.Sleep(1500);
                return FindIn(MainWindow, cf => cf.ByName(placeholder), placeholder, TimeSpan.FromSeconds(1));
            }
            catch (InvalidOperationException) when (_searchPresses < 4)
            {
                BringForward();
                Thread.Sleep(300);
            }
        }
    }

    /// <summary>Whether the element is in the automation tree now; collapsed elements are not.</summary>
    public bool Shows(string automationId) => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is not null;

    /// <summary>
    /// Sets the main window's outer size, so a test can pick a layout breakpoint. The size is what it is at 100 % scaling, as
    /// the layout counts; on a scaled screen the window gets as many more pixels, as far as the screen has room.
    /// </summary>
    public void Resize(int width, int height)
    {
        if (MainWindow.Patterns.Window.Pattern.WindowVisualState.Value != FlaUI.Core.Definitions.WindowVisualState.Normal)
            MainWindow.Patterns.Window.Pattern.SetWindowVisualState(FlaUI.Core.Definitions.WindowVisualState.Normal);
        MainWindow.Patterns.Transform.Pattern.Move(20, 20);
        double scale = GetDpiForWindow(MainWindow.Properties.NativeWindowHandle.Value) / 96.0;
        if (scale > 1 && SystemParametersInfoW(0x0030, 0, out WorkArea work, 0))
        {
            width = Math.Max(width, Math.Min((int)(width * scale), work.Right - work.Left - 20));
            height = Math.Max(height, Math.Min((int)(height * scale), work.Bottom - work.Top - 20));
        }
        MainWindow.Patterns.Transform.Pattern.Resize(width, height);
        Thread.Sleep(1200);
    }

    private struct WorkArea { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint WindowFromPoint(System.Drawing.Point point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, out WorkArea value, uint change);

    public static AutomationElement FindIn(AutomationElement parent, Func<FlaUI.Core.Conditions.ConditionFactory, FlaUI.Core.Conditions.ConditionBase> condition,
        string description, TimeSpan? timeout = null)
        => Retry.WhileNull(() => parent.FindFirstDescendant(condition), timeout ?? TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(250),
                ignoreException: true).Result
            ?? throw new InvalidOperationException("Not found: " + description);

    /// <summary>
    /// Windows of this application other than the main one, such as the overlay. Null when none matches, and also
    /// when listing the desktop's windows timed out (UI Automation asks every top-level window, and on a busy test
    /// machine one may answer late): callers poll, so the next try lists them again.
    /// </summary>
    public Window? FindWindow(Func<Window, bool> match)
    {
        try
        {
            return _application?.GetAllTopLevelWindows(_automation)
                .FirstOrDefault(window => window.Properties.ProcessId.ValueOrDefault == _application.ProcessId && match(window));
        }
        catch (System.Runtime.InteropServices.COMException ex) when (ex.HResult == unchecked((int)0x800705B4))
        {
            return null;
        }
    }

    /// <summary>
    /// Opens a folded section: an Expander, or a Toolkit SettingsExpander, whose expand pattern is on the
    /// Expander inside it. Folded content is not in the automation tree until it is open.
    /// </summary>
    public void Expand(string automationId)
    {
        AutomationElement target = ExpandTarget(Find(automationId), automationId);
        if (target.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value != FlaUI.Core.Definitions.ExpandCollapseState.Expanded)
            target.Patterns.ExpandCollapse.Pattern.Expand();
        Thread.Sleep(600);
    }

    /// <summary>Folds a section opened with <see cref="Expand"/>.</summary>
    public void Collapse(string automationId)
    {
        AutomationElement target = ExpandTarget(Find(automationId), automationId);
        if (target.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value != FlaUI.Core.Definitions.ExpandCollapseState.Collapsed)
            target.Patterns.ExpandCollapse.Pattern.Collapse();
        Thread.Sleep(600);
    }

    public static FlaUI.Core.Definitions.ExpandCollapseState ExpandState(AutomationElement element)
        => ExpandTarget(element, element.Properties.AutomationId.ValueOrDefault ?? "element").Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value;

    /// <summary>Scrolls the element (with an open section, its content) into the visible part of its page.</summary>
    public static void ScrollIntoView(AutomationElement element)
    {
        AutomationElement target = element.Patterns.ExpandCollapse.IsSupported || !element.Patterns.ScrollItem.IsSupported
            ? element
            : element.FindFirstDescendant(cf => cf.ByClassName("Microsoft.UI.Xaml.Controls.Expander")) ?? element;
        if (target.Patterns.ScrollItem.IsSupported) target.Patterns.ScrollItem.Pattern.ScrollIntoView();
        Thread.Sleep(600);
    }

    // The element with the expand pattern: itself, or for a Toolkit SettingsExpander the Expander inside it.
    private static AutomationElement ExpandTarget(AutomationElement element, string description)
        => element.Patterns.ExpandCollapse.IsSupported
            ? element
            : element.FindFirstDescendant(cf => cf.ByClassName("Microsoft.UI.Xaml.Controls.Expander"))
                ?? throw new InvalidOperationException(description + " has nothing to expand");

    /// <summary>Shows one of the overlay's pages (OV-03): "OverlayModsTab", "OverlayPresetsTab" or "OverlayKeysTab".</summary>
    public static void ShowOverlayPage(AutomationElement overlay, string tab)
    {
        AutomationElement item = FindIn(overlay, cf => cf.ByAutomationId(tab), tab);
        if (item.Patterns.SelectionItem.IsSupported) item.Patterns.SelectionItem.Pattern.Select();
        else item.Click();
        Thread.Sleep(600);
    }

    /// <summary>Picks an entry of the EFF or EFMI menu in the workspace's toolbar.</summary>
    public void InvokeLoaderMenu(string entry)
    {
        Invoke(Find("LoaderMenuButton", TimeSpan.FromSeconds(10)));
        Invoke(Find("LoaderMenu" + entry, TimeSpan.FromSeconds(10)));
    }

    public static void Invoke(AutomationElement element)
    {
        if (element.Patterns.Invoke.IsSupported) element.Patterns.Invoke.Pattern.Invoke();
        else if (element.Patterns.Toggle.IsSupported) element.Patterns.Toggle.Pattern.Toggle();
        else if (element.Patterns.SelectionItem.IsSupported) element.Patterns.SelectionItem.Pattern.Select();
        else element.Click();
        Thread.Sleep(600);
    }

    /// <summary>
    /// Clicks an element with the mouse, finding it again for a few seconds while it cannot be clicked: the panel lays itself
    /// out again after a change, and another window may pass over it. What is in its place is said when that does not end.
    /// </summary>
    public static void ClickWhenReachable(Func<AutomationElement?> find, string what)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            AutomationElement? element = find();
            try
            {
                if (element is not null)
                {
                    element.Click();
                    return;
                }
            }
            catch (FlaUI.Core.Exceptions.NoClickablePointException) when (watch.Elapsed < TimeSpan.FromSeconds(5)) { }
            catch (FlaUI.Core.Exceptions.NoClickablePointException ex)
            {
                System.Drawing.Rectangle place = element!.BoundingRectangle;
                AutomationElement? over = element.Automation.FromPoint(new System.Drawing.Point(place.X + place.Width / 2, place.Y + place.Height / 2));
                throw new InvalidOperationException($"{what} at {place} cannot be clicked; there is '{over?.Properties.Name.ValueOrDefault}' "
                    + $"({over?.Properties.ClassName.ValueOrDefault}, process {over?.Properties.ProcessId.ValueOrDefault}).", ex);
            }
            if (element is null && watch.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException(what + " was not found.");
            Thread.Sleep(250);
        }
    }

    /// <summary>
    /// Finds an element by name and invokes it, finding it again while it can't be clicked. A character in the list is
    /// only text to UI Automation, so it gets a mouse click; right after a start the startup scan may be refilling the
    /// list, and the text found a moment ago can be off the screen (NoClickablePointException) or gone.
    /// </summary>
    public void InvokeByName(string name, TimeSpan? timeout = null)
    {
        TimeSpan limit = timeout ?? TimeSpan.FromSeconds(10);
        var watch = Stopwatch.StartNew();
        while (true)
        {
            AutomationElement element = FindByName(name, limit);
            try
            {
                Invoke(element);
                return;
            }
            catch (Exception ex) when ((ex is FlaUI.Core.Exceptions.NoClickablePointException
                or FlaUI.Core.Exceptions.ElementNotAvailableException or System.Runtime.InteropServices.COMException)
                && watch.Elapsed < limit)
            {
                Thread.Sleep(250);
            }
        }
    }

    public JsonNode ShellConfig() => JsonNode.Parse(File.ReadAllText(Path.Combine(AppFolder, "beta-shell.json")))!;

    // The app saves its settings just after a change, so a test reads the file while it may be being written (#121).
    // A half-written or locked file counts as "not saved yet".
    public JsonNode? TryShellConfig()
    {
        try { return ShellConfig(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // Waits up to five seconds until the saved settings show the change. A file that can't be read yet, or a value that
    // isn't there yet, counts as "not saved yet"; returns the settings that showed it.
    public JsonNode WaitForSaved(Func<JsonNode, bool> saved, string what)
    {
        JsonNode? last = null;
        bool Shows()
        {
            last = TryShellConfig();
            if (last is null) return false;
            try { return saved(last); }
            catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or FormatException) { return false; }
        }
        Assert.True(SpinWait.SpinUntil(Shows, TimeSpan.FromSeconds(5)), what + (last is null ? " (the settings file could not be read)" : ""));
        return last!;
    }

    // The saved settings when no change is expected: waits only until the file can be read whole.
    public JsonNode ReadSaved() => WaitForSaved(_ => true, "The settings file should be readable");

    // config.ini, written by the window the same way: waits up to five seconds for a line.
    public void WaitForConfigLine(string line, string what)
    {
        string path = Path.Combine(AppFolder, "config.ini");
        bool Shows()
        {
            try { return File.ReadAllLines(path).Contains(line); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        Assert.True(SpinWait.SpinUntil(Shows, TimeSpan.FromSeconds(5)), what);
    }

    /// <summary>Unhandled exceptions and issues the app logged during the session.</summary>
    public IReadOnlyList<string> Errors()
    {
        var errors = new List<string>();
        string startup = Path.Combine(AppFolder, "startup.log");
        if (File.Exists(startup)) errors.AddRange(File.ReadAllLines(startup).Where(line => line.Contains("Unhandled", StringComparison.Ordinal)));
        string issues = Path.Combine(AppFolder, "app-errors.log");
        // A web request that is only tried again, or that a site did not answer, is nothing the app did wrong.
        if (File.Exists(issues)) errors.AddRange(File.ReadAllLines(issues).Where(line => line.Length > 0 && !line.Contains(", trying again:", StringComparison.Ordinal)
            && !line.Contains("status code does not indicate success: ", StringComparison.Ordinal)).Take(20));
        return errors;
    }

    public void AssertNoErrors()
    {
        IReadOnlyList<string> errors = Errors();
        Assert.True(errors.Count == 0, "The app reported:\n" + string.Join("\n", errors));
    }

    /// <summary>Saves a picture of the main window beside the test output, for a failure that needs looking at.</summary>
    public void Capture(string name)
    {
        try
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "screenshots");
            Directory.CreateDirectory(folder);
            FlaUI.Core.Capturing.Capture.Element(MainWindow).ToFile(Path.Combine(folder, name + ".png"));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Runtime.InteropServices.COMException)
        {
            // A picture is a convenience; it never decides a test.
        }
    }

    public void Dispose()
    {
        try
        {
            if (_application is { HasExited: false })
            {
                using Process process = Process.GetProcessById(_application.ProcessId);
                _application.Close();
                if (!process.WaitForExit(8000)) process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
        _application?.Dispose();
        _automation.Dispose();
        for (int attempt = 0; attempt < 10 && Directory.Exists(Root); attempt++)
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
        }
    }

    // The tested runtime: IMM_UI_APP, or the staging folder scripts\test-all.ps1 leaves behind.
    private static string ApplicationSource()
    {
        string folder = Environment.GetEnvironmentVariable("IMM_UI_APP")
            ?? Path.Combine(RepositoryRoot.Value, "artifacts", "verification", "ReleaseSource");
        if (!File.Exists(Path.Combine(folder, "WinUI3", "ModFolderCopier.WinUI.exe")))
            throw new InvalidOperationException("No built application in " + folder + ". Run scripts\\test-all.ps1 first, or set IMM_UI_APP.");
        return folder;
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "IntegratedModManager.sln"))) return folder.FullName;
        throw new InvalidOperationException("The repository root was not found above " + AppContext.BaseDirectory);
    }

    private static Dictionary<string, string> LoadText(string language) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(RepositoryRoot.Value, "src", "WinUI3", "Strings", language + ".json")))!;

    private static void CopyDirectory(string source, string target)
    {
        foreach (string folder in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, folder)));
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)));
    }
}
