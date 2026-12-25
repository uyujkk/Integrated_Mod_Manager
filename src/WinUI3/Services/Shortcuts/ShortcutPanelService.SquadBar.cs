using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Shortcuts;

namespace ModFolderCopier.WinUI;

// Arknights: Endfield shows no names while playing, but a white ring around the controlled one of the squad's portraits. So a
// repository for it needs no region: the ring says where to look, and each portrait gets its name from the user once (SquadBar,
// SquadBarFollow). A character's own page has no squad bar, but its name, which is read as text. Outside of fights the game hides
// the bar: then the squad is known as it was last seen, and the game's own keys say who comes next: F1 to F4 for a place, Q for the one after.
internal sealed partial class ShortcutPanelService
{
    private readonly SquadBarFollow _squadBar = new();
    // Counts the names given: a look that began before the last one does not ask again.
    private int _portraitsNamed;
    // The keys that switch in the game, F1 to F4 and Q; their presses, while the game is in front; and that a look at them is
    // under way.
    private static readonly uint[] SquadKeys = [0x70, 0x71, 0x72, 0x73, 0x51];
    private readonly KeyPresses[] _squadKeyPresses = [.. SquadKeys.Select(_ => new KeyPresses())];
    private bool _squadKeysWatched;
    private int _lookingAtSquadKeys;
    // The game hides the pointer in the field, as was seen with the bar at several looks in a row: while it shows, a key is for a
    // menu or a text. And how many looks in a row said otherwise.
    private volatile bool _pointerHiddenInField;
    private int _pointerLooks;
    private const int PointerLooksToBelieve = 8;
    // The bar was hidden at the last look, and until when one of the keys makes it worth looking often (Environment.TickCount64).
    private bool _squadBarHidden;
    private long _squadKeyRecent;
    // When a character's page is looked for again; reading text costs far more than looking for the bar.
    private long _nextPageRead;
    // Until when a character's page counts as open: there Q and the others turn its pages.
    private long _pageOpenUntil;

    private bool CanFollowSquadBar => _services.OnlineSource.IsEndfield(_services.Repositories.Selected);

    private bool FollowsSquadBar => CanFollowSquadBar && _characterProfile.SquadBar != false;

    // On the timer's thread, about 30 times a second: whether one of the keys was pressed in the game. They are only read, never
    // kept from it.
    private void WatchSquadKeys()
    {
        if (Interlocked.Exchange(ref _lookingAtSquadKeys, 1) != 0) return;
        try
        {
            bool watched = _squadKeysWatched;
            _squadKeysWatched = _shortcuts.FollowsSquadBar && _shortcuts.SelectedTarget is ShortcutTarget target && ShortcutInputService.ForegroundWindow == target.Handle;
            if (!_squadKeysWatched) return;
            for (int index = 0; index < SquadKeys.Length; index++)
            {
                (bool down, bool since) = ShortcutInputService.KeyPressed(SquadKeys[index]);
                // Held already when the game came forward, or together with Alt or Ctrl: no switch in the game.
                bool press = _squadKeyPresses[index].Look(Environment.TickCount64, down, since, watched)
                    && !ShortcutInputService.IsKeyDown(0x11) && !ShortcutInputService.IsKeyDown(0x12);
                if (!press || (_pointerHiddenInField && !WheelPointer.IsHidden) || Environment.TickCount64 < Volatile.Read(ref _pageOpenUntil)) continue;
                if (index < SquadBar.Places) _squadBar.Press(DateTimeOffset.Now, index + 1);
                else _squadBar.PressNext(DateTimeOffset.Now);
                Volatile.Write(ref _squadKeyRecent, Environment.TickCount64 + 1500);
                Volatile.Write(ref _nextCharacterLook, 0);
            }
        }
        finally { Volatile.Write(ref _lookingAtSquadKeys, 0); }
    }

    // The part of the game's picture that is looked at first: the squad bar, or the region the user drew.
    private CharacterScreenRegion? FollowedRegion(ShortcutTarget target)
        => !FollowsSquadBar ? _characterProfile.Region
            : CharacterScreenCapture.ClientScreenRect(target.Handle) is { Width: > 0, Height: > 0 } client ? SquadBar.Area(client.Width, client.Height) : null;

    // The page's choice between the two; the portraits and the region are both kept.
    private void SetFollowsSquadBar(bool follows)
    {
        if (!CanFollowSquadBar || FollowsSquadBar == follows) return;
        _characterProfile.SquadBar = follows;
        PauseFollow();
        _shortcuts.UnnamedCharacter = null;
        try
        {
            SaveCharacterFollowProfile();
            _shortcuts.CharacterFollowStatus = follows ? T("SquadBar.Hint") : T("CharacterFollow.NotConfiguredReferencesRemainLocal");
        }
        catch (Exception ex) { _shortcuts.CharacterFollowStatus = ex.Message; }
        UpdateCharacterFollowSummary();
        ResumeFollow(keepMessage: true);
    }

    // Who the ring is around, and what to show; nobody until the portrait is known in two looks. And who is in the field, which
    // is not the character whose page is open.
    private async Task<(string? Role, string Status, string? InField)> ReadSquadBarAsync(CharacterFrame frame, ShortcutTarget target)
    {
        // Copies: a portrait may be named while this look goes on.
        int before = _portraitsNamed;
        Dictionary<string, List<byte[]>> named = _characterProfile.Portraits.ToDictionary(pair => pair.Key, pair => pair.Value.ToList(), StringComparer.OrdinalIgnoreCase);
        byte[][] ignored = [.. _characterProfile.IgnoredPortraits];
        SquadLook look = await Task.Run(() => _squadBar.Look(DateTimeOffset.Now, SquadBar.Read(frame.Bgra, frame.Width, frame.Height), named, ignored));
        if (before != _portraitsNamed) return (null, _shortcuts.CharacterFollowStatus, null);
        _squadBarHidden = look.Sight is SquadSight.NoBar or SquadSight.Switched;
        if (!_squadBarHidden)
        {
            // Whatever page was open is closed by now.
            Volatile.Write(ref _pageOpenUntil, 0);
            _pointerLooks = WheelPointer.IsHidden == _pointerHiddenInField ? 0 : _pointerLooks + 1;
            if (_pointerLooks >= PointerLooksToBelieve) (_pointerHiddenInField, _pointerLooks) = (!_pointerHiddenInField, 0);
        }
        if (look.Sight is SquadSight.NoBar)
        {
            (string? written, string? reading) = await ReadCharacterPageAsync(target);
            return (written, reading ?? (look.Role is { } last ? T("SquadBar.Hidden", last) : look.Place > 0 ? T("SquadBar.HiddenUnknown", look.Place) : T("SquadBar.NoBar")), look.Role);
        }
        _nameConfirmation.Reset();
        if (look.Sight is SquadSight.Switched) return (look.Role, T("SquadBar.Hidden", look.Role), look.Role);
        if (look.Sight is SquadSight.Unknown && look.Portrait is { } portrait)
        {
            // The same one stays as it is: the buttons under it may be about to be clicked.
            if (!ReferenceEquals(_shortcuts.UnnamedCharacter?.Portrait, portrait))
            {
                CharacterFrame head = Cut(frame, SquadBar.Head(look.Place - 1));
                _shortcuts.UnnamedCharacter = new(portrait, head.Bgra, head.Width, head.Height, look.Place);
            }
        }
        // In a menu or for a moment not seen, the question stays: naming the portrait needs no look at the game.
        else if (look.Sight is SquadSight.Known or SquadSight.Ignored) _shortcuts.UnnamedCharacter = null;
        string? known = look.Sight is SquadSight.Known ? look.Role : null;
        return (known, look.Sight switch
        {
            SquadSight.Fallen => T("SquadBar.Fallen", look.Place),
            SquadSight.Unknown => T("SquadBar.Unknown", look.Place),
            SquadSight.Ignored => T("SquadBar.Ignored", look.Place),
            _ => look.Role is { } role ? T("CharacterFollow.CurrentCharacter", role, look.Likeness) : T("SquadBar.Looking", look.Place)
        }, known);
    }

    // The name on a character's own page, where it stands or where the user drew the region; nothing to say while there is none.
    private async Task<(string? Role, string? Status)> ReadCharacterPageAsync(ShortcutTarget target)
    {
        // Hidden for a long time while running about, the bar must not cost the game more than while it shows.
        if (Environment.TickCount64 < _nextPageRead) return (null, null);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        CharacterScreenRegion region = _characterProfile.Region is { IsValid: true } drawn ? drawn : SquadBar.NameArea;
        if (!CharacterTextReader.IsAvailable || CoveredByOverlay(target, region))
        {
            _nameConfirmation.Reset();
            return (null, null);
        }
        CharacterFrame frame = await Task.Run(() => CharacterScreenCapture.CaptureRegion(target, region, _services.Language.Current));
        byte[] feature = CharacterImageMatcher.Extract(frame.Bgra, frame.Width, frame.Height, WholeArea);
        if (!CharacterImageMatcher.HasDetail(feature))
        {
            _nameConfirmation.Reset();
            return (null, null);
        }
        (string? role, string? status) = await ReadCharacterNameAsync(frame, feature);
        bool named = role is not null || _nameConfirmation.Waiting;
        if (named) Volatile.Write(ref _pageOpenUntil, Environment.TickCount64 + 1200);
        else _nextPageRead = Environment.TickCount64 + Math.Clamp(15 * watch.ElapsedMilliseconds, 1000, 3000);
        // What else stands there in a menu is no use to tell.
        return (role, named ? status : null);
    }

    // Our own panel is never matched as if it were the game.
    private bool CoveredByOverlay(ShortcutTarget target, CharacterScreenRegion region)
        => _shortcuts.OverlayVisible && _overlay.Window is not null
            && CharacterScreenCapture.OverlapsRegion(WinRT.Interop.WindowNative.GetWindowHandle(_overlay.Window), target, region);

    /// <summary>The characters a portrait can be named as: those with an enabled Mod first, as they are likely in the squad.</summary>
    private IReadOnlyList<(string Role, bool Enabled)> CharactersToName()
        => [.. _shortcuts.ModOptions.GroupBy(RoleOf, StringComparer.OrdinalIgnoreCase).Where(group => group.Key.Length > 0)
            .Select(group => (Role: group.Key, Enabled: group.Any(IsShortcutModDeployed)))
            .OrderByDescending(item => item.Enabled).ThenBy(item => item.Role, StringComparer.CurrentCultureIgnoreCase)];

    // The user said who the portrait is, or with null that it is not to be asked about.
    private void NameCharacter(UnnamedCharacter unnamed, string? role)
    {
        if (ReferenceEquals(_shortcuts.UnnamedCharacter, unnamed)) _shortcuts.UnnamedCharacter = null;
        _portraitsNamed++;
        if (role is null) SquadBarFollow.Ignore(_characterProfile.Portraits, _characterProfile.IgnoredPortraits, unnamed.Portrait);
        else
        {
            SquadBarFollow.Name(_characterProfile.Portraits, _characterProfile.IgnoredPortraits, role, unnamed.Portrait);
            // The fight may be over by now, and the bar gone.
            _squadBar.Named(DateTimeOffset.Now, unnamed.Place, role);
        }
        try
        {
            SaveCharacterFollowProfile();
            _shortcuts.CharacterFollowStatus = role is null ? T("SquadBar.Ignored", unnamed.Place) : T("SquadBar.Remembered", role);
        }
        catch (Exception ex) { _shortcuts.CharacterFollowStatus = ex.Message; }
        UpdateCharacterFollowSummary();
    }

    // "Remember this character": the portrait in the ring belongs to the chosen Mod's character, also when it had another name before.
    private string RememberPortrait(CharacterFrame frame, string role)
    {
        SquadBar bar = SquadBar.Read(frame.Bgra, frame.Width, frame.Height);
        if (bar.Controlled is not { } place) throw new InvalidOperationException(T("SquadBar.NoBar"));
        if (bar.Fallen(place)) throw new InvalidOperationException(T("SquadBar.Fallen", place + 1));
        string[] others = SquadBarFollow.Name(_characterProfile.Portraits, _characterProfile.IgnoredPortraits, role, bar.Portrait(place));
        _shortcuts.UnnamedCharacter = null;
        _portraitsNamed++;
        SaveCharacterFollowProfile();
        return others.Length > 0 ? T("SquadBar.RememberedInstead", role, string.Join(", ", others)) : T("SquadBar.Remembered", role);
    }
}
