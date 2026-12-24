namespace IntegratedModManager.Core.Shortcuts;

/// <summary>
/// One game refresh for all the changes made shortly after each other (OV-21): the game never reads the Mods while another
/// change is being made, and a change that fails or is cancelled asks for none. The caller waits after a change ended and
/// then takes the refresh, which only the ticket of the last change can.
/// </summary>
public sealed class GameRefreshQueue
{
    private int _running, _ticket;
    private bool _owed;

    /// <summary>A change is running, or its refresh is still to come.</summary>
    public bool IsOwed => _owed || _running > 0;

    /// <summary>A change begins; a refresh that is waiting waits for it as well.</summary>
    public void Begin()
    {
        _running++;
        _ticket++;
    }

    /// <summary>A change ended. Returns the ticket for the refresh now owed, or null when nothing changed or another change is running.</summary>
    public int? End(bool changed)
    {
        _running--;
        _owed |= changed;
        return _owed && _running == 0 ? _ticket : null;
    }

    /// <summary>No change began since; the refresh is still wanted.</summary>
    public bool IsCurrent(int ticket) => _owed && _running == 0 && ticket == _ticket;

    /// <summary>Takes the refresh, once; false when it is no longer this ticket's.</summary>
    public bool Take(int ticket)
    {
        if (!IsCurrent(ticket)) return false;
        _owed = false;
        return true;
    }

    /// <summary>The game was refreshed by hand, or another repository is shown: nothing is owed any more.</summary>
    public void Drop() => _owed = false;
}
