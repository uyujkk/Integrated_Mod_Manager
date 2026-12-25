using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// Sending goes on by itself when the window of a known game comes to the front, stays off once the user switched it off there,
// and opening the Shortcuts page, which reads the Mods again, does not switch it off.
public sealed class OverlayInputWithGameTests
{
    private static void WaitUntil(Func<bool> condition, string what, Func<string> state)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 15000) throw new TimeoutException(what + " — " + state());
            Thread.Sleep(100);
        }
    }

    [Fact]
    public void Sending_GoesOnWithTheGame_UnlessSwitchedOffThereOrInTheSettings()
    {
        using AppSession app = AppSession.Configured((shell, _) => shell["Repositories"]![0]!["OnlineGameName"] = "Arknights: Endfield").Start();
        string game = Path.Combine(app.Root, "Endfield.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), game);
        using var target = TestTargetWindow.Start(program: game);

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay", () => app.Ending);
        Thread.Sleep(1200);
        AutomationElement Switch() => AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlaySendSwitch"), "the send switch");
        bool Sends() => Switch().Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On;
        string State() => $"{app.Ending}; sends {Sends()}; in front {TestTargetWindow.InFront()}";
        void ToTheGame()
        {
            var panel = overlay!.BoundingRectangle;
            TestTargetWindow.BringToFront(panel.Left > 700 ? panel.Left - 660 : panel.Right + 40, panel.Top + 60);
            WaitUntil(() => TestTargetWindow.IsInFront, "the game in front", State);
        }
        void ToTheManager()
        {
            app.MainWindow.Focus();
            WaitUntil(() => !TestTargetWindow.IsInFront, "the manager in front", State);
            Thread.Sleep(600);
        }

        // The window is chosen as well, not only switched on.
        ToTheGame();
        WaitUntil(Sends, "on with the game", State);

        // Reading the Mods again, as the Shortcuts page does whenever it opens, leaves it on.
        ToTheManager();
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        Thread.Sleep(2500);
        Assert.True(Sends(), "off after opening the page — " + State());

        // Switched off on the overlay it stays off, until the next time.
        ToTheGame();
        Switch().Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => !Sends(), "switched off", State);
        Thread.Sleep(1500);
        Assert.True(TestTargetWindow.IsInFront, State());
        Assert.False(Sends(), "on again while the game stayed in front");
        // Neither does searching for a Mod, for which the overlay takes the keyboard, bring it back.
        AppSession.ShowOverlayPage(overlay!, "OverlayModsTab");
        AppSession.ClickWhenReachable(() => overlay!.FindFirstDescendant(cf => cf.ByAutomationId("OverlayModSearch")), "The search box");
        WaitUntil(() => !TestTargetWindow.IsInFront, "the overlay in front", State);
        Thread.Sleep(600);
        Keyboard.Type("modb");
        WaitUntil(() => AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayModSearch"), "the search box").Patterns.Value.Pattern.Value.Value == "modb",
            "typed into the search box", State);
        ToTheGame();
        Thread.Sleep(1500);
        Assert.False(Sends(), "on again after searching on the overlay");
        ToTheManager();
        Assert.False(Sends(), "on without the game");
        ToTheGame();
        WaitUntil(Sends, "on at the next return", State);

        // Not wanted at all.
        ToTheManager();
        app.Expand("ShortcutsSendingExpander");
        AutomationElement setting = app.Find("ShortcutInputWithGameToggle", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(setting);
        Assert.Equal(ToggleState.On, setting.Patterns.Toggle.Pattern.ToggleState.Value);
        setting.Patterns.Toggle.Pattern.Toggle();
        Switch().Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => !Sends(), "switched off for good", State);
        ToTheGame();
        Thread.Sleep(1500);
        Assert.False(Sends(), "on although not wanted");
        WaitUntil(() => JsonNode.Parse(File.ReadAllText(Path.Combine(app.AppFolder, "beta-shell.json")))!["InputWithGame"]?.GetValue<bool>() == false, "the choice kept", State);
        app.AssertNoErrors();
    }
}
