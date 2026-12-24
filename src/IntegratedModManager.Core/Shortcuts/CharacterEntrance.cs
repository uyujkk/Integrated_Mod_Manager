namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// When a character comes into the field and may get a random Mod (OV-36). Fast switches and wrong recognitions must not
/// change one thing after another: a character counts once it was recognised without another in between for a while, only
/// when the field had another character before, and after a change there is none for the whole cooldown. Who comes during
/// the cooldown is not made up for later. Only decides; the caller tells what it recognised at each look.
/// </summary>
public sealed class CharacterEntrance
{
    /// <summary>The cooldowns offered, in minutes.</summary>
    public static IReadOnlyList<int> Choices { get; } = [1, 3, 5, 10, 30];

    /// <summary>The cooldown until the user chooses another, in seconds.</summary>
    public const int DefaultCooldownSeconds = 300;

    // How long the same character has to be recognised.
    private static readonly TimeSpan Stable = TimeSpan.FromSeconds(3);
    // No look for this long: the game was not in front or the computer slept, so the time starts again.
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(10);
    private string? _field, _coming;
    private DateTimeOffset _since, _looked;
    private DateTimeOffset? _changed;

    /// <summary>Forgets the field, not the cooldown: turning it off and on is no way around it.</summary>
    public void Reset() => _field = _coming = null;

    /// <summary>A look at the game: the character that came into the field and may be changed now, or null.</summary>
    /// <param name="recognized">The character recognised at this look; null when none was.</param>
    /// <param name="allowed">Whether this character takes part and may be changed now.</param>
    public string? Look(DateTimeOffset now, string? recognized, TimeSpan cooldown, Func<string, bool> allowed)
    {
        bool away = now < _looked || now - _looked > LongestPause;
        _looked = now;
        if (away) _coming = null;
        // Nothing recognised for a moment, such as in a flash of light, does not start the time again.
        if (recognized is null) return null;
        if (!Same(recognized, _coming))
        {
            (_coming, _since) = (recognized, now);
            return null;
        }
        if (now - _since < Stable || Same(recognized, _field)) return null;
        bool first = _field is null;
        _field = recognized;
        // Who is in the field when it begins did not come in.
        if (first || (_changed is { } changed && now >= changed && now - changed < cooldown)) return null;
        return allowed(recognized) ? recognized : null;
    }

    /// <summary>A Mod was changed: the cooldown begins.</summary>
    public void Changed(DateTimeOffset now) => _changed = now;

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
