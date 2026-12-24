using System.Diagnostics;
using System.Text.Json.Nodes;

namespace IntegratedModManager.UI.Tests;

// Preset pictures (snapshots\preset-previews\<repository>\<preset>.jpg), written before stage J finish step 6 moves the
// preview code out of the window: pictures that a preset or state slot names are kept when the app starts, pictures
// nothing names are removed once they are 30 days old (newer ones may belong to presets that settings restored from a
// backup do not name yet, external review P2-32), and deleting a preset deletes its picture. Only AppSession's
// disposable copy is used.
public sealed class PresetPictureTests
{
    private static string Previews(AppSession app) => Path.Combine(app.AppFolder, "snapshots", "preset-previews", "ui-repository");

    private static void WaitUntil(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 15000) throw new TimeoutException(what);
            Thread.Sleep(100);
        }
    }

    [Fact]
    public void Presets_NamedPicturesStayOrphansGoAndDeletingAPresetDeletesItsPicture()
    {
        using AppSession app = AppSession.Configured((shell, _) =>
        {
            shell["CurrentPrimarySection"] = "repository";
            shell["RepositoryWorkspaceView"] = "presets";
            shell["SelectedConfigurationProfileId"] = "with-picture";
            shell["ConfigurationProfiles"] = new JsonArray(new JsonObject
            {
                ["Id"] = "with-picture", ["RepositoryId"] = "ui-repository", ["Name"] = "With picture",
                ["ModRelativePaths"] = new JsonArray(@"TestCharacter\TestModB"),
                ["IncludesPersistentState"] = false, ["PersistentStates"] = new JsonArray(),
                ["PreviewFile"] = "ui-repository/with-picture.jpg"
            });
            shell["ModPersistentSlots"] = new JsonArray(new JsonObject
            {
                ["Id"] = "slot-with-picture", ["RepositoryId"] = "ui-repository", ["ModRelativePath"] = @"TestCharacter\TestModA", ["Name"] = "Pictured",
                ["Values"] = new JsonArray(), ["PreviewFile"] = "ui-repository/slot-with-picture.jpg"
            });
            shell["CharacterOutfits"] = new JsonArray(new JsonObject
            {
                ["Id"] = "outfit-with-picture", ["RepositoryId"] = "ui-repository", ["Character"] = "TestCharacter", ["Name"] = "Pictured",
                ["ModRelativePaths"] = new JsonArray(@"TestCharacter\TestModB"), ["IncludesPersistentState"] = false, ["PersistentStates"] = new JsonArray(),
                ["PreviewFile"] = "ui-repository/outfit-with-picture.jpg"
            });
        });
        Directory.CreateDirectory(Previews(app));
        byte[] picture = File.ReadAllBytes(Path.Combine(app.TestData, "OnlineFixtures", "img", "mod-01.png"));
        foreach (string name in new[] { "with-picture.jpg", "slot-with-picture.jpg", "outfit-with-picture.jpg", "nobody-names-me.jpg", "recent-orphan.jpg" })
            File.WriteAllBytes(Path.Combine(Previews(app), name), picture);
        // An outfit's picture is named as well (OV-31), however old it is.
        File.SetLastWriteTimeUtc(Path.Combine(Previews(app), "outfit-with-picture.jpg"), DateTime.UtcNow.AddDays(-90));
        File.SetLastWriteTimeUtc(Path.Combine(Previews(app), "nobody-names-me.jpg"), DateTime.UtcNow.AddDays(-40));
        app.Start();

        // At startup: pictures a preset or slot names stay, the old one nothing names is removed, a recent one stays.
        WaitUntil(() => !File.Exists(Path.Combine(Previews(app), "nobody-names-me.jpg")), "the old orphan picture removed");
        Assert.True(File.Exists(Path.Combine(Previews(app), "with-picture.jpg")));
        Assert.True(File.Exists(Path.Combine(Previews(app), "slot-with-picture.jpg")));
        Assert.True(File.Exists(Path.Combine(Previews(app), "outfit-with-picture.jpg")));

        AppSession.Invoke(app.Find("DeleteConfigurationProfileButton", TimeSpan.FromSeconds(15)));
        AppSession.Invoke(app.FindByName(app.Text("Dialogs.Delete"), TimeSpan.FromSeconds(10)));
        WaitUntil(() => app.TryShellConfig()?["ConfigurationProfiles"]?.AsArray().Count == 0, "the preset deleted");
        WaitUntil(() => !File.Exists(Path.Combine(Previews(app), "with-picture.jpg")), "its picture deleted");
        Assert.True(File.Exists(Path.Combine(Previews(app), "slot-with-picture.jpg")));
        Assert.True(File.Exists(Path.Combine(Previews(app), "recent-orphan.jpg")));
        app.AssertNoErrors();
    }

    // The settings file is held open, so it cannot be saved: the preset stays, the user is told, and its picture is still
    // there for the next start. Once the file is free, deleting works.
    [Fact]
    public void DeletingAPreset_WhenTheSettingsCannotBeSavedKeepsItsPicture()
    {
        using AppSession app = AppSession.Configured((shell, _) =>
        {
            shell["CurrentPrimarySection"] = "repository";
            shell["RepositoryWorkspaceView"] = "presets";
            shell["SelectedConfigurationProfileId"] = "with-picture";
            shell["ConfigurationProfiles"] = new JsonArray(new JsonObject
            {
                ["Id"] = "with-picture", ["RepositoryId"] = "ui-repository", ["Name"] = "With picture",
                ["ModRelativePaths"] = new JsonArray(@"TestCharacter\TestModB"),
                ["IncludesPersistentState"] = false, ["PersistentStates"] = new JsonArray(),
                ["PreviewFile"] = "ui-repository/with-picture.jpg"
            });
        });
        Directory.CreateDirectory(Previews(app));
        string picture = Path.Combine(Previews(app), "with-picture.jpg");
        File.Copy(Path.Combine(app.TestData, "OnlineFixtures", "img", "mod-01.png"), picture);
        app.Start();
        void Delete()
        {
            WaitUntil(() => app.Find("DeleteConfigurationProfileButton", TimeSpan.FromSeconds(15)).IsEnabled, "the preset selected");
            AppSession.Invoke(app.Find("DeleteConfigurationProfileButton", TimeSpan.FromSeconds(15)));
            AppSession.Invoke(app.FindByName(app.Text("Dialogs.Delete"), TimeSpan.FromSeconds(10)));
        }

        using (new FileStream(Path.Combine(app.AppFolder, "beta-shell.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Delete();
            AppSession.Invoke(app.FindByName(app.Text("Dialogs.OK"), TimeSpan.FromSeconds(10)));
        }
        Assert.True(File.Exists(picture));
        Assert.Equal("with-picture", (string?)Assert.Single(app.ShellConfig()["ConfigurationProfiles"]!.AsArray())!["Id"]);

        // Still selected, so the button deletes it now.
        Delete();
        WaitUntil(() => app.TryShellConfig()?["ConfigurationProfiles"]?.AsArray().Count == 0, "the preset deleted");
        WaitUntil(() => !File.Exists(picture), "its picture deleted");
    }
}
