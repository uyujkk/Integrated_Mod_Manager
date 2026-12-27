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
            if (_services.Workspace.Characters.Selected is not { } character) return;
            string name = character.Name;
            if (_services.Eff.FindGameFolder() is not { } game)
            {
                await ShowMessageAsync(T("Plugins.NoGame"), plugins.Text(action.Label));
                return;
            }
            if ((_services.Eff.Repository ?? await _services.Eff.CreateRepositoryAsync()) is not { } target) return;
            // Only the context menu requests another copy. A batch may have just one box checked.
            PluginJob[] jobs = [.. mods.Where(mod => !batch || !Directory.Exists(Path.Combine(target.SourcePath, name, mod.Name)))
                .Select(mod => new PluginJob(plugin, action, mod.Path, name, target, game))];
            if (jobs.Length == 0)
            {
                await ShowMessageAsync(T("Plugins.AllThere"), plugins.Text(action.Label));
                return;
            }
            plugins.Add(jobs);
            if (jobs.Length < mods.Count) _services.Workspace.Status = T("Plugins.Skipped", mods.Count - jobs.Length);
        }
        if (!batch && plugins.Job is { IsOver: false } job && string.Equals(job.ModPath, mods[0].Path, StringComparison.OrdinalIgnoreCase)) await PluginJobDialog.ShowAsync(_services);
    }
}
