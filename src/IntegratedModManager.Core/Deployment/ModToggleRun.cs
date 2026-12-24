namespace IntegratedModManager.Core.Deployment;

/// <summary>Whether a toggle removes the Mod's deployed folder or puts the Mod there.</summary>
public enum ModToggleKind
{
    /// <summary>The Mod is deployed: its copy or link goes.</summary>
    Remove,
    /// <summary>The Mod is not deployed: it is copied or linked in, replacing the character's other links if asked.</summary>
    Install
}

/// <summary>Where a toggle was when it stopped.</summary>
public enum ModToggleStage
{
    /// <summary>Backing up the folders it may change.</summary>
    Backup,
    /// <summary>Checking that the repository, the Mod and the folders are still what the user agreed to.</summary>
    Check,
    /// <summary>Removing the Mod's folder, or the character's other links.</summary>
    RemoveOld,
    /// <summary>Copying or linking the Mod in.</summary>
    Deploy,
    /// <summary>Noting the change in its backup so it can be undone.</summary>
    Commit,
    /// <summary>After the change was committed: saving records, reading the loader folder again.</summary>
    AfterCommit
}

/// <summary>One enable or disable, after the user agreed to it.</summary>
/// <param name="Kind">Remove or install.</param>
/// <param name="TargetPath">The Mod's deployed folder.</param>
/// <param name="SiblingLinks">
/// For an install, the character's other deployed folders it replaces (links, or the manager's copies, OV-16). For a
/// remove, more folders removed in the same change after the target (a character's original look, OV-18): a failure
/// on any of them puts back those already removed.
/// </param>
public sealed record ModToggleRequest(ModToggleKind Kind, string TargetPath, IReadOnlyList<string> SiblingLinks);

/// <summary>What a toggle changed and where it stopped.</summary>
/// <param name="FailedStage">Null when it finished.</param>
/// <param name="Committed">The change was committed (a later failure undoes nothing).</param>
/// <param name="BackupKept">
/// A folder to remove was not as backed up and nothing was changed; the backup is kept, since only it holds what was
/// there (TargetRemoval.NotAsBackedUp). The caller marks the folder's records for review.
/// </param>
/// <param name="SetAside">With <paramref name="BackupKept"/>: that folder could not be put back and was left beside it.</param>
/// <param name="Touched">The folders the change began to write.</param>
/// <param name="Left">What the change made of each touched folder: gone, or the copy or link it placed.</param>
/// <param name="Error">Why it stopped; with a rollback that failed too, both.</param>
/// <param name="ChangedFolder">The folder that was not as backed up, so that the change stopped there; it may be one of several.</param>
public sealed record ModToggleResult(
    ModToggleStage? FailedStage, bool Committed, bool BackupKept, bool SetAside,
    IReadOnlyList<string> Touched, IReadOnlyDictionary<string, string> Left, Exception? Error, string? ChangedFolder = null)
{
    /// <summary>It finished without an error.</summary>
    public bool Succeeded => Error is null;
}

/// <summary>
/// The parts of a toggle that touch the disk and the records, given by the caller (the app's install service, or a
/// test's own folders). <see cref="ModToggleRun"/> decides the order and what is undone when one fails.
/// </summary>
public interface IModToggleSteps
{
    /// <summary>Backs up every folder the change may touch and returns the backup.</summary>
    Task<string> BackUpAsync();

    /// <summary>Throws when the repository, the Mod or a folder is no longer what the user agreed to.</summary>
    Task CheckStillAgreedAsync();

    /// <summary>Removes a folder only as its backup holds it (<see cref="ModInstallTransactions.RemoveAsBackedUp"/>).</summary>
    Task<TargetRemoval> RemoveAsBackedUpAsync(string backup, string target);

    /// <summary>The error for a folder that was not removed because it was not as backed up.</summary>
    Exception NotRemoved(string target, TargetRemoval removal);

    /// <summary>A folder was removed but left files at <paramref name="leftAt"/>.</summary>
    void LeftBehind(string target, string leftAt);

    /// <summary>The Mod's own folder is gone: its copy record goes too.</summary>
    void Removed(string target);

    /// <summary>Copies or links the Mod in, calling <paramref name="placed"/> with what it put there once it is there.</summary>
    Task DeployAsync(Action<string> placed);

    /// <summary>Notes the change in its backup, with what it left at each folder.</summary>
    Task CommitAsync(string backup, IReadOnlyDictionary<string, string> left);

    /// <summary>What follows a committed change; a failure here undoes nothing.</summary>
    Task AfterCommitAsync();

    /// <summary>Deletes a backup of a change that changed nothing.</summary>
    void Discard(string backup);

    /// <summary>Puts back only the touched folders, and only where they are still what the change left.</summary>
    Task RollbackAsync(string backup, IReadOnlyCollection<string> touched, IReadOnlyDictionary<string, string> left);
}

/// <summary>
/// Runs an enable or disable the user agreed to (OV-12): back up, check nothing changed meanwhile, remove the old folder
/// or links, deploy, commit. A failure before any write discards the backup and changes nothing; one partway puts back
/// only what this change wrote; one after the commit undoes nothing. Shared by the main window and, later, the overlay,
/// so both get the same protection.
/// </summary>
public static class ModToggleRun
{
    /// <summary>Runs <paramref name="request"/> with <paramref name="steps"/>.</summary>
    public static async Task<ModToggleResult> RunAsync(ModToggleRequest request, IModToggleSteps steps)
    {
        string? backup = null;
        var touched = new List<string>();
        var left = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool committed = false, notAsBackedUp = false, setAside = false;
        string? changedFolder = null;
        Exception Stopped(string folder, TargetRemoval removal)
        {
            notAsBackedUp = removal.NotAsBackedUp;
            setAside = removal.LeftAside;
            if (notAsBackedUp) changedFolder = folder;
            return steps.NotRemoved(folder, removal);
        }
        ModToggleStage stage = ModToggleStage.Backup;
        try
        {
            backup = await steps.BackUpAsync();
            stage = ModToggleStage.Check;
            await steps.CheckStillAgreedAsync();

            stage = ModToggleStage.RemoveOld;
            if (request.Kind == ModToggleKind.Remove)
            {
                // Only what the backup holds is removed; a folder changed since stays.
                foreach (string target in (string[])[request.TargetPath, .. request.SiblingLinks])
                {
                    TargetRemoval removal = await steps.RemoveAsBackedUpAsync(backup, target);
                    if (!removal.Removed) throw Stopped(target, removal);
                    touched.Add(target);
                    left[target] = ModInstallTransactions.AbsentState;
                    if (removal.LeftAt is { } leftover) steps.LeftBehind(target, leftover);
                    steps.Removed(target);
                }
            }
            else
            {
                // Each link counts as changed once it is gone, and goes only as its backup holds it.
                foreach (string link in request.SiblingLinks)
                {
                    TargetRemoval removal = await steps.RemoveAsBackedUpAsync(backup, link);
                    if (!removal.Removed) throw Stopped(link, removal);
                    touched.Add(link);
                    left[link] = ModInstallTransactions.AbsentState;
                    if (removal.LeftAt is { } leftover) steps.LeftBehind(link, leftover);
                }
                stage = ModToggleStage.Deploy;
                // The target counts as changed once the copy or link is in place there.
                await steps.DeployAsync(placed: state =>
                {
                    touched.Add(request.TargetPath);
                    left[request.TargetPath] = state;
                });
            }

            stage = ModToggleStage.Commit;
            await steps.CommitAsync(backup, left);
            committed = true;
            stage = ModToggleStage.AfterCommit;
            await steps.AfterCommitAsync();
            return new(null, true, false, false, touched, left, null);
        }
        catch (Exception error)
        {
            Exception reported = error;
            if (backup is not null && !committed && touched.Count == 0 && notAsBackedUp)
            {
                // What was there is not what the backup holds: only the backup has what was there before, so it stays.
            }
            else if (backup is not null && !committed && touched.Count == 0)
            {
                steps.Discard(backup);
            }
            else if (backup is not null && !committed)
            {
                try { await steps.RollbackAsync(backup, touched, left); }
                catch (Exception rollbackError) { reported = new AggregateException(error, rollbackError); }
            }
            return new(stage, committed, backup is not null && !committed && touched.Count == 0 && notAsBackedUp, setAside, touched, left, reported, changedFolder);
        }
    }
}
