using System.Diagnostics;
using System.Drawing;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace IntegratedModManager.UI.Tests;

/// <summary>The Repositories page uses its room: one toolbar row, all characters in one list, larger covers and one menu for the loader.</summary>
public sealed class WorkspaceDensityTests
{
    private static void WaitUntil(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    // Four characters with three Mods each, every one with a picture.
    private static AppSession WithManyMods() => AppSession.Configured((shell, session) =>
    {
        shell["CurrentPrimarySection"] = "repository";
        JsonObject repository = shell["Repositories"]![0]!.AsObject();
        (repository["OnlineGameName"], repository["OnlineCategoryId"]) = ("Arknights: Endfield", "42770");
        for (int character = 1; character <= 4; character++)
        {
            for (int mod = 1; mod <= 3; mod++)
            {
                string folder = Directory.CreateDirectory(Path.Combine(session.TestData, "ModRepository", "Role " + character, $"Look {character}-{mod}")).FullName;
                File.WriteAllText(Path.Combine(folder, "mod.ini"), "[KeySwap]\nkey = " + mod + "\ntype = cycle\n$swap = 0,1\n");
                using var picture = new Bitmap(1280, 720);
                using (Graphics graphics = Graphics.FromImage(picture)) graphics.Clear(Color.FromArgb(40 + character * 40, 70 + mod * 40, 140));
                picture.Save(Path.Combine(folder, "preview.png"));
            }
        }
    });

    [Fact]
    public void AllCharactersShareOneList_AndACharacterLeavesIt()
    {
        using AppSession app = WithManyMods();
        app.Start();
        AppSession.Invoke(app.Find("AllCharactersButton", TimeSpan.FromSeconds(20)));
        app.FindByName("Look 1-1", TimeSpan.FromSeconds(10));
        app.FindByName("TestModA");
        Assert.Equal(app.Text("RepositoryWorkspace.AllCharacters"), app.Find("RepositoryModTitleTextBlock").Name);
        app.Capture("workspace-all-characters");

        // It stays so after reading the folders again, and what is done to a Mod is done to its own character's.
        AppSession.Invoke(app.Find("RefreshButton"));
        Thread.Sleep(1500);
        app.FindByName("Look 1-1", TimeSpan.FromSeconds(10));
        AppSession.ClickWhenReachable(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("Look 1-2")), "the Mod");
        Assert.Equal(app.Text("RepositoryWorkspace.AllCharacters"), app.Find("RepositoryModTitleTextBlock").Name);

        AppSession.ClickWhenReachable(() => app.Find("FirstLevelListView").FindFirstDescendant(cf => cf.ByName("Role 2")), "the character");
        app.FindByName("Look 2-1", TimeSpan.FromSeconds(10));
        WaitUntil(() => app.MainWindow.FindFirstDescendant(cf => cf.ByName("Look 1-1")) is null, "only its Mods are left");
        Assert.Equal(ToggleState.Off, app.Find("AllCharactersButton").Patterns.Toggle.Pattern.ToggleState.Value);
    }

    [Fact]
    public void CoversGrowWithTheirSize_AndTheChoiceIsKept()
    {
        using AppSession app = WithManyMods();
        app.Start();
        AppSession.Invoke(app.Find("AllCharactersButton", TimeSpan.FromSeconds(20)));
        app.InvokeByName(app.Text("RepositoryWorkspace.Covers"));
        app.Find("CoverSizeButton", TimeSpan.FromSeconds(10));
        app.FindByName("Look 1-1", TimeSpan.FromSeconds(10));
        Thread.Sleep(1200);
        app.Capture("workspace-covers-medium");
        int medium = CoverWidth(app);
        AppSession.Invoke(app.Find("CoverSizeButton"));
        app.InvokeByName(app.Text("RepositoryWorkspace.CoverLarge"));
        WaitUntil(() => CoverWidth(app) > medium, "larger covers");
        Thread.Sleep(800);
        app.Capture("workspace-covers-large");
        WaitUntil(() => app.ShellConfig()["WorkspaceCoverSize"]?.GetValue<string>() == "large", "the size is saved");
    }

    private static int CoverWidth(AppSession app)
    {
        AutomationElement element = app.FindByName("Look 1-1");
        while (element.ControlType != ControlType.Button && element.ControlType != ControlType.ListItem) element = element.Parent;
        return element.BoundingRectangle.Width;
    }

    [Fact]
    public void TheLoadersMenuLeadsToTheConversion()
    {
        using AppSession app = WithManyMods();
        app.Start();
        Assert.Contains("EFMI", app.Find("LoaderMenuButton", TimeSpan.FromSeconds(20)).Name, StringComparison.Ordinal);
        AppSession.Invoke(app.Find("LoaderMenuButton"));
        app.Find("LoaderMenuCheck", TimeSpan.FromSeconds(10));
        app.Find("LoaderMenuNew");
        app.Capture("workspace-loader-menu");
        // Without the plugin this leads to where it is installed.
        AppSession.Invoke(app.Find("LoaderMenuConvert"));
        app.WaitForSaved(shell => shell["CurrentPrimarySection"]?.GetValue<string>() == "plugins", "the Plugins page opens");
        Assert.False(app.Shows("ConvertNavButton"));
    }
}
