namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// When the next random Mod of a timed shuffle comes (OV-34). The time counts only while the game is there to be changed:
/// away from it, asleep or with the clock set back, nothing is due, and coming back starts the whole interval again, so what
/// was missed is never made up for. Only decides; the caller asks regularly with the time it is.
/// </summary>
public sealed class TimedShuffle
{
    /// <summary>The intervals offered, in minutes.</summary>
    public static IReadOnlyList<int> Choices { get; } = [5, 10, 15, 30, 60];

    /// <summary>The shortest interval taken from the settings file, in seconds.</summary>
    public const int ShortestSeconds = 5;

    // Longer than this between two questions: the computer slept or the app was held up.
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(30);
    private TimeSpan? _interval;
    private DateTimeOffset? _asked;

    /// <summary>An interval is set, also while paused.</summary>
    public bool IsOn => _interval is not null;

    /// <summary>The user paused it; only the user continues it.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>When the next one comes; null while off, paused or away from the game.</summary>
    public DateTimeOffset? Next { get; private set; }

    /// <summary>Sets the interval, or turns it off with null. The time starts again, and a pause ends.</summary>
    public void Set(int? seconds)
    {
        _interval = seconds is > 0 ? TimeSpan.FromSeconds(Math.Max(ShortestSeconds, seconds.Value)) : null;
        IsPaused = false;
        Next = null;
    }

    public void Pause()
    {
        IsPaused = IsOn;
        Next = null;
    }

    public void Resume() => IsPaused = false;

    /// <summary>A Mod was switched by hand: it stays for a whole interval.</summary>
    public void Restart() => Next = null;

    /// <summary>Whether a random Mod is due now. True once an interval; the next one is counted from now.</summary>
    /// <param name="present">The game is in front and may be changed.</param>
    /// <param name="busy">Something else is being changed or sent: what is due now is skipped, not kept for later.</param>
    public bool Ask(DateTimeOffset now, bool present, bool busy)
    {
        bool away = _asked is not { } asked || now < asked || now - asked > LongestPause;
        _asked = now;
        if (_interval is not { } interval || IsPaused || !present)
        {
            Next = null;
            return false;
        }
        if (away || Next is not { } next)
        {
            Next = now + interval;
            return false;
        }
        if (now < next) return false;
        Next = now + interval;
        return !busy;
    }
}
