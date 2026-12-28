using System.Text.Json;
using IntegratedModManager.Core.Plugins;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>The optional plugins: what each does, who made what it works with, and one button to install it.</summary>
public sealed partial class PluginsPage : UserControl
{
    private readonly AppServices _services;
    private IReadOnlyList<PluginOffer>? _offers;
    private bool _loading;
    // The plugin that is being installed, updated, cleaned or removed; one at a time.
    private string? _busy;
    // How much each plugin takes, as last measured: a card made anew shows it at once.
    private readonly Dictionary<string, long> _sizes = [];

    internal PluginsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        EdgeFade.Attach(PluginsScrollViewer);
        services.Language.LanguageChanged += (_, _) => Render();
        Loaded += async (_, _) => await LoadAsync();
        // The window keeps a shown page and only hides it: coming back counts too.
        RegisterPropertyChangedCallback(VisibilityProperty, async (_, _) =>
        {
            if (Visibility == Visibility.Visible && IsLoaded) await LoadAsync();
        });
        Render();
    }

    private string T(string key, params object?[] values) => _services.Language.T(key, values);

    private async Task LoadAsync()
    {
        // The card that is being installed keeps its progress.
        if (_busy is null) Render();
        if (_offers is not null || _loading) return;
        (_loading, PluginsLoadingBar.Visibility, PluginsInfoBar.IsOpen) = (true, Visibility.Visible, false);
        try { _offers = await _services.Plugins.ListAsync(); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException) { AppLog.LogApplicationIssue("Load the plugin list", ex); }
        (_loading, PluginsLoadingBar.Visibility) = (false, Visibility.Collapsed);
        Render();
    }

    private async void OnRetryClicked(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Render()
    {
        PluginsPageHeader.Title = T("Shell.Plugins");
        PluginsPageHeader.Description = T("Plugins.Description");
        PluginsRetryButton.Content = T("Plugins.Retry");
        AutomationProperties.SetName(PluginsLoadingBar, T("Plugins.Loading"));
        IReadOnlyList<PluginInfo> installed = _services.Plugins.Installed();
        bool failed = _offers is null && !_loading, empty = _offers is { Count: 0 } && installed.Count == 0;
        PluginsInfoBar.Severity = failed ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        PluginsInfoBar.Message = failed ? T("Plugins.ListFailed") : T("Plugins.None");
        PluginsRetryButton.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
        PluginsInfoBar.IsOpen = IsLoaded && (failed || empty);

        PluginsList.Children.Clear();
        foreach (PluginInfo plugin in installed) PluginsList.Children.Add(Card(plugin, plugin, _offers?.FirstOrDefault(offer => offer.Plugin.Id == plugin.Id)));
        foreach (PluginOffer offer in (_offers ?? []).Where(offer => installed.All(plugin => plugin.Id != offer.Plugin.Id))) PluginsList.Children.Add(Card(offer.Plugin, null, offer));
    }

    private Border Card(PluginInfo plugin, PluginInfo? installed, PluginOffer? offer)
    {
        PluginService plugins = _services.Plugins;
        var caption = (Style)Application.Current.Resources["CaptionTextStyle"];
        var status = new TextBlock { Style = caption, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(status, "PluginStatus_" + plugin.Id);
        var progress = new ProgressBar { Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(progress, plugins.Text(plugin.Name));
        var words = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = plugins.Text(plugin.Name), Style = (Style)Application.Current.Resources["SectionTitleTextStyle"], TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = plugins.Text(plugin.Text), TextWrapping = TextWrapping.Wrap }
            }
        };
        // Whose program does the work, with its address and licence.
        foreach (PluginCredit credit in plugin.Credits)
            words.Children.Add(new HyperlinkButton
            {
                Content = new TextBlock { Text = T("Plugins.Credit", credit.Name, credit.Author, credit.License), TextWrapping = TextWrapping.Wrap },
                NavigateUri = new Uri(credit.Url), Padding = new Thickness(0, 2, 0, 2)
            });
        words.Children.Add(status);
        words.Children.Add(progress);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        Button Add(string id, string text, bool primary, Func<Task> run)
        {
            var button = new Button { Content = text, Style = (Style)Application.Current.Resources[primary ? "PrimaryButtonStyle" : "SecondaryButtonStyle"], IsEnabled = _busy is null };
            AutomationProperties.SetAutomationId(button, id + "_" + plugin.Id);
            button.Click += async (_, _) => await RunAsync(plugin, buttons, run);
            buttons.Children.Add(button);
            return button;
        }
        if (offer is not null && (installed is null || offer.Plugin.Version > installed.Version))
            Add("PluginInstall", installed is null ? T("Plugins.Install") : T("Plugins.UpdateTo", offer.Plugin.Version), true, () => InstallAsync(offer, status, progress));
        if (installed is null) status.Text = T("Plugins.DownloadSize", OnlineDownloadService.FormatFileSize(offer!.File.Size));
        else
        {
            Button clean = Add("PluginClean", T("Plugins.Clean"), false, () => CleanAsync(installed));
            ToolTipService.SetToolTip(clean, T("Plugins.CleanHint"));
            Add("PluginRemove", T("Plugins.Remove"), false, () => RemoveAsync(installed));
            ShowSize(installed, status, clean, _sizes.GetValueOrDefault(installed.Id));
            _ = ShowSizeAsync(installed, status, clean);
        }

        var grid = new Grid { ColumnSpacing = 16, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { words, buttons } };
        Grid.SetColumn(buttons, 1);
        var card = new Border { Style = (Style)Application.Current.Resources["CardBorderStyle"], Child = grid };
        AutomationProperties.SetAutomationId(card, "PluginCard_" + plugin.Id);
        return card;
    }

    private void ShowSize(PluginInfo plugin, TextBlock status, Button clean, long bytes)
    {
        status.Text = bytes > 0 ? T("Plugins.InstalledSize", plugin.Version, OnlineDownloadService.FormatFileSize(bytes)) : T("Plugins.Installed", plugin.Version);
        ToolTipService.SetToolTip(status, bytes > 0 ? _services.Plugins.DataFolder(plugin.Id) : null);
        clean.Visibility = bytes > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task ShowSizeAsync(PluginInfo plugin, TextBlock status, Button clean)
    {
        try
        {
            long bytes = await _services.Plugins.DataBytesAsync(plugin.Id);
            _sizes[plugin.Id] = bytes;
            ShowSize(plugin, status, clean, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.LogApplicationIssue("Measure a plugin's files", ex); }
    }

    private async Task RunAsync(PluginInfo plugin, StackPanel buttons, Func<Task> run)
    {
        if (_busy is not null) return;
        if (_services.Plugins is { IsRunning: true, Job: { } job } && job.Plugin.Id == plugin.Id)
        {
            await _services.Dialogs.MessageAsync(_services.Plugins.Text(plugin.Name), T("Plugins.StillRunning"));
            return;
        }
        _busy = plugin.Id;
        foreach (Button button in buttons.Children.OfType<Button>()) button.IsEnabled = false;
        try { await run(); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            AppLog.LogApplicationIssue("Plugin " + plugin.Id, ex);
            _services.Status.Notify(T("Plugins.NoConnection"), InfoBarSeverity.Warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.LogApplicationIssue("Plugin " + plugin.Id, ex);
            _services.Status.Notify(T("Plugins.Failed", ex.Message), InfoBarSeverity.Warning);
        }
        finally { _busy = null; }
        Render();
    }

    private async Task InstallAsync(PluginOffer offer, TextBlock status, ProgressBar progress)
    {
        (status.Text, progress.Visibility, progress.IsIndeterminate) = (T("Plugins.Installing"), Visibility.Visible, true);
        await _services.Plugins.InstallAsync(offer, (got, total) => DispatcherQueue.TryEnqueue(() =>
        {
            progress.IsIndeterminate = total is not > 0 || got >= total;
            progress.Value = total is > 0 ? 100.0 * got / total.Value : 0;
        }), CancellationToken.None);
        _services.Status.Notify(T("Plugins.InstalledNow", _services.Plugins.Text(offer.Plugin.Name)));
    }

    private async Task CleanAsync(PluginInfo plugin)
    {
        PluginAnswer answer = await _services.Plugins.CleanAsync(plugin);
        if (answer.Detail.Length > 0) AppLog.LogApplicationIssue("Plugin " + plugin.Id, new InvalidOperationException(answer.Detail));
        bool done = answer.Result == PluginAnswer.Done;
        _services.Status.Notify(answer.Text.Length > 0 ? answer.Text : T("Plugins.Failed", answer.Detail), done ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private async Task RemoveAsync(PluginInfo plugin)
    {
        if (!await _services.Dialogs.ConfirmAsync(T("Plugins.RemoveTitle", _services.Plugins.Text(plugin.Name)), T("Plugins.RemoveBody"), T("Plugins.Remove"))) return;
        await _services.Plugins.RemoveAsync(plugin.Id);
    }
}
