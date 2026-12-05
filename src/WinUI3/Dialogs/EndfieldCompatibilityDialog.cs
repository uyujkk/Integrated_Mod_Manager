using IntegratedModManager.Core.Endfield;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>Results of the read-only Endfield Mod compatibility check, grouped by status.</summary>
internal static class EndfieldCompatibilityDialog
{
    public static async Task ShowAsync(AppServices services, EndfieldLoaderState loader,
        IReadOnlyList<EndfieldModReport> reports, IReadOnlySet<string> deployedPaths)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        string unknown = T("EndfieldCompatibility.NotFound");
        string efmi = loader.EfmiVersion is { } version ? EndfieldModCompatibility.FormatEfmiVersion(version) : unknown;
        string dll = loader.XxmiDllVersion?.ToString(3) ?? unknown;

        var panel = new StackPanel { Spacing = 10, MaxWidth = 640 };
        panel.Children.Add(new TextBlock
        {
            Text = T("EndfieldCompatibility.Loader", efmi, dll,
                loader.RabbitFxLoaded == true ? loader.RabbitFxVersion ?? T("EndfieldCompatibility.VersionUnknown")
                : loader.RabbitFxLoaded == false ? T("EndfieldCompatibility.NotLoaded") : unknown),
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Opacity = 0.8
        });
        if (loader.EfmiVersion is null)
            panel.Children.Add(new TextBlock { Text = T("EndfieldCompatibility.LoaderMissing"), TextWrapping = TextWrapping.Wrap });

        int problems = reports.Count(report => report.Status == EndfieldModStatus.Problem);
        int notes = reports.Count(report => report.Status == EndfieldModStatus.Note);
        int unrecognized = reports.Count(report => report.Status == EndfieldModStatus.Unrecognized);
        int clean = reports.Count(report => report.Status == EndfieldModStatus.NoIssues);
        var summary = new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = problems > 0 ? InfoBarSeverity.Error : notes > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success,
            Message = reports.Count == 0 ? T("EndfieldCompatibility.NoMods")
                : T("EndfieldCompatibility.Summary", reports.Count, problems, notes, unrecognized, clean)
        };
        AutomationProperties.SetAutomationId(summary, "EndfieldCompatibilitySummary");
        panel.Children.Add(summary);

        AddGroup(EndfieldModStatus.Problem, T("EndfieldCompatibility.GroupProblem"));
        AddGroup(EndfieldModStatus.Note, T("EndfieldCompatibility.GroupNote"));
        AddGroup(EndfieldModStatus.Unrecognized, T("EndfieldCompatibility.GroupUnrecognized"));

        if (clean > 0)
        {
            var names = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            names.Text = string.Join(Environment.NewLine, reports
                .Where(report => report.Status == EndfieldModStatus.NoIssues)
                .Select(report => Heading(report)));
            panel.Children.Add(new Expander
            {
                Header = T("EndfieldCompatibility.GroupNoIssues", clean),
                Content = names,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            });
        }

        panel.Children.Add(new TextBlock { Text = T("EndfieldCompatibility.ReadOnlyNote"), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });

        var dialog = new ContentDialog
        {
            Title = T("EndfieldCompatibility.Title"),
            Content = new ScrollViewer
            {
                Content = panel,
                MaxHeight = services.Dialogs.Viewport.ContentHeight,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            },
            CloseButtonText = T("Common.Close"),
            DefaultButton = ContentDialogButton.Close
        };
        AutomationProperties.SetAutomationId(dialog, "EndfieldCompatibilityDialog");
        await services.Dialogs.ShowAsync(dialog);

        string Heading(EndfieldModReport report)
        {
            string text = string.IsNullOrEmpty(report.Character) ? report.ModName : report.Character + " › " + report.ModName;
            return deployedPaths.Contains(report.ModPath) ? text + " · " + T("EndfieldCompatibility.Deployed") : text;
        }

        void AddGroup(EndfieldModStatus status, string header)
        {
            List<EndfieldModReport> items = reports.Where(report => report.Status == status).ToList();
            if (items.Count == 0) return;
            panel.Children.Add(new TextBlock { Text = header + " (" + items.Count + ")", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            foreach (EndfieldModReport report in items)
            {
                var item = new StackPanel { Spacing = 2 };
                var title = new Grid { ColumnSpacing = 8 };
                title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                title.Children.Add(new TextBlock { Text = Heading(report), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
                var open = new HyperlinkButton { Content = T("EndfieldCompatibility.OpenFolder"), Padding = new Thickness(4, 0, 4, 0) };
                string path = report.ModPath;
                open.Click += (_, _) => services.Dialogs.OpenDirectory(path, T("Common.ModFolder"));
                Grid.SetColumn(open, 1);
                title.Children.Add(open);
                item.Children.Add(title);
                IEnumerable<string> lines = report.Issues.Count > 0
                    ? report.Issues.Select(issue => Describe(issue))
                    : [report.Facts.IniFiles == 0 ? T("EndfieldCompatibility.NoIni") : T("EndfieldCompatibility.NoEfmi")];
                foreach (string line in lines)
                    item.Children.Add(new TextBlock { Text = "• " + line, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(8, 0, 0, 0) });
                panel.Children.Add(item);
            }
        }

        string Describe(EndfieldIssue issue) => issue.Kind switch
        {
            EndfieldIssueKind.NeedsNewerEfmi => T("EndfieldCompatibility.NeedsNewerEfmi", issue.Detail, efmi),
            EndfieldIssueKind.NeedsNewerXxmiDll => T("EndfieldCompatibility.NeedsNewerXxmiDll", issue.Detail, dll),
            EndfieldIssueKind.LegacyMatching => T("EndfieldCompatibility.LegacyMatching", issue.Detail),
            EndfieldIssueKind.MissingRabbitFx => T("EndfieldCompatibility.MissingRabbitFx"),
            EndfieldIssueKind.IntelMergedSkeleton => T("EndfieldCompatibility.IntelMergedSkeleton"),
            _ => issue.Kind.ToString()
        };
    }
}
