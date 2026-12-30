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
            var item = new MenuFlyoutItem { Text = _services.Plugins.Find(mod.Path) is not null ? T("Plugins.MenuRunning") : _services.Plugins.Text(action.Label), Icon = new FontIcon { Glyph = "\uEA86" } };
            AutomationProperties.SetAutomationId(item, "PluginAction_" + plugin.Id);
            item.Click += async (_, _) => await _host.RunUiActionAsync("RunPluginAsync", () => RunPluginAsync(plugin, action, [mod]));
            menu.Items.Add(item);
        }
    }

    private async Task RunPluginAsync(PluginInfo plugin, PluginAction action, IReadOnlyList<SecondLevelFolderItem> mods, bool batch = false)
    {
        PluginService plugins = _services.Plugins;
        if (!batch && plugins.Find(mods[0].Path) is { } same && same != plugins.Job) _services.Status.Notify(T("Plugins.Queued", 1), InfoBarSeverity.Informational);
        else if (batch || plugins.Find(mods[0].Path) is null)
        {
            // Only the context menu offers to make one again. A batch may have just one box checked.
            await plugins.QueueAsync(plugin, action, [.. mods.Select(mod => (mod.Path, mod.Character))], batch ? PluginRepeat.Skip : PluginRepeat.Ask);
        }
        if (!batch && plugins.Job is { IsOver: false } job && string.Equals(job.ModPath, mods[0].Path, StringComparison.OrdinalIgnoreCase)) await PluginJobDialog.ShowAsync(_services);
    }
}
