namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// A hotkey for the wheel, so that nobody has to think one up: Alt with a letter the left hand reaches while the right one
/// moves the mouse, and that no enabled Mod uses. The loader ignores which other keys are held, so a Mod on that letter
/// would change with every use of the wheel.
/// </summary>
public static class WheelHotkeySuggestion
{
    // The best first: the lower row, where games have few of their own keys.
    private const string Letters = "ZXVGBTCNHY";

    /// <param name="enabled">The keys of the Mods in the game, as their INI files write them.</param>
    /// <param name="others">Those of the other Mods, which may be enabled later: the less used, the better.</param>
    /// <param name="isFree">Whether the app and Windows let the chord be used.</param>
    /// <returns>Null when nothing suitable is free.</returns>
    public static HotkeyChord? Choose(IEnumerable<string> enabled, IEnumerable<string> others, Func<HotkeyChord, bool> isFree)
    {
        HashSet<ushort> taken = [.. enabled.SelectMany(KeysOf)];
        ILookup<ushort, ushort> later = others.SelectMany(KeysOf).ToLookup(key => key);
        return Letters.Where(letter => !taken.Contains(letter)).OrderBy(letter => later[letter].Count())
            .Select(letter => (HotkeyChord?)new HotkeyChord(HotkeyChord.Alt, letter)).FirstOrDefault(chord => isFree(chord!.Value));
    }

    private static IReadOnlyList<ushort> KeysOf(string expression)
        => ShortcutKeyPlan.TryCreate(expression, out ShortcutKeyPlan? plan) && plan is not null ? plan.Keys : [];
}
