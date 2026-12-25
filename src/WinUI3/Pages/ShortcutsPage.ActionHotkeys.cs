using CommunityToolkit.WinUI.Controls;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace ModFolderCopier.WinUI;

// OV-23: one row per action that can have a hotkey. Its button shows the keys and records new ones; a chord that cannot
// be used is refused under the row with the reason, and the previous one stays. The rows of the wheel and of the overlay
// itself stand with the overlay's own hotkey: those are all one needs to know, and the rest is optional.
public sealed partial class ShortcutsPage
{
    private sealed record ActionHotkeyRow(SettingsCard Card, Button Record, Button Clear);

    private readonly Dictionary<OverlayHotkeyAction, ActionHotkeyRow> _actionHotkeyRows = [];
    private readonly Button _wheelSuggest = new();
    private OverlayHotkeyAction? _recordingAction;
    private DispatcherTimer? _recordingWatch;

    private void BuildActionHotkeyRows()
    {
        foreach (OverlayHotkeyAction action in Enum.GetValues<OverlayHotkeyAction>())
        {
            var record = new Button { MinWidth = 150 };
            AutomationProperties.SetAutomationId(record, "ShortcutActionHotkey" + action);
            record.Click += (_, _) => StartRecording(action);
            // Before the button sees the key: Space and Enter would click it again.
            record.PreviewKeyDown += OnRecordingKeyDown;
            record.LostFocus += (_, _) => { if (_recordingAction == action) StopRecording(); };
            var clear = new Button { Content = new FontIcon { Glyph = "\uE711", FontSize = 12 } };
            AutomationProperties.SetAutomationId(clear, "ShortcutActionHotkeyClear" + action);
            clear.Click += (_, _) => ViewModel.Request(ShortcutPageAction.ClearActionHotkey, action);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (action == OverlayHotkeyAction.Wheel)
            {
                AutomationProperties.SetAutomationId(_wheelSuggest, "ShortcutWheelSuggestButton");
                _wheelSuggest.Click += (_, _) => ViewModel.Request(ShortcutPageAction.SuggestWheelHotkey);
                buttons.Children.Add(_wheelSuggest);
            }
            buttons.Children.Add(record);
            buttons.Children.Add(clear);
            var card = new SettingsCard { Content = buttons };
            _actionHotkeyRows[action] = new ActionHotkeyRow(card, record, clear);
            (action is OverlayHotkeyAction.Wheel or OverlayHotkeyAction.ToggleOverlay ? ShortcutsOverlayExpander : ShortcutsActionHotkeysExpander).Items.Add(card);
        }
        // The mouse's side buttons, wherever on the page the pointer is.
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnRecordingPointerPressed), handledEventsToo: true);
        // Leaving the page or its window ends recording: the app's own hotkeys come back.
        Unloaded += (_, _) => StopRecording();
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => { if (Visibility != Visibility.Visible) StopRecording(); });
    }

    private void UpdateActionHotkeyTexts()
    {
        ShortcutsActionHotkeysExpander.Header = T("ActionHotkeys.Title");
        ShortcutsActionHotkeysNoteTextBlock.Text = T("ActionHotkeys.Note");
        ShortcutActionHotkeysResetButton.Content = T("ActionHotkeys.Reset");
        ToolTipService.SetToolTip(ShortcutActionHotkeysResetButton, T("ActionHotkeys.ResetHint"));
        _wheelSuggest.Content = T("ActionHotkeys.Suggest");
        ToolTipService.SetToolTip(_wheelSuggest, T("ActionHotkeys.SuggestHint"));
        foreach ((OverlayHotkeyAction action, ActionHotkeyRow row) in _actionHotkeyRows)
        {
            string name = _services.ShortcutPanel.ActionHotkeyName(action);
            row.Card.Header = name;
            AutomationProperties.SetName(row.Clear, T("ActionHotkeys.Clear") + " · " + name);
            ToolTipService.SetToolTip(row.Clear, T("ActionHotkeys.Clear"));
        }
        SyncActionHotkeys();
    }

    private void SyncActionHotkeys()
    {
        foreach ((OverlayHotkeyAction action, ActionHotkeyRow row) in _actionHotkeyRows)
        {
            HotkeyChord? chord = OverlayHotkeyMap.Of(ViewModel.ActionHotkeys, action);
            string keys = _recordingAction == action ? T("ActionHotkeys.PressKeys") : (chord is { } set ? _services.ShortcutPanel.ChordText(set) : T("ActionHotkeys.NotSet"));
            row.Record.Content = keys;
            AutomationProperties.SetName(row.Record, row.Card.Header + " · " + keys);
            row.Clear.IsEnabled = chord is not null;
            row.Card.Description = (ViewModel.ActionHotkeyProblem is { } problem && problem.Action == action ? problem.Text
                : chord is { } held && ViewModel.ActionHotkeysRefused.Contains(action) ? T("ActionHotkeys.UsedBySystem", _services.ShortcutPanel.ChordText(held))
                : chord is { IsMouse: true } ? SideButtonNeeds(action)
                : ActionHotkeyNeeds(action))!;
        }
        bool wheel = OverlayHotkeyMap.Of(ViewModel.ActionHotkeys, OverlayHotkeyAction.Wheel) is not null;
        _wheelSuggest.Visibility = wheel ? Visibility.Collapsed : Visibility.Visible;
        SyncOverlaySummary();
        int assigned = ViewModel.ActionHotkeys.Count(binding => binding.Action is not (OverlayHotkeyAction.Wheel or OverlayHotkeyAction.ToggleOverlay));
        ShortcutActionHotkeysResetButton.IsEnabled = assigned > 0;
        ShortcutsActionHotkeysExpander.Description = assigned == 0 ? T("ActionHotkeys.SummaryNone") : T("ActionHotkeys.Summary", assigned);
    }

    // What an action needs besides its keys.
    private string? ActionHotkeyNeeds(OverlayHotkeyAction action) => action switch
    {
        OverlayHotkeyAction.NextSlot or OverlayHotkeyAction.PreviousSlot or OverlayHotkeyAction.RandomSlot => T("ActionHotkeys.SlotNeeds"),
        OverlayHotkeyAction.RandomOutfit => T("ActionHotkeys.RandomOutfitNeeds"),
        OverlayHotkeyAction.Wheel => T("ActionHotkeys.WheelNeeds"),
        OverlayHotkeyAction.ToggleOverlay => T("ActionHotkeys.ToggleOverlayNeeds"),
        OverlayHotkeyAction.NextMod or OverlayHotkeyAction.PreviousMod => T("ActionHotkeys.ModNeeds"),
        OverlayHotkeyAction.RandomMod => T("ActionHotkeys.RandomNeeds"),
        _ => null
    };

    // A side button reaches the game too, and is not seen at all while a game that runs as administrator is in front.
    private string SideButtonNeeds(OverlayHotkeyAction action)
    {
        string note = ViewModel.PrivilegeWarning ? T("ActionHotkeys.MouseNeedsAdministrator") : T("ActionHotkeys.MouseNote");
        return ActionHotkeyNeeds(action) is { } needs ? needs + "\n" + note : note;
    }

    private void StartRecording(OverlayHotkeyAction action)
    {
        if (_recordingAction == action) { StopRecording(); return; }
        _recordingAction = action;
        ViewModel.Request(ShortcutPageAction.RecordActionHotkey, true);
        SyncActionHotkeys();
        if (_recordingWatch is null)
        {
            _recordingWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _recordingWatch.Tick += (_, _) => LookForSwallowedKeys();
        }
        _recordingWatch.Start();
    }

    // Keys another program registered never reach this page: Windows keeps them for that program, and the button would
    // wait for ever. So the keys held are read as well, and a chord that is down but did not arrive is checked like a
    // recorded one, which then says that it is taken.
    private void LookForSwallowedKeys()
    {
        if (_recordingAction is not { } action || ShortcutInputService.HeldChord() is not { } held) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            // Key messages already on their way came first, and ended the recording.
            if (_recordingAction != action) return;
            Take(action, held);
        });
    }

    private void Take(OverlayHotkeyAction action, HotkeyChord chord)
    {
        // The app's hotkeys stay away until the chord is checked, or its own would be reported as another program's.
        ViewModel.Request(ShortcutPageAction.SetActionHotkey, new OverlayHotkeyBinding(action, chord.Modifiers, chord.Key));
        StopRecording();
    }

    private void StopRecording()
    {
        if (_recordingAction is null) return;
        _recordingAction = null;
        _recordingWatch?.Stop();
        ViewModel.Request(ShortcutPageAction.RecordActionHotkey, false);
        SyncActionHotkeys();
    }

    private void OnRecordingKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_recordingAction is not { } action) return;
        // Tab still leaves the button, which ends recording.
        if (e.Key == VirtualKey.Tab) return;
        e.Handled = true;
        if (e.Key == VirtualKey.Escape) { StopRecording(); return; }
        if (e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.LeftWindows or VirtualKey.RightWindows) return;
        Take(action, new HotkeyChord(HeldModifiers(), (uint)e.Key));
    }

    private void OnRecordingPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_recordingAction is not { } action) return;
        uint button = e.GetCurrentPoint(this).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.XButton1Pressed => HotkeyChord.MouseBack,
            PointerUpdateKind.XButton2Pressed => HotkeyChord.MouseForward,
            _ => 0
        };
        if (button == 0) return;
        e.Handled = true;
        Take(action, new HotkeyChord(HeldModifiers(), button));
    }

    private static uint HeldModifiers()
    {
        static uint Held(VirtualKey key, uint flag)
            => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down) ? flag : 0;
        return Held(VirtualKey.Control, HotkeyChord.Control) | Held(VirtualKey.Menu, HotkeyChord.Alt) | Held(VirtualKey.Shift, HotkeyChord.Shift);
    }

    private void OnActionHotkeysResetClicked(object sender, RoutedEventArgs e) => ViewModel.Request(ShortcutPageAction.ClearActionHotkeys);
}
