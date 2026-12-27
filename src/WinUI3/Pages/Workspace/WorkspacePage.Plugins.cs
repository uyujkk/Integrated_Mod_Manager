using IntegratedModManager.Core.Plugins;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

/// <summary>What the installed plugins add to a Mod's menu; nothing without one.</summary>
public sealed partial class WorkspacePage
{
    private void AddPluginItems(MenuFlyout menu, SecondLevelFolderItem mod)
    {
        foreach ((PluginInfo plugin, PluginAction action) in _services.Plugins.ActionsFor(_services.Repositories.Selected))
        {
            var item = new MenuFlyoutItem { Text = _services.Plugins.IsRunning ? T("Plugins.MenuRunning") : _services.Plugins.Text(action.Label), Icon = new FontIcon { Glyph = "\uEA86" } };
            AutomationProperties.SetAutomationId(item, "PluginAction_" + plugin.Id);
            item.Click += async (_, _) => await _host.RunUiActionAsync("RunPluginAsync", () => RunPluginAsync(plugin, action, mod));
            menu.Items.Add(item);
            // One at a time: the item shows what runs.
            if (_services.Plugins.IsRunning) return;
        }
    }

    private async Task RunPluginAsync(PluginInfo plugin, PluginAction action, SecondLevelFolderItem mod)
    {
        PluginService plugins = _services.Plugins;
        if (!plugins.IsRunning)
        {
            if (_services.Workspace.Characters.Selected is not { } character) return;
            string name = character.Name;
            if (_services.Eff.FindGameFolder() is not { } game)
            {
                await ShowMessageAsync(T("Plugins.NoGame"), plugins.Text(action.Label));
                return;
            }
            if ((_services.Eff.Repository ?? await _services.Eff.CreateRepositoryAsync()) is not { } target) return;
            plugins.Begin(new PluginJob(plugin, action, mod.Path, name, target, game));
        }
        await PluginJobDialog.ShowAsync(_services);
    }
}
