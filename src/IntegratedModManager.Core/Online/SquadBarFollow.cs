namespace IntegratedModManager.Core.Online;

/// <summary>What a look at the squad bar came to.</summary>
public enum SquadSight
{
    /// <summary>No ring: a menu, a scene, or the bar is hidden, as outside of fights. The role is the last one known.</summary>
    NoBar,
    /// <summary>No ring, but the user switched to this one since, by the squad as it was last seen; told once.</summary>
    Switched,
    /// <summary>Seen, but not twice in a row yet, or not clearly enough to say who or that nobody knows.</summary>
    Unsure,
    /// <summary>The controlled character is known.</summary>
    Known,
    /// <summary>The controlled character has fallen.</summary>
    Fallen,
    /// <summary>The portrait stood there for a while and has no name yet.</summary>
    Unknown,
    /// <summary>The user said that this one is not to be asked about.</summary>
    Ignored
}

/// <param name="Place">The controlled place, 1 for the leftmost; without a bar the last one, 0 when none was seen yet.</param>
/// <param name="Role">Who it is, when known.</param>
/// <param name="Likeness">How much the portrait is the one kept.</param>
/// <param name="Portrait">The portrait to be named, when nobody knows it.</param>
public sealed record SquadLook(SquadSight Sight, int Place, string? Role = null, double Likeness = 0, byte[]? Portrait = null);

/// <summary>
/// Follows who is controlled in the squad bar from look to look: a character counts once two looks in a row agree, and a
/// portrait counts as unknown only after it stood there for a while. The game hides the bar outside of fights, so the squad is
/// remembered as last seen, and the key that switches to a place says who is controlled until the bar shows again.
/// Only decides, with the portraits the user named.
/// </summary>
public sealed class SquadBarFollow
{
    /// <summary>From this likeness on a portrait is the one kept, when it is this much ahead of the next character's.</summary>
    public const double Same = .7, Ahead = .06;

    // Less than this is another character's; between the two it may be a flash over the bar.
    private const double Another = .62;
    private static readonly TimeSpan Standing = TimeSpan.FromSeconds(1.2);
    // How long the ring may still be around the one before after the key was pressed.
    private static readonly TimeSpan Switching = TimeSpan.FromSeconds(.5);
    // The whole squad is read again after this, or when another one is controlled.
    private static readonly TimeSpan SquadSeenAgain = TimeSpan.FromSeconds(.8);
    private readonly object gate = new();
    private readonly string?[] squad = new string?[SquadBar.Places];
    // For the key that goes round the squad: the places that have somebody, also without a name. A portrait stays the same from
    // one second to the next, while an empty place shows the scene behind the bar, which is plain or changes.
    private readonly (byte[]? Portrait, int Stayed, bool Fallen)[] places = new (byte[]?, int, bool)[SquadBar.Places];
    private (int Place, DateTimeOffset At)? pressed;
    private (int Place, string? Role) controlled;
    private DateTimeOffset squadSeen;
    private string? candidate;
    private byte[]? unnamed;
    private DateTimeOffset since;

    /// <summary>Who is controlled as far as is known, also while the bar is hidden.</summary>
    public string? Controlled { get { lock (gate) return controlled.Role; } }

    /// <summary>The next look is not in a row with the last one.</summary>
    public void Reset() { lock (gate) Restart(); }

    /// <summary>Another repository, or following begins anew: the squad seen before no longer counts.</summary>
    public void Forget()
    {
        lock (gate)
        {
            Restart();
            Array.Clear(squad);
            Array.Clear(places);
            (pressed, controlled, squadSeen) = (null, default, default);
        }
    }

    /// <summary>The user pressed the key that switches to this place, 1 for the leftmost.</summary>
    public void Press(DateTimeOffset now, int place) { lock (gate) pressed = (place, now); }

    /// <summary>The user pressed the key that goes on to the next place, and from the last one to the first.</summary>
    public void PressNext(DateTimeOffset now)
    {
        lock (gate)
        {
            // Pressed twice between two looks: from where the first one leads.
            int from = pressed?.Place ?? controlled.Place;
            if (from == 0) return;
            bool[] present = [.. squad.Select((role, at) => role is not null || places[at].Stayed > 1 || at == from - 1)];
            int last = Array.LastIndexOf(present, true) + 1;
            // Only one seen so far: the others are there all the same, but nobody knows who.
            if (last < 2) last = squad.Length;
            for (int step = 1; step < last; step++)
            {
                int place = (from - 1 + step) % last;
                if (places[place].Fallen) continue;
                pressed = (place + 1, now);
                return;
            }
        }
    }

    /// <summary>The user named the portrait that stood at this place; without the bar it is told like a switch to it.</summary>
    public void Named(DateTimeOffset now, int place, string role)
    {
        lock (gate)
        {
            if (place < 1 || place > squad.Length) return;
            squad[place - 1] = role;
            if (pressed is null && controlled.Place == place) pressed = (place, now);
        }
    }

    public SquadLook Look(DateTimeOffset now, SquadBar bar, IReadOnlyDictionary<string, List<byte[]>> named, IReadOnlyList<byte[]> ignored)
    {
        lock (gate)
        {
            if (bar.Controlled is not { } place) return WithoutBar();
            SquadLook look = LookAt(now, bar, place, named, ignored);
            if (pressed is { } key && (key.Place == place + 1 || now - key.At > Switching)) pressed = null;
            if (look.Sight is SquadSight.Unsure) return look;
            (int Place, string? Role) current = (look.Place, look.Sight is SquadSight.Fallen ? squad[place] : look.Role);
            bool changed = controlled != current;
            controlled = current;
            // The others are read as well, but not at every look: they change only with the squad.
            if (look.Sight is SquadSight.Known or SquadSight.Ignored && (changed || now - squadSeen > SquadSeenAgain))
            {
                bool later = now - squadSeen > SquadSeenAgain;
                if (later) squadSeen = now;
                for (int at = 0; at < squad.Length; at++)
                {
                    // A fallen one is hidden behind its mark and keeps its place.
                    places[at].Fallen = bar.Fallen(at);
                    if (places[at].Fallen) continue;
                    squad[at] = at == place ? look.Role : Who(bar, at, named).Role;
                    if (!later) continue;
                    if (bar.Empty(at)) { places[at] = default; continue; }
                    bool same = places[at].Portrait is { } before && bar.Likeness(at, before) >= Same;
                    places[at] = (same ? places[at].Portrait : bar.Portrait(at), same ? Math.Min(places[at].Stayed + 1, 3) : Math.Max(places[at].Stayed - 1, 0), false);
                }
            }
            return look;
        }
    }

    private void Restart() => (candidate, unnamed) = (null, null);

    private SquadLook WithoutBar()
    {
        Restart();
        if (pressed is not { } key) return new(SquadSight.NoBar, controlled.Place, controlled.Role);
        pressed = null;
        controlled = (key.Place, squad[key.Place - 1]);
        return new(controlled.Role is null ? SquadSight.NoBar : SquadSight.Switched, controlled.Place, controlled.Role);
    }

    // Whose portrait stands at the place, or nobody's when it is none kept or two are about as alike; and how alike the best is.
    private static (string? Role, double Likeness) Who(SquadBar bar, int place, IReadOnlyDictionary<string, List<byte[]>> named)
    {
        (string Role, double Likeness)[] likeliest = [.. named.Where(pair => pair.Value.Count > 0)
            .Select(pair => (pair.Key, pair.Value.Max(portrait => bar.Likeness(place, portrait)))).OrderByDescending(pair => pair.Item2).Take(2)];
        if (likeliest.Length == 0) return (null, 0);
        bool clear = likeliest[0].Likeness >= Same && (likeliest.Length < 2 || likeliest[0].Likeness - likeliest[1].Likeness >= Ahead);
        return (clear ? likeliest[0].Role : null, likeliest[0].Likeness);
    }

    private SquadLook LookAt(DateTimeOffset now, SquadBar bar, int place, IReadOnlyDictionary<string, List<byte[]>> named, IReadOnlyList<byte[]> ignored)
    {
        if (bar.Fallen(place))
        {
            Restart();
            return new(SquadSight.Fallen, place + 1);
        }
        (string? known, double best) = Who(bar, place, named);
        double left = ignored.Count > 0 ? ignored.Max(portrait => bar.Likeness(place, portrait)) : 0;
        if (left >= Same && left > best)
        {
            Restart();
            return new(SquadSight.Ignored, place + 1);
        }
        if (known is { } role)
        {
            unnamed = null;
            bool again = role.Equals(candidate, StringComparison.OrdinalIgnoreCase);
            candidate = role;
            return new(again ? SquadSight.Known : SquadSight.Unsure, place + 1, role, best);
        }
        candidate = null;
        if (best >= Another || left >= Another)
        {
            unnamed = null;
            return new(SquadSight.Unsure, place + 1, null, best);
        }
        if (unnamed is null || bar.Likeness(place, unnamed) < Same)
        {
            (unnamed, since) = (bar.Portrait(place), now);
            return new(SquadSight.Unsure, place + 1, null, best);
        }
        return now - since < Standing ? new(SquadSight.Unsure, place + 1, null, best) : new(SquadSight.Unknown, place + 1, null, best, unnamed);
    }

    /// <summary>Keeps a portrait for a character, and no longer for any other; returns the others it was kept for.</summary>
    public static string[] Name(IDictionary<string, List<byte[]>> named, IList<byte[]> ignored, string role, byte[] portrait)
    {
        string[] others = Forget(named, ignored, portrait, except: role);
        if (!named.TryGetValue(role, out List<byte[]>? kept)) named[role] = kept = [];
        kept.RemoveAll(other => other.Length != SquadBar.PortraitBytes || SquadBar.Likeness(other, portrait) >= .95);
        kept.Add(portrait);
        if (kept.Count > CharacterImageMatcher.MaxReferencesPerCharacter) kept.RemoveAt(0);
        return others;
    }

    /// <summary>Keeps a portrait as one not to be asked about; returns the characters it was kept for.</summary>
    public static string[] Ignore(IDictionary<string, List<byte[]>> named, IList<byte[]> ignored, byte[] portrait)
    {
        string[] others = Forget(named, ignored, portrait, except: null);
        ignored.Add(portrait);
        return others;
    }

    private static string[] Forget(IDictionary<string, List<byte[]>> named, IList<byte[]> ignored, byte[] portrait, string? except)
    {
        for (int at = ignored.Count - 1; at >= 0; at--) if (SquadBar.Likeness(ignored[at], portrait) >= Same) ignored.RemoveAt(at);
        var others = new List<string>();
        foreach (string role in named.Keys.Where(key => !key.Equals(except, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            if (named[role].RemoveAll(other => SquadBar.Likeness(other, portrait) >= Same) == 0) continue;
            others.Add(role);
            if (named[role].Count == 0) named.Remove(role);
        }
        return [.. others];
    }
}
