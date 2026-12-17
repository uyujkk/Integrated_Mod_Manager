using IntegratedModManager.Core.Deployment;

namespace ModFolderCopier.WinUI;

// Issue #107: which copied Mod folders in the loader folder the manager made. The records live in beta-shell.json
// (CopyDeploymentLedger), never as a file inside a Mod folder where the loader could read it. A same-named folder
// the manager cannot recognise is an external folder: shown, kept, and taken over only when the user says so.
// Moved unchanged from the window (stage J finish, step 4).
internal sealed partial class InstallService
{
    private readonly List<CopyDeploymentRecord> _copyDeployments = [];
    // Set when a planner claimed an old copy by its content on a background thread; saved on the next chance.
    private volatile bool _copyRecordsChanged;

    /// <summary>The records themselves, for the character rename migration (#108), which rewrites them in place.</summary>
    public List<CopyDeploymentRecord> CopyDeployments => _copyDeployments;

    public CopyDeploymentLedger CopyLedger(WorkspaceRepository repository) => new(repository.Id, repository.SourcePath, _copyDeployments);

    /// <summary>For the planners: whether a copied folder is the manager's copy of a source Mod.</summary>
    public Func<string, string, bool> OwnsCopy(WorkspaceRepository repository)
    {
        CopyDeploymentLedger ledger = CopyLedger(repository);
        return (source, target) =>
        {
            bool owned = ledger.Owns(source, target);
            if (ledger.Changed) _copyRecordsChanged = true;
            return owned;
        };
    }

    public void SaveCopyRecordsIfChanged()
    {
        if (!_copyRecordsChanged) return;
        _copyRecordsChanged = false;
        _saveShellConfig();
    }

    public List<CopyDeploymentRecord> CopyRecordsSnapshot()
    {
        lock (_copyDeployments) return [.. _copyDeployments];
    }

    /// <summary>The records read from beta-shell.json (not saved again).</summary>
    public void LoadCopyRecords(IEnumerable<CopyDeploymentRecord> records)
    {
        lock (_copyDeployments)
        {
            _copyDeployments.Clear();
            _copyDeployments.AddRange(records);
        }
    }

    public void RestoreCopyRecords(IReadOnlyCollection<CopyDeploymentRecord> records)
    {
        LoadCopyRecords(records);
        _saveShellConfig();
    }

    /// <summary>
    /// After a rollback that did not put every folder back: the records from before go back for the folders it did not
    /// touch, and the touched ones are marked for review and saved, so whatever is there now is no Mod's, not even one
    /// whose content it matches, until the user takes it over or a deployment there succeeds (PR #197 re-check).
    /// </summary>
    public void RestoreCopyRecordsExcept(IReadOnlyCollection<CopyDeploymentRecord> records, WorkspaceRepository repository, IEnumerable<string> unverifiedFolders)
    {
        string[] folders = unverifiedFolders.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var unverified = folders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        LoadCopyRecords(records.Where(record =>
            !unverified.Contains(Path.TrimEndingDirectorySeparator(Path.GetFullPath(record.DeployedPath)))).ToList());
        CopyDeploymentLedger ledger = CopyLedger(repository);
        foreach (string folder in folders) ledger.MarkForReview(folder);
        _saveShellConfig();
    }

    /// <summary>
    /// What the loader folder holds under the Mod's name (core review of c11cd84, finding 03). An old copy claimed by
    /// its content while checking is saved here, on the caller's thread.
    /// </summary>
    public async Task<ModDeploymentKind> DeploymentKindAsync(WorkspaceRepository repository, string modPath)
    {
        if (string.IsNullOrWhiteSpace(repository.TargetPath)) return ModDeploymentKind.NotDeployed;
        string deployed = ModDeploymentLayout.DeployedPath(repository.TargetPath, modPath);
        Func<string, string, bool> owns = OwnsCopy(repository);
        ModDeploymentKind kind = await Task.Run(() => ModDeploymentIdentity.Of(modPath, deployed, owns));
        SaveCopyRecordsIfChanged();
        return kind;
    }

    /// <summary>Throws, naming the folder, unless the loader folder holds this Mod under its name.</summary>
    public async Task EnsureDeployedAsThisModAsync(WorkspaceRepository repository, string modPath)
    {
        ModDeploymentKind kind = await DeploymentKindAsync(repository, modPath);
        if (kind == ModDeploymentKind.NotDeployed) throw new InvalidDataException(T("PersistentSlots.DeployThisModUnderItsMatching"));
        if (!ModDeploymentIdentity.IsThisMod(kind))
            throw new InvalidDataException(T("PersistentSlots.DeployedFolderIsNotThisMod", ModDeploymentLayout.DeployedName(modPath)));
    }

    /// <summary>The user took over external folders: from now on they are the named Mods' deployments.</summary>
    // Returns how many folders were taken over: one whose name no single repository Mod has is left alone.
    public int AdoptCopies(WorkspaceRepository repository, IEnumerable<string> deployedPaths)
    {
        CopyDeploymentLedger ledger = CopyLedger(repository);
        int adopted = 0;
        foreach (string deployed in deployedPaths)
        {
            if (CopyDeploymentLedger.SourceForDeployedFolder(repository.SourcePath, deployed) is not string source) continue;
            ledger.Adopt(source, deployed);
            adopted++;
        }
        if (adopted > 0) _saveShellConfig();
        return adopted;
    }
}
