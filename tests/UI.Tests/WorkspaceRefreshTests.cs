using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Input;
using FlaUI.Core.Patterns;

namespace IntegratedModManager.UI.Tests;

// What a refresh of the repository keeps (#175). Only the test's own copy and its synthetic data change.
public sealed class WorkspaceRefreshTests
{
    private static void WaitUntil(Func<bool> condition, string what, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    private static void AddCharacter(AppSession app, string name)
    {
        string mod = Path.Combine(app.TestData, "ModRepository", name, "SampleMod");
        Directory.CreateDirectory(mod);
        File.WriteAllText(Path.Combine(mod, "mod.ini"), "; synthetic\n");
    }

    // The character list stays where it was scrolled to when the lists are scanned again, instead of jumping to the top.
    [Fact]
    public void Refresh_KeepsTheCharacterListScrollPosition()
    {
        using AppSession app = AppSession.Configured((shell, _) => shell["CurrentPrimarySection"] = "repository");
        for (int i = 1; i <= 40; i++) AddCharacter(app, $"ScrollCharacter{i:D2}");
        app.Start();
        app.FindByName("ScrollCharacter01", TimeSpan.FromSeconds(15));
        AutomationElement list = app.Find("FirstLevelListView");
        AutomationElement scroller = list.Patterns.Scroll.IsSupported
            ? list
            : AppSession.FindIn(list, cf => cf.ByClassName("ScrollViewer"), "the character list's scroll viewer");
        IScrollPattern scroll = scroller.Patterns.Scroll.Pattern;
        Assert.True(scroll.VerticallyScrollable.Value, "41 characters should not fit the list without scrolling");

        scroll.SetScrollPercent(-1, 70);
        WaitUntil(() => scroll.VerticalScrollPercent.Value > 50, "the character list scrolled down", 5);

        // A new character changes the counts, so the status line shows when the refresh has finished.
        AddCharacter(app, "ScrollCharacter41");
        AppSession.Invoke(app.Find("RefreshButton"));
        string loaded = string.Format(app.Text("LocalLibrary.LoadedFirstLevelFoldersAndSecond"), 42, 43);
        WaitUntil(() => app.Find("StatusTextBlock").Name == loaded, "the refresh finished");

        // The offset is restored after the rebuilt list's layout; it then has to stay there.
        WaitUntil(() => scroll.VerticalScrollPercent.Value > 50, "the character list back where it was scrolled to", 5);
        Thread.Sleep(1500);
        double after = scroll.VerticalScrollPercent.Value;
        Assert.True(after > 50, $"The character list jumped to {after:0}% after the refresh");
        Assert.True(app.IsRunning);
        app.AssertNoErrors();
    }

    private static string AddMod(AppSession app, string character, string name, Color cover)
    {
        string mod = Directory.CreateDirectory(Path.Combine(app.TestData, "ModRepository", character, name)).FullName;
        File.WriteAllText(Path.Combine(mod, "mod.ini"), "[Constants]\nglobal $x = 0\n");
        PaintCover(mod, cover);
        return mod;
    }

    private static void PaintCover(string mod, Color cover)
    {
        using var picture = new Bitmap(320, 200);
        using (Graphics graphics = Graphics.FromImage(picture)) graphics.Clear(cover);
        picture.Save(Path.Combine(mod, "preview.png"), ImageFormat.Png);
    }

    private static AppSession WithCovers()
    {
        AppSession app = AppSession.Configured((shell, _) => shell["CurrentPrimarySection"] = "repository");
        for (int i = 1; i <= 6; i++) AddMod(app, "TestCharacter", $"Still {i}", Color.FromArgb(40 * i, 90, 200));
        return app;
    }

    private static double Differs(Bitmap first, Bitmap second)
    {
        int points = 0, different = 0;
        for (int x = 0; x < first.Width; x += 3)
        {
            for (int y = 0; y < first.Height; y += 3)
            {
                Color a = first.GetPixel(x, y), b = second.GetPixel(x, y);
                points++;
                if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 24) different++;
            }
        }
        return 100.0 * different / points;
    }

    private static bool IsSelected(AppSession app, string mod) => app.Find("SecondLevelListView")
        .FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem))
        .Any(row => row.Patterns.SelectionItem.Pattern.IsSelected.Value && row.FindFirstDescendant(cf => cf.ByName(mod)) is not null);

    // The lists, the details and the pictures were emptied and filled again at every refresh, which looked like a shake.
    [Fact]
    public void Refresh_OfTheSameFilesLeavesThePageStill()
    {
        using AppSession app = WithCovers();
        app.Start();
        app.Resize(1500, 900);
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("Still 4")), "the Mod");
        WaitUntil(() => app.Find("CurrentFolderTextBlock").Name == "Still 4", "the Mod's details");
        Rectangle window = app.MainWindow.BoundingRectangle, list = app.Find("FirstLevelListView").BoundingRectangle;
        // Everything below the toolbar and above the status line, which says what is going on.
        var page = Rectangle.FromLTRB(list.Left, list.Top, window.Right - 40, app.Find("StatusTextBlock").BoundingRectangle.Top - 20);
        Mouse.MoveTo(new Point(window.Left + window.Width / 2, window.Top + 12));
        Thread.Sleep(2500);

        AutomationElement refresh = app.Find("RefreshButton");
        using Bitmap before = Capture.Rectangle(page).Bitmap;
        var frames = new List<(long At, Bitmap Picture)>();
        var watch = Stopwatch.StartNew();
        Task invoke = Task.Run(() => AppSession.Invoke(refresh));
        while (watch.ElapsedMilliseconds < 2500) frames.Add((watch.ElapsedMilliseconds, Capture.Rectangle(page).Bitmap));
        invoke.Wait(5000);

        double most = 0;
        foreach ((long at, Bitmap picture) in frames)
        {
            double differs = Differs(before, picture);
            if (differs > most && differs > .3)
            {
                string folder = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots")).FullName;
                before.Save(Path.Combine(folder, "refresh-before.png"));
                picture.Save(Path.Combine(folder, $"refresh-{at:0000}.png"));
            }
            most = Math.Max(most, differs);
            picture.Dispose();
        }
        Assert.True(frames.Count > 15, $"Only {frames.Count} pictures were taken");
        Assert.True(most <= .3, $"{most:0.0} % of the page changed during the refresh");
        Assert.True(IsSelected(app, "Still 4"));
        app.AssertNoErrors();
    }

    // What did change still shows: a Mod that came, one that went, and the selected one when it is gone.
    [Fact]
    public void Refresh_ShowsWhatChangedAndKeepsTheSelection()
    {
        using AppSession app = WithCovers();
        app.Start();
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("Still 4")), "the Mod");
        WaitUntil(() => app.Find("CurrentFolderTextBlock").Name == "Still 4", "the Mod's details");
        string character = Path.Combine(app.TestData, "ModRepository", "TestCharacter");

        AddMod(app, "TestCharacter", "Still 0", Color.Red);
        Directory.Delete(Path.Combine(character, "Still 2"), recursive: true);
        AppSession.Invoke(app.Find("RefreshButton"));
        app.FindByName("Still 0", TimeSpan.FromSeconds(10));
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("Still 2")) is null, "the deleted Mod left the list");
        Assert.True(IsSelected(app, "Still 4"));
        Assert.Equal("Still 4", app.Find("CurrentFolderTextBlock").Name);

        Directory.Delete(Path.Combine(character, "Still 4"), recursive: true);
        AppSession.Invoke(app.Find("RefreshButton"));
        WaitUntil(() => app.Find("CurrentFolderTextBlock").Name is not ("Still 4" or ""), "another Mod's details");
        string now = app.Find("CurrentFolderTextBlock").Name;
        WaitUntil(() => IsSelected(app, now), "the list and the details agree");

        // The whole character is gone: another one takes its place.
        AddCharacter(app, "Another");
        AppSession.Invoke(app.Find("RefreshButton"));
        app.FindByName("Another", TimeSpan.FromSeconds(10));
        Directory.Delete(character, recursive: true);
        AppSession.Invoke(app.Find("RefreshButton"));
        WaitUntil(() => app.Find("CurrentFolderTextBlock").Name == "SampleMod", "the remaining character's Mod");
        app.AssertNoErrors();
    }
}
