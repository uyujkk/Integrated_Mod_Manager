using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Shortcuts;
using IntegratedModManager.Core.Updates;

namespace IntegratedModManager.Core.Tests;

// External review of 8fb2e2a, P2-27 to P2-30: replacing a tracked Mod with its newer version, and checking for one.
public sealed class ExternalReviewModUpdateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-update-" + Guid.NewGuid().ToString("N"));
    private string Repo => Path.Combine(_root, "repo");
    private string Mod => Path.Combine(Repo, "Character", "Mod");
    private string Payload => Path.Combine(_root, "payload");
    private string Backups => Path.Combine(_root, "backups");

    public ExternalReviewModUpdateTests()
    {
        Directory.CreateDirectory(Mod);
        Directory.CreateDirectory(Payload);
        File.WriteAllText(Path.Combine(Mod, "old.ini"), "original");
        File.WriteAllText(Path.Combine(Payload, "new.ini"), "new version");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static string UpdatesSource() => File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services",
        "ModTrackingService.Updates.cs"));

    [Fact]
    public void AReplacementThatCannotMoveTheOriginalBackNamesWhereItIs()
    {
        int moves = 0;
        var error = Assert.Throws<ModUpdateRollbackFailedException>(() => ModUpdateReplacement.Replace(
            ModUpdateReplacement.Capture(Repo, Mod), Payload, Backups, "{}", (from, to) =>
            {
                // The original goes to the backup; putting the update in place and moving the original back both fail.
                if (++moves > 1) throw new IOException("in use");
                Directory.Move(from, to);
            }));

        Assert.False(Directory.Exists(Mod));
        Assert.Equal("original", File.ReadAllText(Path.Combine(error.BackupPath, "old.ini")));
        Assert.Contains(error.BackupPath, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AReplacementThatMovesTheOriginalBackFailsAsBefore()
    {
        int moves = 0;
        var error = Assert.Throws<IOException>(() => ModUpdateReplacement.Replace(
            ModUpdateReplacement.Capture(Repo, Mod), Payload, Backups, "{}", (from, to) =>
            {
                if (++moves == 2) throw new IOException("in use");
                Directory.Move(from, to);
            }));

        Assert.IsNotType<ModUpdateRollbackFailedException>(error);
        Assert.Equal("original", File.ReadAllText(Path.Combine(Mod, "old.ini")));
    }

    [Fact]
    public void ModUpdatePageNamesTheBackupWhenTheOriginalIsNotMovedBack()
    {
        string source = UpdatesSource();
        Assert.Contains("catch (ModUpdateRollbackFailedException rollback)", source, StringComparison.Ordinal);
        Assert.Contains("T(\"ModUpdates.OriginalNotMovedBack\", rollbackBackup)", source, StringComparison.Ordinal);
        Assert.Contains("result.BackupPath = rollbackBackup", source, StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateResultsStandOnlyForTheTrackingRecordTheyWereMadeFor()
    {
        string source = UpdatesSource();
        Assert.Contains("result.Origin = origin;", source, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(result.Origin, origin)", source, StringComparison.Ordinal);
        // A replacement updates the row a check made while it ran, not only the row it started from.
        Assert.Contains("_services.Tracking.Results.Where(item => Covers(item, origin)", source, StringComparison.Ordinal);
        string host = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "MainWindow.UpdatesHost.cs"));
        Assert.Equal(2, host.Split("ModTrackingService.Covers(result, origin)").Length - 1);
        string install = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "OnlineDownloads",
            "OnlineDownloadService.Install.cs"));
        Assert.Contains("_services.Tracking.Results.RemoveAll(result => string.Equals(result.Path, extractFolder", install, StringComparison.Ordinal);
    }

    [Fact]
    public void AFailedBatchDoesNotCountAsAFinishedCheck()
    {
        string check = ExternalReviewBackupTests.Method(UpdatesSource(), "public async Task CheckTrackedModUpdatesAsync(bool showDialogs)");
        Assert.Contains("failedIds.UnionWith(batch);", check, StringComparison.Ordinal);
        Assert.Contains("bool batchFailed = rateLimited || failedIds.Count > 0;", check, StringComparison.Ordinal);
        int guard = check.IndexOf("if (!batchFailed)", StringComparison.Ordinal);
        int advance = check.IndexOf("LastCheckUtc = DateTimeOffset.UtcNow;", StringComparison.Ordinal);
        Assert.True(guard > 0 && advance > guard);
        Assert.Contains("ScheduleRetryAfterFailedCheck();", check, StringComparison.Ordinal);
    }

    private static ShortcutBinding Automatic(DetectedModShortcut shortcut)
        => new(shortcut.Shortcut, "auto " + shortcut.Target) { AutoSection = shortcut.Section, AutoTarget = shortcut.Target };

    [Fact]
    public void RebuildReadsAutomaticBindingsAgainAndKeepsTheUsersOwn()
    {
        var existing = new List<ShortcutBinding>
        {
            new("VK_F1", "old automatic") { AutoSection = "KeyOld", AutoTarget = "$old" },
            new("VK_F2", "my own note"),
            new("VK_F3", "my override"),
        };
        DetectedModShortcut[] detected =
        [
            new("VK_F3", "KeyNew3", "cycle", "$c", "mod.ini"),
            new("VK_F4", "KeyNew4", "cycle", "$d", "mod.ini"),
        ];

        List<ShortcutBinding> rebuilt = ModShortcutRebuild.Merge(existing, detected, Automatic, 256);

        Assert.Equal(["VK_F2", "VK_F3", "VK_F4"], rebuilt.Select(binding => binding.Shortcut));
        Assert.Equal("my override", rebuilt[1].Action);
        Assert.Equal("$d", rebuilt[2].AutoTarget);
        Assert.DoesNotContain(rebuilt, binding => binding.AutoSection == "KeyOld");
    }

    [Fact]
    public void RebuildKeepsToTheLimit()
    {
        DetectedModShortcut[] detected = Enumerable.Range(0, 5).Select(i => new DetectedModShortcut("K" + i, "S" + i, "cycle", "$" + i, "mod.ini")).ToArray();
        Assert.Equal(3, ModShortcutRebuild.Merge([new("M", "mine")], detected, Automatic, 3).Count);
    }

    [Fact]
    public void AReplacementRebuildsTheAutomaticBindings()
    {
        string source = UpdatesSource();
        int committed = source.IndexOf("committed = true;", StringComparison.Ordinal);
        int rebuild = source.IndexOf("await _services.ShortcutBindings.RebuildAutomaticAsync(result.Path);", StringComparison.Ordinal);
        Assert.True(committed > 0 && rebuild > committed);
    }
}
