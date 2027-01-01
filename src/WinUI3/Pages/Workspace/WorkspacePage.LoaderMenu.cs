using IntegratedModManager.Core.Eff;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>
/// "EFF" or "EFMI" in the toolbar of an Endfield repository: everything that has to do with its loader in one place, which
/// was spread over the dashboard, an icon and the menus of Mods.
/// </summary>
public sealed partial class WorkspacePage
{
    private DropDownButton? _loaderMenuButton;

    private void InitializeLoaderMenu(StackPanel host)
    {
        _loaderMenuButton = new DropDownButton { MinHeight = 34, Padding = new Thickness(10, 5, 8, 6), CornerRadius = new CornerRadius(4), Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(_loaderMenuButton, "LoaderMenuButton");
        // What is installed is looked up when the menu opens, not each time the page draws.
        _loaderMenuButton.Click += (_, _) => ShowLoaderMenu();
        host.Children.Add(_loaderMenuButton);
        RefreshLoaderMenu();
    }

    private void RefreshLoaderMenu()
    {
        if (_loaderMenuButton is not { } button) return;
        WorkspaceRepository? repository = _services.Repositories.Selected;
        bool endfield = _services.OnlineSource.IsEndfield(repository);
        button.Visibility = endfield ? Visibility.Visible : Visibility.Collapsed;
        if (!endfield) return;
        string loader = EffService.LoaderName(repository!);
        button.Content = RepositoryIconLabel("\uE945", loader);
        AutomationProperties.SetName(button, T("LoaderMenu.Name", loader));
        ToolTipService.SetToolTip(button, T("LoaderMenu.Hint", loader));
    }

    private void ShowLoaderMenu()
    {
        if (_services.Repositories.Selected is not { } repository) return;
        var menu = new MenuFlyout();
        MenuFlyoutItem Add(string id, string glyph, string text, Func<Task> run)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            AutomationProperties.SetAutomationId(item, "LoaderMenu" + id);
            item.Click += async (_, _) => await _host.RunUiActionAsync("Loader menu: " + id, run);
            menu.Items.Add(item);
            return item;
        }
        Task Show(Action show) { show(); return Task.CompletedTask; }

        if (repository.IsEff)
        {
            EffInstallation found = EffService.Inspect(repository);
            string version = found.State == EffInstallState.NoGame ? string.Empty : EffInstaller.InstalledVersion(found.GameFolder)?.ToString(3) ?? string.Empty;
            string state = found.State != EffInstallState.Ready ? T("LoaderMenu.NotReady")
                : T("LoaderMenu.Ready", version, T(repository.UseDirectoryLinks ? "LoaderMenu.WithLinks" : "LoaderMenu.WithCopies"));
            menu.Items.Add(new MenuFlyoutItem { Text = state, IsEnabled = false });
            menu.Items.Add(new MenuFlyoutSeparator());
            Add("SetUp", "\uE713", _services.Eff.Newer is { } newer ? T("LoaderMenu.Update", newer) : T("LoaderMenu.SetUp"), async () =>
            {
                await _services.Eff.SetUpAsync(repository);
                RefreshLoaderNotice();
                await RefreshListsAsync();
            });
        }
        Add("Check", "\uE9D9", T(repository.IsEff ? "Eff.Check" : "EndfieldCompatibility.Check"), CheckEndfieldCompatibilityAsync).IsEnabled = !_endfieldCompatibilityBusy;
        Add("Folder", "\uE838", T("LoaderMenu.Folder"), () => Show(() => _services.Dialogs.OpenDirectory(Paths.Target.Trim(), T("LoaderMenu.Folder")))).IsEnabled = Directory.Exists(Paths.Target.Trim());
        Add("Links", "\uE71B", T("LoaderMenu.Links"), () => Show(() => _host.ShowFeature("DeployMode")));
        menu.Items.Add(new MenuFlyoutSeparator());
        // Without the plugin this leads to where it is installed.
        Add("Convert", "\uE8AB", T("LoaderMenu.Convert"), () => Show(() => _host.Open(PrimarySection.Convert)));
        if (repository.IsEff)
        {
            foreach (WorkspaceRepository other in _services.Repositories.Items.Where(item => !item.IsEff && EffService.IsEndfield(item)))
                Add("Switch", "\uE8AB", T("LoaderMenu.GoTo", other.Name), () => Show(() => _host.SwitchRepository(other.Id, openManager: true)));
        }
        else if (_services.Eff.Repository is { } eff) Add("Switch", "\uE8AB", T("LoaderMenu.GoTo", eff.Name), () => Show(() => _host.SwitchRepository(eff.Id, openManager: true)));
        else Add("New", "\uE710", T("LoaderMenu.New"), () => _services.Eff.CreateRepositoryAsync());
        menu.ShowAt(_loaderMenuButton);
    }
}
