using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ModFolderCopier.WinUI;

// Random Mods that come by themselves, among the shuffle button's choices: every few minutes (OV-34), when the manager or the
// game starts (OV-35) and when a character comes into the field (OV-36). They are folded, as most users never need them, and
// the heading says how many are on. While the timed ones are on, a row on the Mods page says when the next comes.
internal sealed partial class ShortcutOverlayController
{
    private Grid? _timedRow;
    private TextBlock? _timedText;
    private Button? _timedPause;
    // Folded again only by the user, so the choices stay in reach while they are set up.
    private bool _automaticOpen;

    /// <summary>The user is being asked something, or a change is running: nothing may happen by itself now.</summary>
    public bool IsAsking => _modToggleBusy || (IsVisible && (IsGuiding || _checkAsks || _combinationCheck is not null));

    private Expander BuildAutomaticShuffle()
    {
        var choices = new StackPanel { Spacing = 6 };
        var automatic = new Expander
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, IsExpanded = _automaticOpen, Content = choices,
            Padding = new Thickness(10)
        };
        AutomationProperties.SetAutomationId(automatic, "OverlayAutomaticShuffle");
        automatic.Expanding += (_, _) => _automaticOpen = true;
        automatic.Collapsed += (_, _) => _automaticOpen = false;
        string? character = _galleryCharacter;
        OverlayAutomaticShuffle now = _actions.AutomaticShuffle(character);
        bool follows = _shortcuts.CanRefreshAfterSwitch;
        // Only of use once it is on: who takes part, and how long nothing more is changed after one.
        var details = new StackPanel { Spacing = 6, Margin = new Thickness(28, 0, 0, 0) };
        CheckBox? takesPart = null;
        bool filling = false;
        var follow = new TextBlock { Text = T("AutomaticShuffle.NeedsFollow"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8 };

        var interval = Pick("OverlayTimedShuffle", T("TimedShuffle.Title"));
        interval.IsEnabled = follows;
        interval.Items.Add(new ComboBoxItem { Content = T("TimedShuffle.Off") });
        foreach (int minutes in TimedShuffle.Choices) interval.Items.Add(new ComboBoxItem { Content = T("TimedShuffle.Every", minutes), Tag = minutes * 60 });
        // An interval written into the settings by hand is shown as none of these.
        interval.SelectedIndex = _shortcuts.TimedShuffleSeconds is { } seconds ? TimedShuffle.Choices.ToList().IndexOf(seconds / 60) + 1 : 0;
        interval.SelectionChanged += (_, _) =>
        {
            _actions.SetTimedShuffle((interval.SelectedItem as ComboBoxItem)?.Tag as int?);
            Head();
        };
        Choice("OverlayShuffleAtManagerStart", T("AutomaticShuffle.ManagerStart"), now.ManagerStart, true, on => now with { ManagerStart = on });
        Choice("OverlayShuffleAtGameStart", T("AutomaticShuffle.GameStart"), now.GameStart, follows, on => now with { GameStart = on });
        Choice("OverlayShuffleOnEntrance", T("AutomaticShuffle.Entrance"), now.Entrance, follows, on => now with { Entrance = on });

        takesPart = Choice("OverlayEntranceCharacter", T("AutomaticShuffle.TakesPart", character ?? string.Empty), now.CharacterTakesPart, follows && character is not null,
            on => now with { CharacterTakesPart = on }, details);
        var cooldown = Pick("OverlayEntranceCooldown", T("AutomaticShuffle.Cooldown"), details);
        foreach (int minutes in CharacterEntrance.Choices) cooldown.Items.Add(new ComboBoxItem { Content = T("AutomaticShuffle.Minutes", minutes), Tag = minutes * 60 });
        cooldown.SelectedIndex = CharacterEntrance.Choices.ToList().IndexOf(now.CooldownSeconds / 60);
        cooldown.SelectionChanged += (_, _) =>
        {
            if ((cooldown.SelectedItem as ComboBoxItem)?.Tag is int chosen) Set(now with { CooldownSeconds = chosen });
        };
        details.Children.Add(follow);
        choices.Children.Add(details);
        Note(T(follows ? "AutomaticShuffle.Hint" : "AutomaticShuffle.NotChecked"));
        if (now.Last is { } last) AutomationProperties.SetAutomationId(Note(last), "OverlayAutomaticShuffleLast");
        Head();
        return automatic;

        void Set(OverlayAutomaticShuffle chosen)
        {
            _actions.SetAutomaticShuffle(chosen, character);
            now = _actions.AutomaticShuffle(character);
            Head();
        }

        void Head()
        {
            int on = (_shortcuts.TimedShuffleSeconds is null ? 0 : 1) + (now.ManagerStart ? 1 : 0) + (now.GameStart ? 1 : 0) + (now.Entrance ? 1 : 0);
            string heading = on == 0 ? T("AutomaticShuffle.HeadingOff") : T("AutomaticShuffle.HeadingOn", on);
            automatic.Header = heading;
            AutomationProperties.SetName(automatic, heading);
            details.Visibility = now.Entrance ? Visibility.Visible : Visibility.Collapsed;
            filling = true;
            if (takesPart is not null) takesPart.IsChecked = now.CharacterTakesPart;
            filling = false;
            follow.Visibility = _shortcuts.CharacterFollowEnabled ? Visibility.Collapsed : Visibility.Visible;
        }

        CheckBox Choice(string id, string text, bool on, bool enabled, Func<bool, OverlayAutomaticShuffle> with, StackPanel? into = null)
        {
            var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, IsEnabled = enabled, AllowFocusOnInteraction = false };
            AutomationProperties.SetAutomationId(box, id);
            AutomationProperties.SetName(box, text);
            // Not its Click, which a screen reader's toggle does not raise.
            box.Checked += (_, _) => { if (!filling) Set(with(true)); };
            box.Unchecked += (_, _) => { if (!filling) Set(with(false)); };
            (into ?? choices).Children.Add(box);
            return box;
        }

        ComboBox Pick(string id, string heading, StackPanel? into = null)
        {
            var box = new ComboBox { Header = heading, HorizontalAlignment = HorizontalAlignment.Stretch, AllowFocusOnInteraction = false };
            AutomationProperties.SetAutomationId(box, id);
            AutomationProperties.SetName(box, heading);
            (into ?? choices).Children.Add(box);
            return box;
        }

        TextBlock Note(string text)
        {
            var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8 };
            choices.Children.Add(note);
            return note;
        }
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
