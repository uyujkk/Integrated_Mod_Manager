using IntegratedModManager.Core.Deployment;

namespace ModFolderCopier.WinUI;

// What the user changed in the copies loaders read. A copy goes when its Mod is disabled and the next comes from the
// library, so its changed INI files, and EFF's saved values, are kept in between (CopiedModSettings).
internal sealed partial class InstallService
{
    public CopiedModSettings CopiedSettings { get; } = new(Path.Combine(AppContext.BaseDirectory, "backups", "copied-settings"));

    /// <summary>
    /// Keeps the changed settings of a copy that is about to be removed. A folder that is no recorded copy is not looked
    /// at. When they cannot be kept this throws, so the copy is not removed with them.
    /// </summary>
    public void KeepCopiedSettings(WorkspaceRepository repository, string deployedPath)
    {
        if (CopySourceOf(repository, deployedPath) is { } mod) CopiedSettings.Keep(repository.Id, mod, deployedPath);
    }

    /// <summary>Puts the kept settings into an unfinished copy. Safe off the window's thread.</summary>
    public CopiedSettingsResult PutCopiedSettings(WorkspaceRepository repository, string sourcePath, string preparedFolder)
        => CopiedSettings.PutInto(repository.Id, Path.GetRelativePath(repository.SourcePath, sourcePath), preparedFolder);

    /// <summary>Says which kept files were not put back because the Mod is another version now, and where they are.</summary>
    public void ReportCopiedSettings(WorkspaceRepository repository, string sourcePath, CopiedSettingsResult result)
    {
        string mod = Path.GetRelativePath(repository.SourcePath, sourcePath);
        if (result.NotPut.Count > 0)
            services.Status.Notify(T("CopiedSettings.NotPut", Path.GetFileName(sourcePath), string.Join(T("Common.ListSeparator"), result.NotPut),
                CopiedSettings.FilesOf(repository.Id, mod)), Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning);
    }

    private string? CopySourceOf(WorkspaceRepository repository, string deployedPath)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(deployedPath));
        return CopyRecordsSnapshot().Where(record => string.Equals(record.RepositoryId, repository.Id, StringComparison.Ordinal)
                && record.SourceRelativePath.Length > 0 && record.DeployedPath.Length > 0
                && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(record.DeployedPath)), path, StringComparison.OrdinalIgnoreCase))
            .MaxBy(record => record.RecordedAtUtc)?.SourceRelativePath;
    }
}
