using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Plugins;
using IntegratedModManager.Core.Presets;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// Several Mods of the current list at once: add them to a combination preset, copy them to a folder, or delete them.
// Tags already have their own batch dialog (MainWindow.LocalTags.cs).
public sealed partial class WorkspacePage
{
    private Button? _batchModsButton;

    private async Task ShowBatchModActionsAsync()
    {
        WorkspaceRepository? repository = _services.Repositories.Selected;
        if (repository is null) return;
        // Only Mods of the repository selected now: a list left from another one is never acted on (PR #200 re-check).
        SecondLevelFolderItem[] items = _modList.VisibleMods.Where(mod => IsInRepository(mod.Path, repository)).ToArray();
        if (items.Length == 0) { await ShowMessageAsync(T("LocalTags.NoModsInTheCurrentFilter"), T("BatchMods.Title")); return; }

        (PluginInfo Plugin, PluginAction Action)[] pluginActions = [.. _services.Plugins.ActionsFor(repository)];
        if (await BatchModActionsDialog.ShowAsync(_services, items, _modList.SelectedMod, [.. _services.Combinations.CurrentRepositoryProfiles()], _services.Combinations.SelectedId,
                pluginActions.Select(item => _services.Plugins.Text(item.Action.Label)), _host.Root.ActualHeight)
            is not { } choice || !ReferenceEquals(_services.Repositories.Selected, repository)) return;
        SecondLevelFolderItem[] chosen = [.. choice.Mods];
        switch (choice.Action)
        {
            case 0:
                await AddModsToPresetAsync(repository, chosen, choice.ProfileId!);
                break;
            case 1:
                await CopyModsToFolderAsync(chosen);
                break;
            case 2:
                await DeleteModsAsync(repository, chosen);
                break;
            case >= 4:
                await RunPluginAsync(pluginActions[choice.Action - 4].Plugin, pluginActions[choice.Action - 4].Action, chosen, batch: true);
                break;
            default:
                // Files only: loader values belong to presets and are exported from there.
                await ExportModsAsBundleAsync(repository.SourcePath, T("BatchMods.BundleName", chosen.Length), repository.OnlineGameName, false,
                    chosen.Select(mod => new CombinationPresetState(Path.GetRelativePath(repository.SourcePath, mod.Path), [])).ToArray(),
                    T("BatchMods.ExportBundleConfirm", chosen.Length));
                break;
        }
    }

    // The preset restores this set of Mods next time; loader values for the added Mods are not captured here.
    private async Task AddModsToPresetAsync(WorkspaceRepository repository, IReadOnlyList<SecondLevelFolderItem> mods, string profileId)
    {
        if (_services.Combinations.Profiles.FirstOrDefault(item => item.Id == profileId) is not { } profile) return;
        // Checked by the folder name each Mod is deployed under, over the whole set the preset would hold: two Mods with
        // one name would make a preset that cannot be restored. Nothing is added then, and both sides are named
        // (external review P2-12).
        IReadOnlyList<string[]> clashes = CombinationRestorePreviewService.DeployedNameClashes(
            profile.ModRelativePaths.Concat(mods.Select(mod => Path.GetRelativePath(repository.SourcePath, mod.Path))));
        if (clashes.Count > 0)
        {
            await ShowMessageAsync(T("BatchMods.SameDeployedName", profile.Name,
                string.Join(Environment.NewLine, clashes.Select(group => string.Join(" ↔ ", group)))), T("BatchMods.Title"));
            return;
        }
        int before = profile.ModRelativePaths.Count;
        foreach (SecondLevelFolderItem mod in mods)
        {
            string relative = Path.GetRelativePath(repository.SourcePath, mod.Path);
            if (profile.ModRelativePaths.Contains(relative, StringComparer.OrdinalIgnoreCase)) continue;
            profile.ModRelativePaths.Add(relative);
            // A preset with loader values keeps one state per Mod, or it no longer restores (review finding 11): an
            // added Mod gets an empty one, and the values already saved stay.
            if (profile.IncludesPersistentState
                && !profile.PersistentStates.Any(state => string.Equals(state.ModRelativePath, relative, StringComparison.OrdinalIgnoreCase)))
                profile.PersistentStates.Add(new ModConfigurationPersistentState { ModRelativePath = relative });
        }
        int added = profile.ModRelativePaths.Count - before;
        if (added > 0)
        {
            profile.UpdatedAtUtc = DateTimeOffset.UtcNow;
            _host.SaveShellConfig();
            RefreshConfigurationProfiles();
        }
        _services.Workspace.Status = T("BatchMods.AddedToPreset", added, profile.Name);
    }

    private async Task CopyModsToFolderAsync(IReadOnlyList<SecondLevelFolderItem> mods)
    {
        if (await _services.Dialogs.PickFolderAsync() is not { } folder) return;
        int copied = await Task.Run(() =>
        {
            int count = 0;
            foreach (SecondLevelFolderItem mod in mods)
            {
                string target = Path.Combine(folder, mod.Name);
                for (int suffix = 2; Directory.Exists(target) || File.Exists(target); suffix++) target = Path.Combine(folder, $"{mod.Name} ({suffix})");
                _services.Install.CopyDirectoryTree(mod.Path, target);
                count++;
            }
            return count;
        });
        _services.Workspace.Status = T("BatchMods.Copied", copied, folder);
    }

    private async Task DeleteModsAsync(WorkspaceRepository repository, IReadOnlyList<SecondLevelFolderItem> mods)
    {
        // The repository the user chose the Mods in; checked again after the confirmation and before each Mod, so the
        // links are looked up in, and the folders deleted from, that repository only (PR #200 re-check).
        (string repositoryId, string repositorySource, string repositoryTarget) = (repository.Id, repository.SourcePath, repository.TargetPath);
        mods = mods.Where(mod => IsInRepository(mod.Path, repository)).ToArray();
        if (mods.Count == 0) return;
        if (mods.FirstOrDefault(mod => _services.OnlineDownloads.HasDownloadInto(mod.Path)) is { } downloading)
        {
            await WaitsForDownloadAsync(downloading.Path, T("LocalLibrary.DeleteFailed"));
            return;
        }
        string loaderRoot = (repository.TargetPath ?? string.Empty).Trim();
        var links = new Dictionary<SecondLevelFolderItem, IReadOnlyList<string>>();
        // Each folder as it is when the user is asked: only these are deleted (main review P1-04).
        var confirmedFolders = new Dictionary<SecondLevelFolderItem, ModFolderIdentity>();
        // A Mod whose links could not be listed is kept: deleting it could leave links to a missing folder. That
        // includes a loader folder that is set but cannot be reached right now (issue #109).
        var unverified = new List<string>();
        SetBusyState(true);
        try
        {
            foreach (SecondLevelFolderItem mod in mods)
            {
                try
                {
                    confirmedFolders[mod] = await Task.Run(() => ModFolderRemoval.Capture(mod.Path, repository.SourcePath));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _host.LogApplicationIssue("Read Mod folder before delete", ex);
                    unverified.Add(mod.Name + ": " + ex.Message);
                    continue;
                }
                LinkScanResult scan = await Task.Run(() => DirectoryLinkDeployment.ScanLinksTargeting(mod.Path, loaderRoot));
                if (scan.IsComplete)
                {
                    links[mod] = scan.Links;
                    continue;
                }
                _host.LogApplicationIssue("Find deployed links before delete", new IOException($"{scan.Status}: {scan.Detail}"));
                unverified.Add(mod.Name + ": " + (scan.Status == LinkScanStatus.Unavailable ? T("BatchMods.LoaderUnavailable", scan.Detail) : scan.Detail));
            }
        }
        finally
        {
            SetBusyState(false);
        }
        SecondLevelFolderItem[] deletable = mods.Where(links.ContainsKey).ToArray();
        string unverifiedNote = unverified.Count == 0 ? string.Empty : T("BatchMods.LinksUnknown", string.Join("\n", unverified));
        if (deletable.Length == 0)
        {
            await ShowMessageAsync(unverifiedNote, T("LocalLibrary.DeleteFailed"));
            return;
        }
        int linkCount = deletable.Sum(mod => links[mod].Count);
        string names = string.Join("\n", deletable.Select(mod => mod.Name));
        string confirm = T("BatchMods.ConfirmDelete", deletable.Length, linkCount, names) + (unverified.Count == 0 ? string.Empty : "\n\n" + unverifiedNote);
        if (!await ShowDangerConfirmAsync(confirm, T("LocalLibrary.ConfirmDelete"), T("Dialogs.Delete"))) return;
        if (!IsStillSelected(repositoryId, repositorySource, repositoryTarget))
        {
            await ShowMessageAsync(T("LocalLibrary.ModNotInSelectedRepository", string.Join(T("Common.ListSeparator"), deletable.Select(mod => mod.Name))), T("LocalLibrary.DeleteFailed"));
            return;
        }

        string selectedFirstLevelPath = _services.Workspace.Characters.Selected?.Path ?? string.Empty;
        var failed = new List<string>();
        var leftovers = new List<string>();
        if (_services.DeploymentGate.TryEnter(new DeploymentContext("delete", repositoryId, repositoryTarget)) is not { } lease)
        {
            await ShowMessageAsync(T("Overlay.ToggleBusy"), T("LocalLibrary.DeleteFailed"));
            return;
        }
        SetBusyState(true);
        try
        {
            foreach (SecondLevelFolderItem mod in deletable)
            {
                // A Mod that could not be deleted keeps its folder, links and records (review finding 12).
                try
                {
                    if (!IsStillSelected(repositoryId, repositorySource, repositoryTarget) || !IsInRepository(mod.Path, repository))
                        throw new InvalidOperationException(T("LocalLibrary.ModNotInSelectedRepository", mod.Name));
                    ModFolderRemovalResult removed = await RemoveModAndItsLinks(mod, links[mod], confirmedFolders[mod], loaderRoot);
                    if (removed.Leftover is not null) leftovers.Add(mod.Name + ": " + removed.Leftover + " (" + removed.LeftoverError?.Message + ")");
                }
                catch (ModFolderChangedException ex)
                {
                    _host.LogApplicationIssue("Batch delete Mod", ex);
                    failed.Add(mod.Name + ": " + T("BatchMods.ChangedAfterDeleteConfirmed", ex.Location));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    _host.LogApplicationIssue("Batch delete Mod", ex);
                    failed.Add(mod.Name + ": " + ex.Message);
                }
            }
        }
        finally
        {
            lease.Dispose();
            SetBusyState(false);
        }
        _host.SaveConfig();
        await RefreshListsAsync();
        SelectFirstLevelByPath(selectedFirstLevelPath);
        _services.Workspace.Status = T("BatchMods.Deleted", deletable.Length - failed.Count);
        if (failed.Count > 0 || leftovers.Count > 0)
        {
            string report = (failed.Count == 0 ? string.Empty : T("BatchMods.NotDeletedKept", string.Join("\n", failed)))
                + (failed.Count > 0 && leftovers.Count > 0 ? "\n\n" : string.Empty)
                + (leftovers.Count == 0 ? string.Empty : T("BatchMods.DeletedWithLeftovers", string.Join("\n", leftovers)));
            await ShowMessageAsync(report, T("LocalLibrary.DeleteFailed"));
        }
    }
}
