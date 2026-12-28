using System.Text.Json;
using IntegratedModManager.Core.Eff;
using IntegratedModManager.Core.Plugins;
using IntegratedModManager.Core.Repository;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Converts EFMI Mods to EFF: picks them from all characters at once, shows the one that is worked on with its log, and
/// what the plugin and the programs it works with need. The work itself is <see cref="PluginService"/>'s and goes on
/// whatever page is shown.
/// </summary>
public sealed partial class ConvertPage : UserControl
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];
    private readonly AppServices _services;
    private readonly PluginJobView _view;
    private readonly BatchObservableCollection<ConvertItem> _shown = [];
    private List<ConvertItem> _items = [];
    private string? _repositoryId;
    private int _scan;
    private bool _filling, _loadingModules, _working;
    private IReadOnlyList<PluginOffer>? _offers;
    private readonly Dictionary<string, IReadOnlyList<PluginModule>?> _modules = [];
    private PluginJob? _lastJob;
    private int _lastEnded = -1;

    internal ConvertPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _view = new PluginJobView(services, logHeight: 200);
        ConvertJobHost.Content = _view;
        ConvertList.ItemsSource = _shown;
        ScrollGutter.Attach(ConvertList);
        EdgeFade.Attach(ConvertList, ConvertSideScroll);
        SizeChanged += (_, _) => ArrangeColumns();
        services.Language.LanguageChanged += (_, _) => ApplyLanguage();
        services.Plugins.Changed += (_, _) => { if (IsShown) RenderJob(); };
        Loaded += async (_, _) => await OpenAsync();
        // The window keeps a shown page and only hides it: coming back counts too.
        RegisterPropertyChangedCallback(VisibilityProperty, async (_, _) => { if (IsShown) await OpenAsync(); });
        ApplyLanguage();
    }

    private PluginService Plugins => _services.Plugins;

    private bool IsShown => IsLoaded && Visibility == Visibility.Visible;

    private string T(string key, params object?[] values) => _services.Language.T(key, values);

    private WorkspaceRepository[] Sources => [.. _services.Repositories.Items.Where(item => !item.IsEff && EffService.IsEndfield(item) && Directory.Exists(item.SourcePath))];

    private WorkspaceRepository? Source => Sources.FirstOrDefault(item => item.Id == _repositoryId) ?? Sources.FirstOrDefault(item => item.Id == _services.Repositories.SelectedId) ?? Sources.FirstOrDefault();

    private (PluginInfo Plugin, PluginAction Action)? Converter => Plugins.ActionsFor(Source).Select(found => ((PluginInfo, PluginAction)?)found).FirstOrDefault();

    private async Task OpenAsync()
    {
        RenderJob();
        RenderModules();
        await Task.WhenAll(LoadModsAsync(), LoadModulesAsync(now: false));
    }

    private void ApplyLanguage()
    {
        ConvertPageHeader.Title = T("Shell.Convert");
        ConvertPageHeader.Description = T("Convert.Description");
        ConvertSearchBox.PlaceholderText = T("Convert.Search");
        AutomationProperties.SetName(ConvertSearchBox, T("Convert.Search"));
        AutomationProperties.SetName(ConvertFilterBox, T("Common.Filters"));
        AutomationProperties.SetName(ConvertRepositoryPicker, T("RepositoryWorkspace.CurrentRepository"));
        AutomationProperties.SetName(ConvertList, T("Convert.Description"));
        ConvertStopButton.Content = T("Plugins.Stop");
        ConvertStopAllButton.Content = T("Plugins.StopAll");
        ConvertModulesTitle.Text = T("Convert.Modules");
        ConvertCheckButton.Content = T("Convert.CheckUpdates");
        ConvertManageButton.Content = T("Convert.Manage");
        AutomationProperties.SetName(ConvertModulesBar, T("Convert.Modules"));
        FillFilter();
        RenderJob();
        RenderModules();
        UpdateButtons();
    }

    // Side by side while there is room, else one under the other.
    private void ArrangeColumns()
    {
        bool wide = ActualWidth >= 820;
        ConvertColumns.ColumnDefinitions.Clear();
        ConvertColumns.RowDefinitions.Clear();
        ConvertColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (wide) ConvertColumns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(ActualWidth * .42, 380, 620)) });
        ConvertColumns.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        if (!wide) ConvertColumns.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(ConvertSideScroll, wide ? 1 : 0);
        Grid.SetRow(ConvertSideScroll, wide ? 0 : 1);
    }

    // --- The Mods ---

    private async Task LoadModsAsync()
    {
        int scan = ++_scan;
        WorkspaceRepository[] sources = Sources;
        WorkspaceRepository? source = Source;
        _filling = true;
        ConvertRepositoryPicker.Items.Clear();
        foreach (WorkspaceRepository item in sources) ConvertRepositoryPicker.Items.Add(new ComboBoxItem { Content = item.Name, Tag = item.Id });
        ConvertRepositoryPicker.SelectedIndex = source is null ? -1 : Array.IndexOf(sources, source);
        ConvertRepositoryPicker.Visibility = sources.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        _filling = false;
        string? there = _services.Eff.Repository?.SourcePath;
        List<ConvertItem> items = [];
        if (source is not null)
        {
            try
            {
                items = await Task.Run(() =>
                {
                    // Only what a Mod's folder itself holds is read; the index stays the repository page's.
                    RepositoryScanResult found = new RepositoryScanService(new NoIndex()).Scan(source.Id, source.SourcePath, shouldSkipFolder: _services.OnlineDownloads.IsExtractionInProgress);
                    return found.Categories.SelectMany(category => category.Mods).Where(mod => EffModManifest.Read(mod.ModPath) is null)
                        .Select(mod => new ConvertItem(mod.ModPath, [.. mod.Files])).ToList();
                });
                await Task.Run(() => MarkThere(items, there));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { AppLog.LogApplicationIssue("List the Mods to convert", ex); }
        }
        if (scan != _scan) return;
        HashSet<string> chosen = [.. Chosen.Select(item => item.Path)];
        _items = items;
        ShowStates();
        FillFilter();
        Filter(chosen);
    }

    private static void MarkThere(IEnumerable<ConvertItem> items, string? library)
    {
        foreach (ConvertItem item in items) item.IsThere = library is not null && Directory.Exists(Path.Combine(library, item.Character, item.Name));
    }

    private void ShowStates()
    {
        foreach (ConvertItem item in _items)
            item.State = Plugins.Find(item.Path) is { } job ? T(job.State == PluginJobState.Waiting ? "Plugins.Waiting" : "Convert.Working") : item.IsThere ? T("Convert.There") : string.Empty;
    }

    private void FillFilter()
    {
        int index = Math.Max(0, ConvertFilterBox.SelectedIndex);
        _filling = true;
        ConvertFilterBox.Items.Clear();
        ConvertFilterBox.Items.Add(T("Convert.NotYet", _items.Count(item => !item.IsThere)));
        ConvertFilterBox.Items.Add(T("Convert.All", _items.Count));
        ConvertFilterBox.SelectedIndex = index;
        _filling = false;
    }

    private void Filter(HashSet<string>? chosen = null)
    {
        chosen ??= [.. Chosen.Select(item => item.Path)];
        bool all = ConvertFilterBox.SelectedIndex == 1;
        _filling = true;
        _shown.ReplaceAll(_items.Where(item => (all || !item.IsThere) && RepositoryWorkspacePolicy.MatchesQuery(item.Name, item.Character, ConvertSearchBox.Text)));
        foreach (ConvertItem item in _shown.Where(item => chosen.Contains(item.Path))) ConvertList.SelectedItems.Add(item);
        _filling = false;
        ConvertEmptyText.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ConvertEmptyText.Text = Source is null ? T("Convert.NoRepository") : _items.Count == 0 ? T("Convert.NoMods") : ConvertSearchBox.Text.Trim().Length > 0 ? T("RepositoryWorkspace.NoMatchingModsTryAnotherSearch") : T("Convert.AllDone");
        UpdateButtons();
    }

    private IEnumerable<ConvertItem> Chosen => ConvertList.SelectedItems.OfType<ConvertItem>();

    private void UpdateButtons()
    {
        int count = Chosen.Count();
        ConvertStartButton.Content = count > 0 ? T("Convert.Start", count) : T("Convert.Choose");
        ConvertStartButton.IsEnabled = count > 0 && Converter is not null && !_working;
        ToolTipService.SetToolTip(ConvertStartButton, Converter is null ? T("Convert.InstallFirst") : null);
        ConvertSelectAllButton.Content = T(count > 0 && count == _shown.Count ? "Convert.SelectNone" : "Convert.SelectAll");
        ConvertSelectAllButton.IsEnabled = _shown.Count > 0;
    }

    private async void OnContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not ConvertItem { ImageAsked: false } item) return;
        item.ImageAsked = true;
        try
        {
            if (ModPreviewImagePolicy.SelectPreviewImage(item.Files, ImageExtensions) is { } path && new FileInfo(path).Length <= ImageService.MaxImageBytes)
                item.Image = await ImageService.LoadLocalBitmapAsync(path, decodePixelWidth: 160);
        }
        catch (Exception ex) { AppLog.LogApplicationIssue("Preview of a Mod to convert", ex); }
    }

    private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling) UpdateButtons();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Filter();

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling) Filter();
    }

    private async void OnRepositoryPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || ConvertRepositoryPicker.SelectedItem is not ComboBoxItem { Tag: string id }) return;
        _repositoryId = id;
        await LoadModsAsync();
    }

    private void OnSelectAllClicked(object sender, RoutedEventArgs e)
    {
        if (ConvertList.SelectedItems.Count == _shown.Count) ConvertList.SelectedItems.Clear();
        else ConvertList.SelectAll();
    }

    private async void OnStartClicked(object sender, RoutedEventArgs e)
    {
        if (Converter is not { } converter || _working) return;
        _working = true;
        UpdateButtons();
        try
        {
            await Plugins.QueueAsync(converter.Plugin, converter.Action, [.. Chosen.Select(item => (item.Path, item.Character))], skipThere: true);
            ConvertList.SelectedItems.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Say(ex); }
        finally { _working = false; }
        ShowStates();
        UpdateButtons();
    }

    private void Say(Exception ex)
    {
        AppLog.LogApplicationIssue("Convert page", ex);
        _services.Status.Notify(T("Plugins.Failed", ex.Message), InfoBarSeverity.Warning);
    }

    // --- What is being converted ---

    private void RenderJob()
    {
        PluginJob? job = Plugins.Job;
        bool running = Plugins.IsRunning;
        ConvertJobTitle.Text = job is null ? T("Convert.Now") : job.ModName;
        ToolTipService.SetToolTip(ConvertJobTitle, job?.ModPath);
        int waiting = Plugins.WaitingCount, ended = Plugins.Ended.Count;
        ConvertJobHint.Text = job is null ? T("Convert.Idle") : waiting > 0 ? T("Convert.WaitingCount", waiting) : string.Empty;
        ConvertJobHint.Visibility = ConvertJobHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConvertStopButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        ConvertStopAllButton.Visibility = running && waiting > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConvertJobHost.Visibility = job is null ? Visibility.Collapsed : Visibility.Visible;
        _view.Show(job);
        if (job == _lastJob && ended == _lastEnded) return;
        bool finished = ended != _lastEnded && _lastEnded >= 0;
        (_lastJob, _lastEnded) = (job, ended);
        RenderResults();
        if (!finished) { ShowStates(); return; }
        MarkThere(_items, _services.Eff.Repository?.SourcePath);
        ShowStates();
        FillFilter();
        Filter();
    }

    // The one shown above is not listed again.
    private void RenderResults()
    {
        ConvertResults.Children.Clear();
        foreach (PluginJob job in Plugins.Ended.Where(job => job != Plugins.Job).Take(8))
        {
            var words = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = job.ModName, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = job.Text, Style = (Style)Application.Current.Resources[job.State == PluginJobState.Failed ? "ErrorTextStyle" : "CaptionTextStyle"], TextWrapping = TextWrapping.Wrap }
                }
            };
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { words } };
            bool made = job.State is PluginJobState.Done or PluginJobState.Partly;
            var button = new Button { Content = T(made ? "Plugins.Open" : "Plugins.Retry"), Style = (Style)Application.Current.Resources["SecondaryButtonStyle"], VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => { if (made) Plugins.OpenRepository(job.Target.Id); else Plugins.Add(job.Again()); };
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            ConvertResults.Children.Add(row);
        }
    }

    private void OnStopClicked(object sender, RoutedEventArgs e)
    {
        if (Plugins.Job is { IsOver: false } job) Plugins.Cancel(job);
    }

    private void OnStopAllClicked(object sender, RoutedEventArgs e) => Plugins.CancelAll();

    // --- The plugin and its programs ---

    private async Task LoadModulesAsync(bool now)
    {
        if (_loadingModules || _working) return;
        _loadingModules = true;
        RenderModules();
        try { _offers = await Plugins.ListAsync(now); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException) { AppLog.LogApplicationIssue("Load the plugin list", ex); }
        foreach (PluginInfo plugin in Converters(Plugins.Installed()))
        {
            try { _modules[plugin.Id] = await Plugins.ModulesAsync(plugin); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { AppLog.LogApplicationIssue("Plugin " + plugin.Id, ex); }
        }
        _loadingModules = false;
        RenderModules();
        UpdateButtons();
    }

    private static IEnumerable<PluginInfo> Converters(IEnumerable<PluginInfo> plugins) => plugins.Where(plugin => plugin.Actions.Any(action => action is { From: "efmi", To: "eff" }));

    private void RenderModules()
    {
        if (_working) return;
        ConvertModules.Children.Clear();
        ConvertCheckButton.IsEnabled = !_loadingModules;
        ConvertModulesBar.IsIndeterminate = true;
        ConvertModulesBar.Visibility = _loadingModules ? Visibility.Visible : Visibility.Collapsed;
        PluginInfo[] installed = [.. Converters(Plugins.Installed())];
        foreach (PluginInfo plugin in installed)
        {
            PluginOffer? newer = _offers?.FirstOrDefault(offer => offer.Plugin.Id == plugin.Id && offer.Plugin.Version > plugin.Version);
            Button? update = newer is null ? null : Action("ConvertPluginUpdate", T("Plugins.UpdateTo", newer.Plugin.Version), () => InstallAsync(newer));
            AddModule(Plugins.Text(plugin.Name), plugin.Version.ToString(), newer is not null ? T("Convert.HasNewer") : _offers is null ? T("Convert.NotChecked") : T("Convert.UpToDate"), newer is not null, update);
            IReadOnlyList<PluginModule>? modules = _modules.GetValueOrDefault(plugin.Id);
            foreach (PluginModule module in modules ?? [])
                AddModule(module.Name, module.Version.Length > 0 ? module.Version : "—", module.Version.Length == 0 ? T("Convert.FirstTime", module.Newest) : module.Newest.Length > 0 ? T("Plugins.UpdateTo", module.Newest) : char.IsAsciiDigit(module.Version[0]) ? T("Convert.UpToDate") : string.Empty, module.Newest.Length > 0, null, inner: true);
            // Newer versions also come by themselves with the next conversion.
            if (modules?.Any(module => module.Newest.Length > 0) == true)
                ConvertModules.Children.Add(Action("ConvertToolsUpdate", T(modules.Any(module => module.Version.Length == 0) ? "Convert.GetTools" : "Convert.UpdateTools"), () => PrepareAsync(plugin)));
        }
        foreach (PluginOffer offer in (_offers ?? []).Where(offer => Converters([offer.Plugin]).Any() && installed.All(plugin => plugin.Id != offer.Plugin.Id)))
            AddModule(Plugins.Text(offer.Plugin.Name), offer.Plugin.Version.ToString(), T("Plugins.DownloadSize", OnlineDownloadService.FormatFileSize(offer.File.Size)), false, Action("ConvertPluginInstall", T("Plugins.Install"), () => InstallAsync(offer), primary: true));
        bool failed = _offers is null && !_loadingModules;
        ConvertModulesText.Text = failed ? T("Plugins.ListFailed") : installed.Length == 0 && !_loadingModules ? T("Convert.InstallFirst") : string.Empty;
        ConvertModulesText.Visibility = ConvertModulesText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button Action(string id, string text, Func<Task> run, bool primary = false)
    {
        var button = new Button { Content = text, Style = (Style)Application.Current.Resources[primary ? "PrimaryButtonStyle" : "SecondaryButtonStyle"], VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += async (_, _) => await WorkAsync(run);
        return button;
    }

    private void AddModule(string name, string version, string state, bool newer, Button? button, bool inner = false)
    {
        var words = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (!inner) words.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        var number = new TextBlock { Text = version, Style = (Style)Application.Current.Resources["CaptionTextStyle"], VerticalAlignment = VerticalAlignment.Center };
        FrameworkElement last = button ?? (FrameworkElement)new TextBlock { Text = state, Style = (Style)Application.Current.Resources[newer ? "StatusBadgeTextStyle" : "CaptionTextStyle"], VerticalAlignment = VerticalAlignment.Center };
        if (button is not null) ToolTipService.SetToolTip(button, state);
        var row = new Grid
        {
            ColumnSpacing = 10, MinHeight = 28, Margin = new Thickness(inner ? 16 : 0, 0, 0, 0),
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } }, Children = { words, number, last }
        };
        Grid.SetColumn(number, 1);
        Grid.SetColumn(last, 2);
        ConvertModules.Children.Add(row);
    }

    // Installing and updating: one at a time, and not under a conversion.
    private async Task WorkAsync(Func<Task> run)
    {
        if (_working || _loadingModules) return;
        if (Plugins.IsRunning)
        {
            await _services.Dialogs.MessageAsync(T("Convert.Modules"), T("Plugins.StillRunning"));
            return;
        }
        _working = true;
        foreach (Button button in ConvertModules.Children.OfType<Button>().Concat(ConvertModules.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<Button>()))) button.IsEnabled = false;
        ConvertCheckButton.IsEnabled = false;
        UpdateButtons();
        (ConvertModulesBar.Visibility, ConvertModulesBar.IsIndeterminate, ConvertModulesText.Visibility, ConvertModulesText.Text) = (Visibility.Visible, true, Visibility.Visible, T("Plugins.Installing"));
        try { await run(); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            AppLog.LogApplicationIssue("Convert page", ex);
            _services.Status.Notify(T("Plugins.NoConnection"), InfoBarSeverity.Warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception) { Say(ex); }
        finally { _working = false; }
        await LoadModulesAsync(now: false);
    }

    private void ShowWork(double? percent, string? text = null)
    {
        (ConvertModulesBar.IsIndeterminate, ConvertModulesBar.Value) = (percent is null, percent ?? 0);
        if (!string.IsNullOrEmpty(text)) ConvertModulesText.Text = percent is null ? text : $"{text} · {percent:0}%";
    }

    private async Task InstallAsync(PluginOffer offer)
    {
        await Plugins.InstallAsync(offer, (got, total) => DispatcherQueue.TryEnqueue(() => ShowWork(total is > 0 && got < total ? 100.0 * got / total.Value : null, T("Plugins.Installing"))), CancellationToken.None);
        _services.Status.Notify(T("Plugins.InstalledNow", Plugins.Text(offer.Plugin.Name)));
    }

    private async Task PrepareAsync(PluginInfo plugin)
    {
        PluginAnswer answer = await Plugins.PrepareAsync(plugin, step => { if (_working && step.Result.Length == 0) ShowWork(step.Progress, step.Text); });
        if (answer.Detail.Length > 0) AppLog.LogApplicationIssue("Plugin " + plugin.Id, new InvalidOperationException(answer.Detail));
        bool done = answer.Result == PluginAnswer.Done;
        _services.Status.Notify(answer.Text.Length > 0 ? answer.Text : T("Plugins.Failed", answer.Detail), done ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
    }

    private async void OnCheckClicked(object sender, RoutedEventArgs e) => await LoadModulesAsync(now: true);

    private void OnManageClicked(object sender, RoutedEventArgs e) => OpenPlugins();

    /// <summary>Opens the Plugins page; the window provides this.</summary>
    internal Action OpenPlugins { get; set; } = () => { };

    private sealed class NoIndex : IRepositoryIndexStore
    {
        public IReadOnlyList<RepositoryModIndexEntry> Read(string repositoryId, string sourceRoot) => [];

        public void Replace(string repositoryId, string sourceRoot, IReadOnlyList<RepositoryModIndexEntry> folders) { }
    }
}
