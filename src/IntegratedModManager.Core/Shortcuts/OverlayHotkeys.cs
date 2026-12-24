namespace IntegratedModManager.Core.Shortcuts;

/// <summary>What a hotkey can do in game without opening the overlay (OV-23). Stored by number: only ever add at the end.</summary>
public enum OverlayHotkeyAction
{
    NextMod,
    PreviousMod,
    NextSlot,
    PreviousSlot,
    Favorite,
    OriginalLook,
    UndoLast,
    RandomMod,
    RandomSlot,
    RandomOutfit,
    Wheel,
    ToggleOverlay
}

/// <summary>
/// A key with its modifiers as RegisterHotKey takes them: Alt 1, Ctrl 2, Shift 4, and a virtual key, which can also be one of
/// the mouse's two side buttons.
/// </summary>
public readonly record struct HotkeyChord(uint Modifiers, uint Key)
{
    public const uint Alt = 1, Control = 2, Shift = 4;

    /// <summary>The mouse's side buttons as virtual keys: the one a browser goes back with, and the other.</summary>
    public const uint MouseBack = 5, MouseForward = 6;

    public bool IsMouse => Key is MouseBack or MouseForward;

    /// <summary>
    /// Whether the chord may be used. It needs Ctrl or Alt, so playing and typing never press one by accident, and a
    /// letter, digit, function, numpad or navigation key; never the Windows key, Alt+F4 or Ctrl+Alt+Del. A side button of
    /// the mouse is never typed, so it is enough alone.
    /// </summary>
    public bool IsValid => (Modifiers & ~(Alt | Control | Shift)) == 0 && (IsMouse || (Modifiers & (Alt | Control)) != 0 && KeyName(Key) is not null
        && !(Key == 0x73 && (Modifiers & Alt) != 0) && !(Key == 0x2E && (Modifiers & (Alt | Control)) == (Alt | Control)));

    /// <summary>The chord as the user presses it, such as "Ctrl+Alt+K".</summary>
    public string Label => Text("Mouse 4", "Mouse 5");

    /// <summary>The chord with the side buttons' names in the user's language.</summary>
    public string Text(string mouseBack, string mouseForward) => ((Modifiers & Control) != 0 ? "Ctrl+" : string.Empty) + ((Modifiers & Alt) != 0 ? "Alt+" : string.Empty)
        + ((Modifiers & Shift) != 0 ? "Shift+" : string.Empty) + (Key switch { MouseBack => mouseBack, MouseForward => mouseForward, _ => KeyName(Key) ?? "?" });

    private static string? KeyName(uint key) => key switch
    {
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)key).ToString(),
        >= 0x70 and <= 0x7B => "F" + (key - 0x6F),
        >= 0x60 and <= 0x69 => "Num " + (key - 0x60),
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2D => "Ins",
        0x2E => "Del",
        _ => null
    };
}

/// <summary>One action's hotkey, as saved in the settings.</summary>
public sealed record OverlayHotkeyBinding(OverlayHotkeyAction Action, uint Modifiers, uint Key)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public HotkeyChord Chord => new(Modifiers, Key);
}

/// <summary>Why a chord cannot be assigned; <see cref="System"/> is found only by asking Windows.</summary>
public enum HotkeyConflict
{
    None,
    NotAllowed,
    OtherAction,
    OverlayHotkey,
    System
}

/// <summary>The hotkeys assigned to the actions (OV-23): none by default, one per action, each chord once.</summary>
public static class OverlayHotkeyMap
{
    public static HotkeyChord? Of(IEnumerable<OverlayHotkeyBinding> bindings, OverlayHotkeyAction action)
        => bindings.FirstOrDefault(binding => binding.Action == action)?.Chord;

    /// <summary>What stands against giving <paramref name="chord"/> to <paramref name="action"/>, and the action that has it already.</summary>
    /// <param name="overlay">The show/hide hotkey while it is on.</param>
    public static (HotkeyConflict Conflict, OverlayHotkeyAction? With) Check(
        IEnumerable<OverlayHotkeyBinding> bindings, OverlayHotkeyAction action, HotkeyChord chord, HotkeyChord? overlay)
        => !chord.IsValid ? (HotkeyConflict.NotAllowed, null)
            : overlay == chord ? (HotkeyConflict.OverlayHotkey, null)
            : bindings.FirstOrDefault(binding => binding.Action != action && binding.Chord == chord) is { } other ? (HotkeyConflict.OtherAction, other.Action)
            : (HotkeyConflict.None, null);

    public static IReadOnlyList<OverlayHotkeyBinding> Assign(IEnumerable<OverlayHotkeyBinding> bindings, OverlayHotkeyAction action, HotkeyChord chord)
        => [.. Clear(bindings, action), new OverlayHotkeyBinding(action, chord.Modifiers, chord.Key)];

    public static IReadOnlyList<OverlayHotkeyBinding> Clear(IEnumerable<OverlayHotkeyBinding> bindings, OverlayHotkeyAction action)
        => bindings.Where(binding => binding.Action != action).ToList();

    /// <summary>
    /// What a side button does when it is pressed with these modifiers held. Players hold Shift or Ctrl to run or walk, so a
    /// button assigned alone also counts then, unless one with the held modifiers is assigned too.
    /// </summary>
    public static OverlayHotkeyAction? ForMouse(IEnumerable<OverlayHotkeyBinding> bindings, uint button, uint held)
        => bindings.Where(binding => binding.Key == button && binding.Chord.IsMouse && (binding.Modifiers & ~held) == 0)
            .MaxBy(binding => System.Numerics.BitOperations.PopCount(binding.Modifiers))?.Action;

    /// <summary>The usable entries of a settings file: known actions with allowed chords, the first for an action and a chord.</summary>
    public static IReadOnlyList<OverlayHotkeyBinding> Valid(IEnumerable<OverlayHotkeyBinding?>? bindings)
        => (bindings ?? []).OfType<OverlayHotkeyBinding>().Where(binding => Enum.IsDefined(binding.Action) && binding.Chord.IsValid)
            .DistinctBy(binding => binding.Action).DistinctBy(binding => binding.Chord).ToList();
}

/// <summary>
/// Lets one hotkey action run at a time and none right after another (OV-23): holding a key, or pressing it again while
/// a Mod is being switched, never queues a second change. Times are milliseconds of a running clock.
/// </summary>
public sealed class HotkeyRepeatGuard
{
    public const long PauseMilliseconds = 250;
    private bool _running;
    private long? _ended;

    public bool TryEnter(long now)
    {
        if (_running || _ended is { } ended && now - ended < PauseMilliseconds) return false;
        return _running = true;
    }

    public void Exit(long now)
    {
        _running = false;
        _ended = now;
    }
}
