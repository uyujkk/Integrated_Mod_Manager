using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Repository;

namespace ModFolderCopier.WinUI;

internal sealed partial class WorkspaceService
{
    /// <summary>
    /// A Mod's deployment state in the loader folder: not configured, not deployed, linked, copied, or another folder
    /// under its name (stage J finish, step 7b). Linked and copied only when the folder is this Mod's: a link to it, or
    /// a copy the records give to it. A folder with the name only, such as another same-named Mod's, is not shown as
    /// deployed (external review P2-21). Read only: nothing is claimed by its content for a list.
    /// </summary>
    public string FolderCopyState(string targetDir, string directoryPath, Func<string, string, bool>? ownsByRecord = null)
    {
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return T("Localization.NotConfigured");
        }

        string targetPath = ModDeploymentLayout.DeployedPath(targetDir, directoryPath);
        if (!Directory.Exists(targetPath) && !File.Exists(targetPath))
        {
            return T("Localization.NotDeployed");
        }

        return ModDeploymentIdentity.Of(directoryPath, targetPath, ownsByRecord ?? CopiesByRecord(_services.Repositories.Selected)) switch
        {
            ModDeploymentKind.Linked => T("Localization.Linked"),
            ModDeploymentKind.OwnedCopy => T("Localization.Copied"),
            ModDeploymentKind.NotDeployed => T("Localization.NotDeployed"),
            _ => T("Localization.OtherFolder")
        };
    }

    /// <summary>
    /// The read-only check of the copy records for <paramref name="repository"/>, made on the window's thread before a
    /// scan reads the loader folder on another (external review P2-21).
    /// </summary>
    public Func<string, string, bool> CopiesByRecord(WorkspaceRepository? repository)
        => repository is null ? (_, _) => false : _services.Install.CopyLedger(repository).OwnsByRecord;

    /// <summary>A character of the repository was renamed (#108): its local tags and tag filters name the new folder.</summary>
    public void RenameCharacterTags(WorkspaceRepository repository, CharacterRenamePlan plan, ReferenceUndoLog log)
    {
        if (LocalLibraries.TryGetValue(WorkspaceIdentity.Library(repository.Id, repository.SourcePath), out LocalLibraryState? tags))
        {
            log.Rekey(tags.ModTags, plan.MapRelative);
            log.Rekey(tags.ModPreviewFiles, plan.MapRelative);
            foreach (LocalModFilter filter in tags.Filters)
                log.Rewrite(() => filter.Character, value => filter.Character = value, plan.MapRelative);
        }
    }
}
