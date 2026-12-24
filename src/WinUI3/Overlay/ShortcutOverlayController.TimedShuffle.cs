using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// OV-34: the timed shuffle on the Mods page. Its interval stands with the shuffle button's other choices; while it is on, a
// row says when the next Mod comes and holds or stops it.
internal sealed partial class ShortcutOverlayController
{
    private Grid? _timedRow;
    private TextBlock? _timedText;
    private Button? _timedPause;

    /// <summary>The user is being asked something, or a change is running: nothing may happen by itself now.</summary>
    public bool IsAsking => _modToggleBusy || (IsVisible && (IsGuiding || _checkAsks || _combinationCheck is not null));

    private void AddTimedShuffleChoice(StackPanel options)
    {
        var interval = new ComboBox
        {
            Header = T("TimedShuffle.Title"), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = _shortcuts.CanRefreshAfterSwitch, AllowFocusOnInteraction = false
        };
        AutomationProperties.SetAutomationId(interval, "OverlayTimedShuffle");
        AutomationProperties.SetName(interval, T("TimedShuffle.Title"));
        interval.Items.Add(new ComboBoxItem { Content = T("TimedShuffle.Off") });
        foreach (int minutes in TimedShuffle.Choices) interval.Items.Add(new ComboBoxItem { Content = T("TimedShuffle.Every", minutes), Tag = minutes * 60 });
        // An interval written into the settings by hand is shown as none of these.
        interval.SelectedIndex = _shortcuts.TimedShuffleSeconds is { } seconds ? TimedShuffle.Choices.ToList().IndexOf(seconds / 60) + 1 : 0;
        interval.SelectionChanged += (_, _) => _actions.SetTimedShuffle((interval.SelectedItem as ComboBoxItem)?.Tag as int?);
        options.Children.Add(interval);
        options.Children.Add(new TextBlock
        {
            Text = T(_shortcuts.CanRefreshAfterSwitch ? "TimedShuffle.Hint" : "TimedShuffle.NotChecked"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8
        });
    }

    private Grid BuildTimedShuffleRow()
    {
        var row = _timedRow = new Grid { ColumnSpacing = 6 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _timedText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = TextBrush, Opacity = .85, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(_timedText, "OverlayTimedShuffleText");
        row.Children.Add(_timedText);
        _timedPause = Small("OverlayTimedShufflePause", 1);
        _timedPause.Click += (_, _) => _actions.PauseTimedShuffle(!_shortcuts.TimedShufflePaused);
        Button stop = Small("OverlayTimedShuffleStop", 2);
        stop.Content = T("TimedShuffle.Stop");
        stop.Click += (_, _) => _actions.SetTimedShuffle(null);
        UpdateTimedShuffle();
        return row;

        Button Small(string id, int column)
        {
            var button = new Button
            {
                Style = SecondaryButton, Foreground = TextBrush, AllowFocusOnInteraction = false, Padding = new Thickness(8, 2, 8, 3), FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetAutomationId(button, id);
            Grid.SetColumn(button, column);
            row.Children.Add(button);
            return button;
        }
    }

    private void UpdateTimedShuffle()
    {
        if (_timedRow is null || _timedText is null || _timedPause is null) return;
        _timedText.Text = _shortcuts.TimedShuffleText;
        _timedPause.Content = T(_shortcuts.TimedShufflePaused ? "TimedShuffle.Continue" : "TimedShuffle.Pause");
        Visibility shown = _shortcuts.TimedShuffleText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_timedRow.Visibility == shown) return;
        _timedRow.Visibility = shown;
        QueueFit();
    }
}
