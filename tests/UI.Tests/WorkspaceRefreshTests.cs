using System.Diagnostics;
using FlaUI.Core.AutomationElements;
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
}
