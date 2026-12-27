using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Endfield;
using IntegratedModManager.Core.Presets;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Endfield's two loaders side by side. EFMI and EFF each have a repository of their own, so nothing one has is read or
/// written for the other; this service says which is which, and lets one make way for the other: unless the user allows
/// both, enabling a Mod of one first takes out the other's, and remembers them.
/// </summary>
internal sealed class EffService
{
    private readonly AppServices _services;
    private HttpClient _http = null!;
    private EffRelease? _latest;

    public EffService(AppServices services)
    {
        _services = services;
        EffStateEngine.BackupRoot = Path.Combine(AppContext.BaseDirectory, "backups", "eff-state");
    }

    public void Attach(HttpClient http) => _http = http;

    private static string DownloadFolder => Path.Combine(AppContext.BaseDirectory, "cache", "eff");

    /// <summary>EFF's latest release, asked for once while the app runs.</summary>
    public async Task<EffRelease> LatestAsync(CancellationToken cancellationToken) => _latest ??= await EffReleases.LatestAsync(_http, cancellationToken);

    /// <summary>A newer EFF than the one in the game folder, found by the last check.</summary>
    public Version? Newer { get; private set; }

    /// <summary>Raised on the UI thread after a check for a newer EFF.</summary>
    public event EventHandler? NewerChecked;

    /// <summary>Looks for a newer EFF, along with the app's own update check. The EFF repository shows it.</summary>
    public async Task LookForUpdateAsync()
    {
        if (Repository is not { } repository || EffInstaller.InstalledVersion(Inspect(repository).GameFolder) is not { } here) return;
        try
        {
            _latest = await EffReleases.LatestAsync(_http);
            Newer = _latest.Version > here ? _latest.Version : null;
            NewerChecked?.Invoke(this, EventArgs.Empty);
            // The EFF repository itself shows it above its Mods.
            if (Newer is not null && _services.Repositories.Selected?.IsEff != true) _services.Status.Notify(T("Eff.NewVersion", Newer), Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException or IOException)
        {
            AppLog.LogApplicationIssue("Look for a newer EFF", ex);
        }
    }

    public void ForgetNewer() => Newer = null;

    /// <summary>Downloads EFF from its own release, checks it, and puts it beside the game. Only on the user's click.</summary>
    public async Task<EffInstallResult> InstallAsync(EffRelease release, string gameFolder, Action<long, long?> progress, CancellationToken cancellationToken)
    {
        string package = await EffReleases.DownloadAsync(_http, release.Loader, DownloadFolder, progress, cancellationToken);
        try { return await Task.Run(() => EffInstaller.Install(package, gameFolder, Path.Combine(AppContext.BaseDirectory, "backups", "eff-install")), CancellationToken.None); }
        finally
        {
            File.Delete(package);
            Newer = null;
        }
    }

    /// <summary>The author's checking library, once its tools have been downloaded.</summary>
    public static string? CheckLibrary() => EffTools.FindLibrary(DownloadFolder);

    public async Task DownloadToolsAsync(EffRelease release, Action<long, long?> progress, CancellationToken cancellationToken)
    {
        string package = await EffReleases.DownloadAsync(_http, release.Tools ?? throw new InvalidDataException("EFF's latest release has no tools."), DownloadFolder, progress, cancellationToken);
        try { await Task.Run(() => EffTools.Unpack(package, release.Version, DownloadFolder), cancellationToken); }
        finally { File.Delete(package); }
    }

    /// <summary>What went wrong with a download or an installation, in the user's words.</summary>
    public string Explain(Exception exception) => exception switch
    {
        EffFilesInUseException => T("Eff.InstallInUse"),
        UnauthorizedAccessException => T("Eff.InstallNoRights", exception.Message),
        HttpRequestException or OperationCanceledException => T("Eff.DownloadFailed", exception.Message),
        _ => T("Eff.InstallFailed", exception.Message)
    };

    private string T(string key, params object?[] values) => _services.Language.T(key, values);

    public static bool IsEndfield(WorkspaceRepository? repository)
        => repository is not null && (repository.IsEff || EndfieldBridgeIntegration.IsEndfield(repository.OnlineCategoryId, repository.OnlineGameName));

    /// <summary>Makes an EFF repository after the setup dialog; the window, which selects it, provides this.</summary>
    public Func<Task<WorkspaceRepository?>> CreateRepositoryAsync { get; set; } = () => Task.FromResult<WorkspaceRepository?>(null);

    /// <summary>The repository of EFF's Mods, if there is one.</summary>
    public WorkspaceRepository? Repository => _services.Repositories.Items.FirstOrDefault(item => item.IsEff);

    /// <summary>The setup dialog again for a repository that is there: EFF was installed, moved or repaired since.</summary>
    public async Task SetUpAsync(WorkspaceRepository repository)
    {
        if (await EffSetupDialog.ShowAsync(_services, repository) is not { } setup) return;
        Apply(repository, setup);
        if (_services.Repositories.Selected?.Id == repository.Id) (_services.Paths.Source, _services.Paths.Target) = (repository.SourcePath, repository.TargetPath);
        _services.Configuration.SaveShell(throwOnError: true);
    }

    public static void Apply(WorkspaceRepository repository, EffSetupResult setup)
    {
        Directory.CreateDirectory(setup.SourcePath);
        repository.SourcePath = setup.SourcePath;
        // Where plugin\mods leads, when it is a link: the app does not work through one.
        repository.TargetPath = setup.Found.ModsFolder.Length > 0 ? setup.Found.ModsFolder : setup.Found.ModsPath;
        repository.PersistentUserIniPath = setup.Found.SettingsFile;
        repository.EndfieldGamePath = Path.Combine(setup.Found.GameFolder, EffInstallation.GameExecutable);
    }

    /// <summary>The game's folder, from a repository that knows it or the launcher's usual places; null when neither has it.</summary>
    public string? FindGameFolder()
    {
        IEnumerable<string> known = _services.Repositories.Items.Where(IsEndfield).Select(item => item.EndfieldGamePath);
        IEnumerable<string> usual = DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady)
            .SelectMany(drive => new[] { @"Hypergryph Launcher\games\Endfield Game", @"Program Files\Hypergryph Launcher\games\Endfield Game",
                @"GRYPHLINK\games\EndField Game", @"Program Files\GRYPHLINK\games\EndField Game", @"Games\Endfield Game" }
                .Select(place => Path.Combine(drive.RootDirectory.FullName, place)));
        return known.Concat(usual).Select(EffInstallation.FindGameFolder).FirstOrDefault(folder => folder is not null);
    }

    /// <summary>
    /// Once at the start, before anything reads the folders: puts back a Mod that a reload had taken out when the app was
    /// closed or stopped in between.
    /// </summary>
    public void RecoverInterruptedReloads()
    {
        foreach (WorkspaceRepository repository in _services.Repositories.Items.Where(item => item.IsEff && item.TargetPath.Length > 0))
        {
            try
            {
                int recovered = EffReload.Recover(repository.TargetPath);
                if (recovered > 0) AppLog.LogApplicationIssue("EFF reload", new IOException($"{recovered} Mod folder(s) of an interrupted reload were put back."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.LogApplicationIssue("Put back the Mods of an interrupted EFF reload", ex); }
        }
    }

    /// <summary>Why EFF would not load the links of this repository now; null when it does.</summary>
    public string? LinkProblem(WorkspaceRepository repository)
    {
        EffInstallation found = Inspect(repository);
        return EffLinks.Look(found, repository.SourcePath) switch
        {
            EffLinkState.TooOld => T("Eff.LinksTooOld", EffLinks.Since, EffInstaller.InstalledVersion(found.GameFolder)?.ToString() ?? "?"),
            EffLinkState.NotLocal => T("Eff.LinksNotLocal", repository.SourcePath),
            EffLinkState.SwitchedOff => T("Eff.LinksSwitchedOff"),
            _ => null
        };
    }

    /// <summary>
    /// Asks before a repository's Mods are linked instead of copied, and allows links in eff.ini. False when the user
    /// declined or this EFF cannot follow them, which has been said.
    /// </summary>
    public async Task<bool> UseLinksAsync(WorkspaceRepository repository)
    {
        EffLinkState state = EffLinks.Look(Inspect(repository), repository.SourcePath);
        if (state is EffLinkState.TooOld or EffLinkState.NotLocal)
        {
            await _services.Dialogs.MessageAsync(T("Eff.LinksTitle"), LinkProblem(repository) ?? string.Empty);
            return false;
        }
        if (!await _services.Dialogs.ConfirmAsync(T("Eff.LinksTitle"), T("Eff.LinksConfirm") + (state == EffLinkState.SwitchedOff ? "\n" + T("Eff.LinksConfirmIni") : string.Empty), T("Eff.LinksUse"))) return false;
        if (state == EffLinkState.SwitchedOff)
        {
            string settings = Inspect(repository).SettingsFile;
            await Task.Run(() => EffLinks.SwitchOn(settings, Path.Combine(AppContext.BaseDirectory, "backups", "eff-settings")));
        }
        return true;
    }

    /// <summary>What the loader is called in texts.</summary>
    public static string LoaderName(WorkspaceRepository repository) => repository.IsEff ? "EFF" : "EFMI";

    /// <summary>EFF as it is in the game folder now. The eff.ini a repository names says where that is.</summary>
    public static EffInstallation Inspect(WorkspaceRepository repository)
        => EffInstallation.Inspect(EffStateEngine.Handles(repository.PersistentUserIniPath) ? Path.GetDirectoryName(repository.PersistentUserIniPath)
            : repository.TargetPath);

    /// <summary>
    /// The Endfield repositories of the other loader with Mods enabled now, and those Mods. Reads folders only; throws
    /// when a loader folder cannot be read, since guessing would leave both on.
    /// </summary>
    public async Task<IReadOnlyList<(WorkspaceRepository Repository, IReadOnlyList<string> Enabled)>> OtherLoaderInUseAsync(WorkspaceRepository repository)
    {
        if (!IsEndfield(repository)) return [];
        var found = new List<(WorkspaceRepository, IReadOnlyList<string>)>();
        foreach (WorkspaceRepository other in _services.Repositories.Items.Where(item => item.Id != repository.Id && item.IsEff != repository.IsEff && IsEndfield(item)).ToArray())
        {
            if (string.IsNullOrWhiteSpace(other.SourcePath) || string.IsNullOrWhiteSpace(other.TargetPath)
                || !Directory.Exists(other.SourcePath) || !Directory.Exists(other.TargetPath)) continue;
            Func<string, string, bool> owns = _services.Install.OwnsCopy(other);
            IReadOnlyList<string> enabled = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(other.SourcePath, other.TargetPath, owns));
            _services.Install.SaveCopyRecordsIfChanged();
            if (enabled.Count > 0) found.Add((other, enabled));
        }
        return found;
    }

    /// <summary>For the overlay, which cannot ask: why Mods of this repository cannot be enabled now; null when they can.</summary>
    public async Task<string?> BlockedByOtherLoaderAsync(WorkspaceRepository repository)
    {
        if (_services.ShellSettings.AllowBothEndfieldLoaders || !IsEndfield(repository)) return null;
        try
        {
            return await OtherLoaderInUseAsync(repository) is [var other, ..]
                ? T("Eff.OverlayBlocked", LoaderName(other.Repository), LoaderName(repository)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return T("Eff.OtherLoaderUnreadable", ex.Message); }
    }

    /// <summary>
    /// Before Mods of <paramref name="repository"/> are enabled: asks, and takes out the other loader's. With both allowed
    /// it only warns when the other one has a Mod of the same character on. False when the user does not want it, or when
    /// something could not be taken out: then nothing is to be enabled.
    /// </summary>
    public async Task<bool> MakeWayAsync(WorkspaceRepository repository, string? character)
    {
        IReadOnlyList<(WorkspaceRepository Repository, IReadOnlyList<string> Enabled)> others;
        try { others = await OtherLoaderInUseAsync(repository); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.LogApplicationIssue("Read the other Endfield loader", ex);
            await _services.Dialogs.MessageAsync(T("Eff.SwitchTitle", LoaderName(repository)), T("Eff.OtherLoaderUnreadable", ex.Message));
            return false;
        }
        if (others.Count == 0) return true;
        string otherLoader = LoaderName(others[0].Repository);
        if (_services.ShellSettings.AllowBothEndfieldLoaders)
        {
            string[] same = character is null ? [] : others.SelectMany(other => other.Enabled)
                .Where(mod => string.Equals(mod.Split('\\', '/')[0], character, StringComparison.OrdinalIgnoreCase)).Select(mod => Path.GetFileName(mod)).ToArray();
            return same.Length == 0 || await _services.Dialogs.ConfirmAsync(T("Eff.SameCharacterTitle"),
                T("Eff.SameCharacter", character, otherLoader, string.Join(T("Common.ListSeparator"), same)), T("Eff.EnableAnyway"));
        }
        int count = others.Sum(other => other.Enabled.Count);
        if (!await _services.Dialogs.ConfirmAsync(T("Eff.SwitchTitle", LoaderName(repository)),
                T("Eff.SwitchBody", LoaderName(repository), string.Join(T("Common.ListSeparator"), others.Select(other => other.Repository.Name)), count, otherLoader),
                T("Eff.SwitchConfirm", otherLoader))) return false;
        foreach ((WorkspaceRepository other, IReadOnlyList<string> enabled) in others)
        {
            if (await PauseAsync(other, enabled) is not { } problem) continue;
            await _services.Dialogs.MessageAsync(T("Eff.SwitchTitle", LoaderName(repository)), T("Eff.SwitchFailed", other.Name, problem));
            return false;
        }
        _services.Status.Notify(T("Eff.Paused", otherLoader, count));
        return true;
    }

    // The list reaches the settings before the first folder goes, so it is never lost with them. Null when done.
    private async Task<string?> PauseAsync(WorkspaceRepository repository, IReadOnlyList<string> enabled)
    {
        if (_services.DeploymentGate.TryEnter(new DeploymentContext("loader switch", repository.Id, repository.TargetPath)) is not { } lease) return T("Overlay.ToggleBusy");
        using (lease)
        {
            List<string>? before = repository.PausedMods;
            repository.PausedMods = [.. enabled];
            try { _services.Configuration.SaveShell(throwOnError: true); }
            catch (Exception ex)
            {
                repository.PausedMods = before;
                return ex.Message;
            }
            CombinationRestoreOutcome outcome = await ApplyAsync(repository, []);
            if (outcome.Errors.Count == 0) return null;
            repository.PausedMods = before;
            _services.Configuration.SaveShell();
            return string.Join("\n", outcome.Errors);
        }
    }

    /// <summary>
    /// Enables the Mods again that were on when the other loader took over, beside what was enabled since, after the other
    /// one has made way. A Mod that is gone from the library is left out and named.
    /// </summary>
    public async Task ResumeAsync(WorkspaceRepository repository)
    {
        if (repository.PausedMods is not { Count: > 0 } paused) return;
        if (_services.DeploymentGate.TryEnter(new DeploymentContext("loader switch", repository.Id, repository.TargetPath)) is not { } lease)
        {
            await _services.Dialogs.MessageAsync(T("Eff.ResumeTitle", LoaderName(repository)), T("Overlay.ToggleBusy"));
            return;
        }
        using (lease)
        {
            if (!await MakeWayAsync(repository, null)) return;
            Func<string, string, bool> owns = _services.Install.OwnsCopy(repository);
            IReadOnlyList<string> now = await Task.Run(() => ModCombinationDeploymentPolicy.Capture(repository.SourcePath, repository.TargetPath, owns));
            string[] missing = [.. paused.Where(mod => !Directory.Exists(Path.Combine(repository.SourcePath, mod)))];
            var wanted = new List<string>(now);
            foreach (string mod in paused.Except(missing).Except(now, StringComparer.OrdinalIgnoreCase))
            {
                string character = mod.Split('\\', '/')[0];
                bool taken = now.Any(other => string.Equals(other.Split('\\', '/')[0], character, StringComparison.OrdinalIgnoreCase));
                if (!taken || CharacterSelectionPolicy.AllowsMultiple(character, repository.AllowMultipleModsPerCharacter, repository.CharacterSelectionOverrides)) wanted.Add(mod);
            }
            CombinationRestoreOutcome outcome = await ApplyAsync(repository, wanted);
            if (outcome.Errors.Count > 0)
            {
                await _services.Dialogs.MessageAsync(T("Eff.ResumeTitle", LoaderName(repository)), string.Join("\n", outcome.Errors));
                return;
            }
            ForgetPaused(repository);
            _services.Status.Notify(T("Eff.Resumed", wanted.Count) + (missing.Length > 0
                ? "\n" + T("Eff.ResumedWithout", string.Join(T("Common.ListSeparator"), missing.Select(Path.GetFileName))) : string.Empty));
        }
    }

    public void ForgetPaused(WorkspaceRepository repository)
    {
        repository.PausedMods = null;
        _services.Configuration.SaveShell();
    }

    // The Mods alone, by the flow presets use: one backup, each folder removed only as backed up, all put back on a failure.
    private async Task<CombinationRestoreOutcome> ApplyAsync(WorkspaceRepository repository, IReadOnlyList<string> mods)
    {
        var profile = new ModConfigurationProfile { RepositoryId = repository.Id, Name = T("Eff.SwitchTitle", LoaderName(repository)), ModRelativePaths = [.. mods] };
        CombinationRestorePlan plan = await _services.CombinationRestore.PrepareAsync(profile, repository, string.Empty, CombinationRestoreMode.ModsOnly) with { IsSaved = false };
        if (plan.Preview.CanRestore) return await _services.CombinationRestore.RunAsync(plan);
        return new(false, false, 0, 0, null, string.Empty,
            [.. plan.Preview.Issues.Select(issue => CombinationRestoreDialog.IssueText(_services, issue.Code) + (issue.Subject.Length > 0 ? " · " + issue.Subject : string.Empty))]);
    }

    /// <summary>Why a Mod cannot go into this repository's loader; null when it can or when nothing tells.</summary>
    public string? DoesNotFit(WorkspaceRepository repository, string modPath)
    {
        if (!IsEndfield(repository)) return null;
        if (!ModLoaderDetection.Fits(ModLoaderDetection.OfFolder(modPath), repository.IsEff))
            return T(repository.IsEff ? "Eff.EfmiModInEff" : "Eff.EffModInEfmi", Path.GetFileName(modPath));
        if (!repository.IsEff) return null;
        if (repository.UseDirectoryLinks && (LinkProblem(repository) ?? (EffLinks.CanBeLinked(modPath) ? null : T("Eff.LinkNeedsTopLevel", Path.GetFileName(modPath)))) is { } problem) return problem;
        EffModManifest[] old = [.. EffModManifest.FindRoots(modPath).Select(EffModManifest.Read).OfType<EffModManifest>().Where(mod => mod.NeedsConversion)];
        return old.Length > 0 ? T("Eff.OldFormat", Path.GetFileName(modPath), old[0].Format) : null;
    }
}
