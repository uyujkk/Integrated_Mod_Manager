using IntegratedModManager.Core.Updates;

namespace IntegratedModManager.Core.Tests;

public sealed class ModUpdateBackupsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("imm-old-mods-").FullName;
    private static readonly DateTime Now = DateTime.UtcNow;
    private string Backups => Path.Combine(_root, ".imm-mod-update-backups");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Add(int daysAgo, int bytes)
    {
        string folder = Path.Combine(Backups, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "original", "textures"));
        File.WriteAllText(Path.Combine(folder, "update.json"), "{}");
        File.WriteAllBytes(Path.Combine(folder, "original", "textures", "x.dds"), new byte[bytes - 2]);
        Directory.SetCreationTimeUtc(folder, Now.AddDays(-daysAgo));
        return folder;
    }

    [Fact]
    public void TheOldestGoUntilTheRestFitButTheNewOnesStay()
    {
        string oldest = Add(30, 1000), older = Add(20, 1000), old = Add(10, 1000), recent = Add(2, 1000), newest = Add(0, 1000);
        Assert.Empty(ModUpdateBackups.Prune(Backups, 5000, Now - ModUpdateBackups.KeptFor));
        Assert.Equal([oldest, older], ModUpdateBackups.Prune(Backups, 3000, Now - ModUpdateBackups.KeptFor).Select(item => item.Path));
        // Even above the limit nothing of the last days goes.
        Assert.Equal([old], ModUpdateBackups.Prune(Backups, 500, Now - ModUpdateBackups.KeptFor).Select(item => item.Path));
        Assert.True(Directory.Exists(recent) && Directory.Exists(newest));
        // Asked for by the user, all go.
        Assert.Equal(2, ModUpdateBackups.Prune(Backups, 0, DateTime.MaxValue).Count);
        Assert.Empty(Directory.GetDirectories(Backups));
    }

    [Fact]
    public void WhatIsNotABackupIsLeftAlone()
    {
        string backup = Add(30, 1000), named = Directory.CreateDirectory(Path.Combine(Backups, "My own Mod")).FullName, bare = Directory.CreateDirectory(Path.Combine(Backups, Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(named, "update.json"), "{}");
        File.WriteAllText(Path.Combine(bare, "mod.ini"), "x");
        Assert.Equal((backup, 1000L), ModUpdateBackups.Read(Backups).Select(item => (item.Path, item.Size)).Single());
        ModUpdateBackups.Prune(Backups, 0, DateTime.MaxValue);
        Assert.False(Directory.Exists(backup));
        Assert.True(File.Exists(Path.Combine(named, "update.json")) && File.Exists(Path.Combine(bare, "mod.ini")));
        Assert.Empty(ModUpdateBackups.Read(Path.Combine(_root, "none")));
    }

    [Fact]
    public void TheyLieBesideTheRepository()
    {
        Assert.Equal(@"F:\Mods\.imm-mod-update-backups", ModUpdateBackups.FolderFor(@"F:\Mods\EFMI\"));
        Assert.Null(ModUpdateBackups.FolderFor(@"F:\"));
        Assert.Null(ModUpdateBackups.FolderFor(" "));
    }
}
