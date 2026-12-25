using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-07: the overlay follows the character in the field, recognised from the screen as in a game: a test window paints
// one of two pictures and the repository holds a reference of each. The gallery and the Mod shown move together and only
// after a stable recognition; locked they stay, and unlocking goes back to the character in the field. Nothing is
// enabled or disabled by any of it.
public sealed class OverlayFollowTests
{
    private static void WaitUntil(Func<bool> condition, string what, Func<string> state, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + " — " + state());
            Thread.Sleep(100);
        }
    }

    // What the matcher makes of the painted picture: 24 x 24 cells of blue, green and red.
    private static string Reference(Func<int, int, bool> white)
    {
        byte[] cells = new byte[24 * 24 * 3];
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
                if (white(x, y)) cells.AsSpan((y * 24 + x) * 3, 3).Fill(255);
        return Convert.ToBase64String(cells);
    }

    [Fact]
    public void Overlay_RecognitionLeftOn_IsOnAtTheNextStart_UntilSwitchedOff()
    {
        string file = string.Empty;
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            string source = (string)shell["Repositories"]![0]!["SourcePath"]!;
            string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToUpperInvariant())))[..24];
            file = Path.Combine(Directory.CreateDirectory(Path.Combine(session.AppFolder, "character-references")).FullName, name + ".json");
            File.WriteAllText(file, new JsonObject
            {
                ["Following"] = true,
                ["Region"] = new JsonObject { ["X"] = .25, ["Y"] = .25, ["Width"] = .5, ["Height"] = .5 },
                ["References"] = new JsonObject { ["TestCharacter"] = new JsonArray(Reference((x, _) => x < 12)) }
            }.ToJsonString());
        }).Start();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay", () => app.Ending);
        ToggleState Switch() => AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayFollowSwitch"), "the recognition switch").Patterns.Toggle.Pattern.ToggleState.Value;
        bool Kept() => JsonNode.Parse(File.ReadAllText(file))!["Following"]!.GetValue<bool>();
        WaitUntil(() => Switch() == ToggleState.On, "on by itself", () => app.Ending);
        Assert.True(Kept());

        AppSession.Invoke(AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayFollowSwitch"), "the recognition switch"));
        WaitUntil(() => Switch() == ToggleState.Off && !Kept(), "off, and kept", () => app.Ending);
        // Reading the repository again does not bring it back.
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        Thread.Sleep(2500);
        Assert.Equal(ToggleState.Off, Switch());
        app.AssertNoErrors();
    }

    [Fact]
    public void Overlay_FollowsAStableRecognition_StaysWhileLocked_AndGoesBackWhenUnlocked()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            string source = (string)shell["Repositories"]![0]!["SourcePath"]!;
            foreach (string mod in new[] { "SecondA", "SecondB" })
            {
                string folder = Directory.CreateDirectory(Path.Combine(source, "SecondCharacter", mod)).FullName;
                File.WriteAllText(Path.Combine(folder, "mod.ini"), "[KeyLook]\nkey = l\ntype = cycle\n$look = 0,1\n");
            }
            // Both of TestCharacter's Mods are enabled; the one used last is the one to show.
            shell["OverlayRecentUses"] = new JsonArray(new JsonObject
            {
                ["RepositoryId"] = "ui-repository", ["Kind"] = 0, ["ModPath"] = @"TestCharacter\TestModB", ["PresetId"] = "", ["Name"] = "B",
                ["UsedAtUtc"] = "2026-12-01T10:00:00Z"
            });
            string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToUpperInvariant())))[..24];
            string references = Directory.CreateDirectory(Path.Combine(session.AppFolder, "character-references")).FullName;
            File.WriteAllText(Path.Combine(references, name + ".json"), new JsonObject
            {
                ["Region"] = new JsonObject { ["X"] = .25, ["Y"] = .25, ["Width"] = .5, ["Height"] = .5 },
                ["References"] = new JsonObject
                {
                    ["TestCharacter"] = new JsonArray(Reference((x, _) => x < 12)),
                    ["SecondCharacter"] = new JsonArray(Reference((_, y) => y < 12))
                }
            }.ToJsonString());
        }).Start();
        string picture = Path.Combine(app.AppFolder, "test-picture.txt");
        File.WriteAllText(picture, "X");
        using var target = TestTargetWindow.Start(picture: picture);
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string Loader() => string.Join("|", Directory.GetFiles(loader, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(file => file + "=" + File.GetLastWriteTimeUtc(file).Ticks));
        string before = Loader();

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? opened = null;
        WaitUntil(() => (opened = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay", () => string.Empty);
        Window overlay = opened!;
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay, "OverlayModsTab");
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayRefreshTargetsButton"), "refresh windows"));
        ComboBox picker = AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayTargetPicker"), "target picker").AsComboBox();
        picker.Expand();
        Thread.Sleep(500);
        picker.Items.First(entry => entry.Name.Contains(TestTargetWindow.Title, StringComparison.Ordinal)).Patterns.SelectionItem.Pattern.Select();
        picker.Collapse();

        AutomationElement Find(string id) => AppSession.FindIn(overlay, cf => cf.ByAutomationId(id), id);
        bool On(string id) => Find(id).Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On;
        void Front()
        {
            var panel = overlay.BoundingRectangle;
            TestTargetWindow.BringToFront(panel.Left > 700 ? panel.Left - 660 : panel.Right + 40, panel.Top + 60);
            WaitUntil(() => TestTargetWindow.IsInFront, "the target in front", () => string.Empty);
        }
        string Status() => Find("OverlayFollowStatus").Name;
        string Title() => Find("OverlayTitleText").Name;
        string[] Gallery() => [.. overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Select(row => row.Name).Order()];
        string State() => $"title {Title()}; gallery {string.Join(",", Gallery())}; status {Status()}; in front {TestTargetWindow.InFront()}";
        string[] first = ["TestModA", "TestModB"], second = ["SecondA", "SecondB"];
        bool Shows(string mod, string[] gallery) => Title().Contains(mod, StringComparison.Ordinal) && Gallery().SequenceEqual(gallery);

        AutomationElement lockButton = Find("OverlayFollowLock");
        Assert.False(lockButton.IsEnabled, "nothing to lock while not following");
        AppSession.Invoke(Find("OverlayFollowSwitch"));
        Assert.True(On("OverlayFollowSwitch"), Status());
        Front();

        // The overlay opened on the list's first Mod. Recognised, the first character comes with the Mod used last.
        Assert.True(Shows("SecondA", second), State());
        File.WriteAllText(picture, "A");
        WaitUntil(() => Shows("TestModB", first), "the first character", State);

        // The second character: none of its Mods is enabled and nothing tells which (being shown at the start was not the
        // user's choice), so the first is shown and said so.
        File.WriteAllText(picture, "B");
        WaitUntil(() => Shows("SecondA", second), "the second character", State);
        WaitUntil(() => Status() == app.Text("CharacterFollow.ShowingOneOfSeveral").Replace("{0}", "SecondCharacter").Replace("{1}", "SecondA"), "the note on several Mods", State);

        // Pictures that never stay and one that is nobody's: the view does not move. Three looks must agree, half a second at least.
        for (int turn = 0; turn < 8; turn++)
        {
            File.WriteAllText(picture, turn % 2 == 0 ? "A" : "X");
            Thread.Sleep(turn % 2 == 0 ? 220 : 900);
            Assert.True(Shows("SecondA", second), "jitter moved the view — " + State());
        }

        // Stable again, the view goes back.
        File.WriteAllText(picture, "A");
        WaitUntil(() => Shows("TestModB", first), "the first character again", State);

        // Locked: the second character in the field changes nothing but the status; unlocked, the view goes there.
        AppSession.Invoke(lockButton);
        File.WriteAllText(picture, "B");
        Front();
        WaitUntil(() => Status() == app.Text("CharacterFollow.LockedWhile").Replace("{0}", "TestCharacter").Replace("{1}", "SecondCharacter"), "locked, the other one seen", State);
        Assert.True(Shows("TestModB", first), "locked — " + State());
        AppSession.Invoke(lockButton);
        WaitUntil(() => Shows("SecondA", second), "back to the character in the field", State);

        // Another Mod of the character in the field keeps following; one of another character locks the view there.
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("SecondB")), "SecondB"));
        WaitUntil(() => Shows("SecondB", second), "SecondB", State);
        Assert.False(On("OverlayFollowLock"), "still following");
        ComboBox characters = Find("OverlayModCharacterPicker").AsComboBox();
        characters.Expand();
        Thread.Sleep(400);
        characters.Items.First(item => item.Name == "TestCharacter").Patterns.SelectionItem.Pattern.Select();
        characters.Collapse();
        Thread.Sleep(400);
        AppSession.Invoke(AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModItem").And(cf.ByName("TestModA")), "TestModA"));
        WaitUntil(() => On("OverlayFollowLock"), "locked by choosing another character", State);
        Assert.True(On("OverlayFollowSwitch"), "following goes on");
        Front();
        Thread.Sleep(3500);
        Assert.True(Shows("TestModA", first), "the chosen Mod stays — " + State());

        // Unlocked, the Mod chosen for the second character before is the one shown. Off, there is nothing to lock.
        AppSession.Invoke(lockButton);
        WaitUntil(() => Shows("SecondB", second), "the Mod chosen before", State);
        AppSession.Invoke(Find("OverlayFollowSwitch"));
        WaitUntil(() => !lockButton.IsEnabled && !On("OverlayFollowLock"), "off", State);

        Assert.Equal(before, Loader());
        app.AssertNoErrors();
    }
}
