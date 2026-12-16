using IntegratedModManager.Core.Configuration;

namespace IntegratedModManager.Core.Tests;

public sealed class ConfigurationFileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-config-store-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = new(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
    private string Config => Path.Combine(_root, "config.ini");
    private string Backups => Path.Combine(_root, "backups", "config");

    public ConfigurationFileStoreTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // Core review of c11cd84, finding 13: with the shell validator a file whose field has the wrong type falls back to
    // the newest backup that reads, instead of passing as "a JSON object" and failing later.
    [Fact]
    public void Read_WithTheShellValidatorRestoresTheBackupOfAFileWithAWrongType()
    {
        string shell = Path.Combine(_root, "beta-shell.json");
        const string good = """{ "Repositories": [ { "Id": "repoA", "SourcePath": "D:\\Mods" } ] }""";
        ConfigurationFileStore store = Store();
        store.Write(shell, good);
        store.Write(shell, """{ "Repositories": [] }""");
        File.WriteAllText(shell, """{ "Repositories": "bad" }""");

        ConfigurationReadResult result = store.Read(shell, ModFolderCopier.WinUI.BetaShellConfig.IsValidText);

        // The second write backed up the first; the second's content was then overwritten by the damaged one.
        Assert.True(result.RestoredFromBackup);
        Assert.Equal(good, result.Text);
        Assert.Equal(result.Text, File.ReadAllText(shell));
    }

    [Fact]
    public void PreserveUnreadable_KeepsACopyOnceAndNothingForAMissingFile()
    {
        string shell = Path.Combine(_root, "beta-shell.json");
        ConfigurationFileStore store = Store();
        Assert.Null(store.PreserveUnreadable(shell));
        File.WriteAllText(shell, """{ "Repositories": "bad" }""");

        string copy = Assert.IsType<string>(store.PreserveUnreadable(shell));
        _now = _now.AddMinutes(1);
        string again = Assert.IsType<string>(store.PreserveUnreadable(shell));
        File.WriteAllText(shell, """{ "Repositories": 7 }""");
        string other = Assert.IsType<string>(store.PreserveUnreadable(shell));

        Assert.Equal(_root, Path.GetDirectoryName(copy));
        Assert.StartsWith("beta-shell.json.unreadable-", Path.GetFileName(copy), StringComparison.Ordinal);
        Assert.Equal("""{ "Repositories": "bad" }""", File.ReadAllText(copy));
        Assert.Equal(copy, again);
        Assert.NotEqual(copy, other);
        Assert.Equal("""{ "Repositories": 7 }""", File.ReadAllText(other));
    }

    [Fact]
    public void Write_ReplacesTheFileWithoutBomOrTemporaryLeftovers()
    {
        Store().Write(Config, "source_dir=x\n");

        Assert.Equal("source_dir=x\n", File.ReadAllText(Config));
        Assert.NotEqual(0xEF, File.ReadAllBytes(Config)[0]);
        Assert.Equal([Config], Directory.GetFiles(_root));
        Assert.False(Directory.Exists(Backups));
    }

    // Another process reading the file (here: a handle that closes during the first wait) only delays the replace. A UI
    // test reading the settings while the app saved them once failed the save with "access denied".
    [Fact]
    public void Write_RetriesWhileAnotherProcessHasTheFileOpen()
    {
        File.WriteAllText(Config, "old");
        var reader = new FileStream(Config, FileMode.Open, FileAccess.Read, FileShare.Read);
        var waits = new List<TimeSpan>();
        var store = new ConfigurationFileStore(Backups, 10, TimeSpan.FromMinutes(10), () => _now, wait =>
        {
            waits.Add(wait);
            reader.Dispose();
        });

        store.Write(Config, "new");

        Assert.Equal("new", File.ReadAllText(Config));
        Assert.Single(waits);
        Assert.Equal([Config], Directory.GetFiles(_root));
    }

    [Fact]
    public void Write_FailsAfterTheRetriesWhenTheFileStaysOpen()
    {
        File.WriteAllText(Config, "old");
        int waits = 0;
        var store = new ConfigurationFileStore(Backups, 10, TimeSpan.FromMinutes(10), () => _now, _ => waits++);
        using (new FileStream(Config, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception error = Assert.ThrowsAny<Exception>(() => store.Write(Config, "new"));
            Assert.True(error is UnauthorizedAccessException or IOException, error.ToString());
        }

        Assert.Equal(5, waits);
        Assert.Equal("old", File.ReadAllText(Config));
        Assert.Equal([Config], Directory.GetFiles(_root));
    }

    [Fact]
    public void Write_BacksUpTheOldFileAtMostOncePerInterval()
    {
        ConfigurationFileStore store = Store();
        store.Write(Config, "v1");
        store.Write(Config, "v2");
        _now += TimeSpan.FromMinutes(5);
        store.Write(Config, "v3");
        _now += TimeSpan.FromMinutes(6);
        store.Write(Config, "v4");

        string[] backups = Directory.GetFiles(Backups).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["v1", "v3"], backups.Select(File.ReadAllText));
        Assert.All(backups, backup => Assert.StartsWith("config.ini.", Path.GetFileName(backup)));
        Assert.Equal("v4", File.ReadAllText(Config));
    }

    [Fact]
    public void Write_KeepsOnlyTheNewestBackups()
    {
        ConfigurationFileStore store = Store(keepBackups: 2);
        for (int version = 1; version <= 5; version++)
        {
            store.Write(Config, "v" + version);
            File.SetLastWriteTimeUtc(Config, new DateTime(2026, 1, version, 0, 0, 0, DateTimeKind.Utc));
            _now += TimeSpan.FromMinutes(11);
        }

        Assert.Equal(["v3", "v4"], Directory.GetFiles(Backups).Select(File.ReadAllText).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Read_ReturnsValidTextWithoutTouchingBackups()
    {
        File.WriteAllText(Config, "source_dir=ok");

        ConfigurationReadResult result = Store().Read(Config, LegacyConfigFile.IsValid);

        Assert.Equal(new ConfigurationReadResult("source_dir=ok", false), result);
    }

    [Fact]
    public void Read_RestoresTheNewestValidBackupWhenTheFileIsDamaged()
    {
        Directory.CreateDirectory(Backups);
        Backup("config.ini.20261001-000000000.bak", "source_dir=older", new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        Backup("config.ini.20261002-000000000.bak", "source_dir=newer", new DateTime(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc));
        Backup("config.ini.20261003-000000000.bak", "damaged too", new DateTime(2026, 10, 3, 0, 0, 0, DateTimeKind.Utc));
        Backup("other.json.20261004-000000000.bak", "source_dir=wrong file", new DateTime(2026, 10, 4, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Config, "garbage");

        ConfigurationReadResult result = Store().Read(Config, LegacyConfigFile.IsValid);

        Assert.Equal("source_dir=newer", result.Text);
        Assert.True(result.RestoredFromBackup);
        Assert.Equal("source_dir=newer", File.ReadAllText(Config));
        // PR #194 re-check: the damaged file is copied aside before the backup replaces it.
        string copy = Assert.IsType<string>(result.DamagedCopy);
        Assert.Equal("garbage", File.ReadAllText(copy));
        Assert.Equal([Config, copy], Directory.GetFiles(_root).Order(StringComparer.Ordinal));
        Assert.StartsWith("config.ini.unreadable-", Path.GetFileName(copy), StringComparison.Ordinal);
    }

    // PR #194 re-check: a newest backup that could not be read ended the search, so an older good one was never tried.
    [Fact]
    public void Read_SkipsABackupThatCannotBeReadForAnOlderOne()
    {
        Directory.CreateDirectory(Backups);
        Backup("config.ini.20261001-000000000.bak", "source_dir=older", new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        Backup("config.ini.20261002-000000000.bak", "source_dir=newer", new DateTime(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Config, "garbage");

        ConfigurationReadResult result;
        using (new FileStream(Path.Combine(Backups, "config.ini.20261002-000000000.bak"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = Store().Read(Config, LegacyConfigFile.IsValid);
        }

        Assert.True(result.RestoredFromBackup);
        Assert.Equal("source_dir=older", result.Text);
        Assert.Equal("source_dir=older", File.ReadAllText(Config));
    }

    // PR #194 re-check: an earlier copy that could not be read stopped the new copy, and with it the restore.
    [Fact]
    public void Read_AnEarlierCopyThatCannotBeReadDoesNotStopTheRestore()
    {
        Directory.CreateDirectory(Backups);
        Backup("config.ini.20261001-000000000.bak", "source_dir=saved", DateTime.UtcNow);
        File.WriteAllText(Config, "garbage");
        string earlier = Path.Combine(_root, "config.ini.unreadable-20261001-000000000");
        File.WriteAllText(earlier, "garbage");

        ConfigurationReadResult result;
        using (new FileStream(earlier, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = Store().Read(Config, LegacyConfigFile.IsValid);
        }

        Assert.True(result.RestoredFromBackup);
        Assert.Equal("source_dir=saved", File.ReadAllText(Config));
        string copy = Assert.IsType<string>(result.DamagedCopy);
        Assert.NotEqual(earlier, copy);
        Assert.Equal("garbage", File.ReadAllText(copy));
    }

    [Fact]
    public void Read_LeavesTheDamagedFileWhenItCannotBeCopiedAside()
    {
        Directory.CreateDirectory(Backups);
        Backup("config.ini.20261001-000000000.bak", "source_dir=saved", DateTime.UtcNow);
        File.WriteAllText(Config, "garbage");

        using (new FileStream(Config, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Store().Read(Config, LegacyConfigFile.IsValid));
        }

        Assert.Equal("garbage", File.ReadAllText(Config));
        Assert.Equal([Config], Directory.GetFiles(_root));
    }

    [Fact]
    public void Read_RestoresABackupWhenTheFileIsMissing()
    {
        Directory.CreateDirectory(Backups);
        Backup("config.ini.20261001-000000000.bak", "source_dir=saved", DateTime.UtcNow);

        ConfigurationReadResult result = Store().Read(Config, LegacyConfigFile.IsValid);
        Assert.True(result.RestoredFromBackup);
        Assert.Null(result.DamagedCopy);
        Assert.Equal("source_dir=saved", File.ReadAllText(Config));
    }

    [Fact]
    public void Read_DamagedFileWithoutUsableBackupThrowsAndKeepsTheFile()
    {
        File.WriteAllText(Config, "garbage");

        Assert.Throws<InvalidDataException>(() => Store().Read(Config, LegacyConfigFile.IsValid));
        Assert.Equal("garbage", File.ReadAllText(Config));
    }

    [Theory]
    [InlineData("{}", true)]
    [InlineData("{\"Repositories\":[]}", true)]
    [InlineData("[]", false)]
    [InlineData("null", false)]
    [InlineData("{", false)]
    [InlineData("", false)]
    public void IsJsonObject_AcceptsOnlyAJsonObject(string text, bool expected)
    {
        Assert.Equal(expected, ConfigurationFileStore.IsJsonObject(text));
    }

    private ConfigurationFileStore Store(int keepBackups = 10) => new(Backups, keepBackups, TimeSpan.FromMinutes(10), () => _now);

    private void Backup(string name, string content, DateTime lastWriteUtc)
    {
        string path = Path.Combine(Backups, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }
}
