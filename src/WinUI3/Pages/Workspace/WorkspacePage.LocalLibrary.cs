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
        if (!_showingListsReadAgain) SelectCharacter(FirstLevelListView.SelectedItem as FirstLevelFolderItem);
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

    private void OnModListRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        DependencyObject? source = e.OriginalSource as DependencyObject;
        while (source is not null && source != SecondLevelListView && source is not ListViewItem)
            source = VisualTreeHelper.GetParent(source);
        if (source is not ListViewItem { Content: SecondLevelFolderItem item }) return;

        e.Handled = true;
        var position = e.GetPosition(SecondLevelListView);
        // Anchor to the list, not the template that selection or a thumbnail refresh can recycle.
        CreateModMenu(item).ShowAt(SecondLevelListView, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = position });
    }

    private void OnSecondLevelItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SecondLevelFolderItem item } element) return;
        e.Handled = true;
        CreateModMenu(item).ShowAt(element);
    }

    private MenuFlyout CreateModMenu(SecondLevelFolderItem item)
    {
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
        AddPluginItems(menu, item);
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
        return menu;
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
    // The caller holds the loader folder (OV-13); a link that came since the user was asked, such as with a random Mod, would
    // be left without its Mod, so nothing is deleted then.
    private async Task<ModFolderRemovalResult> RemoveModAndItsLinks(SecondLevelFolderItem item, IReadOnlyList<string> deployedLinks, ModFolderIdentity confirmed, string loaderRoot)
    {
        LinkScanResult now = await Task.Run(() => DirectoryLinkDeployment.ScanLinksTargeting(item.Path, loaderRoot));
        if (!now.IsComplete || now.Links.Except(deployedLinks, StringComparer.OrdinalIgnoreCase).Any())
            throw new InvalidOperationException(T("Overlay.ToggleContextChanged"));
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
                if (_services.DeploymentGate.TryEnter(new DeploymentContext("delete", ownerId, ownerTarget, item.Path)) is not { } lease)
                {
                    await ShowMessageAsync(T("Overlay.ToggleBusy"), T("LocalLibrary.DeleteFailed"));
                    return;
                }
                SetBusyState(true);
                try
                {
                    removed = await RemoveModAndItsLinks(item, deployedLinks, confirmedFolder, loaderRoot);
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
                    lease.Dispose();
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

    // The scan is WorkspaceService's (stage J finish, step 7b). Reading the shown folder again leaves everything in place
    // until the scan is in and then changes only what differs, so that nothing flickers. For another folder the page
    // clears its lists and details first, redraws the characters once they are in, and selects the previous ones again.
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
        bool keepShown = _services.Workspace.Characters.All.Count > 0
            && string.Equals(_loadedFirstLevelSourceDir, scanSourceDir, StringComparison.OrdinalIgnoreCase);
        bool charactersRedrawn = true;
        if (!keepShown) _modIniReferencedImagesCache.Clear();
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
                if (keepShown) charactersRedrawn = ShowListsReadAgain();
                else ApplyFirstLevelFilter();
            },
            keepShown);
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
        if (keepShown) RefreshRepositoryCountsV4();
        else if (_services.Workspace.Characters.Visible.Count > 0)
        {
            if (_services.Workspace.Characters.ShowsAll) ShowAllCharacters();
            else SelectFirstLevelByPath(previousCategory);
            if (!string.IsNullOrEmpty(previousMod)) SelectSecondLevelByPath(previousMod);
            if (_services.Workspace.Characters is { Selected: null, ShowsAll: false }) FirstLevelListView.SelectedIndex = 0;
        }

        if (charactersRedrawn && scrollSnapshot is { } snapshot
            && RepositoryWorkspacePolicy.ShouldRestoreCharacterScrollOffset(
                snapshot.SourceDir, Paths.Source, snapshot.Search, FirstLevelSearchTextBox.Text, snapshot.Offset))
        {
            QueueRestoreFirstLevelScrollOffset(snapshot.Offset);
        }
    }

    private bool _showingListsReadAgain;

    // The folder shown was read again: the rows that are still there stay, with their pictures, the selection and the
    // place in the list. Returns whether the character list was drawn anew and lost its place.
    private bool ShowListsReadAgain()
    {
        CharacterListViewModel characters = _services.Workspace.Characters;
        string? characterPath = characters.Selected?.Path, modPath = _services.Workspace.CurrentModPath;
        _modIniReferencedImagesCache.Clear();
        bool redrawn = false;
        void OnChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
            => redrawn |= args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset;
        characters.Visible.CollectionChanged += OnChanged;
        _showingListsReadAgain = true;
        FirstLevelFolderItem? character;
        try
        {
            characters.ApplyFilter(FirstLevelSearchTextBox.Text, gently: true);
            character = characters.ShowsAll ? null : characters.FindVisible(characterPath);
            FirstLevelListView.SelectedItem = character;
        }
        finally
        {
            _showingListsReadAgain = false;
            characters.Visible.CollectionChanged -= OnChanged;
        }
        if (character is null && !characters.ShowsAll)
        {
            // The character is gone or hidden by the search: the first one shown takes its place.
            if (characters.Visible.Count > 0) FirstLevelListView.SelectedIndex = 0;
            else SelectCharacter(null);
            return redrawn;
        }

        characters.Selected = character;
        _services.Workspace.SecondLevelItems.Update(characters.ShowsAll ? characters.All.SelectMany(item => item.Children) : character!.Children);
        RefreshRepositoryModView(gently: true);
        // Its state, files or bindings may be new. Another Mod was selected already when this one is gone.
        if (GetSelectedSecondLevelItem() is { } mod) ApplySecondLevelSelectionState(mod, preserveStatus: true);
        else if (modPath is not null) ApplySecondLevelSelectionState(null, preserveStatus: true);
        UpdateCharacterHeaderActions();
        RefreshAllCharactersButton();
        RefreshShownRowsV4();
        return redrawn;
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
        => PopulateSecondLevelList(firstItem?.Children, T("LocalLibrary.CurrentFirstLevelFolder") + firstItem?.Path, preserveStatus);

    private void PopulateSecondLevelList(IReadOnlyList<SecondLevelFolderItem>? mods, string status, bool preserveStatus)
    {
        using var timing = _host.MeasureRepositoryUi(RepositoryPerformanceOperation.Populate, mods?.Count ?? 0);
        _modList.SelectedMod = null;
        ClearPreview();
        ShowModSummary(null);
        _services.Workspace.CurrentModPath = null;
        LoadDefaultShortcutTemplate();
        LoadLinkForCurrentMod(null);

        if (mods is null)
        {
            _services.Workspace.SecondLevelItems.ReplaceAll([]);
            ApplySecondLevelSelectionState(null, preserveStatus: true);
            RefreshRepositoryModView();
            return;
        }

        _services.Workspace.SecondLevelItems.ReplaceAll(mods);
        RefreshRepositoryModView();

        if (!preserveStatus)
        {
            _services.Workspace.Status = status;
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

    // The change itself is the shared deploy service's (OV-12), so the overlay and global shortcuts get the same
    // checks, backup and rollback; the page shows its progress and reads the lists again afterwards.
    internal async Task ToggleDirectoryCopyAsync(SecondLevelFolderItem item)
    {
        ModToggleOutcome outcome = await _services.ModToggle.ToggleAsync(item.Path, item.Name, Paths.Target, this);
        if (!outcome.Ran) return;
        await RefreshListsAsync();
        SelectSecondLevelByPath(item.Path);
    }

    // A Mod enabled or disabled from the overlay or a shortcut (OV-15): the lists show it, unless the page is busy with
    // its own change, which reads them again when it ends.
    private async void OnModDeployedElsewhere(object? sender, string modPath)
    {
        try
        {
            if (IsWorkspaceBusy) return;
            await RefreshListsAsync();
            SelectSecondLevelByPath(_services.Workspace.CurrentModPath ?? modPath);
        }
        catch (Exception ex) { _host.LogApplicationIssue("Refresh after an overlay toggle", ex); }
    }

    void IModToggleView.SetBusy(bool busy) => SetBusyState(busy);

    void IModToggleView.ShowProgress(int percent, string message) => UpdateProgress(percent, message);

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
    internal Task DeployModAsync(
        string sourcePath,
        string targetPath,
        WorkspaceRepository repository,
        IProgress<ProgressInfo> progress,
        Action<string>? placed = null)
        => _services.ModToggle.DeployAsync(sourcePath, targetPath, repository, progress, placed);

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

        if (_services.Workspace.Characters.ShowsAll)
        {
            if (_services.Workspace.SecondLevelItems.FirstOrDefault(mod => string.Equals(mod.Path, path, StringComparison.CurrentCultureIgnoreCase)) is not { } listed) return;
            SecondLevelListView.SelectedItem = listed;
            if (_modList.VisibleMods.Contains(listed)) SecondLevelListView.ScrollIntoView(listed);
            ApplySecondLevelSelectionState(listed, preserveStatus: true);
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

    private static (string Source, string Target)? FindDeploymentOverlap(string? sourceRoot, string targetRoot, string modPath, string deployedPath)
        => ModToggleService.FindDeploymentOverlap(sourceRoot, targetRoot, modPath, deployedPath);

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

    private string? _shownPreviewStamp;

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

        // The same picture stays as it is; drawing it anew would flicker.
        string stamp = ImageService.StampOf(imagePath);
        if (PreviewImage.Source is null || _shownPreviewStamp != stamp)
        {
            BitmapImage bitmap = await ImageService.LoadLocalBitmapAsync(imagePath);
            if (requestVersion != _previewImageRequestVersion)
            {
                return false;
            }
            (PreviewImage.Source, _shownPreviewStamp) = (bitmap, stamp);
        }

        _repositoryShownPreviewPath = imagePath;
        if (updateCoverImage && GetSelectedSecondLevelItem() is { } selected && (selected.CoverImageSource is null || selected.CoverStamp != stamp))
            (selected.CoverStamp, selected.CoverDecodeWidth, selected.CoverImageSource) = (stamp, 0, PreviewImage.Source);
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
        if (_services.Workspace.Characters is { Selected: null, ShowsAll: false } && _services.Workspace.Characters.Visible.Count > 0)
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
