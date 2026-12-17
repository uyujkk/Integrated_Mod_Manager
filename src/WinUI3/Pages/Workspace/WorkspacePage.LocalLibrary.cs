using IntegratedModManager.Core.Deployment;
using IntegratedModManager.Core.Repository;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace ModFolderCopier.WinUI;

public sealed partial class WorkspacePage
{
    internal void AnimateImageReveal(UIElement image) => AnimateImageReveal(_services, image);

    internal static void AnimateImageReveal(AppServices services, UIElement image)
    {
        if (services.Appearance.ReduceAnimations())
        {
            ElementCompositionPreview.GetElementVisual(image).Opacity = 1f;
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(image);
        var compositor = visual.Compositor;
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(220);
        animation.InsertKeyFrame(0f, 0f);
        animation.InsertKeyFrame(1f, 1f);
        visual.StartAnimation("Opacity", animation);
    }

    private void OnPreviewImageOpened(object sender, RoutedEventArgs e)
    {
        AnimateImageReveal(PreviewImage);
    }

    private async void OnPreviewImageTapped(object sender, TappedRoutedEventArgs e)
    {
        try
        {
            SecondLevelFolderItem? mod = GetSelectedSecondLevelItem();
            IReadOnlyList<string> candidates = mod is null
                ? []
                : GetPreviewCandidatesForMod(mod.Path, mod.Files);
            int selectedIndex = 0;
            if (!string.IsNullOrWhiteSpace(_repositoryShownPreviewPath))
            {
                for (int index = 0; index < candidates.Count; index++)
                {
                    if (string.Equals(candidates[index], _repositoryShownPreviewPath, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIndex = index;
                        break;
                    }
                }
            }

            await _host.ShowImageViewerAsync(
                PreviewImage.Source,
                mod?.Name ?? T("LocalLibrary.ModPreview"),
                candidates.Count > 1 ? candidates : null,
                selectedIndex);
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnPreviewImageTapped", ex);
        }
    }

    private async void OnPickSourceClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            await _services.Workspace.PickSourceAsync();
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnPickSourceClicked", ex);
        }
    }

    private async void OnPickTargetClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            await _services.Workspace.PickTargetAsync();
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnPickTargetClicked", ex);
        }
    }

    private async void OnPickLauncherClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            await _services.Workspace.PickLauncherAsync();
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnPickLauncherClicked", ex);
        }
    }

    private async void OnRunLauncherClicked(object sender, RoutedEventArgs e) => await _host.RunUiActionAsync("OnRunLauncherClicked", _services.Launcher.RunAsync);

    private async void OnRefreshClicked(object sender, RoutedEventArgs e) => await _host.RunUiActionAsync("OnRefreshClicked", RefreshListsAsync);

    internal async void OnImportZipClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            FirstLevelFolderItem? item = _services.Workspace.Characters.Selected;
            if (item is null)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.SelectAFirstLevelCategoryFirst"),
                    T("LocalLibrary.NoCategorySelected"));
                return;
            }

            string? archive = await _services.Dialogs.PickFileAsync(_services.Install.SupportedArchiveExtensions
                .Select(value => Path.GetExtension(value)!)
                .Where(extension => !string.IsNullOrWhiteSpace(extension))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            if (archive is not null)
            {
                await ImportArchiveToSecondLevelFolderAsync(archive, item);
            }
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Open archive picker", ex);
            await ShowMessageAsync(
                T("LocalLibrary.CouldNotOpenTheArchivePicker") + ex.Message,
                T("LocalLibrary.ImportModFailed"));
        }
    }

    private async void OnToggleCopyClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var item = GetSelectedSecondLevelItem();
            if (item is null)
            {
                await ShowMessageAsync(
                    T("Common.SelectASecondLevelModFirst"),
                    T("Common.NoModSelected"));
                return;
            }

            await ToggleDirectoryCopyAsync(item);
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnToggleCopyClicked", ex);
        }
    }

    private void OnFirstLevelSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _services.Workspace.Characters.Selected = FirstLevelListView.SelectedItem as FirstLevelFolderItem;
        PopulateSecondLevelList(_services.Workspace.Characters.Selected);
        UpdateCharacterHeaderActions();
    }

    private void OnFirstLevelSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        ++_firstLevelScrollRestoreRevision;
        _pendingRefreshScrollSnapshot = null;
        ApplyFirstLevelFilter();
    }

    private void OnFirstLevelItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FirstLevelFolderItem item } element)
        {
            return;
        }

        FirstLevelListView.SelectedItem = item;
        CreateFirstLevelMenu(item).ShowAt(element);
        e.Handled = true;
    }

    // Shared by the character right-click menu and the "More" button in the character list header.
    private MenuFlyout CreateFirstLevelMenu(FirstLevelFolderItem item)
    {
        var menu = new MenuFlyout();
        var openItem = new MenuFlyoutItem
        {
            Text = T("LocalLibrary.OpenFolder"),
            Icon = new FontIcon { Glyph = "\uE838" }
        };
        openItem.Click += (_, _) => _services.Dialogs.OpenDirectory(item.Path, T("LocalLibrary.FirstLevelFolder"));
        menu.Items.Add(openItem);

        var renameItem = new MenuFlyoutItem
        {
            Text = T("LocalLibrary.Rename"),
            Icon = new FontIcon { Glyph = "\uE70F" }
        };
        renameItem.Click += OnRenameFirstLevelClicked;
        menu.Items.Add(renameItem);
        AddCharacterSelectionMenuItem(menu, item);
        AddCharacterAvatarMenuItems(menu, item);
        return menu;
    }

    private async void OnCreateFirstLevelClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            string sourceDir = Paths.Source.Trim();
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                await ShowMessageAsync(
                    T("LocalLibrary.SetAValidModStorageFolder"),
                    T("Common.InvalidPath"));
                return;
            }

            string? name = await PromptForTextAsync(
                T("LocalLibrary.EnterTheNewFirstLevelFolder"),
                T("Common.CreateFirstLevelFolder"),
                string.Empty, T("Dialogs.Create"));
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            try
            {
                string targetPath = Path.Combine(sourceDir, name.Trim());
                if (Directory.Exists(targetPath))
                {
                    await ShowMessageAsync(
                        T("LocalLibrary.AFirstLevelFolderWithThe"),
                        T("LocalLibrary.CreateFailed"));
                    return;
                }

                Directory.CreateDirectory(targetPath);
                await RefreshListsAsync();
                SelectFirstLevelByPath(targetPath);
                _services.Workspace.Status = T("LocalLibrary.CreatedFirstLevelFolder", name.Trim());
            }
            catch (Exception ex)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.FailedToCreateTheFirstLevel") + ex.Message,
                    T("LocalLibrary.CreateFailed"));
            }
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnCreateFirstLevelClicked", ex);
        }
    }

    private async void OnRenameFirstLevelClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            FirstLevelFolderItem? item = _services.Workspace.Characters.Selected;
            if (item is null)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.SelectAFirstLevelFolderFirst"),
                    T("LocalLibrary.NoFolderSelected"));
                return;
            }

            if (await WaitsForDownloadAsync(item.Path, T("LocalLibrary.RenameFailed"))) return;
            string? name = await PromptForTextAsync(
                T("LocalLibrary.EnterTheNewFirstLevelFolder"),
                T("LocalLibrary.RenameFirstLevelFolder"),
                item.Name, T("Dialogs.Rename"));
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            string trimmed = name.Trim();
            if (string.Equals(trimmed, item.Name, StringComparison.CurrentCulture))
            {
                return;
            }

            WorkspaceRepository repository = _services.Repositories.Selected!;
            string? loader = string.IsNullOrWhiteSpace(repository.TargetPath) ? null : repository.TargetPath;
            CharacterRenamePlan plan = await Task.Run(() => CharacterRename.Prepare(item.Path, trimmed, loader));
            if (!plan.CanRename)
            {
                await ShowMessageAsync(_services.Install.CharacterRenameBlockText(plan, repository), T("LocalLibrary.RenameFailed"));
                return;
            }

            // Checked again: a download into this character may have started while the name was typed. Nothing awaits
            // between this check and the move, so a download cannot start in between.
            if (await WaitsForDownloadAsync(item.Path, T("LocalLibrary.RenameFailed"))) return;
            try
            {
                // The folder, the links into it and every saved path move together, or none of them do (#108).
                CharacterRename.Execute(plan, new CharacterRenameReferences(_services, repository));
                // The install backups name the character too: an undo puts links and copy records back to its new
                // folder, not to one that is gone or was given the old name since (external review P2-09).
                await Task.Run(() => _services.Install.RenameCharacterInBackups(repository, plan));
                await RefreshListsAsync();
                SelectFirstLevelByPath(plan.NewPath);
                _services.Workspace.Status = T("LocalLibrary.RenamedFirstLevelFolderTo", trimmed);
            }
            catch (CharacterRenameException ex)
            {
                _host.LogApplicationIssue("Rename character", ex);
                await ShowMessageAsync(
                    ex.RolledBack
                        ? T("LocalLibrary.RenameUndone", ex.Message)
                        : T("LocalLibrary.RenameNotFullyUndone", ex.Message, string.Join(Environment.NewLine, ex.Unrestored)),
                    T("LocalLibrary.RenameFailed"));
                await RefreshListsAsync();
            }
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnRenameFirstLevelClicked", ex);
        }
    }

    private async void OnSecondLevelSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (_syncingRepositorySelection) return;
            _modList.SelectedMod = SecondLevelListView.SelectedItem as SecondLevelFolderItem;
            try
            {
                SecondLevelFolderItem? item = GetSelectedSecondLevelItem();
                ApplySecondLevelSelectionState(item);
                if (item is not null
                    && await _services.ShortcutBindings.TryImportFromModFilesAsync(item.Path) > 0
                    && string.Equals(_services.Workspace.CurrentModPath, item.Path, StringComparison.CurrentCultureIgnoreCase))
                {
                    LoadBindingsForCurrentMod(item);
                    // The row's shortcut count and the tab header read the bindings just imported.
                    ApplyModRowState(item);
                    UpdateRepositorySelectedMetadataV4();
                    _services.Workspace.Status = T("LocalLibrary.ShortcutsWereDetectedFromTheMod");
                }
            }
            catch (Exception ex)
            {
                _host.LogApplicationIssue("Mod selection", ex);
                ClearPreview();
                _services.Workspace.Status = T("LocalLibrary.CouldNotReadTheSelectedMod", ex.Message);
            }
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnSecondLevelSelectionChanged", ex);
        }
    }

    private async void OnSecondLevelDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        try
        {
            var item = GetSelectedSecondLevelItem();
            if (item is not null)
            {
                await ToggleDirectoryCopyAsync(item);
            }
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnSecondLevelDoubleTapped", ex);
        }
    }

    private void OnSecondLevelItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SecondLevelFolderItem item } element)
        {
            return;
        }

        SecondLevelListView.SelectedItem = item;
        var menu = new MenuFlyout();
        // Another folder under the Mod's name is there too: the action removes it, after asking (external review P2-21).
        bool isInstalled = item.State == StateCopiedText || item.State == StateLinkedText || item.State == T("Localization.OtherFolder");
        var toggleItem = new MenuFlyoutItem
        {
            Text = isInstalled ? T("LocalLibrary.RemoveFromTarget") : T("LocalLibrary.DeployToTarget"),
            Icon = new FontIcon { Glyph = isInstalled ? "\uE74D" : "\uE8B0" }
        };
        toggleItem.Click += async (_, _) => await _host.RunUiActionAsync("ToggleDirectoryCopyAsync", () => ToggleDirectoryCopyAsync(item));
        menu.Items.Add(toggleItem);

        var openItem = new MenuFlyoutItem
        {
            Text = T("LocalLibrary.OpenModFolder"),
            Icon = new FontIcon { Glyph = "\uE838" }
        };
        openItem.Click += (_, _) => _services.Dialogs.OpenDirectory(item.Path, T("Common.ModFolder"));
        menu.Items.Add(openItem);
        menu.Items.Add(new MenuFlyoutSeparator());

        var tagsItem = new MenuFlyoutItem { Text = T("LocalLibrary.EditTags") };
        tagsItem.Click += async (_, _) => await _host.RunUiActionAsync("EditLocalTagsAsync", () => EditLocalTagsAsync(item));
        menu.Items.Add(tagsItem);
        var deleteItem = new MenuFlyoutItem
        {
            Text = T("LocalLibrary.DeleteMod"),
            Icon = new FontIcon { Glyph = "\uE74D" }
        };
        deleteItem.Click += OnDeleteSecondLevelClicked;
        menu.Items.Add(deleteItem);
        menu.ShowAt(element);
        e.Handled = true;
    }

    // The page stays usable during downloads (#175). A download keeps the path of the folder it installs into, so
    // renaming that character meanwhile would leave the Mod's files and its install record at the old path, and
    // deleting or deploying a half-extracted Mod fails or copies part of it. These actions ask the user to wait; shows
    // the message and returns true when blocked.
    private async Task<bool> WaitsForDownloadAsync(string? folder, string title)
    {
        if (!_services.OnlineDownloads.HasDownloadInto(folder)) return false;
        await ShowMessageAsync(T("LocalLibrary.DownloadStillRunning", Path.GetFileName(Path.TrimEndingDirectorySeparator(folder!))), title);
        return true;
    }

    // Removes the deployment links too: deleting only the source would leave links that break conflict checks for every
    // later installation. Throws with the folder, its links and its records as they were; the records go only once the
    // Mod is gone (review finding 12). Returns the folder that kept files which could not be deleted, if any. Deletes
    // only the folder the user confirmed: one changed or swapped in since is put back and reported (main review P1-04).
    // The removal reads every file again, so it runs off the UI thread; the records are dropped back on it.
    private async Task<ModFolderRemovalResult> RemoveModAndItsLinks(SecondLevelFolderItem item, IReadOnlyList<string> deployedLinks, ModFolderIdentity confirmed)
    {
        ModFolderRemovalResult result = await Task.Run(() => ModFolderRemoval.Remove(confirmed, deployedLinks));
        _services.Tracking.Origins.Remove(item.Path);
        _services.ShortcutBindings.Links.Remove(item.Path);
        if (result.Leftover is not null) _host.LogApplicationIssue("Delete Mod files", result.LeftoverError!);
        return result;
    }

    private async void OnDeleteSecondLevelClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            SecondLevelFolderItem? item = GetSelectedSecondLevelItem();
            if (item is null)
            {
                await ShowMessageAsync(
                    T("Common.SelectASecondLevelModFirst"),
                    T("Common.NoModSelected"));
                return;
            }

            if (await WaitsForDownloadAsync(item.Path, T("LocalLibrary.DeleteFailed"))) return;
            // Only a Mod of the repository selected now, and only while it stays selected (PR #200 re-check).
            WorkspaceRepository? owner = _services.Repositories.Selected;
            if (owner is null || !IsInRepository(item.Path, owner))
            {
                await ShowMessageAsync(T("LocalLibrary.ModNotInSelectedRepository", item.Path), T("LocalLibrary.DeleteFailed"));
                return;
            }
            string ownerId = owner.Id, ownerSource = owner.SourcePath, ownerTarget = owner.TargetPath;
            string loaderRoot = (_services.Repositories.Selected?.TargetPath ?? Paths.Target).Trim();
            // The folder as it is when the user is asked: the delete acts on this one only (main review P1-04).
            ModFolderIdentity confirmedFolder;
            SetBusyState(true);
            try
            {
                confirmedFolder = await Task.Run(() => ModFolderRemoval.Capture(item.Path, ownerSource));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _host.LogApplicationIssue("Read Mod folder before delete", ex);
                await ShowMessageAsync(T("LocalLibrary.DeleteNothingChanged", item.Name, ex.Message), T("LocalLibrary.DeleteFailed"));
                return;
            }
            finally
            {
                SetBusyState(false);
            }
            // Without the full list of links, deleting the folder could leave links to a missing folder (issue #109):
            // a loader folder that is set but cannot be reached stops the delete like a failed scan.
            LinkScanResult scan = await Task.Run(() => DirectoryLinkDeployment.ScanLinksTargeting(item.Path, loaderRoot));
            if (scan.Status == LinkScanStatus.Unavailable)
            {
                _host.LogApplicationIssue("Find deployed links before delete", new DirectoryNotFoundException(scan.Detail));
                await ShowMessageAsync(T("LocalLibrary.LoaderUnavailableBeforeDelete", scan.Detail, item.Name), T("LocalLibrary.DeleteFailed"));
                return;
            }
            if (scan.Status == LinkScanStatus.Failed)
            {
                _host.LogApplicationIssue("Find deployed links before delete", new IOException(scan.Detail));
                await ShowMessageAsync(T("LocalLibrary.LinksUnknown", item.Name, scan.Detail), T("LocalLibrary.DeleteFailed"));
                return;
            }
            IReadOnlyList<string> deployedLinks = scan.Links;

            string linkNote = deployedLinks.Count == 0
                ? string.Empty
                : T("LocalLibrary.LinkSInTheLoaderFolder", deployedLinks.Count, string.Join("\n", deployedLinks));
            bool confirmed = await ShowDangerConfirmAsync(
                T("LocalLibrary.AreYouSureYouWantTo", item.Name) + linkNote,
                T("LocalLibrary.ConfirmDelete"), T("Dialogs.Delete"));
            if (!confirmed)
            {
                return;
            }
            if (!IsStillSelected(ownerId, ownerSource, ownerTarget))
            {
                await ShowMessageAsync(T("LocalLibrary.TargetChangedAfterConfirmation", item.Path), T("LocalLibrary.DeleteFailed"));
                return;
            }

            try
            {
                string selectedFirstLevelPath = (_services.Workspace.Characters.Selected)?.Path ?? string.Empty;
                ModFolderRemovalResult removed;
                SetBusyState(true);
                try
                {
                    removed = await RemoveModAndItsLinks(item, deployedLinks, confirmedFolder);
                }
                catch (ModFolderChangedException ex)
                {
                    _host.LogApplicationIssue("Delete Mod", ex);
                    await ShowMessageAsync(T("LocalLibrary.ChangedAfterDeleteConfirmed", item.Name, ex.Location), T("LocalLibrary.DeleteFailed"));
                    await RefreshListsAsync();
                    return;
                }
                catch (Exception ex)
                {
                    _host.LogApplicationIssue("Delete Mod", ex);
                    await ShowMessageAsync(T("LocalLibrary.DeleteNothingChanged", item.Name, ex.Message), T("LocalLibrary.DeleteFailed"));
                    return;
                }
                finally
                {
                    SetBusyState(false);
                }
                _host.SaveConfig();
                await RefreshListsAsync();
                SelectFirstLevelByPath(selectedFirstLevelPath);
                _services.Workspace.Status = T("LocalLibrary.DeletedSecondLevelMod", item.Name);
                if (removed.Leftover is not null)
                {
                    await ShowMessageAsync(T("LocalLibrary.DeletedWithLeftover", item.Name, removed.Leftover, removed.LeftoverError?.Message ?? string.Empty),
                        T("LocalLibrary.DeleteFailed"));
                }
            }
            catch (Exception ex)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.FailedToDeleteTheSecondLevel") + ex.Message,
                    T("LocalLibrary.DeleteFailed"));
            }
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnDeleteSecondLevelClicked", ex);
        }
    }

    private void OnDropTargetDragLeave(object sender, DragEventArgs e)
    {
        if (sender is Border border)
        {
            SetDropTargetHighlight(border, false);
        }
    }

    private void SetDropTargetHighlight(Border border, bool isActive)
    {
        border.BorderBrush = GetAppThemeBrush(isActive ? "AppNavSelectedBorderBrush" : "AppCardBorderBrush");
        border.BorderThickness = isActive ? new Thickness(2) : new Thickness(1);
    }

    private void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.None;
        if (sender is Border border)
        {
            SetDropTargetHighlight(border, false);
        }

        if (GetSelectedSecondLevelItem() is null)
        {
            return;
        }

        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            if (sender is Border activeBorder)
            {
                SetDropTargetHighlight(activeBorder, true);
            }
        }
    }

    private async void OnPreviewDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (sender is Border border)
            {
                SetDropTargetHighlight(border, false);
            }

            var item = GetSelectedSecondLevelItem();
            if (item is null)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.SelectASecondLevelModBefore"),
                    T("Common.NoModSelected"));
                return;
            }

            if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                await ShowMessageAsync(
                    T("LocalLibrary.OnlyImageFilesDraggedFromFile"),
                    T("LocalLibrary.UnsupportedDropContent"));
                return;
            }

            IReadOnlyList<IStorageItem> droppedItems = await e.DataView.GetStorageItemsAsync();
            StorageFile? imageFile = droppedItems.OfType<StorageFile>().FirstOrDefault(file => IsImageFile(file.Path));
            if (imageFile is null)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.NoSupportedImageFileWasDetected"),
                    T("LocalLibrary.NoImageFound"));
                return;
            }

            await ImportPreviewImageAsync(imageFile.Path, item);
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnPreviewDrop", ex);
        }
    }

    private void OnSecondLevelDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.None;
        if (sender is Border border)
        {
            SetDropTargetHighlight(border, false);
        }

        if (_services.Workspace.Characters.Selected is null)
        {
            return;
        }

        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            if (sender is Border activeBorder)
            {
                SetDropTargetHighlight(activeBorder, true);
            }
        }
    }

    private async void OnSecondLevelDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (sender is Border border)
            {
                SetDropTargetHighlight(border, false);
            }

            FirstLevelFolderItem? item = _services.Workspace.Characters.Selected;
            if (item is null)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.SelectAFirstLevelCategoryBefore"),
                    T("LocalLibrary.NoCategorySelected"));
                return;
            }

            if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                await ShowMessageAsync(
                    T("LocalLibrary.OnlyArchiveFilesDraggedFromFile"),
                    T("LocalLibrary.UnsupportedDropContent"));
                return;
            }

            IReadOnlyList<IStorageItem> droppedItems = await e.DataView.GetStorageItemsAsync();
            StorageFile? archiveFile = droppedItems
                .OfType<StorageFile>()
                .FirstOrDefault(file => _services.Install.IsSupportedArchiveFile(file.Path));

            if (archiveFile is null)
            {
                await ShowMessageAsync(
                    T("LocalLibrary.NoSupportedArchiveFileWasDetected"),
                    T("LocalLibrary.NoArchiveFound"));
                return;
            }

            await ImportArchiveToSecondLevelFolderAsync(archiveFile.Path, item);
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnSecondLevelDrop", ex);
        }
    }

    // The scan is WorkspaceService's (stage J finish, step 7b); the page clears its lists and details first, redraws the
    // characters once they are in, and selects the previous character and Mod again.
    internal async Task RefreshListsAsync()
    {
        using var timing = _host.MeasureRepositoryUi(RepositoryPerformanceOperation.Refresh, _services.Workspace.Characters.All.Sum(first => first.Children.Count));
        string scanSourceDir = Paths.Source.Trim();
        _pendingRefreshScrollSnapshot ??= (
            _loadedFirstLevelSourceDir,
            FirstLevelSearchTextBox.Text,
            FindDescendantScrollViewer(FirstLevelListView)?.VerticalOffset ?? 0);
        string? previousMod = _services.Workspace.CurrentModPath;
        string? previousCategory = (_services.Workspace.Characters.Selected)?.Path;
        _modIniReferencedImagesCache.Clear();
        WorkspaceScanResult? result = await _services.Workspace.ScanAsync(
            cleared: () =>
            {
                _modList.SelectedMod = null;
                _services.Workspace.SecondLevelItems.Clear();
                _services.Workspace.CurrentModPath = null;
                RefreshPersistentSlotControls();
                FirstCountTextBlock.Text = "0";
                SecondCountTextBlock.Text = "0";
                ShowModSummary(null);
                LoadDefaultShortcutTemplate();
                LoadLinkForCurrentMod(null);
                ClearPreview();
                UpdateProgress(0, T("Common.NoActiveCopyTask"));
            },
            loaded: () =>
            {
                HideWorkspaceScanError();
                _loadedFirstLevelSourceDir = scanSourceDir;
                timing?.SetCounts(_services.Workspace.Characters.All.Sum(first => first.Children.Count));
                ApplyFirstLevelFilter();
            });
        if (result is null)
        {
            if (!_services.Workspace.IsScanning) _pendingRefreshScrollSnapshot = null;
            return;
        }
        var scrollSnapshot = _pendingRefreshScrollSnapshot;
        _pendingRefreshScrollSnapshot = null;
        if (result.Failed)
        {
            ShowWorkspaceScanError(T("LocalLibrary.RepositoryScanFailedTheExistingIndex"));
            return;
        }

        FirstCountTextBlock.Text = result.CharacterCount.ToString();
        SecondCountTextBlock.Text = result.ModCount.ToString();
        if (_services.Workspace.Characters.Visible.Count > 0)
        {
            SelectFirstLevelByPath(previousCategory);
            if (!string.IsNullOrEmpty(previousMod)) SelectSecondLevelByPath(previousMod);
            if (_services.Workspace.Characters.Selected is null) FirstLevelListView.SelectedIndex = 0;
        }

        if (scrollSnapshot is { } snapshot
            && RepositoryWorkspacePolicy.ShouldRestoreCharacterScrollOffset(
                snapshot.SourceDir, Paths.Source, snapshot.Search, FirstLevelSearchTextBox.Text, snapshot.Offset))
        {
            QueueRestoreFirstLevelScrollOffset(snapshot.Offset);
        }
    }

    // A page made after the scan (stage J finish, step 7b) draws what it found: the counts, the characters and the first
    // one selected, as the scan's end did. The status line keeps the scan's result, as it did then.
    internal void ShowLoadedLists()
    {
        _loadedFirstLevelSourceDir = Paths.Source.Trim();
        _pendingRefreshScrollSnapshot = null;
        FirstCountTextBlock.Text = _services.Workspace.Characters.All.Count.ToString();
        SecondCountTextBlock.Text = _services.Workspace.Characters.All.Sum(first => first.Children.Count).ToString();
        UpdateWorkspaceProgress();
        if (_services.Workspace.Characters.All.Count == 0) return;
        string status = _services.Workspace.Status;
        ApplyFirstLevelFilter();
        _services.Workspace.Status = status;
    }

    internal void PopulateSecondLevelList(FirstLevelFolderItem? firstItem, bool preserveStatus = false)
    {
        using var timing = _host.MeasureRepositoryUi(RepositoryPerformanceOperation.Populate, firstItem?.Children.Count ?? 0);
        _modList.SelectedMod = null;
        ClearPreview();
        ShowModSummary(null);
        _services.Workspace.CurrentModPath = null;
        LoadDefaultShortcutTemplate();
        LoadLinkForCurrentMod(null);

        if (firstItem is null)
        {
            _services.Workspace.SecondLevelItems.ReplaceAll([]);
            ApplySecondLevelSelectionState(null, preserveStatus: true);
            RefreshRepositoryModView();
            return;
        }

        _services.Workspace.SecondLevelItems.ReplaceAll(firstItem.Children);
        RefreshRepositoryModView();

        if (!preserveStatus)
        {
            _services.Workspace.Status = T("LocalLibrary.CurrentFirstLevelFolder") + firstItem.Path;
        }

        // The first Mod the filters show, not the first of the character, which they may hide (external review P2-23).
        // Before the list view is ready nothing is filtered yet.
        if ((_repositoryV4Ready ? _modList.VisibleMods.FirstOrDefault() : _services.Workspace.SecondLevelItems.FirstOrDefault()) is { } firstVisible)
        {
            SecondLevelListView.SelectedItem = firstVisible;
            ApplySecondLevelSelectionState(firstVisible, preserveStatus: true);
        }
        else
        {
            ApplySecondLevelSelectionState(null, preserveStatus: true);
        }
    }

    internal void ShowSecondLevelDetails(SecondLevelFolderItem? item, bool preserveStatus = false)
    {
        if (item is null)
        {
            ShowModSummary(null);
            ClearPreview();
            LoadLinkForCurrentMod(null);
            return;
        }

        ShowModSummary(item);
        UpdatePreviewForDirectory(item.Path, item.Files);

        if (!preserveStatus)
        {
            _services.Workspace.Status = T("LocalLibrary.Viewing") + item.Path;
        }
    }

    private void ApplySecondLevelSelectionState(SecondLevelFolderItem? item, bool preserveStatus = false)
    {
        _services.Workspace.CurrentModPath = item?.Path;
        ShowSecondLevelDetails(item, preserveStatus);
        LoadBindingsForCurrentMod(item);
        LoadLinkForCurrentMod(item);
        RefreshPersistentSlotControls();
        SyncRepositorySelectionV4(item);
    }

    // The details summary: the Mod's name and its deployment state, coloured by state.
    internal void ShowModSummary(SecondLevelFolderItem? item)
    {
        _modDetails.Show(item, StateNotSelectedText, item is null ? ModStateTone.Neutral
            : RepositoryWorkspacePolicy.StateTone(item.State, StateMissingText, StateCopiedText, StateLinkedText));
        RenderModSummary();
    }

    internal void RenderModSummary()
    {
        CurrentFolderTextBlock.Text = _modDetails.Name;
        CurrentStateTextBlock.Text = _modDetails.State;
        CurrentStateTextBlock.Foreground = _modDetails.Tone switch
        {
            ModStateTone.Deployed => CopiedBrush,
            ModStateTone.NotDeployed => MissingBrush,
            _ => _services.Appearance.IsDark ? new SolidColorBrush(Colors.WhiteSmoke) : NeutralBrush
        };
    }

    // Set before the first await of a deploy or removal and cleared when it ends: a second request (a repeated key, a
    // double click) meanwhile is ignored, so two changes never plan for the same folder at once (external review P2-10).
    private bool _deploymentToggleRunning;

    internal async Task ToggleDirectoryCopyAsync(SecondLevelFolderItem item)
    {
        if (_deploymentToggleRunning) return;
        _deploymentToggleRunning = true;
        try
        {
            await ToggleDirectoryCopyOnceAsync(item);
        }
        finally
        {
            _deploymentToggleRunning = false;
        }
    }

    private async Task ToggleDirectoryCopyOnceAsync(SecondLevelFolderItem item)
    {
        if (await WaitsForDownloadAsync(item.Path, T("LocalLibrary.CannotContinue"))) return;
        string targetDir = Paths.Target.Trim();
        if (string.IsNullOrWhiteSpace(targetDir) || !Directory.Exists(targetDir))
        {
            await ShowMessageAsync(
                T("LocalLibrary.ChooseAValidTargetFolderFirst"),
                T("LocalLibrary.TargetFolderNotSet"));
            return;
        }

        string targetPath = GetTargetDirectoryPath(targetDir, item.Path);
        WorkspaceRepository? repository = _services.Repositories.Selected;
        if (repository is null)
        {
            await ShowMessageAsync(T("Common.SelectARepositoryFirst"), T("LocalLibrary.CannotContinue"));
            return;
        }
        // A Mod of the repository switched away from is never deployed into this one (PR #200 re-check).
        if (!IsInRepository(item.Path, repository))
        {
            await ShowMessageAsync(T("LocalLibrary.ModNotInSelectedRepository", item.Path), T("LocalLibrary.CannotContinue"));
            return;
        }
        repository.TargetPath = targetDir;
        string repositoryId = repository.Id, repositorySource = repository.SourcePath;

        // Issue #105: a loader folder inside the repository (or the other way round, or the same folder through a
        // link) would make this Mod's deployed folder its own source; stop before any backup, copy or delete.
        if (FindDeploymentOverlap(repository.SourcePath, targetDir, item.Path, targetPath) is (string source, string target))
        {
            await ShowMessageAsync(T("LocalLibrary.PathsOverlap", source, target), T("LocalLibrary.CannotContinue"));
            return;
        }

        if (!await _services.Install.OfferBrokenLinkCleanupAsync(targetDir))
        {
            return;
        }

        bool targetExists = Directory.Exists(targetPath);
        // What the user is asked about below; it must still be there when the change starts (PR #200 re-check).
        string seenTarget = await Task.Run(() => ModInstallTransactions.StateOf(targetPath));
        // Issue #107: a copied folder with this Mod's name that the manager did not make is the user's; say so first.
        if (targetExists && !DirectoryLinkDeployment.IsDirectoryLink(targetPath))
        {
            bool owned = await Task.Run(() => _services.Install.OwnsCopy(repository)(item.Path, targetPath));
            _services.Install.SaveCopyRecordsIfChanged();
            if (!owned && !await ShowDangerConfirmAsync(T("LocalLibrary.RemoveExternalFolder", targetPath), T("LocalLibrary.ExternalFolder"), T("Dialogs.Remove")))
                return;
        }
        // Issue #154: a link with this Mod's name that points somewhere else is not ours; removing it only removes the
        // link, but say so first.
        else if (targetExists && !DirectoryLinkDeployment.PointsTo(targetPath, item.Path))
        {
            string? pointsTo = DirectoryLinkDeployment.TryGetStoredTarget(targetPath);
            // A backup refuses a link out of the repository, so such a link is removed on its own, without one, and
            // the message says it cannot be undone (review finding 20). The folder it points to is never touched.
            bool outside = pointsTo is null || !DirectoryLinkDeployment.IsInsideRepository(pointsTo, repository.SourcePath);
            string question = T("LocalLibrary.RemoveForeignLink", targetPath, pointsTo ?? "?")
                + (outside ? "\n" + T("LocalLibrary.ForeignLinkRemovedWithoutBackup") : string.Empty);
            if (!await ShowDangerConfirmAsync(question, T("LocalLibrary.ForeignLink"), T("Dialogs.Remove"))) return;
            if (outside)
            {
                await RemoveForeignLinkAsync(item, targetPath, pointsTo);
                return;
            }
        }
        IReadOnlyList<string> siblingLinksToReplace = Array.Empty<string>();
        // What each sibling link was when the user was asked: it must still be that when the change starts, and each is
        // removed only as its backup holds it (external review P2-11).
        IReadOnlyDictionary<string, string> seenSiblings = new Dictionary<string, string>();
        try
        {
            if (!targetExists && repository.UseDirectoryLinks && !AllowsMultipleMods(repository, item.Path))
            {
                (siblingLinksToReplace, seenSiblings) = await Task.Run(() =>
                {
                    IReadOnlyList<string> links = DirectoryLinkDeployment.FindSiblingLinksToReplace(item.Path, repository.SourcePath, targetDir);
                    return (links, (IReadOnlyDictionary<string, string>)links.ToDictionary(link => link, ModInstallTransactions.StateOf,
                        StringComparer.OrdinalIgnoreCase));
                });
            }

            if (!targetExists && _host.EnableConflictDetection)
            {
                string[] ignoredTargets = [targetPath, .. siblingLinksToReplace];
                List<string> conflicts = await Task.Run(() => _services.Install.DetectModFileConflicts(item.Path, targetDir, ignoredTargets));
                (string? Candidate, ModIniConflictSummary Summary)[] iniConflicts = (await Task.Run(() =>
                        _services.Install.DetectModIniConflictsSafely(item.Path, targetDir, ignoredTargets)))
                    .Select(summary => ((string?)null, summary)).ToArray();
                if ((conflicts.Count > 0 || iniConflicts.Length > 0) && !await _services.Install.ConfirmInstallConflictsAsync(conflicts, iniConflicts))
                {
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            _host.LogApplicationIssue("Mod deployment planning", ex);
            await ShowMessageAsync(
                T("LocalLibrary.CouldNotInspectTheSelectedMod") + ex.Message,
                T("LocalLibrary.CannotContinue"));
            return;
        }

        string? transactionPath = null;
        // What this change began to write, and whether it finished: a failure before any write removes the backup
        // and changes nothing, one partway puts back only these folders, and one after the commit (the refresh, a
        // message) undoes nothing (PR #200 re-check).
        var touched = new List<string>();
        // What the change made of each touched folder so far: gone, or the copy or link it placed. A rollback removes
        // only that; a folder that came from elsewhere meanwhile is kept (PR #200 re-check).
        var left = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool committed = false;
        // The folder to remove was not as backed up (TargetRemoval.NotAsBackedUp); setAside: and it could not be moved back.
        bool notAsBackedUp = false, setAside = false;
        HashSet<string> recordsBefore = _services.Install.CopyRecordsFingerprint();
        SetBusyState(true);
        try
        {
            transactionPath = await _services.Install.CreateInstallTransactionAsync(
                targetExists
                    ? T("LocalLibrary.RemoveMod", item.Name)
                    : siblingLinksToReplace.Count > 0
                        ? T("LocalLibrary.SwitchSameCharacterMod", item.Name)
                    : T("LocalLibrary.InstallMod", item.Name),
                repository,
                [targetPath, .. siblingLinksToReplace]);
            // The dialogs and the backup took time: the repository, the Mod and what is at the target must still be
            // what the user agreed to, or the backup is undone and nothing else changes (PR #200 re-check).
            if (!IsStillSelected(repositoryId, repositorySource, targetDir)
                || !await Task.Run(() => Directory.Exists(item.Path) && ModInstallTransactions.StateOf(targetPath) == seenTarget))
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", targetPath));
            if (await Task.Run(() => seenSiblings.FirstOrDefault(pair => ModInstallTransactions.StateOf(pair.Key) != pair.Value).Key) is { } changedSibling)
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", changedSibling));

            if (targetExists)
            {
                UpdateProgress(15, T("LocalLibrary.RemovingFolder"));
                // Only what the backup holds is removed (PR #200 ninth review); a folder changed since stays.
                TargetRemoval removal = await Task.Run(() => ModInstallTransactions.RemoveAsBackedUp(transactionPath!, targetPath));
                if (!removal.Removed)
                {
                    notAsBackedUp = removal.NotAsBackedUp;
                    setAside = removal.LeftAside;
                    throw new IOException(T("CombinationPresets.FolderChangedAfterBackup", targetPath, removal.LeftAt ?? targetPath));
                }
                touched.Add(targetPath);
                left[targetPath] = ModInstallTransactions.AbsentState;
                if (removal.LeftAt is { } leftover) _host.LogApplicationIssue("Remove a Mod", new IOException("Could not delete " + leftover));
                _services.Install.CopyLedger(repository).Forget(targetPath);
                _host.SaveShellConfig();
                UpdateProgress(100, T("LocalLibrary.RemovalComplete"));
                _services.Workspace.Status = item.Name + T("LocalLibrary.WasRemovedFromTheTargetFolder");
                ShowAppNotification(T("LocalLibrary.RemovedFromTarget", item.Name));
            }
            else
            {
                if (siblingLinksToReplace.Count > 0)
                {
                    UpdateProgress(10, T("LocalLibrary.DisconnectingThePreviousLinkForThis"));
                    // Each link counts as changed once it is gone, not the whole set before the first (PR #200 re-check).
                    // Each goes only as its backup holds it, the link the user agreed to replace: one pointed elsewhere
                    // meanwhile stops the change, and the links already removed go back (external review P2-11).
                    await Task.Run(() =>
                    {
                        foreach (string oldLinkPath in siblingLinksToReplace)
                        {
                            TargetRemoval removal = ModInstallTransactions.RemoveAsBackedUp(transactionPath!, oldLinkPath);
                            if (!removal.Removed)
                                throw new IOException(T("CombinationPresets.FolderChangedAfterBackup", oldLinkPath, removal.LeftAt ?? oldLinkPath));
                            lock (touched)
                            {
                                touched.Add(oldLinkPath);
                                left[oldLinkPath] = ModInstallTransactions.AbsentState;
                            }
                            if (removal.LeftAt is { } leftover) _host.LogApplicationIssue("Replace a sibling link", new IOException("Could not delete " + leftover));
                        }
                    });
                }

                var progress = new Progress<ProgressInfo>(info => UpdateProgress(info.Percent, info.Message));
                // The target counts as changed once the copy or link is in place there: a staged copy that could not be
                // moved in (something took the name meanwhile) changed nothing there (PR #200 re-check).
                await DeployModAsync(item.Path, targetPath, repository, progress, placed: state =>
                {
                    touched.Add(targetPath);
                    left[targetPath] = state;
                });
                string replacedNames = string.Join(T("Common.ListSeparator"), siblingLinksToReplace.Select(Path.GetFileName));
                _services.Workspace.Status = repository.UseDirectoryLinks
                    ? siblingLinksToReplace.Count > 0
                        ? T("LocalLibrary.DisconnectedAndLinked", replacedNames, item.Name)
                        : item.Name + T("LocalLibrary.WasLinkedIntoTheTargetFolder")
                    : item.Name + T("LocalLibrary.WasCopiedToTheTargetFolder");
                ShowAppNotification(
                repository.UseDirectoryLinks
                    ? siblingLinksToReplace.Count > 0
                        ? T("LocalLibrary.SwitchedSameCharacterLink", replacedNames, item.Name)
                        : T("LocalLibrary.LinkedIntoTarget", item.Name)
                    : T("LocalLibrary.CopiedToTarget", item.Name));
            }

            await _services.Install.CommitInstallTransactionAsync(transactionPath, left);
            committed = true;
            // A copy recorded or forgotten here must reach the disk, or a restart reads the old record for this folder
            // (PR #200 re-check): it is then marked for review beside the settings, and the user told.
            // Whatever the mode: removing a copy, or replacing it with a link, ends its records too.
            string[] recordFolders = [targetPath, .. siblingLinksToReplace];
            if (_services.Install.CopyRecordsChangedSince(recordsBefore)
                && _services.Install.RecordsNotSavedNote(_services.Install.SaveRecordsOrMarkForReview(repository, recordFolders), recordFolders) is { Length: > 0 } recordsNote)
                await ShowMessageAsync(recordsNote, T("CopyReview.RestoredButRecordsNotSaved"));
            await _services.ShortcutPanel.RefreshDeployedModsAsync(targetExists ? null : item.Path);
        }
        catch (Exception ex)
        {
            if (!string.IsNullOrWhiteSpace(transactionPath) && !committed && touched.Count == 0 && notAsBackedUp)
            {
                // What was there is not what the backup holds, whether it is back at the target or, when it could not
                // be moved back, set aside with the target empty (PR #200 tenth and eleventh reviews). Only the backup
                // holds what was there before, so it stays; nothing is put at the target; and the old record, which
                // would pass to what is there now or put there next, becomes a review mark saved strictly.
                ReviewMarksSaved saved = _services.Install.RestoreCopyRecordsExcept(_services.Install.CopyRecordsSnapshot(), repository, [targetPath]);
                ex = new IOException(ex.Message + "\n\n"
                    + T(setAside ? "InstallTransactions.BackupKeptForFolderSetAside" : "InstallTransactions.FolderNotAsBackedUpMarkedForReview")
                    + (_services.Install.RecordsNotSavedNote(saved, [targetPath]) is { Length: > 0 } note ? "\n" + note : string.Empty), ex);
            }
            else if (!string.IsNullOrWhiteSpace(transactionPath) && !committed && touched.Count == 0)
            {
                _services.Install.DiscardInstallTransaction(transactionPath);
            }
            else if (!string.IsNullOrWhiteSpace(transactionPath) && !committed)
            {
                try
                {
                    await _services.Install.RollbackInstallTransactionAsync(transactionPath, clearLastTransaction: true, afterFailure: true,
                        onlyTargets: touched, expectedStates: left);
                }
                catch (Exception rollbackError)
                {
                    ex = new AggregateException(ex, rollbackError);
                }
            }

            await ShowMessageAsync(
                T(committed ? "LocalLibrary.DoneButAfterwardsFailed"
                    : setAside ? "LocalLibrary.StoppedWithTheFolderSetAside"
                    : touched.Count == 0 ? "LocalLibrary.StoppedBeforeAnyChange"
                    : "LocalLibrary.OperationFailedTheAppAttemptedTo") + ex.Message,
                T("LocalLibrary.Error"));
        }
        finally
        {
            SetBusyState(false);
            await RefreshListsAsync();
            SelectSecondLevelByPath(item.Path);
        }
    }

    // Only the link goes, and only the one the user agreed to remove: right before, it must still be a link to the same
    // place, so neither a folder nor another link that took its place meanwhile is removed (PR #200 re-check). What it
    // pointed to is logged.
    private async Task RemoveForeignLinkAsync(SecondLevelFolderItem item, string linkPath, string? pointsTo)
    {
        SetBusyState(true);
        try
        {
            await Task.Run(() =>
            {
                if (!DirectoryLinkDeployment.IsDirectoryLink(linkPath) || pointsTo is null
                    || !string.Equals(DirectoryLinkDeployment.TryGetStoredTarget(linkPath), pointsTo, StringComparison.OrdinalIgnoreCase))
                    throw new IOException(T("LocalLibrary.ForeignLinkChanged", linkPath));
                DirectoryLinkDeployment.RemoveLink(linkPath);
            });
            _host.LogApplicationIssue("Remove a link out of the repository",
                new InvalidOperationException($"Removed {linkPath}, which pointed to {pointsTo ?? "?"}."));
            _services.Workspace.Status = item.Name + T("LocalLibrary.WasRemovedFromTheTargetFolder");
            ShowAppNotification(T("LocalLibrary.RemovedFromTarget", item.Name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await ShowMessageAsync(T("LocalLibrary.OperationFailedTheAppAttemptedTo") + ex.Message, T("LocalLibrary.Error"));
        }
        finally
        {
            SetBusyState(false);
            await RefreshListsAsync();
            SelectSecondLevelByPath(item.Path);
        }
    }

    private async Task ImportArchiveToSecondLevelFolderAsync(string archivePath, FirstLevelFolderItem item)
    {
        string? importedPath = null;
        SetBusyState(true);
        try
        {
            importedPath = await Task.Run(() => _services.Install.ImportArchiveContents(archivePath, item.Path));

            string importedName = Path.GetFileName(importedPath);
            _services.Workspace.Status = T("LocalLibrary.InstalledAs", Path.GetFileName(archivePath), item.Name, importedName, importedPath);
            ShowAppNotification(T("LocalLibrary.ArchiveInstalled", item.Name, importedName));
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(
                T("LocalLibrary.ArchiveImportFailed") + ex.Message,
                T("LocalLibrary.ImportFailed"));
        }
        finally
        {
            SetBusyState(false);
        }

        if (importedPath is not null)
        {
            await RefreshListsAsync();
            SelectFirstLevelByPath(item.Path);
            SelectSecondLevelByPath(importedPath);
            await _services.ShortcutBindings.TryImportFromModFilesAsync(importedPath);
        }
    }

    private async Task ImportPreviewImageAsync(string imagePath, SecondLevelFolderItem item)
    {
        bool previewUpdated = false;
        SetBusyState(true);
        try
        {
            if (!IsImageFile(imagePath))
            {
                throw new InvalidOperationException(T("LocalLibrary.TheDroppedFileIsNotA"));
            }

            // Copied in under a new name; no file of the Mod is overwritten or removed (main review P1-06, review of #202).
            ModCoverImportResult imported = await Task.Run(() => ModCoverImport.Import(item.Path, imagePath, MainWindow.ImageExtensions));
            string savedFileName = Path.GetFileName(imported.SavedPath);

            RememberLocalPreviewFile(item.Path, savedFileName);
            _services.Workspace.Status = item.Name + T("LocalLibrary.SPreviewImageWasUpdated");
            ShowAppNotification(T("LocalLibrary.PreviewUpdated", item.Name));
            previewUpdated = true;
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(
                T("LocalLibrary.PreviewImportFailed") + ex.Message,
                T("LocalLibrary.ImportFailed"));
        }
        finally
        {
            SetBusyState(false);
        }

        if (previewUpdated)
        {
            await RefreshListsAsync();
            SelectSecondLevelByPath(item.Path);
        }
    }

    // Copied beside the target first and moved in at the end: a folder that appeared at the target meanwhile is never
    // written into or replaced (PR #200 re-check).
    // Returns what was moved in (ModInstallTransactions.StateOf of the staged copy, read before the move): the change's
    // own record of the target, not read back from the target, where something else may be by then (PR #200 re-check).
    private async Task<string> CopyDirectoryWithProgressAsync(string sourcePath, string finalTargetPath, IProgress<ProgressInfo> progress)
    {
        return await Task.Run(() =>
        {
            if (Directory.Exists(finalTargetPath) || File.Exists(finalTargetPath))
                throw new IOException(T("LocalLibrary.TargetChangedAfterConfirmation", finalTargetPath));
            string fullTarget = Path.GetFullPath(finalTargetPath);
            string targetPath = Path.Combine(Path.GetDirectoryName(fullTarget)!, $".{Path.GetFileName(fullTarget)}.install-{Guid.NewGuid():N}");
            string staged;
            try
            {
                CopyInto(targetPath);
                staged = ModInstallTransactions.StateOf(targetPath);
                Directory.Move(targetPath, fullTarget);
            }
            catch
            {
                try { if (Directory.Exists(targetPath)) _services.Install.DeleteDirectoryTreeSafely(targetPath); }
                catch (Exception cleanup) { _host.LogApplicationIssue("Remove the unfinished copy", cleanup); }
                throw;
            }
            progress.Report(new ProgressInfo(100, T("LocalLibrary.CopyComplete")));
            return staged;
        });

        void CopyInto(string targetPath)
        {
            (List<string> directories, List<string> files) = _services.Install.InspectDirectoryTreeSafely(sourcePath);
            int totalSteps = directories.Count + files.Count + 1;
            int currentStep = 0;

            Directory.CreateDirectory(targetPath);
            currentStep++;
            progress.Report(new ProgressInfo(currentStep * 100 / totalSteps, T("LocalLibrary.CreatingFolder")));

            foreach (string directory in directories)
            {
                string relativePath = Path.GetRelativePath(sourcePath, directory);
                Directory.CreateDirectory(_services.Install.GetSafePathInsideDirectory(targetPath, relativePath));
                currentStep++;
                progress.Report(new ProgressInfo(currentStep * 100 / totalSteps, T("LocalLibrary.CreatingSubfolders")));
            }

            foreach (string file in files)
            {
                string relativePath = Path.GetRelativePath(sourcePath, file);
                string destinationFile = _services.Install.GetSafePathInsideDirectory(targetPath, relativePath);
                string? destinationDir = Path.GetDirectoryName(destinationFile);
                if (!string.IsNullOrEmpty(destinationDir))
                {
                    Directory.CreateDirectory(destinationDir);
                }

                File.Copy(file, destinationFile, overwrite: false);
                currentStep++;
                progress.Report(new ProgressInfo(currentStep * 100 / totalSteps, T("LocalLibrary.CopyingFiles")));
            }
        }
    }

    internal async Task DeployModAsync(
        string sourcePath,
        string targetPath,
        WorkspaceRepository repository,
        IProgress<ProgressInfo> progress,
        Action<string>? placed = null)
    {
        // placed runs once the copy or link is at the target, before anything is recorded for it, with what the change
        // put there, from the change itself (the staged copy, the link's target), never read back from the target: a
        // caller that puts back or later undoes what it changed removes only that, and keeps anything else found there.
        if (!repository.UseDirectoryLinks)
        {
            string staged = await CopyDirectoryWithProgressAsync(sourcePath, targetPath, progress);
            placed?.Invoke(staged);
            // Issue #107: the manager's own copy, recorded in its settings.
            _services.Install.CopyLedger(repository).Record(sourcePath, targetPath);
            _host.SaveShellConfig();
            return;
        }

        progress.Report(new ProgressInfo(15, T("LocalLibrary.ValidatingRepositoryPath")));
        string fullSourcePath = Path.GetFullPath(sourcePath);
        if (!OnlineDownloadService.IsPathInsideDirectory(fullSourcePath, repository.SourcePath))
        {
            throw new InvalidOperationException(T("LocalLibrary.RefusedToLinkADirectoryOutside"));
        }

        await Task.Run(() => DirectoryLinkDeployment.CreateJunction(targetPath, fullSourcePath));
        placed?.Invoke(ModInstallTransactions.LinkState(fullSourcePath));
        progress.Report(new ProgressInfo(100, T("LocalLibrary.DirectoryJunctionCreated")));
    }

    internal void UpdateProgress(int percent, string message)
    {
        CopyProgressBar.Value = percent;
        ProgressTextBlock.Text = message;
    }

    private bool _workspaceBusy;
    private int _workspaceBusyDepth;
    private int _firstLevelScrollRestoreRevision;
    private string _loadedFirstLevelSourceDir = string.Empty;
    private (string SourceDir, string Search, double Offset)? _pendingRefreshScrollSnapshot;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _workspaceProgressDelay;

    // The progress bar on the toolbar's lower edge while the repository is scanned or a long action runs (stage J7-b).
    // It overlays the edge instead of taking a row, and waits 300 ms so quick scans do not flash it.
    private void UpdateWorkspaceProgress()
    {
        if (!_services.Workspace.IsScanning && !_workspaceBusy)
        {
            _workspaceProgressDelay?.Stop();
            WorkspaceProgressBar.Visibility = Visibility.Collapsed;
            return;
        }
        if (WorkspaceProgressBar.Visibility == Visibility.Visible) return;
        _workspaceProgressDelay ??= CreateWorkspaceProgressDelay();
        _workspaceProgressDelay.Start();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer CreateWorkspaceProgressDelay()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(300);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (_services.Workspace.IsScanning || _workspaceBusy) WorkspaceProgressBar.Visibility = Visibility.Visible;
        };
        return timer;
    }

    private void ShowWorkspaceScanError(string message)
    {
        WorkspaceErrorInfoBar.Message = message;
        if (WorkspaceErrorInfoBar.ActionButton is not Button retry)
        {
            retry = new Button();
            retry.Click += async (_, _) => await _host.RunUiActionAsync("RetryRepositoryScan", RefreshListsAsync);
            WorkspaceErrorInfoBar.ActionButton = retry;
        }
        retry.Content = T("DownloadTasks.Retry");
        WorkspaceErrorInfoBar.Visibility = Visibility.Visible;
        WorkspaceErrorInfoBar.IsOpen = true;
    }

    private void HideWorkspaceScanError()
    {
        WorkspaceErrorInfoBar.IsOpen = false;
        WorkspaceErrorInfoBar.Visibility = Visibility.Collapsed;
    }

    // Counted (#175): every SetBusyState(true) needs exactly one SetBusyState(false), in a finally, or the page stays
    // locked. Refresh the lists after the false, not inside the busy section: rows rebuilt while the lists are disabled
    // can stay unclickable.
    internal void SetBusyState(bool busy)
    {
        _workspaceBusyDepth = RepositoryWorkspacePolicy.NextBusyDepth(_workspaceBusyDepth, busy);
        bool isBusy = _workspaceBusyDepth > 0;
        _workspaceBusy = isBusy;
        UpdateWorkspaceProgress();
        SettingsView.IsBusy = isBusy;
        Paths.IsLinkDeploymentEditable = !isBusy;
        FirstLevelListView.IsEnabled = !isBusy;
        SecondLevelListView.IsEnabled = !isBusy;
        ToggleCopyButton.IsEnabled = !isBusy;
        OpenModLinkButton.IsEnabled = !isBusy && !string.IsNullOrWhiteSpace(ModLinkTextBox.Text);
        SetRepositoryWorkspaceBusyV4(isBusy);
    }

    internal void SelectSecondLevelByPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        for (int firstIndex = 0; firstIndex < _services.Workspace.Characters.Visible.Count; firstIndex++)
        {
            FirstLevelFolderItem first = _services.Workspace.Characters.Visible[firstIndex];
            if (first.Children.Any(child => string.Equals(child.Path, path, StringComparison.CurrentCultureIgnoreCase)))
            {
                if (FirstLevelListView.SelectedIndex != firstIndex)
                {
                    ++_firstLevelScrollRestoreRevision;
                    FirstLevelListView.SelectedIndex = firstIndex;
                    FirstLevelListView.ScrollIntoView(first);
                }

                for (int secondIndex = 0; secondIndex < _services.Workspace.SecondLevelItems.Count; secondIndex++)
                {
                    if (string.Equals(_services.Workspace.SecondLevelItems[secondIndex].Path, path, StringComparison.CurrentCultureIgnoreCase))
                    {
                        SecondLevelFolderItem selected = _services.Workspace.SecondLevelItems[secondIndex];
                        SecondLevelListView.SelectedItem = selected;
                        if (_modList.VisibleMods.Contains(selected)) SecondLevelListView.ScrollIntoView(selected);
                        ApplySecondLevelSelectionState(_services.Workspace.SecondLevelItems[secondIndex], preserveStatus: true);
                        return;
                    }
                }
            }
        }
    }

    private static ScrollViewer? FindDescendantScrollViewer(DependencyObject parent)
    {
        if (parent is ScrollViewer viewer)
        {
            return viewer;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            if (FindDescendantScrollViewer(VisualTreeHelper.GetChild(parent, i)) is { } result)
            {
                return result;
            }
        }

        return null;
    }

    private void QueueRestoreFirstLevelScrollOffset(double offset)
    {
        int revision = ++_firstLevelScrollRestoreRevision;
        int attempts = 0;
        EventHandler<object>? handler = null;
        void Restore()
        {
            if (_services.IsClosing || revision != _firstLevelScrollRestoreRevision)
            {
                FirstLevelListView.LayoutUpdated -= handler;
                return;
            }

            if (FindDescendantScrollViewer(FirstLevelListView) is not { } viewer
                || (viewer.ScrollableHeight <= 0 && _services.Workspace.Characters.Visible.Count > 1))
            {
                if (++attempts > 12)
                {
                    FirstLevelListView.LayoutUpdated -= handler;
                }

                return;
            }

            viewer.ChangeView(null, Math.Clamp(offset, 0, viewer.ScrollableHeight), null, disableAnimation: true);
            FirstLevelListView.LayoutUpdated -= handler;
        }

        handler = (_, _) => Restore();
        FirstLevelListView.LayoutUpdated += handler;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Restore);
    }

    private static List<string> GetFiles(string directory)
    {
        string[] files = Directory.GetFiles(directory);
        Array.Sort(files, StringComparer.CurrentCultureIgnoreCase);
        return files.ToList();
    }

    // The first overlapping pair: the repository and loader folders, then the Mod and its deployed folder.
    private static (string Source, string Target)? FindDeploymentOverlap(string? sourceRoot, string targetRoot, string modPath, string deployedPath)
    {
        if (!string.IsNullOrWhiteSpace(sourceRoot) && DeploymentPathSeparation.Compare(sourceRoot, targetRoot) != PathOverlap.None)
            return (sourceRoot, targetRoot);
        // Issue #154: the deployed folder itself is not followed, since with junction deployment it is our own link.
        return DeploymentPathSeparation.CompareDeployed(modPath, deployedPath) != PathOverlap.None ? (modPath, deployedPath) : null;
    }

    private static string GetTargetDirectoryPath(string targetDir, string sourceDirectoryPath)
    {
        return ModDeploymentLayout.DeployedPath(targetDir, sourceDirectoryPath);
    }

    internal string GetFolderCopyState(string targetDir, string directoryPath) => _services.Workspace.FolderCopyState(targetDir, directoryPath);

    internal SecondLevelFolderItem? GetSelectedSecondLevelItem()
    {
        return _modList.SelectedMod ?? SecondLevelListView.SelectedItem as SecondLevelFolderItem;
    }

    private async void UpdatePreviewForDirectory(string directoryPath, List<string> files)
    {
        try
        {
            int requestVersion = ++_previewImageRequestVersion;
            try
            {
                List<string> liveFiles = await Task.Run(() => Directory.Exists(directoryPath)
                    ? GetFiles(directoryPath)
                    : files.Where(File.Exists).ToList());
                IReadOnlySet<string>? iniReferenced = await EnsureModIniReferencedImagesAsync(directoryPath, liveFiles);
                if (requestVersion != _previewImageRequestVersion)
                {
                    return;
                }

                string? previewPath = ModPreviewImagePolicy.SelectPreviewImage(
                    liveFiles,
                    _host.ImageExtensions,
                    PreferredLocalPreviewFile(directoryPath),
                    iniReferenced);
                await SetPreviewImageAsync(previewPath, requestVersion);
                if (requestVersion == _previewImageRequestVersion)
                {
                    UpdateFetchOnlinePreviewButton();
                }
            }
            catch (Exception ex)
            {
                _host.LogApplicationIssue("Mod preview selection", ex);
                if (requestVersion == _previewImageRequestVersion)
                {
                    _repositoryShownPreviewPath = null;
                    PreviewImage.Source = null;
                    PreviewHintTextBlock.Text = T("LocalLibrary.TheImageCouldNotBeLoaded");
                    PreviewHintTextBlock.Visibility = Visibility.Visible;
                    UpdateRepositoryPreviewCaption(GetSelectedSecondLevelItem());
                    UpdateFetchOnlinePreviewButton();
                }
            }
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("UpdatePreviewForDirectory", ex);
        }
    }

    private async Task<bool> SetPreviewImageAsync(string? imagePath, int requestVersion, bool updateCoverImage = true)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            if (requestVersion == _previewImageRequestVersion)
            {
                _repositoryShownPreviewPath = null;
                PreviewImage.Source = null;
                PreviewHintTextBlock.Text = T("LocalLibrary.NoPreviewImageWasFoundFor");
                PreviewHintTextBlock.Visibility = Visibility.Visible;
                UpdateRepositoryPreviewCaption(GetSelectedSecondLevelItem());
            }
            return false;
        }

        BitmapImage bitmap = await ImageService.LoadLocalBitmapAsync(imagePath);
        if (requestVersion != _previewImageRequestVersion)
        {
            return false;
        }

        _repositoryShownPreviewPath = imagePath;
        PreviewImage.Source = bitmap;
        if (updateCoverImage && GetSelectedSecondLevelItem() is { } selected) selected.CoverImageSource = bitmap;
        PreviewHintTextBlock.Visibility = Visibility.Collapsed;
        UpdateRepositoryPreviewCaption(GetSelectedSecondLevelItem());
        return true;
    }

    internal void ClearPreview()
    {
        _previewImageRequestVersion++;
        _repositoryShownPreviewPath = null;
        PreviewImage.Source = null;
        PreviewHintTextBlock.Text = T("LocalLibrary.NoPreviewImageWasFoundFor");
        PreviewHintTextBlock.Visibility = Visibility.Visible;
        UpdateRepositoryPreviewCaption(null);
    }

    internal string? FindPreviewImage(List<string> files) => FindPreviewImage(files, _host.ImageExtensions);

    internal string? FindPreviewImageForMod(string? modPath, List<string> files)
        => ModPreviewImagePolicy.SelectPreviewImage(
            files,
            _host.ImageExtensions,
            PreferredLocalPreviewFile(modPath),
            TryGetCachedModIniReferencedImages(modPath));

    internal IReadOnlyList<string> GetPreviewCandidatesForMod(string? modPath, List<string> files)
        => ModPreviewImagePolicy.GetPreviewCandidates(
            files,
            _host.ImageExtensions,
            TryGetCachedModIniReferencedImages(modPath));

    internal static string? FindPreviewImage(List<string> files, IReadOnlyCollection<string> imageExtensions)
        => ModPreviewImagePolicy.SelectPreviewImage(files, imageExtensions);

    private bool IsImageFile(string path)
    {
        string extension = Path.GetExtension(path);
        return !string.IsNullOrEmpty(extension) && _host.ImageExtensions.Contains(extension.ToLowerInvariant());
    }

    internal void ApplyFirstLevelFilter()
    {
        string? selectedPath = _services.Workspace.Characters.Selected?.Path;
        _services.Workspace.Characters.ApplyFilter(FirstLevelSearchTextBox.Text);
        SelectFirstLevelByPath(selectedPath);
        if (_services.Workspace.Characters.Selected is null && _services.Workspace.Characters.Visible.Count > 0)
        {
            FirstLevelListView.SelectedIndex = 0;
        }
    }

    internal void SelectFirstLevelByPath(string? path)
    {
        if (_services.Workspace.Characters.FindVisible(path) is { } item)
        {
            FirstLevelListView.SelectedItem = item;
        }
    }
}
