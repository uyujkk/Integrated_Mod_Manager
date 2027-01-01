using System.Numerics;
using IntegratedModManager.Core.Configuration;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace ModFolderCopier.WinUI;

public sealed partial class OnlinePage
{
    private void OnOnlineDetailHeroImageOpened(object sender, RoutedEventArgs e)
    {
        _host.AnimateImageReveal(OnlineDetailHeroImage);
    }

    private async void OnOnlineDetailHeroImageTapped(object sender, TappedRoutedEventArgs e)
    {
        try
        {
            await _host.ShowImageViewerAsync(
                OnlineDetailHeroImage.Source,
                T("OnlineDetails.OnlineModImages"),
                _onlineDetailImageUrls,
                _onlineDetailImageIndex);
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnOnlineDetailHeroImageTapped", ex);
        }
    }

    internal async Task ShowOnlineModDetailsAsync(OnlineModCard mod)
    {
        TraceOnlineUiState("Details requested", mod.ItemId);
        _activeOnlineDetailMod = mod;
        RefreshOnlineDetailNavigation();
        string contextKey = GetOnlineDetailContextKey();
        await _onlineDetailState.RunLatestAsync(
            OpenOnlineDetailPaneAsync,
            token => _services.OnlineDownloads.GetOnlineModDetailsAsync(mod, token),
            (details, token) => TryTranslateOnlineModDetailsAsync(details, token),
            (details, displayDetails) =>
            {
                if (!ReferenceEquals(details, displayDetails))
                {
                    ApplyOnlineDetailText(_activeOnlineDetailMod ?? mod, details, displayDetails);
                }
            },
            ex => _services.OnlineDownloads.ReportOnlineActionErrorAsync(
                T("OnlineDetails.FailedToOpenModDetails") + ex.Message,
                T("OnlineDetails.DetailsLoadFailed"), ex),
            () => !_services.IsClosing
                && _activeOnlineDetailMod is { } active
                && (ReferenceEquals(active, mod) || (mod.ItemId > 0 && active.ItemId == mod.ItemId))
                && string.Equals(contextKey, GetOnlineDetailContextKey(), StringComparison.Ordinal),
            loading =>
            {
                if (loading) PrepareOnlineDetailLoadingState(mod);
                else RefreshOnlineDetailActionState();
            },
            publishPreliminary: rawDetails =>
            {
                OnlineModDetails preliminaryDetails = CreatePreliminaryOnlineModDetails(rawDetails);
                PopulateOnlineDetailPane(_activeOnlineDetailMod ?? mod, rawDetails, preliminaryDetails);
                AnimateOnlineDetailContentRefresh();
            });
    }

    private OnlineModDetails CreatePreliminaryOnlineModDetails(OnlineModDetails rawDetails)
    {
        if (!IsChineseUi)
        {
            return rawDetails;
        }

        bool hasTranslatableText = !string.IsNullOrWhiteSpace(rawDetails.Summary)
            || !string.IsNullOrWhiteSpace(rawDetails.Description)
            || !string.IsNullOrWhiteSpace(rawDetails.AccessRequirementSummary)
            || rawDetails.ShortcutBindings.Any(binding => !string.IsNullOrWhiteSpace(binding.Action));
        if (!hasTranslatableText)
        {
            return rawDetails;
        }

        return new OnlineModDetails
        {
            Summary = rawDetails.Summary,
            Description = rawDetails.Description,
            ImageUrls = rawDetails.ImageUrls,
            TranslationNote = T("OnlineDetails.TranslatingContent"),
            AccessRequirementSummary = rawDetails.AccessRequirementSummary,
            ShortcutBindings = rawDetails.ShortcutBindings
        };
    }

    private void PrepareOnlineDetailLoadingState(OnlineModCard mod)
    {
        _onlineDetailHasMetadata = false;
        OnlineDetailPaneTitleTextBlock.Text = mod.Title;
        string characterSource = mod.IsCharacterNameInferred ? T("Common.Detected") : string.Empty;
        OnlineDetailPaneMetaTextBlock.Text = $"{T("OnlineDetails.Character")}: {mod.CharacterName}{characterSource}    {T("OnlineDetails.Author")}: {mod.Author}";
        OnlineDetailPaneStatusTextBlock.Text = T("OnlineDetails.LoadingDetailsAndPreviewImages");
        OnlineDetailSummaryTextBlock.Text = T("OnlineDetails.PreparingTheModSummary");
        OnlineDetailDescriptionTextBlock.Text = string.Empty;
        OnlineDetailRequirementBorder.Visibility = Visibility.Collapsed;
        OnlineDetailTranslationNoteTextBlock.Visibility = Visibility.Collapsed;
        OnlineDetailDownloadHintTextBlock.Text = T("OnlineDetails.DownloadAndPageActionsWillBe");
        OpenOnlineDetailPageButton.Content = T("Common.OpenOriginalPage");
        DownloadOnlineDetailButton.Content = T("Common.Loading");
        OpenOnlineDetailPageButton.IsEnabled = !string.IsNullOrWhiteSpace(mod.ProfileUrl);
        UpdateOnlineLikeAction(mod);
        DownloadOnlineDetailButton.IsEnabled = false;
        SelectOnlineDetailDownloadButton.IsEnabled = false;
        UpdateOnlineConversion(mod);
        PopulateOnlineDetailImages([]);
        OnlineDetailHeroPlaceholderTextBlock.Text = T("OnlineDetails.LoadingPreviewImages");
    }

    private async Task OpenOnlineDetailPaneAsync()
    {
        TraceOnlineUiState("Pane opening");
        int animationVersion = ++_onlineDetailAnimationVersion;
        bool wasOpen = IsOnlineDetailOpen;
        OnlineDetailDrawer.Visibility = Visibility.Visible;
        await Task.Delay(1);
        if (_services.IsClosing || animationVersion != _onlineDetailAnimationVersion) return;
        UpdateOnlineResponsiveLayout(_host.Bounds.Width);
        UpdateOnlineWorkspaceWidthConstraint();
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_services.IsClosing || animationVersion != _onlineDetailAnimationVersion) return;
            UpdateOnlineResponsiveLayout(_host.Bounds.Width);
            UpdateOnlineWorkspaceWidthConstraint();
            // The cards re-flowed around the drawer; bring the one being shown back into view.
            int index = GetActiveOnlineDetailIndex();
            if (index >= 0 && GetOnlineResultsElement() is ListViewBase results)
                results.ScrollIntoView(_services.Online.Page.VisibleMods[index]);
        });
        if (animationVersion != _onlineDetailAnimationVersion)
        {
            return;
        }

        // Animate the panel inside the drawer: the drawer itself is placed by layout through
        // its visual Offset, so animating that would pull it to the left edge.
        var visual = ElementCompositionPreview.GetElementVisual(OnlineDetailPaneBorder);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Offset");
        if (_services.Appearance.ReduceAnimations())
        {
            visual.Opacity = 1f;
            visual.Offset = Vector3.Zero;
            return;
        }

        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
        visual.Opacity = wasOpen ? 0.72f : 0.12f;
        visual.Offset = new Vector3(wasOpen ? 14f : 56f, 0f, 0f);
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(wasOpen ? 150 : 230);
        fade.InsertKeyFrame(1f, 1f, easing);
        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.Duration = TimeSpan.FromMilliseconds(wasOpen ? 180 : 270);
        slide.InsertKeyFrame(1f, Vector3.Zero, easing);
        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Offset", slide);
    }

    private void AnimateOnlineDetailContentRefresh()
    {
        if (_services.Appearance.ReduceAnimations())
        {
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(OnlineDetailPaneBorder);
        var compositor = visual.Compositor;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Duration = TimeSpan.FromMilliseconds(160);
        fade.InsertKeyFrame(0f, 0.78f);
        fade.InsertKeyFrame(1f, 1f);
        visual.StartAnimation("Opacity", fade);
    }

    private UIElement CreateOnlineDetailImage(string? imageUrl, CancellationToken cancellationToken)
    {
        if (Uri.TryCreate(imageUrl, UriKind.Absolute, out _))
        {
            var image = new Image
            {
                Stretch = Stretch.UniformToFill
            };
            _ = _services.Images.LoadCachedAsync(image, imageUrl!, cancellationToken);
            return image;
        }

        return new TextBlock
        {
            Text = T("OnlineDetails.PreviewFailedToLoad"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["CaptionTextStyle"]
        };
    }

    private async Task<OnlineModDetails> TryTranslateOnlineModDetailsAsync(
        OnlineModDetails details,
        CancellationToken cancellationToken)
    {
        if (!IsChineseUi)
        {
            return details;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            List<ShortcutBinding> boundedBindings = details.ShortcutBindings
                .Take(ShortcutBindingService.ScanSafetyLimit)
                .ToList();
            string sourceSummary = details.Summary ?? string.Empty;
            string sourceRequirement = details.AccessRequirementSummary ?? string.Empty;
            string sourceDescription = details.Description ?? string.Empty;

            var inputs = new List<string>(3 + boundedBindings.Count)
            {
                sourceSummary,
                sourceRequirement,
                sourceDescription
            };
            foreach (ShortcutBinding binding in boundedBindings)
            {
                inputs.Add(binding.Action ?? string.Empty);
            }

            // Translates unique items sequentially by default with shared short-circuiting on 429/timeout/connection failures;
            // experimental batching (OnlinePreferences.BatchTranslationRequests) packs fields with a collision-free marker.
            IReadOnlyList<TranslationOutcome> outcomes = await _services.OnlineDownloads.TranslateTextBatchWithStatusForDisplayAsync(
                inputs,
                "zh-CN",
                cancellationToken);
            TranslationOutcome summaryOutcome = outcomes.Count > 0
                ? outcomes[0]
                : new TranslationOutcome(sourceSummary, false);
            TranslationOutcome requirementOutcome = outcomes.Count > 1
                ? outcomes[1]
                : new TranslationOutcome(sourceRequirement, false);
            TranslationOutcome descriptionOutcome = outcomes.Count > 2
                ? outcomes[2]
                : new TranslationOutcome(sourceDescription, false);

            int requestedCount = 0;
            int translatedCount = 0;
            bool anyPartiallyTranslated = false;
            void RecordField(string source, TranslationOutcome outcome)
            {
                if (string.IsNullOrWhiteSpace(source))
                {
                    return;
                }

                requestedCount++;
                if (outcome.IsTranslated)
                {
                    translatedCount++;
                }
                else if (outcome.IsPartiallyTranslated)
                {
                    anyPartiallyTranslated = true;
                }
            }

            RecordField(sourceSummary, summaryOutcome);
            RecordField(sourceRequirement, requirementOutcome);
            RecordField(sourceDescription, descriptionOutcome);

            var translatedBindings = new List<ShortcutBinding>(boundedBindings.Count);
            for (int index = 0; index < boundedBindings.Count; index++)
            {
                int outcomeIndex = 3 + index;
                string sourceAction = boundedBindings[index].Action ?? string.Empty;
                TranslationOutcome bindingOutcome = outcomeIndex < outcomes.Count
                    ? outcomes[outcomeIndex]
                    : new TranslationOutcome(sourceAction, false);
                RecordField(sourceAction, bindingOutcome);
                string action = !string.IsNullOrWhiteSpace(bindingOutcome.Text)
                    ? bindingOutcome.Text
                    : sourceAction;
                translatedBindings.Add(new ShortcutBinding(boundedBindings[index].Shortcut, action));
            }

            string translationNote = requestedCount == 0
                ? string.Empty
                : translatedCount == requestedCount
                    ? T("OnlineDetails.TheContentBelowWasTranslatedAutomatically")
                    : translatedCount > 0 || anyPartiallyTranslated
                        ? T("OnlineDetails.PartialAutomaticTranslationNote")
                        : T("OnlineDetails.AutomaticTranslationIsUnavailableRightNow");

            return new OnlineModDetails
            {
                Summary = string.IsNullOrWhiteSpace(summaryOutcome.Text) ? sourceSummary : summaryOutcome.Text,
                Description = string.IsNullOrWhiteSpace(descriptionOutcome.Text) ? sourceDescription : descriptionOutcome.Text,
                ImageUrls = details.ImageUrls,
                TranslationNote = translationNote,
                AccessRequirementSummary = string.IsNullOrWhiteSpace(requirementOutcome.Text) ? sourceRequirement : requirementOutcome.Text,
                ShortcutBindings = translatedBindings.Count > 0 ? translatedBindings : details.ShortcutBindings
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return new OnlineModDetails
            {
                Summary = details.Summary,
                Description = details.Description,
                ImageUrls = details.ImageUrls,
                TranslationNote = T("OnlineDetails.AutomaticTranslationIsUnavailableRightNow"),
                AccessRequirementSummary = details.AccessRequirementSummary,
                ShortcutBindings = details.ShortcutBindings
            };
        }
    }

    private void PopulateOnlineDetailPane(OnlineModCard mod, OnlineModDetails rawDetails, OnlineModDetails displayDetails)
    {
        TraceOnlineUiState("Details publishing", mod.ItemId);
        _onlineDetailHasMetadata = true;
        ApplyOnlineDetailText(mod, rawDetails, displayDetails);
        UpdateOnlineDetailDownloadControls(mod);
        PopulateOnlineDetailImages(displayDetails.ImageUrls);
    }

    private void ApplyOnlineDetailText(OnlineModCard mod, OnlineModDetails rawDetails, OnlineModDetails displayDetails)
    {
        TrackedModOrigin? installedOrigin = _services.OnlineDownloads.FindInstalledOnlineMod(mod);
        OnlineDetailPaneTitleTextBlock.Text = mod.Title;
        string characterSource = mod.IsCharacterNameInferred ? T("Common.Detected") : string.Empty;
        OnlineDetailPaneMetaTextBlock.Text = $"{T("OnlineDetails.Character")}: {mod.CharacterName}{characterSource}    {T("OnlineDetails.Author")}: {mod.Author}";

        var statusParts = new List<string>
        {
            $"{T("OnlineDetails.Category")}: {mod.RootCategoryName}",
            $"{T("OnlineDetails.Updated")}: {mod.UpdatedAt:yyyy-MM-dd HH:mm}",
            $"ID: {mod.ItemId}"
        };

        if (installedOrigin is not null)
        {
            statusParts.Insert(0, T("Common.Installed"));
        }

        if (displayDetails.ShortcutBindings.Count > 0)
        {
            statusParts.Add(T("OnlineDetails.ShortcutNotesDetected", displayDetails.ShortcutBindings.Count));
        }

        string loader = ShowsOnlineLoaders ? OnlineLoaderHint(_services.OnlineDownloads.Loaders.KindOf(mod.ItemId)) : string.Empty;
        OnlineDetailPaneStatusTextBlock.Text = string.Join("    ", statusParts) + (loader.Length > 0 ? "\n" + loader : string.Empty);

        if (!string.IsNullOrWhiteSpace(displayDetails.AccessRequirementSummary))
        {
            OnlineDetailRequirementBorder.Visibility = Visibility.Visible;
            OnlineDetailRequirementTitleTextBlock.Text = T("Common.PossibleExtraAccessRequirements");
            OnlineDetailRequirementTextBlock.Text = displayDetails.AccessRequirementSummary;
        }
        else
        {
            OnlineDetailRequirementBorder.Visibility = Visibility.Collapsed;
            OnlineDetailRequirementTitleTextBlock.Text = string.Empty;
            OnlineDetailRequirementTextBlock.Text = string.Empty;
        }

        OnlineDetailSummaryTextBlock.Text = string.IsNullOrWhiteSpace(displayDetails.Summary)
            ? T("OnlineDetails.ThisEntryDoesNotProvideA")
            : displayDetails.Summary;
        OnlineDetailDescriptionTextBlock.Text = displayDetails.Description ?? string.Empty;

        if (string.IsNullOrWhiteSpace(displayDetails.TranslationNote))
        {
            OnlineDetailTranslationNoteTextBlock.Visibility = Visibility.Collapsed;
            OnlineDetailTranslationNoteTextBlock.Text = string.Empty;
        }
        else
        {
            OnlineDetailTranslationNoteTextBlock.Visibility = Visibility.Visible;
            OnlineDetailTranslationNoteTextBlock.Text = displayDetails.TranslationNote;
        }

        if (installedOrigin is not null)
        {
            OnlineDetailDownloadHintTextBlock.Text = T("OnlineDetails.InstalledAtYouCanStillDownload", installedOrigin.Path);
        }
        else if (!string.IsNullOrWhiteSpace(rawDetails.AccessRequirementSummary))
        {
            OnlineDetailDownloadHintTextBlock.Text = T("OnlineDetails.TheDownloadStatusWillMentionPossible", rawDetails.AccessRequirementSummary);
        }
        else
        {
            OnlineDetailDownloadHintTextBlock.Text = T("OnlineDetails.YouCanOpenTheOriginalPage");
        }
    }

    internal void UpdateOnlineDetailDownloadControls(OnlineModCard mod)
    {
        bool isInstalled = _services.OnlineDownloads.FindInstalledOnlineMod(mod) is not null;
        OnlineDownloadCandidate? defaultFile = OnlineDownloadSelectionPolicy.SelectDefault(mod.DownloadFiles);
        int availableFileCount = mod.DownloadFiles.Count(file => !string.IsNullOrWhiteSpace(file.DownloadUrl));

        OpenOnlineDetailPageButton.Content = T("Common.OpenOriginalPage");
        SelectOnlineDetailDownloadButton.Content = availableFileCount > 0
            ? T("OnlineDetails.SelectFile", availableFileCount)
            : T("Common.SelectFile");
        DownloadOnlineDetailButton.Content = !string.IsNullOrWhiteSpace(mod.DownloadUrl) || mod.ItemId > 0
            ? (isInstalled
                ? T("OnlineDetails.DownloadLatestAgain")
                : T("Common.DownloadLatestArchive"))
            : T("OnlineDetails.NoDownload");

        OpenOnlineDetailPageButton.IsEnabled = !string.IsNullOrWhiteSpace(mod.ProfileUrl);
        UpdateOnlineLikeAction(mod);
        SelectOnlineDetailDownloadButton.IsEnabled = mod.ItemId > 0;
        DownloadOnlineDetailButton.IsEnabled = !string.IsNullOrWhiteSpace(mod.DownloadUrl) || mod.ItemId > 0;
        if ((_onlineDetailState.IsLoading && !_onlineDetailHasMetadata) || IsOnlineDownloadActionBlocked(mod))
        {
            SelectOnlineDetailDownloadButton.IsEnabled = false;
            DownloadOnlineDetailButton.IsEnabled = false;
        }
        UpdateOnlineConversion(mod);

        if (defaultFile is not null)
        {
            string size = defaultFile.FileSizeBytes > 0 ? $" · {OnlineDownloadService.FormatFileSize(defaultFile.FileSizeBytes)}" : string.Empty;
            string date = defaultFile.AddedAt > DateTimeOffset.MinValue
                ? $" · {defaultFile.AddedAt:yyyy-MM-dd}"
                : string.Empty;
            OnlineDetailDownloadSelectionTextBlock.Text = T("OnlineDetails.Default", defaultFile.FileName, size, date);
            ToolTipService.SetToolTip(OnlineDetailDownloadSelectionTextBlock, OnlineDetailDownloadSelectionTextBlock.Text);
        }
        else if (!string.IsNullOrWhiteSpace(mod.DownloadUrl) || mod.ItemId > 0)
        {
            OnlineDetailDownloadSelectionTextBlock.Text = T("OnlineDetails.TheNewestAvailableArchiveIsDownloaded");
            ToolTipService.SetToolTip(OnlineDetailDownloadSelectionTextBlock, null);
        }
        else
        {
            OnlineDetailDownloadSelectionTextBlock.Text = T("OnlineDetails.NoDownloadableFileIsCurrentlyAvailable");
            ToolTipService.SetToolTip(OnlineDetailDownloadSelectionTextBlock, null);
        }
    }

    internal void ResetOnlineDetailPaneToPlaceholder()
    {
        OnlineDetailPaneTitleTextBlock.Text = T("OnlineDetails.ModDetailsAndPreview");
        OnlineDetailPaneMetaTextBlock.Text = T("OnlineDetails.SelectAnOnlineModFromThe");
        OnlineDetailPaneStatusTextBlock.Text = string.Empty;
        OnlineDetailSummaryTextBlock.Text = string.Empty;
        OnlineDetailDescriptionTextBlock.Text = string.Empty;
        OnlineDetailDownloadHintTextBlock.Text = T("OnlineDetails.OpenPageAndDownloadExtractActions");
        OnlineDetailRequirementBorder.Visibility = Visibility.Collapsed;
        OnlineDetailRequirementTitleTextBlock.Text = T("Common.PossibleExtraAccessRequirements");
        OnlineDetailRequirementTextBlock.Text = string.Empty;
        OnlineDetailTranslationNoteTextBlock.Visibility = Visibility.Collapsed;
        OnlineDetailTranslationNoteTextBlock.Text = string.Empty;
        OpenOnlineDetailPageButton.IsEnabled = false;
        LikeOnlineDetailButton.Visibility = Visibility.Collapsed;
        SelectOnlineDetailDownloadButton.IsEnabled = false;
        DownloadOnlineDetailButton.IsEnabled = false;
        UpdateOnlineConversion(null);
        OpenOnlineDetailPageButton.Content = T("Common.OpenOriginalPage");
        SelectOnlineDetailDownloadButton.Content = T("Common.SelectFile");
        DownloadOnlineDetailButton.Content = T("Common.DownloadLatestArchive");
        OnlineDetailDownloadSelectionTextBlock.Text = T("OnlineDetails.TheNewestAvailableArchiveIsDownloaded2");
        ToolTipService.SetToolTip(OnlineDetailDownloadSelectionTextBlock, null);
        PopulateOnlineDetailImages([]);
    }

    private void PopulateOnlineDetailImages(List<string> imageUrls)
    {
        CancelAndDispose(ref _onlineDetailImagesCancellation);
        OnlineDetailThumbnailPanel.Children.Clear();
        List<string> usableImages = imageUrls
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Skip(1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        _onlineDetailImageUrls.Clear();
        _onlineDetailImageUrls.AddRange(usableImages);
        _onlineDetailImageIndex = 0;

        if (usableImages.Count == 0)
        {
            _onlineHeroImageRequestVersion++;
            CancelAndDispose(ref _onlineDetailHeroCancellation);
            OnlineDetailHeroImage.Source = null;
            OnlineDetailHeroImage.Visibility = Visibility.Collapsed;
            OnlineDetailHeroPlaceholderTextBlock.Visibility = Visibility.Visible;
            OnlineDetailHeroPlaceholderTextBlock.Text = T("OnlineDetails.ThisEntryDoesNotProvideUsable");
            OnlineDetailThumbnailScrollViewer.Visibility = Visibility.Collapsed;
            return;
        }

        ShowOnlineDetailHeroImage(usableImages[0], 0);

        if (usableImages.Count == 1)
        {
            OnlineDetailThumbnailScrollViewer.Visibility = Visibility.Collapsed;
            return;
        }

        var galleryCancellation = new CancellationTokenSource();
        _onlineDetailImagesCancellation = galleryCancellation;
        OnlineDetailThumbnailScrollViewer.Visibility = Visibility.Visible;
        for (int index = 0; index < Math.Min(usableImages.Count, 10); index++)
        {
            int imageIndex = index;
            string imageUrl = usableImages[index];
            Button thumbButton = new()
            {
                Width = 112,
                Height = 72,
                Padding = new Thickness(0),
                Style = (Style)Application.Current.Resources["SecondaryButtonStyle"],
                Content = new Border
                {
                    Style = (Style)Application.Current.Resources["InsetBorderStyle"],
                    Child = CreateOnlineDetailImage(imageUrl, galleryCancellation.Token)
                }
            };
            thumbButton.Click += (_, _) => ShowOnlineDetailHeroImage(imageUrl, imageIndex);
            OnlineDetailThumbnailPanel.Children.Add(thumbButton);
        }
    }

    private async void ShowOnlineDetailHeroImage(string? imageUrl, int imageIndex = 0)
    {
        try
        {
            TraceOnlineUiState("Hero requested");
            _onlineDetailImageIndex = Math.Clamp(
                imageIndex,
                0,
                Math.Max(0, _onlineDetailImageUrls.Count - 1));
            int requestVersion = ++_onlineHeroImageRequestVersion;
            CancelAndDispose(ref _onlineDetailHeroCancellation);
            if (Uri.TryCreate(imageUrl, UriKind.Absolute, out _))
            {
                var heroCancellation = new CancellationTokenSource();
                _onlineDetailHeroCancellation = heroCancellation;
                OnlineDetailHeroImage.Source = null;
                OnlineDetailHeroImage.Visibility = Visibility.Visible;
                OnlineDetailHeroPlaceholderTextBlock.Visibility = Visibility.Visible;
                OnlineDetailHeroPlaceholderTextBlock.Text = T("OnlineDetails.LoadingHighResolutionPreview");
                BitmapImage? bitmap = null;
                try
                {
                    bitmap = await _services.Images.LoadOnlineBitmapAsync(imageUrl!, heroCancellation.Token, highPriority: true);
                }
                catch (OperationCanceledException) when (heroCancellation.IsCancellationRequested)
                {
                    return;
                }

                if (requestVersion != _onlineHeroImageRequestVersion)
                {
                    return;
                }

                if (bitmap is not null)
                {
                    TraceOnlineUiState("Hero assigning decoded bitmap");
                    OnlineDetailHeroImage.Source = bitmap;
                    OnlineDetailHeroImage.Visibility = Visibility.Visible;
                    OnlineDetailHeroPlaceholderTextBlock.Visibility = Visibility.Collapsed;
                    OnlineDetailHeroPlaceholderTextBlock.Text = string.Empty;
                    return;
                }
            }

            OnlineDetailHeroImage.Source = null;
            OnlineDetailHeroImage.Visibility = Visibility.Collapsed;
            OnlineDetailHeroPlaceholderTextBlock.Visibility = Visibility.Visible;
            OnlineDetailHeroPlaceholderTextBlock.Text = T("OnlineDetails.FailedToLoadThePreviewImage");
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("ShowOnlineDetailHeroImage", ex);
        }
    }

    private Task<string> TranslateChunkAsync(string text, string targetLanguage)
        => TextTranslationClient.TranslateAsync(_host.Http, text, targetLanguage);

    private async void OnCloseOnlineDetailsClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            await CloseOnlineDetailPaneAsync();
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnCloseOnlineDetailsClicked", ex);
        }
    }

    // ‹ › in the drawer header step through the Mods on this page, in the order shown.
    // A refreshed card can replace the active one, so match by item id as well.
    private int GetActiveOnlineDetailIndex()
    {
        if (_activeOnlineDetailMod is not { } active) return -1;
        for (int index = 0; index < _services.Online.Page.VisibleMods.Count; index++)
        {
            OnlineModCard candidate = _services.Online.Page.VisibleMods[index];
            if (ReferenceEquals(candidate, active) || (active.ItemId > 0 && candidate.ItemId == active.ItemId)) return index;
        }
        return -1;
    }

    private void RefreshOnlineDetailNavigation()
    {
        int index = GetActiveOnlineDetailIndex();
        OnlineDetailPreviousButton.IsEnabled = index > 0;
        OnlineDetailNextButton.IsEnabled = index >= 0 && index < _services.Online.Page.VisibleMods.Count - 1;
        foreach ((Button button, string label) in new[]
        {
            (OnlineDetailPreviousButton, T("OnlineDetails.PreviousMod")),
            (OnlineDetailNextButton, T("OnlineDetails.NextMod"))
        })
        {
            ToolTipService.SetToolTip(button, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        }
    }

    private async void OnOnlineDetailPreviousClicked(object sender, RoutedEventArgs e) => await _host.RunUiActionAsync("Previous online detail", () => ShowAdjacentOnlineDetailAsync(-1));

    private async void OnOnlineDetailNextClicked(object sender, RoutedEventArgs e) => await _host.RunUiActionAsync("Next online detail", () => ShowAdjacentOnlineDetailAsync(1));

    private async Task ShowAdjacentOnlineDetailAsync(int step)
    {
        int index = GetActiveOnlineDetailIndex();
        int target = index + step;
        if (index < 0 || target < 0 || target >= _services.Online.Page.VisibleMods.Count) return;
        OnlineModCard mod = _services.Online.Page.VisibleMods[target];
        if (GetOnlineResultsElement() is ListViewBase results) results.ScrollIntoView(mod);
        await _host.RunUiActionAsync("ShowOnlineModDetailsAsync", () => ShowOnlineModDetailsAsync(mod));
    }

    internal async Task CloseOnlineDetailPaneAsync()
    {
        if (_services.IsClosing) return;
        // The cards re-flow to more columns on close; keep the one just viewed on screen.
        int lastShownIndex = GetActiveOnlineDetailIndex();
        OnlineModCard? lastShown = lastShownIndex >= 0 ? _services.Online.Page.VisibleMods[lastShownIndex] : null;
        // Close takes effect before the animation awaits, not 165ms later.
        InvalidateOnlineDetailRequest();
        _activeOnlineDetailMod = null;
        DownloadOnlineDetailButton.IsEnabled = false;
        SelectOnlineDetailDownloadButton.IsEnabled = false;
        ConvertOnlineDetailButton.IsEnabled = false;
        int animationVersion = ++_onlineDetailAnimationVersion;
        var visual = ElementCompositionPreview.GetElementVisual(OnlineDetailPaneBorder);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Offset");

        if (!_services.Appearance.ReduceAnimations() && IsOnlineDetailOpen)
        {
            var compositor = visual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f));
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = TimeSpan.FromMilliseconds(130);
            fade.InsertKeyFrame(1f, 0f, easing);
            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.Duration = TimeSpan.FromMilliseconds(160);
            slide.InsertKeyFrame(1f, new Vector3(42f, 0f, 0f), easing);
            visual.StartAnimation("Opacity", fade);
            visual.StartAnimation("Offset", slide);
            await Task.Delay(165);
        }

        if (_services.IsClosing || animationVersion != _onlineDetailAnimationVersion)
        {
            return;
        }

        _activeOnlineDetailMod = null;
        OnlineDetailDrawer.Visibility = Visibility.Collapsed;
        UpdateOnlineResponsiveLayout(_host.Bounds.Width);
        UpdateOnlineWorkspaceWidthConstraint();
        if (lastShown is not null)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_services.IsClosing && _services.Online.Page.VisibleMods.Contains(lastShown) && GetOnlineResultsElement() is ListViewBase results)
                    results.ScrollIntoView(lastShown);
            });
        }
        ResetOnlineDetailPaneToPlaceholder();
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Offset");
        visual.Opacity = 1f;
        visual.Offset = Vector3.Zero;
    }

    private async void OnOpenOnlineDetailPageClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_activeOnlineDetailMod is null)
            {
                return;
            }

            await _services.Dialogs.OpenExternalUrlAsync(_activeOnlineDetailMod.ProfileUrl, T("Common.OpenPageFailed"));
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnOpenOnlineDetailPageClicked", ex);
        }
    }

    private void UpdateOnlineLikeAction(OnlineModCard mod)
    {
        string label = T("OnlineDetails.LikeOnGameBanana");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(LikeOnlineDetailButton, label);
        ToolTipService.SetToolTip(LikeOnlineDetailButton, label);
        LikeOnlineDetailButton.Visibility = GameBananaWeb.ModPage(mod.ItemId, mod.ProfileUrl) is not null
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateOnlineDetailSavedButton(mod);
    }

    // The drawer's "save for later" button mirrors the card's: a clock and "Save for later", or a check mark and
    // "Remove from saved".
    internal void UpdateOnlineDetailSavedButton(OnlineModCard? shown = null)
    {
        if (SaveOnlineDetailButton is null) return;
        OnlineModCard? current = shown ?? _activeOnlineDetailMod;
        bool saved = current is not null && IsSavedOnlineMod(current);
        string label = saved ? T("OnlineLibrary.RemoveFromSaved") : T("OnlineLibrary.SaveForLater");
        SaveOnlineDetailIcon.Glyph = saved ? "\uE73E" : "\uE823";
        SaveOnlineDetailTextBlock.Text = label;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SaveOnlineDetailButton, label);
        SaveOnlineDetailButton.IsEnabled = current is not null && _services.Repositories.Selected is not null;
        UpdateOnlineDetailAuthorButtons(current);
    }

    // Under the author line: all of this author's works, and a star to save the author (filled once saved).
    internal void UpdateOnlineDetailAuthorButtons(OnlineModCard? shown = null)
    {
        if (OnlineDetailAuthorActions is null) return;
        OnlineModCard? current = shown ?? _activeOnlineDetailMod;
        bool hasAuthor = current is { AuthorId: > 0 };
        OnlineDetailAuthorActions.Visibility = hasAuthor ? Visibility.Visible : Visibility.Collapsed;
        if (!hasAuthor) return;
        bool saved = IsSavedAuthor(current!);
        OnlineDetailAuthorWorksButton.Content = T("OnlineLibrary.AuthorWorks", current!.Author);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(OnlineDetailAuthorWorksButton, T("OnlineLibrary.AuthorWorks", current.Author));
        string label = saved ? T("OnlineLibrary.UnsaveAuthor") : T("OnlineLibrary.SaveAuthor");
        OnlineDetailSaveAuthorIcon.Glyph = ((char)(saved ? 0xE735 : 0xE734)).ToString();
        OnlineDetailSaveAuthorTextBlock.Text = label;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(OnlineDetailSaveAuthorButton, label);
        OnlineDetailSaveAuthorButton.IsEnabled = _services.Repositories.Selected is not null;
    }

    private async void OnOnlineDetailAuthorWorksClicked(object sender, RoutedEventArgs e)
    {
        if (_activeOnlineDetailMod is not { AuthorId: > 0 } mod) return;
        await _host.RunUiActionAsync("BrowseOnlineAuthorAsync", () => BrowseOnlineAuthorAsync(mod.AuthorId, mod.Author));
    }

    private void OnOnlineDetailSaveAuthorClicked(object sender, RoutedEventArgs e)
    {
        if (_activeOnlineDetailMod is { } mod) ToggleSavedAuthor(mod);
    }

    private void OnSaveOnlineDetailClicked(object sender, RoutedEventArgs e)
    {
        if (_activeOnlineDetailMod is { } mod) ToggleSavedOnlineMod(mod);
    }

    private async void OnLikeOnlineDetailClicked(object sender, RoutedEventArgs e)
    {
        if (_activeOnlineDetailMod is not { } mod || GameBananaWeb.ModPage(mod.ItemId, mod.ProfileUrl) is not { } page) return;

        try { await ShowGameBananaPageAsync(page); }
        catch (Exception ex) { _host.ReportUiActionFailure(nameof(OnLikeOnlineDetailClicked), ex); }
    }

    private async void OnDownloadOnlineDetailClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_activeOnlineDetailMod is null)
            {
                return;
            }

            await _services.OnlineDownloads.DownloadAndExtractOnlineModAsync(_activeOnlineDetailMod);
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnDownloadOnlineDetailClicked", ex);
        }
    }

    // The loader of a Mod may only be known after its details are open.
    private void UpdateOnlineConversion(OnlineModCard? mod)
    {
        bool offered = mod is not null && _services.OnlineDownloads.OffersConversion(mod);
        // In the EFF repository the one button says what it does with a Mod that is for EFMI.
        bool included = mod is { ItemId: > 0 } && _services.OnlineDownloads.ConvertsByItself && _services.OnlineDownloads.Loaders.KindOf(mod.ItemId) is ModLoaderKind.Efmi;
        if (included && (!_onlineDetailState.IsLoading || _onlineDetailHasMetadata)) DownloadOnlineDetailButton.Content = T("Eff.DownloadAndConvert");
        ToolTipService.SetToolTip(DownloadOnlineDetailButton, included ? T("Eff.DownloadAndConvertHint") : null);
        ConvertOnlineDetailButton.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        ConvertOnlineDetailButton.IsEnabled = offered && DownloadOnlineDetailButton.IsEnabled;
        ConvertOnlineDetailButton.Content = T("Eff.DownloadAndConvert");
        ToolTipService.SetToolTip(ConvertOnlineDetailButton, T("Eff.DownloadAndConvertHint"));
    }

    private async void OnConvertOnlineDetailClicked(object sender, RoutedEventArgs e)
    {
        if (_activeOnlineDetailMod is not { } mod) return;
        await _host.RunUiActionAsync("Download and convert", () => _services.OnlineDownloads.DownloadAndExtractOnlineModAsync(mod, convert: true));
    }

    private async void OnSelectOnlineDetailDownloadClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_activeOnlineDetailMod is null)
            {
                return;
            }

            OnlineModCard sourceMod = _activeOnlineDetailMod;
            WorkspaceRepository? downloadRepository = _services.Repositories.Selected;
            OnlineDownloadContext downloadContext = OnlineDownloadService.CaptureOnlineDownloadContext(downloadRepository);
            bool useEndfieldMetadata = _services.OnlineSource.IsEndfield(downloadRepository);
            IReadOnlyCollection<string> characterAliases = _services.OnlineDownloads.GetCharacterFolderAliases(sourceMod);
            string detailContext = GetOnlineDetailContextKey();
            using OnlineDownloadActionAdapter.Lease? action = _services.OnlineDownloads.DownloadActions.TryBegin(
                downloadContext, OnlineDownloadService.GetOnlineDownloadIdentity(sourceMod));
            if (action is null) return;
            try
            {
                RefreshOnlineDetailActionState();
                OnlineModCard effectiveMod = await _services.OnlineDownloads.RefreshOnlineModDownloadInfoAsync(sourceMod, useEndfieldMetadata, action.Token);
                action.Token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(_activeOnlineDetailMod, sourceMod)
                    || !string.Equals(detailContext, GetOnlineDetailContextKey(), StringComparison.Ordinal)) return;

                _activeOnlineDetailMod = effectiveMod;
                UpdateOnlineDetailDownloadControls(effectiveMod);
                IReadOnlyList<OnlineDownloadCandidate> candidates =
                    OnlineDownloadSelectionPolicy.OrderForManualSelection(effectiveMod.DownloadFiles);
                if (candidates.Count == 0)
                {
                    await ShowMessageAsync(
                        T("OnlineDetails.ThisItemDidNotReturnSelectable"),
                        T("OnlineDetails.NoFileList"));
                    return;
                }

                (OnlineDownloadCandidate? selectedFile, bool convert) = await DownloadFilePickerDialog.ChooseAsync(_services, effectiveMod, candidates,
                    _services.OnlineDownloads.OffersConversion(effectiveMod), _services.OnlineDownloads.ConvertsByItself);
                action.Token.ThrowIfCancellationRequested();
                if (selectedFile is null || !ReferenceEquals(_activeOnlineDetailMod, effectiveMod)
                    || !string.Equals(detailContext, GetOnlineDetailContextKey(), StringComparison.Ordinal)) return;
                await _services.OnlineDownloads.DownloadAndExtractOnlineModCoreAsync(effectiveMod, selectedFile, false,
                    downloadContext, useEndfieldMetadata, characterAliases, action, convert: convert);
            }
            catch (OperationCanceledException) when (action.Token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _host.LogApplicationIssue("Select online download file", ex);
                await _services.OnlineDownloads.ReportOnlineActionErrorAsync(T("OnlineDetails.FailedToSelectDownloadFile") + ex.Message,
                    T("Common.OnlineDownloadFailed"), ex);
            }
            finally
            {
                action.Dispose();
                RefreshOnlineDetailActionState();
                if (!_services.IsClosing) RefreshOnlinePaneV2();
            }
        }
        catch (Exception ex)
        {
            _host.ReportUiActionFailure("OnSelectOnlineDetailDownloadClicked", ex);
        }
    }
}
