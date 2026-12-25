using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// A repository for Arknights: Endfield follows the squad bar, with no region: a test window shows a game's picture with
// portraits at the lower left and the white ring around one of them. A new portrait is asked about once, and named it is known
// at every place; without the bar the name on a character's page is read, and F1 to F4 and Q are followed by the squad last seen.
// Nothing is enabled or disabled by any of it.
public sealed class OverlaySquadBarTests
{
    private const int Width = 1280, Height = 720;

    private static void WaitUntil(Func<bool> condition, string what, Func<string> state, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what + " — " + state());
            Thread.Sleep(100);
        }
    }

    // The bar as the game has it at 1920 x 1080, drawn smaller. Each number is a face of its own: hair, eyes and a clasp.
    private static string Game(string folder, string name, int[] who, int controlled, string? page = null)
    {
        string file = Path.Combine(folder, name + ".png");
        using var picture = new Bitmap(Width, Height);
        using (Graphics graphics = Graphics.FromImage(picture))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var sky = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(70, 96, 120), Color.FromArgb(38, 60, 44), 90f)) graphics.FillRectangle(sky, 0, 0, Width, Height);
            if (page is not null)
            {
                using var font = new Font("Arial", 30, FontStyle.Bold);
                graphics.DrawString(page, font, Brushes.White, 40, 176);
            }
            graphics.ScaleTransform(Width / 1920f, Height / 1080f);
            for (int place = 0; place < who.Length; place++)
            {
                float center = 84 + place * 350 / 3f;
                var random = new Random(who[place]);
                Color Any() => Color.FromArgb(random.Next(30, 230), random.Next(30, 230), random.Next(30, 230));
                using (var hair = new SolidBrush(Any())) graphics.FillEllipse(hair, center - 32, 916, 64, 76);
                using (var skin = new SolidBrush(Color.FromArgb(240, 214, 200))) graphics.FillEllipse(skin, center - 18, 940, 36, 40);
                for (int strand = 0; strand < 7; strand++)
                {
                    using var pen = new Pen(Any(), 3 + random.Next(4));
                    graphics.DrawLine(pen, center - 26 + random.Next(52), 918 + random.Next(14), center - 26 + random.Next(52), 944 + random.Next(30));
                }
                using var eyes = new SolidBrush(Any());
                graphics.FillEllipse(eyes, center - 12, 954, 7, 9);
                graphics.FillEllipse(eyes, center + 5, 954, 7, 9);
            }
            if (controlled >= 0)
                using (var ring = new Pen(Color.White, 3)) graphics.DrawEllipse(ring, 84 + controlled * 350 / 3f - 61, 969 - 61, 122, 122);
        }
        picture.Save(file, ImageFormat.Png);
        return file;
    }

    [Fact]
    public void Endfield_AsksOnceWhoAPortraitIs_ThenFollowsTheRing_AndReadsTheNameOnACharactersPage()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            shell["Repositories"]![0]!["OnlineGameName"] = "Arknights: Endfield";
            string source = (string)shell["Repositories"]![0]!["SourcePath"]!;
            foreach (string character in new[] { "Second", "Rowena" })
            {
                string folder = Directory.CreateDirectory(Path.Combine(source, character, character + "Mod")).FullName;
                File.WriteAllText(Path.Combine(folder, "mod.ini"), "[KeyLook]\nkey = l\ntype = cycle\n$look = 0,1\n");
            }
        }).Start();
        string pictures = Directory.CreateDirectory(Path.Combine(app.Root, "game")).FullName, picture = Path.Combine(app.AppFolder, "test-picture.txt");
        void Show(int[] who, int controlled, string? page = null) => File.WriteAllText(picture, Game(pictures, $"{string.Join("-", who)}-{controlled}-{page}", who, controlled, page));
        Show([], -1);
        using var target = TestTargetWindow.Start(picture: picture, client: new Size(Width, Height));
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string Loader() => string.Join("|", Directory.GetFiles(loader, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => file + "=" + File.GetLastWriteTimeUtc(file).Ticks));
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
        bool Asked() => overlay.FindFirstDescendant(cf => cf.ByAutomationId("OverlayUnnamedText")) is not null;
        // Missing for a moment while the panel is built again.
        string Text(string id) => overlay.FindFirstDescendant(cf => cf.ByAutomationId(id))?.Name ?? "(not there)";
        string Status() => Text("OverlayFollowStatus");
        string Title() => Text("OverlayTitleText");
        string State() => $"{app.Ending}; title {Title()}; asked {Asked()}; status {Status()}; in front {TestTargetWindow.InFront()}";
        void Front()
        {
            // The bar is at the window's lower left, so the window stands beside the overlay.
            var panel = overlay.BoundingRectangle;
            TestTargetWindow.BringToFront(panel.Left > Width + 60 ? panel.Left - Width - 40 : panel.Right + 30, 40);
            WaitUntil(() => TestTargetWindow.IsInFront, "the game in front", () => string.Empty);
        }

        // As long as a finger holds it, and lets go of it. Pressed again faster than that: KeyPressesTests.
        void Tap(VirtualKeyShort key)
        {
            Keyboard.Press(key);
            Thread.Sleep(80);
            Keyboard.Release(key);
            Thread.Sleep(50);
        }

        // No region was drawn, and it stays on.
        AppSession.Invoke(Find("OverlayFollowSwitch"));
        Thread.Sleep(400);
        Assert.Equal(ToggleState.On, Find("OverlayFollowSwitch").Patterns.Toggle.Pattern.ToggleState.Value);
        Front();
        WaitUntil(() => Status() == app.Text("SquadBar.NoBar"), "no bar yet", State);

        // A new portrait: its picture and the characters. TestCharacter has an enabled Mod and is a button; the others are in the list.
        Show([1, 2, 3], 1);
        WaitUntil(Asked, "the question", State);
        Assert.Equal(["TestCharacter"], overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayUnnamedRole")).Select(button => button.Name));
        ComboBox others = Find("OverlayUnnamedOthers").AsComboBox();
        others.Expand();
        Thread.Sleep(500);
        others.Items.First(item => item.Name == "Second").Patterns.SelectionItem.Pattern.Select();
        others.Collapse();
        Front();
        WaitUntil(() => Title().Contains("SecondMod", StringComparison.Ordinal) && !Asked(), "the character just named", State);

        Show([1, 2, 3], 0);
        WaitUntil(Asked, "the question for the next one", State);
        AppSession.Invoke(Find("OverlayUnnamedRole"));
        Front();
        WaitUntil(() => Title().Contains("TestMod", StringComparison.Ordinal) && !Asked(), "the other one named", State);

        // From now on the ring alone tells, also with the squad in another order; that takes well under two seconds.
        Show([3, 1, 2], 2);
        var watch = Stopwatch.StartNew();
        WaitUntil(() => Title().Contains("SecondMod", StringComparison.Ordinal), "the ring moved on", State);
        Assert.True(watch.ElapsedMilliseconds < 3000, $"{watch.ElapsedMilliseconds} ms");
        Show([3, 1, 2], 1);
        WaitUntil(() => Title().Contains("TestMod", StringComparison.Ordinal), "the ring moved back", State);

        // The third is left out: nobody is asked for again, and the view stays.
        Show([3, 1, 2], 0);
        WaitUntil(Asked, "the question for the third", State);
        AppSession.Invoke(Find("OverlayUnnamedIgnore"));
        Front();
        WaitUntil(() => Status() == app.Text("SquadBar.Ignored").Replace("{0}", "1") && !Asked(), "left out", State);
        Thread.Sleep(2500);
        Assert.False(Asked(), State());
        Assert.Contains("TestMod", Title());

        // A character's own page has no bar, but its name; back in the field the ring counts again.
        Show([], -1, page: "Rowena");
        WaitUntil(() => Title().Contains("RowenaMod", StringComparison.Ordinal), "the name on the page", State);
        // There the keys belong to the page.
        Tap(VirtualKeyShort.F2);
        Thread.Sleep(1500);
        Assert.Contains("RowenaMod", Title());
        Show([1, 2, 3], 1);
        WaitUntil(() => Title().Contains("SecondMod", StringComparison.Ordinal), "back in the field", State);

        // Outside of fights the game hides the bar: the view stays, and the keys that switch are followed by the squad last seen.
        Show([], -1);
        WaitUntil(() => Status() == app.Text("SquadBar.Hidden").Replace("{0}", "Second"), "the bar is hidden", State);
        Tap(VirtualKeyShort.F1);
        WaitUntil(() => Title().Contains("TestMod", StringComparison.Ordinal), "switched with F1", State);
        Tap(VirtualKeyShort.F3);
        WaitUntil(() => Status() == app.Text("SquadBar.HiddenUnknown").Replace("{0}", "3"), "one left out", State);
        Assert.Contains("TestMod", Title());
        Tap(VirtualKeyShort.F2);
        WaitUntil(() => Title().Contains("SecondMod", StringComparison.Ordinal), "switched with F2", State);
        // The bar decides again as soon as it shows.
        Show([1, 2, 3], 0);
        WaitUntil(() => Title().Contains("TestMod", StringComparison.Ordinal), "the bar is back", State);
        // Q goes round the squad; the third stood there long enough to count, though nobody knows it.
        Thread.Sleep(4500);
        Show([], -1);
        WaitUntil(() => Status() == app.Text("SquadBar.Hidden").Replace("{0}", "TestCharacter"), "hidden again", State);
        void Next() => Tap(VirtualKeyShort.KEY_Q);
        Next();
        WaitUntil(() => Title().Contains("SecondMod", StringComparison.Ordinal), "the next one with Q", State);
        Next();
        WaitUntil(() => Status() == app.Text("SquadBar.HiddenUnknown").Replace("{0}", "3"), "the third with Q", State);
        Next();
        WaitUntil(() => Title().Contains("TestMod", StringComparison.Ordinal), "round to the first", State);

        JsonNode kept = JsonNode.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(app.AppFolder, "character-references"), "*.json"))))!;
        Assert.Equal(["Second", "TestCharacter"], kept["Portraits"]!.AsObject().Select(pair => pair.Key).Order());
        Assert.Single(kept["IgnoredPortraits"]!.AsArray());
        Assert.Equal(before, Loader());

        // The page has the choice between the bar and a region of one's own.
        AppSession.Invoke(app.Find("ShortcutsNavButton"));
        // Opening it reads the repository again, which leaves recognition on; the choice is kept for the next start.
        Thread.Sleep(2500);
        Assert.Equal(ToggleState.On, Find("OverlayFollowSwitch").Patterns.Toggle.Pattern.ToggleState.Value);
        Assert.True(kept["Following"]!.GetValue<bool>());
        app.Expand("ShortcutsFollowExpander");
        AutomationElement toggle = app.Find("ShortcutFollowSquadBarToggle", TimeSpan.FromSeconds(10));
        AppSession.ScrollIntoView(toggle);
        Assert.Equal(ToggleState.On, toggle.Patterns.Toggle.Pattern.ToggleState.Value);
        toggle.Patterns.Toggle.Pattern.Toggle();
        WaitUntil(() => Find("OverlayFollowSwitch").Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.Off, "stopped for the other way", State);
        AppSession.Invoke(Find("OverlayFollowSwitch"));
        WaitUntil(() => Status() == app.Text("CharacterFollow.SelectARegionAndSaveReferences"), "a region is needed now", State);
        app.AssertNoErrors();
    }
}
