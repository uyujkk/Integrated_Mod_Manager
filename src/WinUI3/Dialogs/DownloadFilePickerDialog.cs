using System.Globalization;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Online;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>Choosing which file of an online entry to download (moved from the window in stage J8).</summary>
internal static class DownloadFilePickerDialog
{
    /// <param name="canConvert">Offers to convert the file to EFF after the download as well.</param>
    /// <param name="convertsByItself">A file for EFMI is converted in any case, which its button says.</param>
    public static async Task<(OnlineDownloadCandidate? File, bool Convert)> ChooseAsync(AppServices services, OnlineModCard mod, IReadOnlyList<OnlineDownloadCandidate> candidates,
        bool canConvert, bool convertsByItself)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        DialogViewport viewport = services.Dialogs.Viewport;
        var fileList = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single, Padding = ScrollGutter.Right,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };

        OnlineDownloadCandidate? defaultFile = OnlineDownloadSelectionPolicy.SelectDefault(candidates);
        ListViewItem? defaultItem = null;
        foreach (OnlineDownloadCandidate candidate in candidates)
        {
            string fileName = string.IsNullOrWhiteSpace(candidate.FileName)
                ? T("OnlineDetails.File", candidate.FileId)
                : candidate.FileName;

            var title = new TextBlock
            {
                Text = fileName,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 2
            };

            var metadata = new List<string>();
            if (!string.IsNullOrWhiteSpace(candidate.Version))
            {
                metadata.Add(T("OnlineDetails.Version", candidate.Version));
            }
            if (candidate.FileSizeBytes > 0)
            {
                metadata.Add(OnlineDownloadService.FormatFileSize(candidate.FileSizeBytes));
            }
            if (candidate.AddedAt > DateTimeOffset.MinValue)
            {
                metadata.Add(candidate.AddedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture));
            }
            if (services.OnlineDownloads.Loaders.KindOfFile(candidate.FileId) is { } loader && loader is ModLoaderKind.Eff or ModLoaderKind.Efmi or ModLoaderKind.Both)
                metadata.Add(loader == ModLoaderKind.Both ? "EFF + EFMI" : loader == ModLoaderKind.Eff ? "EFF" : "EFMI");
            metadata.Add(candidate.IsArchived ? T("OnlineDetails.Archived") : T("OnlineDetails.Current"));
            if (!candidate.IsSupportedArchive)
            {
                metadata.Add(T("OnlineDetails.CannotAutoExtract"));
            }

            var details = new StackPanel { Spacing = 3 };
            details.Children.Add(title);
            details.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", metadata),
                Style = (Style)Application.Current.Resources["CaptionTextStyle"],
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrWhiteSpace(candidate.Description))
            {
                details.Children.Add(new TextBlock
                {
                    Text = candidate.Description,
                    Style = (Style)Application.Current.Resources["MutedTextStyle"],
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxLines = 2
                });
            }

            var item = new ListViewItem
            {
                Content = details,
                Tag = candidate,
                Padding = new Thickness(10, 8, 10, 8),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsEnabled = candidate.IsSupportedArchive
            };
            fileList.Items.Add(item);
            if (ReferenceEquals(candidate, defaultFile))
            {
                defaultItem = item;
            }
        }

        fileList.SelectedItem = defaultItem
            ?? fileList.Items.OfType<ListViewItem>().FirstOrDefault(item => item.IsEnabled);

        var content = new Grid
        {
            Width = Math.Min(620, viewport.MaxWidth - 48),
            Height = Math.Min(480, viewport.ContentHeight),
            RowSpacing = 10
        };
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(new TextBlock
        {
            Text = T("OnlineDetails.TheNewestCurrentArchiveIsSelected"),
            Style = (Style)Application.Current.Resources["MutedTextStyle"],
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetRow(fileList, 1);
        content.Children.Add(fileList);

        var dialog = new ContentDialog
        {
            Title = T("OnlineDetails.SelectDownloadFile", mod.Title),
            Content = content,
            PrimaryButtonText = T("OnlineDetails.DownloadSelected"),
            SecondaryButtonText = canConvert ? T("Eff.DownloadAndConvert") : string.Empty,
            CloseButtonText = T("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = fileList.SelectedItem is ListViewItem
        };
        void Update()
        {
            dialog.PrimaryButtonText = T(convertsByItself && fileList.SelectedItem is ListViewItem { Tag: OnlineDownloadCandidate chosen }
                && services.OnlineDownloads.Loaders.KindOfFile(chosen.FileId) is ModLoaderKind.Efmi ? "Eff.DownloadAndConvert" : "OnlineDetails.DownloadSelected");
            dialog.IsPrimaryButtonEnabled = fileList.SelectedItem is ListViewItem { IsEnabled: true };
            dialog.IsSecondaryButtonEnabled = dialog.IsPrimaryButtonEnabled && fileList.SelectedItem is ListViewItem { Tag: OnlineDownloadCandidate file }
                && services.OnlineDownloads.Loaders.KindOfFile(file.FileId) is null or ModLoaderKind.Unknown or ModLoaderKind.Efmi;
        }
        Update();
        fileList.SelectionChanged += (_, _) => Update();

        ContentDialogResult result = await services.Dialogs.ShowAsync(dialog);
        return result != ContentDialogResult.None && fileList.SelectedItem is ListViewItem { Tag: OnlineDownloadCandidate selected }
            ? (selected, result == ContentDialogResult.Secondary) : (null, false);
    }
}
