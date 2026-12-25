using System.Diagnostics;
using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-34: a random Mod every few minutes, here every six seconds. Only while the game window is in front, with one refresh
// each; paused, away and stopped nothing changes, and coming back starts the time again.
public sealed class OverlayTimedShuffleTests
{
    private const int Seconds = 6;

    private static AppSession Start(string game, int? seconds) => AppSession.Configured((shell, session) =>
    {
        shell["Repositories"]![0]!["UseDirectoryLinks"] = true;
        shell["Repositories"]![0]!["OnlineGameName"] = game;
        if (seconds is not null)
        {
            shell["Repositories"]![0]!["RefreshAfterSwitch"] = true;
            shell["Repositories"]![0]!["TimedShuffleSeconds"] = seconds;
        }
        foreach (string folder in Directory.GetDirectories(Path.Combine(session.TestData, "Loader", "Mods"))) Directory.Delete(folder, recursive: true);
        File.WriteAllText(Path.Combine(session.TestData, "Loader", "d3dx.ini"), "[Hunting]\r\nreload_config = no_modifiers VK_F10\r\n");
    }).Start();

    private static string Loaded(AppSession app) => string.Join(",", Directory.GetDirectories(Path.Combine(app.TestData, "Loader", "Mods")).Select(path => Path.GetFileName(path)!).Order());
    // Another Mod is there now. For a moment the one before still is, under the name it gets before it is deleted.
    private static bool IsAnother(AppSession app, string before)
        => Loaded(app) is { Length: > 0 } now && now != before && !now.Contains("DISABLED ", StringComparison.Ordinal);

    private static AutomationElement? Find(Window overlay, string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id));
    private static string Text(Window overlay) => Find(overlay, "OverlayTimedShuffleText") is { IsOffscreen: false } text ? text.Properties.Name.ValueOrDefault ?? string.Empty : string.Empty;

    private static void WaitUntil(Func<bool> condition, string what, Func<string>? state = null, int seconds = 25)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + (state is null ? string.Empty : " — " + state()));
            Thread.Sleep(100);
        }
    }

    private static Window OpenOnTheGame(AppSession app)
    {
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay!, "OverlayModsTab");
        AppSession.Invoke(Find(overlay!, "OverlayRefreshTargetsButton")!);
        ComboBox picker = Find(overlay!, "OverlayTargetPicker")!.AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();
        ToTheGame();
        return overlay!;
    }

    private static void ToTheGame()
    {
        TestTargetWindow.BringToFront(500, 400);
        WaitUntil(() => TestTargetWindow.IsInFront, "the game window in front");
    }

    [Fact]
    public void InTheGame_AnotherModComes_UntilPausedLeftOrStopped()
    {
        using AppSession app = Start("Arknights: Endfield", Seconds);
        string keyLog = Path.Combine(app.Root, "target-keys.log");
        using var target = TestTargetWindow.Start(keyLog);
        Window overlay = OpenOnTheGame(app);
        int Refreshes() => TestTargetWindow.KeysIn(keyLog).Count(key => key == "F10");
        string State() => $"loaded {Loaded(app)}; refreshes {Refreshes()}; timer '{Text(overlay)}'; in front {TestTargetWindow.InFront()}; errors {string.Join(" / ", app.Errors())}";
        void Quiet(string when)
        {
            string before = Loaded(app);
            int refreshes = Refreshes();
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < Seconds * 1500)
            {
                Assert.True(Loaded(app) == before && Refreshes() == refreshes, when + " — " + State());
                Thread.Sleep(200);
            }
        }

        string first = Loaded(app);
        WaitUntil(() => IsAnother(app, first), "a first Mod", State);
        string second = Loaded(app);
        WaitUntil(() => IsAnother(app, second), "another Mod", State);
        WaitUntil(() => Refreshes() >= 2, "a refresh for each", State);

        Find(overlay, "OverlayTimedShufflePause")!.Click();
        WaitUntil(() => Text(overlay) == app.Text("TimedShuffle.Paused"), "paused", State);
        Thread.Sleep(1500);
        Quiet("paused");

        // Away from the game when it goes on: the time waits, and the whole interval passes once the game is back.
        app.MainWindow.SetForeground();
        Thread.Sleep(500);
        // Windows may refuse that to a program that is not in front itself; a click on the title bar always works.
        if (TestTargetWindow.IsInFront) Mouse.Click(new Point(app.MainWindow.BoundingRectangle.Left + 240, app.MainWindow.BoundingRectangle.Top + 16));
        WaitUntil(() => !TestTargetWindow.IsInFront, "another window in front", State);
        AppSession.Invoke(Find(overlay, "OverlayTimedShufflePause")!);
        WaitUntil(() => Text(overlay) == app.Text("TimedShuffle.Waiting"), "waiting for the game", State);
        Quiet("away from the game");
        string away = Loaded(app);
        ToTheGame();
        var back = Stopwatch.StartNew();
        WaitUntil(() => IsAnother(app, away), "on again in the game", State);
        Assert.True(back.ElapsedMilliseconds > (Seconds - 2) * 1000, $"made up for what was missed after {back.ElapsedMilliseconds} ms");

        Find(overlay, "OverlayTimedShuffleStop")!.Click();
        app.WaitForSaved(saved => saved["Repositories"]![0]!["TimedShuffleSeconds"] is null, "The timer off should be saved");
        WaitUntil(() => Text(overlay).Length == 0, "no timer shown", State);
        Thread.Sleep(1500);
        Quiet("stopped");
        app.AssertNoErrors();
    }

    [Fact]
    public void Off_UntilAnIntervalIsChosen_AndOnlyWhereTheGameFollows()
    {
        using (AppSession app = Start("Arknights: Endfield", null))
        {
            using var target = TestTargetWindow.Start();
            Window overlay = OpenOnTheGame(app);
            Assert.Equal(string.Empty, Text(overlay));
            ComboBox interval = Choice(overlay);
            interval.Expand();
            Thread.Sleep(500);
            interval.Items.First(item => item.Name == string.Format(app.Text("TimedShuffle.Every"), 15)).Patterns.SelectionItem.Pattern.Select();
            app.WaitForSaved(saved => (int?)saved["Repositories"]![0]!["TimedShuffleSeconds"] == 900 && (bool?)saved["Repositories"]![0]!["RefreshAfterSwitch"] == true,
                "The interval and the refresh it needs should be saved");
            WaitUntil(() => Text(overlay).Length > 0, "the timer shown");
            app.AssertNoErrors();
        }
        using (AppSession app = Start("Another game", Seconds))
        {
            using var target = TestTargetWindow.Start();
            Window overlay = OpenOnTheGame(app);
            string before = Loaded(app);
            Thread.Sleep(Seconds * 1500);
            Assert.Equal(before, Loaded(app));
            Assert.False(Choice(overlay).IsEnabled, "offered for a game that was not checked");
            app.AssertNoErrors();
        }
    }

    private static ComboBox Choice(Window overlay)
    {
        return OverlayAutomaticShuffleTests.Choice(overlay, "OverlayTimedShuffle").AsComboBox();
    }
}
