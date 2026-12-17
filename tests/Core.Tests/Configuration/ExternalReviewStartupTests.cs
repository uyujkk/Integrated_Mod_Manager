using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

// External review of 8fb2e2a, P2-31 to P2-34: settings that are missing at startup, previews after a restore, and
// handing off to the updater.
public sealed class ExternalReviewStartupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-startup-" + Guid.NewGuid().ToString("N"));

    public ExternalReviewStartupTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine([ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", .. parts]));

    [Fact]
    public void AMissingSettingsFileWithABackupIsRestoredFromIt()
    {
        string path = Path.Combine(_root, "beta-shell.json");
        var store = new ConfigurationFileStore(Path.Combine(_root, "backups"), backupInterval: TimeSpan.Zero);
        store.Write(path, "{\"a\":1}");
        store.Write(path, "{\"a\":2}");
        File.Delete(path);

        Assert.True(store.HasBackup(path));
        ConfigurationReadResult result = store.Read(path, ConfigurationFileStore.IsJsonObject);

        Assert.True(result.RestoredFromBackup);
        Assert.Equal("{\"a\":1}", result.Text);
        Assert.Equal("{\"a\":1}", File.ReadAllText(path));
    }

    [Fact]
    public void AFileThatWasNeverWrittenHasNoBackup()
    {
        var store = new ConfigurationFileStore(Path.Combine(_root, "backups"));
        Assert.False(store.HasBackup(Path.Combine(_root, "config.ini")));
        store.Write(Path.Combine(_root, "other.json"), "{}");
        store.Write(Path.Combine(_root, "other.json"), "{}");
        Assert.False(store.HasBackup(Path.Combine(_root, "config.ini")));
    }

    [Fact]
    public void StartupReadsTheBackupOfAMissingSettingsFileInsteadOfStartingOver()
    {
        string configuration = Source("Services", "Settings", "ConfigurationService.cs");
        Assert.Contains("if (!File.Exists(_services.ShellConfig.ShellConfigPath) && !_services.ShellConfig.HasBackup(_services.ShellConfig.ShellConfigPath))",
            configuration, StringComparison.Ordinal);
        Assert.Contains("if (!File.Exists(_services.ShellConfig.ConfigPath) && !_services.ShellConfig.HasBackup(_services.ShellConfig.ConfigPath))",
            configuration, StringComparison.Ordinal);
        string shell = Source("Services", "ShellConfigService.cs");
        Assert.Contains("!HasBackup(ConfigPath) && !HasBackup(ShellConfigPath)", shell, StringComparison.Ordinal);
    }

    [Fact]
    public void RecentOrphanPreviewsSurviveTheCleanup()
    {
        string root = Path.Combine(_root, "previews");
        var store = new PresetPreviewStore(root);
        string recent = store.Write("repo", "recent", [1]);
        string old = store.Write("repo", "old", [1]);
        File.SetLastWriteTimeUtc(store.Resolve(old)!, DateTime.UtcNow.AddDays(-40));

        int removed = store.RemoveOrphans([], TimeSpan.FromDays(30)).Removed;

        Assert.Equal(1, removed);
        Assert.True(File.Exists(store.Resolve(recent)));
        Assert.False(File.Exists(store.Resolve(old)));
    }

    [Fact]
    public void NoPreviewCleanupRightAfterSettingsWereRestored()
    {
        string configuration = Source("Services", "Settings", "ConfigurationService.cs");
        Assert.Contains("if (config is not null && !restoredShell) _services.PresetPreviews.RemoveOrphanPresetPreviews(config);",
            configuration, StringComparison.Ordinal);
        string previews = File.ReadAllText(Directory.GetFiles(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3"),
            "PresetPreviewService.cs", SearchOption.AllDirectories).Single());
        Assert.Contains("Store.RemoveOrphans(kept, OrphanPreviewGrace)", previews, StringComparison.Ordinal);
    }

    [Fact]
    public void TheUpdaterIsStartedOnlyAfterTheSettingsAreSaved()
    {
        string update = Source("Services", "AppUpdateService.cs");
        string start = ExternalReviewBackupTests.Method(update, "private async Task<bool> StartLocalUpdateAsync(string packagePath)");
        int save = start.IndexOf("if (!_services.Configuration.Save())", StringComparison.Ordinal);
        int launch = start.IndexOf("Process.Start(", StringComparison.Ordinal);
        Assert.True(save > 0 && launch > save);
        Assert.Contains("return false;", start[save..launch], StringComparison.Ordinal);
    }

    [Fact]
    public void OneApplicationUpdateRunsAtATimeWithItsOwnDownloadFile()
    {
        string update = Source("Services", "AppUpdateService.cs");
        string download = ExternalReviewBackupTests.Method(update, "private async Task DownloadAndInstallApplicationUpdateAsync(LatestReleaseInfo release)");
        Assert.Contains("_updateRunning", download, StringComparison.Ordinal);
        Assert.Contains("finalPath + \".\" + Guid.NewGuid().ToString(\"N\") + \".download\"", update, StringComparison.Ordinal);
        // Not handed off: the progress ends instead of staying at 100%.
        Assert.Contains("if (!await StartLocalUpdateAsync(finalPath))", update, StringComparison.Ordinal);
        string prompt = ExternalReviewBackupTests.Method(update, "public async Task PromptAndStartLocalUpdateAsync()");
        Assert.Contains("if (_updateRunning) return;", prompt, StringComparison.Ordinal);
    }

    // P3-03: opening a character from the dashboard refreshes the lists itself; the pending refresh of a repository
    // switch must not run after it.
    [Fact]
    public void OpeningACharacterFromTheDashboardConsumesThePendingRefresh()
    {
        string open = ExternalReviewBackupTests.Method(Source("MainWindow.DashboardHost.cs"), "private async Task OpenCharacterFromDashboardAsync(string path)");
        int consumed = open.IndexOf("_pendingRepositoryRefresh = false;", StringComparison.Ordinal);
        int refresh = open.IndexOf("await RefreshListsAsync();", StringComparison.Ordinal);
        Assert.True(consumed > 0 && refresh > consumed);
    }
}
