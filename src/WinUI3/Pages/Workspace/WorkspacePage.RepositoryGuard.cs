using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

// What a file action checks before it runs (PR #200 re-check): the Mod is in the repository selected now, and that
// repository is still the one the user confirmed for. The lists of the repository switched away from are dropped.
public sealed partial class WorkspacePage
{
    internal bool IsWorkspaceBusy => _workspaceBusy || _services.Workspace.IsScanning;

    // Enter deploys or removes the selected Mod only while the Mod list itself has the keyboard focus.
    internal bool ModListHasFocus()
    {
        if (XamlRoot is null) return false;
        for (var element = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, SecondLevelListView)) return true;
        }
        return false;
    }

    // After a switch the lists and the selected Mod belong to the other repository: nothing may act on them.
    internal void ForgetRepositoryLists()
    {
        _services.Workspace.CancelScanForRepositorySwitch();
        _modList.SelectedMod = null;
        SecondLevelListView.SelectedItem = null;
        _services.Workspace.Characters.Selected = null;
        _services.Workspace.SecondLevelItems.Clear();
        _services.Workspace.Characters.Visible.Clear();
        _services.Workspace.Characters.All.Clear();
    }

    private static bool IsInRepository(string modPath, WorkspaceRepository repository)
        => !string.IsNullOrWhiteSpace(repository.SourcePath)
            && OnlineDownloadService.IsPathInsideDirectory(Path.GetFullPath(modPath), repository.SourcePath);

    // The repository selected now is the one a confirmation was given for, with the same folders.
    private bool IsStillSelected(string repositoryId, string sourcePath, string targetPath)
        => _services.Repositories.Selected is { } selected
            && string.Equals(selected.Id, repositoryId, StringComparison.Ordinal)
            && SameFolder(selected.SourcePath, sourcePath)
            && SameFolder(selected.TargetPath, targetPath);

    private static bool SameFolder(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second)) return string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(second);
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first.Trim())),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(second.Trim())), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
