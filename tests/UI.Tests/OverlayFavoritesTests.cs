using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace IntegratedModManager.UI.Tests;

// OV-05: starring Mods on the overlay's Mods page. A star belongs to its repository and path, so the same path starred
// in another repository is not starred here; starred Mods come first; "only favourites" lists them with the ones whose
// folder is gone, which can be removed; nothing of this changes what is deployed.
public sealed class OverlayFavoritesTests
{
    private static void WaitUntil(Func<bool> condition, string what, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > seconds * 1000) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    private static JsonObject Favorite(string repository, string path) => new() { ["RepositoryId"] = repository, ["RelativePath"] = path };

    private static string[] Saved(AppSession app) => [.. (app.ReadSaved()["OverlayFavoriteMods"]?.AsArray() ?? [])
        .Select(item => $"{item!["RepositoryId"]}:{item["RelativePath"]}").Order()];

    private static string[] Rows(Window overlay)
        => [.. overlay.FindAllDescendants(cf => cf.ByAutomationId("OverlayModItem")).Select(row => row.Name)];

    private static AutomationElement Star(Window overlay, string name)
        => AppSession.FindIn(overlay, cf => cf.ByAutomationId("OverlayModFavorite").And(cf.ByName(name)), name);

    [Fact]
    public void Overlay_StarsBelongToTheirRepository_ComeFirst_AndGoneOnesCanBeRemoved()
    {
        using AppSession app = AppSession.Configured((shell, session) =>
        {
            OverlaySamples.Apply(shell, session);
            shell["OverlayFavoriteMods"] = new JsonArray(
                Favorite("ui-repository", @"TestCharacter\TestModB"),
                Favorite("ui-repository", @"TestCharacter\Gone"),
                Favorite("other-repository", @"TestCharacter\TestModA"));
        }).Start();
        string loader = Path.Combine(app.TestData, "Loader", "Mods");
        string[] deployed = [.. Directory.GetDirectories(loader).Select(Path.GetFileName).Order()!];

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.F9);
        Window? overlay = null;
        WaitUntil(() => (overlay = app.FindWindow(window => window.Title.StartsWith("IMM ", StringComparison.Ordinal))) is not null, "the overlay");
        Thread.Sleep(1200);
        AppSession.ShowOverlayPage(overlay!, "OverlayModsTab");

        // B is starred here and comes first; A is starred only in another repository.
        WaitUntil(() => Rows(overlay!).SequenceEqual(["TestModB", "TestModA"]), "B first, then A: " + string.Join(",", Rows(overlay!)));
        Star(overlay!, app.Text("Overlay.Unstar") + " · TestModB");
        Star(overlay!, app.Text("Overlay.Star") + " · TestModA");

        // Only favourites: B from any character, and the starred Mod whose folder is gone.
        AppSession.Invoke(AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayModFavoritesOnly"), "favourites only"));
        WaitUntil(() => Rows(overlay!).SequenceEqual(["TestCharacter · TestModB"]), "only B: " + string.Join(",", Rows(overlay!)));
        AutomationElement gone = AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayModFavoriteMissing"), "the gone favourite");
        Assert.Contains(@"TestCharacter\Gone", gone.Name, StringComparison.Ordinal);
        AppSession.Invoke(AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayModFavoriteRemove"), "remove"));
        WaitUntil(() => overlay!.FindFirstDescendant(cf => cf.ByAutomationId("OverlayModFavoriteMissing")) is null, "the gone favourite removed");
        WaitUntil(() => Saved(app).SequenceEqual([@"other-repository:TestCharacter\TestModA", @"ui-repository:TestCharacter\TestModB"]),
            "saved without the gone one: " + string.Join(",", Saved(app)));

        // Back to the character's list; starring A here adds this repository's star beside the other one.
        AppSession.Invoke(AppSession.FindIn(overlay!, cf => cf.ByAutomationId("OverlayModFavoritesOnly"), "favourites only"));
        WaitUntil(() => Rows(overlay!).Length == 2, "both Mods again");
        AppSession.Invoke(Star(overlay!, app.Text("Overlay.Star") + " · TestModA"));
        WaitUntil(() => Saved(app).Contains(@"ui-repository:TestCharacter\TestModA"), "A starred here: " + string.Join(",", Saved(app)));
        Assert.Contains(@"other-repository:TestCharacter\TestModA", Saved(app));

        Assert.Equal(deployed, Directory.GetDirectories(loader).Select(Path.GetFileName).Order());
        Assert.True(app.IsRunning);
        app.AssertNoErrors();
    }
}
