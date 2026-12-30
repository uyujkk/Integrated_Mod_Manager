using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Updates;

namespace ModFolderCopier.WinUI;

/// <summary>
/// How much the backups and caches take, and cleaning them up: by themselves above a limit, or when the user asks for it in
/// the settings. Settings files, their backups and the records of what is installed are not among them.
/// </summary>
internal sealed class StorageService(AppServices services)
{
    // The pictures and pages are downloaded again when they are missing. Characters and categories are few and stay.
    private static readonly string[] OnlineFolders = ["online-images", "online-pages", "online-details", "eff"];
    private static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static string Cache(string name) => Path.Combine(AppContext.BaseDirectory, "cache", name);

    // The updater keeps them beside the app's own folder.
    private static string? InstallFolder => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));

    private static string? AppUpdatesFolder => InstallFolder is { } root ? Path.Combine(root, "backups", "updates") : null;

    private string[] OldModFolders()
        => [.. services.Repositories.Items.Select(item => ModUpdateBackups.FolderFor(item.SourcePath)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>What there is to show: the conversion's data only with a plugin for it.</summary>
    public IReadOnlyList<StorageKind> Kinds
        => services.Plugins.HasConverter ? Enum.GetValues<StorageKind>() : [.. Enum.GetValues<StorageKind>().Where(kind => kind != StorageKind.Conversion)];

    public async Task<long> MeasureAsync(StorageKind kind)
    {
        if (kind == StorageKind.Conversion) return services.Plugins.Converter is var (plugin, _) ? await services.Plugins.DataBytesAsync(plugin.Id) : 0;
        string[] folders = kind switch
        {
            StorageKind.OldMods => OldModFolders(),
            StorageKind.Installs => [services.Deployment.InstallBackupPath],
            StorageKind.AppUpdates => AppUpdatesFolder is { } updates ? [updates] : [],
            _ => [.. OnlineFolders.Select(Cache)]
        };
        return await Task.Run(() => kind == StorageKind.OldMods ? folders.Sum(folder => ModUpdateBackups.Read(folder).Sum(item => item.Size)) : folders.Sum(SizeOf));
    }

    /// <summary>Something is under way that still needs it.</summary>
    public bool IsBusy(StorageKind kind) => kind switch
    {
        StorageKind.OldMods => services.Tracking.InProgress.Count > 0 || services.Plugins.IsRunning,
        StorageKind.Conversion => services.Plugins.IsRunning,
        // An update that was broken off is put back from there.
        StorageKind.AppUpdates => InstallFolder is { } root && File.Exists(Path.Combine(root, ".update-in-progress")),
        _ => false
    };

    /// <summary>Deletes all of it that is not in use, and nothing that is still needed to undo the last change.</summary>
    public async Task ClearAsync(StorageKind kind)
    {
        switch (kind)
        {
            case StorageKind.OldMods:
                string[] folders = OldModFolders();
                await Task.Run(() => PruneOldMods(folders, 0, DateTime.MaxValue));
                break;
            case StorageKind.Installs:
                await Task.Run(services.Install.ClearInstallBackups);
                await services.Install.RefreshBackupListAsync();
                break;
            case StorageKind.AppUpdates:
                if (AppUpdatesFolder is { } updates) await Task.Run(() => ClearFiles(updates));
                break;
            case StorageKind.Online:
                await Task.Run(() => { foreach (string name in OnlineFolders) ClearFiles(Cache(name)); });
                break;
            case StorageKind.Conversion when services.Plugins.Converter is var (plugin, _):
                await services.Plugins.CleanAsync(plugin);
                break;
        }
    }

    /// <summary>Keeps the older versions of Mods under the limit for backups; those of the last days always stay.</summary>
    public void PruneOldMods()
        => PruneOldMods(OldModFolders(), InstallBackupPruning.LimitBytes(services.ShellSettings.InstallBackupLimitGb), DateTime.UtcNow - ModUpdateBackups.KeptFor);

    private static void PruneOldMods(string[] folders, long limitBytes, DateTime keepAfterUtc)
    {
        foreach (string folder in folders)
        {
            try { ModUpdateBackups.Prune(folder, limitBytes, keepAfterUtc, ex => AppLog.LogApplicationIssue("Remove an older version of a Mod", ex)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.LogApplicationIssue("Read the older versions of Mods", ex); }
        }
    }

    private static long SizeOf(string folder)
    {
        try { return Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*", Everything).Sum(file => file.Length) : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    // The folder itself stays, the app may be about to write into it. A file in use is left.
    private static void ClearFiles(string folder)
    {
        if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
        foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles("*", Everything).ToArray())
        {
            try
            {
                if (file.IsReadOnly) file.IsReadOnly = false;
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (string empty in Directory.EnumerateDirectories(folder, "*", Everything).OrderByDescending(path => path.Length).ToArray())
        {
            try { if (!Directory.EnumerateFileSystemEntries(empty).Any()) Directory.Delete(empty); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
