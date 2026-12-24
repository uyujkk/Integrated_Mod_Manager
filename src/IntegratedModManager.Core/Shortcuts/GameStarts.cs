namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// Tells the starts of a game from looks at its running processes (OV-35). Each start is reported once, however often it is
/// looked at: a game that restarts itself while starting is still the same start, and one that ran before the first look
/// was not started now.
/// </summary>
public sealed class GameStarts
{
    // A launcher or a protection program may start the game's process again within this time.
    private static readonly TimeSpan OneStart = TimeSpan.FromMinutes(1);
    private readonly HashSet<(int Id, long Started)> _seen = [];
    private bool _looked;
    private DateTimeOffset? _last;

    /// <summary>Another game is watched from now on, or none was watched for a while.</summary>
    public void Reset()
    {
        _seen.Clear();
        _looked = false;
        _last = null;
    }

    /// <summary>Whether the game was started since the last look.</summary>
    /// <param name="running">The game's processes: the id with the time it was started, as ids are used again.</param>
    public bool Look(DateTimeOffset now, IReadOnlyCollection<(int Id, long Started)> running)
    {
        bool isNew = _looked && running.Any(process => !_seen.Contains(process));
        _looked = true;
        _seen.IntersectWith(running);
        _seen.UnionWith(running);
        if (!isNew || (_last is { } last && now >= last && now - last < OneStart)) return false;
        _last = now;
        return true;
    }
}
