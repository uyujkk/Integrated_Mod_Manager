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

    /// <summary>
    /// The file of review marks when it could not be read (PR #197 re-check). While set, no copy counts as the
    /// manager's: nothing is claimed by its content, removed or replaced as a managed copy, or taken over, since a
    /// folder it marks would otherwise be trusted by its old record. Cleared once the file reads again at the next start.
    /// </summary>
    public string? UnreadableReviewJournal { get; private set; }

    /// <summary>For the planners: whether a copied folder is the manager's copy of a source Mod.</summary>
    public Func<string, string, bool> OwnsCopy(WorkspaceRepository repository)
    {
        CopyDeploymentLedger ledger = CopyLedger(repository);
        return (source, target) =>
        {
            if (UnreadableReviewJournal is not null) return false;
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

    /// <summary>
    /// The copy records by value, to tell later whether a change altered any (<see cref="CopyRecordsChangedSince"/>):
    /// a record's origin can change in place, so the records themselves cannot be compared.
    /// </summary>
    public HashSet<string> CopyRecordsFingerprint()
    {
        lock (_copyDeployments)
            return _copyDeployments.Select(record => string.Join("|", record.RepositoryId, record.SourceRelativePath, record.DeployedPath,
                record.Origin, record.RecordedAtUtc.UtcTicks)).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether the copy records differ from <paramref name="before"/>. A change saves them strictly whenever they do,
    /// whatever the deployment mode: a link deployment removes copies and their records too (PR #200 re-check).
    /// </summary>
    public bool CopyRecordsChangedSince(IReadOnlySet<string> before) => !CopyRecordsFingerprint().SetEquals(before);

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
    /// touch, and the touched ones are marked for review, so whatever is there now is no Mod's, not even one whose
    /// content it matches, until the user takes it over or a deployment there succeeds (PR #197 re-check). The marks
    /// must reach the disk: when beta-shell.json cannot be written they go to a file of their own beside it, which the
    /// next start merges in. The result says which happened.
    /// </summary>
    public ReviewMarksSaved RestoreCopyRecordsExcept(IReadOnlyCollection<CopyDeploymentRecord> records, WorkspaceRepository repository, IEnumerable<string> unverifiedFolders)
    {
        string[] folders = unverifiedFolders.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // By folder, not by path: a record made when the loader folder was reached through a link is for the same folder.
        var identities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var unverified = folders.Select(folder => CopyDeploymentLedger.FolderIdentity(folder, identities)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        LoadCopyRecords(records.Where(record =>
            !unverified.Contains(CopyDeploymentLedger.FolderIdentity(record.DeployedPath, identities))).ToList());
        CopyDeploymentLedger ledger = CopyLedger(repository);
        foreach (string folder in folders) ledger.MarkForReview(folder);
        return SaveRecordsOrMarkForReview(repository, folders);
    }

    /// <summary>
    /// What to tell the user when a change's copy records did not reach the settings (PR #200 re-check): the folders
    /// count as external after a restart, or, when not even the file of marks could be written, must be checked by
    /// hand. Empty when they were saved.
    /// </summary>
    public string RecordsNotSavedNote(ReviewMarksSaved saved, IEnumerable<string> folders) => saved switch
    {
        ReviewMarksSaved.InSettings => string.Empty,
        ReviewMarksSaved.InJournal => T("CopyReview.RecordsNotSaved", string.Join(Environment.NewLine, folders))
            + Environment.NewLine + T("CombinationPresets.ReviewMarksKeptAside", CopyReviewJournal.FileName),
        _ => T("CopyReview.RecordsNotSaved", string.Join(Environment.NewLine, folders))
            + Environment.NewLine + T("CombinationPresets.ReviewMarksNotSaved")
    };

    /// <summary>
    /// Saves the copy records strictly. When beta-shell.json cannot be written, the records on disk may name the wrong
    /// Mod for <paramref name="folders"/>, so those folders are marked for review in the file of marks the next start
    /// merges in (PR #197); the records in this session stay as they are. The result says which happened.
    /// </summary>
    public ReviewMarksSaved SaveRecordsOrMarkForReview(WorkspaceRepository repository, IReadOnlyCollection<string> folders)
    {
        try
        {
            List<CopyDeploymentRecord> saving = CopyRecordsSnapshot();
            services.Configuration.SaveShell(throwOnError: true);
            // Marks an earlier failed save kept aside go only when the records just saved hold every one of them.
            TryDeleteReviewJournal(saving);
            return ReviewMarksSaved.InSettings;
        }
        catch (Exception ex)
        {
            _log("Save review marks", ex);
        }

        try
        {
            var marks = new List<CopyDeploymentRecord>();
            var marking = new CopyDeploymentLedger(repository.Id, repository.SourcePath, marks);
            foreach (string folder in folders) marking.MarkForReview(folder);
            CopyReviewJournal.Write(services.ShellConfig.CopyReviewJournalPath, marks);
            return ReviewMarksSaved.InJournal;
        }
        catch (Exception ex)
        {
            _log("Keep review marks aside", ex);
            // An earlier file of marks that cannot be read is not replaced: it is kept, and copies are not trusted.
            if (ex is InvalidDataException or System.Text.Json.JsonException)
            {
                UnreadableReviewJournal = services.ShellConfig.CopyReviewJournalPath;
                ReportUnreadableReviewJournal();
            }
            return ReviewMarksSaved.NotSaved;
        }
    }

    /// <summary>
    /// At start: review marks a failed save left beside the settings go into the records, and the file is removed only
    /// once the settings holding them were saved. While the settings did not load from their file, the marks protect the
    /// folders in this session and the file stays.
    /// </summary>
    public void ApplyPendingReviewMarks(bool settingsLoadedFromFile)
    {
        string path = services.ShellConfig.CopyReviewJournalPath;
        if (!File.Exists(path)) return;
        List<CopyDeploymentRecord> marks, rehomed;
        try
        {
            marks = CopyReviewJournal.Read(path);
            // Settings not loaded from their file: the repositories are new, so the marks go to the one holding each
            // folder, or they would protect nothing (PR #200 re-check).
            rehomed = settingsLoadedFromFile ? marks : CopyReviewJournal.Rehome(marks,
                services.Repositories.Items.Select(repository => (repository.Id, (string?)repository.TargetPath)));
            CopyReviewJournal.MergeInto(_copyDeployments, rehomed);
        }
        catch (Exception ex)
        {
            // Reading or merging: either way the file is not taken for empty, it stays, the start goes on, and copies
            // are not trusted until it reads again (PR #197 re-check).
            _log("Read pending review marks", ex);
            UnreadableReviewJournal = path;
            ReportUnreadableReviewJournal();
            return;
        }

        if (!settingsLoadedFromFile)
        {
            // The file keeps the marks under the new ids, so a later start that loads the settings can remove it once
            // they were saved; if this fails the marks still name the old ids and are given again next time.
            CopyDeploymentRecord[] changed = rehomed.Except(marks).ToArray();
            if (changed.Length == 0) return;
            try
            {
                CopyReviewJournal.Write(path, changed, replacing: marks.Except(rehomed));
            }
            catch (Exception ex)
            {
                _log("Keep review marks aside", ex);
            }
            return;
        }
        try
        {
            List<CopyDeploymentRecord> saving = CopyRecordsSnapshot();
            services.Configuration.SaveShell(throwOnError: true);
            TryDeleteReviewJournal(saving);
        }
        catch (Exception ex)
        {
            _log("Apply pending review marks", ex);
        }
    }

    // Only marks held by records that were just saved; a file that cannot be read is kept, and copies are not trusted.
    private void TryDeleteReviewJournal(IReadOnlyCollection<CopyDeploymentRecord> savedRecords)
    {
        string path = services.ShellConfig.CopyReviewJournalPath;
        try
        {
            CopyReviewJournal.DeleteIfHeldBy(path, savedRecords);
        }
        catch (InvalidDataException ex)
        {
            _log("Read pending review marks", ex);
            UnreadableReviewJournal = path;
            ReportUnreadableReviewJournal();
        }
        catch (Exception ex)
        {
            // Kept whatever went wrong; one that no longer reads also stops trusting copies.
            _log("Remove pending review marks", ex);
            if (ex is not (IOException or UnauthorizedAccessException))
            {
                UnreadableReviewJournal = path;
                ReportUnreadableReviewJournal();
            }
        }
    }

    private void ReportUnreadableReviewJournal()
    {
        if (UnreadableReviewJournal is { } path) services.Workspace.Status = T("CopyReview.JournalUnreadable", path);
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
    // Adopted: how many folders were taken over; one whose name no single repository Mod has is left alone. Refused:
    // the folders that are no longer plain folders as the preview showed them (previewed: StateOf when it was made);
    // when there is any, nothing is taken over (PR #200 re-checks), and the caller makes the preview again. Saved
    // strictly, right away: a take-over the settings do not hold is taken back, so the session never trusts folders a
    // restart would not, and an IOException says so; nothing waits for a later save.
    // chosenSources: the repository Mod chosen for a folder, by its deployed path: the preset's Mod of that name. A
    // folder whose name several repository Mods have is then taken over for that one (external review P2-22).
    public CopyTakeOverResult AdoptCopies(WorkspaceRepository repository, IEnumerable<string> deployedPaths,
        IReadOnlyDictionary<string, string>? previewed = null, IReadOnlyDictionary<string, string>? chosenSources = null)
    {
        if (UnreadableReviewJournal is not null)
        {
            ReportUnreadableReviewJournal();
            return new CopyTakeOverResult(0, []);
        }

        string[] folders = deployedPaths.ToArray();
        IReadOnlyList<string> refused = CopyTakeOverCheck.Refused(folders, previewed);
        if (refused.Count > 0) return new CopyTakeOverResult(0, refused);

        // Every folder's Mod is found before any record changes (PR #200 ninth review): finding one reads the library,
        // which can fail, and a failure then leaves the records as they were.
        (string Source, string Deployed)[] found = folders
            .Select(deployed => (Source: CopyDeploymentLedger.SourceForTakeOver(repository.SourcePath, deployed, chosenSources), Deployed: deployed))
            .Where(pair => pair.Source is not null)
            .Select(pair => (pair.Source!, pair.Deployed))
            .ToArray();
        if (found.Length == 0) return new CopyTakeOverResult(0, []);

        List<CopyDeploymentRecord> before = CopyRecordsSnapshot();
        CopyDeploymentLedger ledger = CopyLedger(repository);
        try
        {
            // Writing the records and saving them is one step: whatever fails in it puts every record back.
            foreach ((string source, string deployed) in found) ledger.Adopt(source, deployed);
            services.Configuration.SaveShell(throwOnError: true);
            TryDeleteReviewJournal(CopyRecordsSnapshot());
        }
        catch (Exception ex)
        {
            LoadCopyRecords(before);
            _log("Save a take-over", ex);
            throw new IOException(T("CopyReview.TakeOverNotSaved", ex.Message), ex);
        }
        return new CopyTakeOverResult(found.Length, []);
    }
}

/// <summary>What <see cref="InstallService.AdoptCopies"/> did: folders taken over, or the ones that stopped it.</summary>
public sealed record CopyTakeOverResult(int Adopted, IReadOnlyList<string> Refused);

/// <summary>Where the review marks of a failed rollback were saved.</summary>
internal enum ReviewMarksSaved
{
    InSettings,
    InJournal,
    NotSaved
}
