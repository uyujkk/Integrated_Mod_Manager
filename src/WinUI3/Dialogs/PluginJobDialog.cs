using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

/// <summary>A plugin at work on one Mod, from its question to the result, in one dialog. Closed while it works, it goes on.</summary>
internal static class PluginJobDialog
{
    public static async Task ShowAsync(AppServices services)
    {
        string T(string key, params object?[] values) => services.Language.T(key, values);
        PluginService plugins = services.Plugins;
        if (plugins.Job is not { } job) return;
        var name = new TextBlock { Text = job.ModName, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["SectionTitleTextStyle"] };
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetAutomationId(text, "PluginJobText");
        AutomationProperties.SetLiveSetting(text, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var bar = new ProgressBar();
        AutomationProperties.SetName(bar, job.ModName);
        var dialog = new ContentDialog
        {
            Title = plugins.Text(job.Action.Label),
            Content = new StackPanel { Spacing = 12, MinWidth = 380, MaxWidth = 520, Children = { name, bar, text } }
        };
        bool open = false;
        PluginJobState? shown = null;

        // One question for all of them; what they come to is shown among the downloads.
        bool Several() => job.State is PluginJobState.Asking or PluginJobState.Question && plugins.WaitingCount > 0;

        void Refresh(object? sender, EventArgs args)
        {
            name.Text = Several() ? T("BatchMods.BundleName", plugins.WaitingCount + 1) : job.ModName;
            text.Text = job.Text;
            bar.Visibility = job.State is PluginJobState.Asking or PluginJobState.Running ? Visibility.Visible : Visibility.Collapsed;
            (bar.IsIndeterminate, bar.Value) = (job.Percent is null, job.Percent ?? 0);
            dialog.PrimaryButtonText = job.State switch
            {
                PluginJobState.Question => T("Plugins.Start"),
                PluginJobState.Running => T("Plugins.Stop"),
                PluginJobState.Done or PluginJobState.Partly => T("Plugins.Open"),
                _ => string.Empty
            };
            dialog.CloseButtonText = job.State switch
            {
                PluginJobState.Running => T("Plugins.InBackground"),
                _ when job.IsOver => T("Common.Close"),
                _ => T("Common.Cancel")
            };
            // Enter must not stop what runs.
            bool main = dialog.PrimaryButtonText.Length > 0 && job.State != PluginJobState.Running;
            dialog.DefaultButton = main ? ContentDialogButton.Primary : ContentDialogButton.Close;
            if (shown == job.State) return;
            shown = job.State;
            // The focus goes along: “Start” turns into “Stop” under it, and a default button is only drawn as one while no other
            // has the focus.
            dialog.DispatcherQueue.TryEnqueue(() => FindButton(dialog, main ? "PrimaryButton" : "CloseButton")?.Focus(FocusState.Programmatic));
        }
        dialog.PrimaryButtonClick += (_, args) =>
        {
            open = job.State is PluginJobState.Done or PluginJobState.Partly;
            args.Cancel = !open && !Several();
            if (job.State == PluginJobState.Question) plugins.Agree();
            else if (job.State == PluginJobState.Running) plugins.Cancel(job);
        };
        Refresh(null, EventArgs.Empty);
        plugins.Changed += Refresh;
        plugins.IsShown = true;
        try { await services.Dialogs.ShowAsync(dialog); }
        finally
        {
            plugins.Changed -= Refresh;
            plugins.IsShown = false;
        }
        // Closed before it began: nothing was agreed to.
        if (job.State is PluginJobState.Asking or PluginJobState.Question) plugins.CancelAll();
        if (open) plugins.OpenRepository(job.Target.Id);
    }

    // The buttons are parts of the dialog's template.
    private static Button? FindButton(DependencyObject parent, string name)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button button && button.Name == name) return button;
            if (FindButton(child, name) is { } found) return found;
        }
        return null;
    }
}
