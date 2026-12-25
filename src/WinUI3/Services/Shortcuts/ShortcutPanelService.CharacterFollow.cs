using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Repository;
using IntegratedModManager.Core.Shortcuts;
using Path = System.IO.Path;

namespace ModFolderCopier.WinUI;

internal sealed partial class ShortcutPanelService
{
    private readonly CharacterImageMatcher _characterMatcher = new();
    private CharacterFollowProfile _characterProfile = new();
    private string? _characterProfilePath;
    // Why the repository's reference file could not be read; while set, nothing is saved over it (external review P2-20).
    private string? _characterProfileUnread;
    private System.Threading.Timer? _characterFollowTimer;
    private bool _characterCaptureBusy;
    // Following looks at the game right now. That changes nothing, so it keeps neither a hotkey nor a random Mod waiting.
    private bool _lookingAtCharacter;
    // When the next look is due (Environment.TickCount64), and since when only blank pictures came.
    private long _nextCharacterLook;
    private long? _blankSince;
    // The picture last read as text and what it said: one that did not change is not read again.
    private (byte[] Feature, int Catalogs, CharacterNameMatch? Match, string Text)? _lastRead;
    private bool _characterAutoSelecting;
    private readonly Dictionary<string, string> _characterPreferredMods = new(StringComparer.OrdinalIgnoreCase);
    // Recognition by name: the text in the region, read by Windows, against each character's folder and catalog names.
    private readonly CharacterTextReader _characterText = new();
    private readonly CharacterConfirmation _nameConfirmation = new();
    // The region has shown a character's name since it was chosen: the name decides, a picture only while there is none.
    private bool _regionShowsNames;
    // Which character is shown while following, and whether the user locked it (OV-07).
    private readonly CharacterFollowView _followView = new();
    // The character whose Mod was the first of several, nothing telling which; until the user chooses one.
    private string? _followGuessed;
    private Dictionary<string, IReadOnlyList<string>>? _characterNames;
    // What the names were built from (the Mod list, the repository's avatar bindings, the catalog loads so far):
    // when it changes, the names are built again, so a catalog that arrives later or a new binding counts at once.
    private string? _characterNamesSource;
    private int _characterCatalogLoads;

    // Character follow runs once the Shortcuts page or the overlay was used; the page shows its switch and state.
    private void StartCharacterFollow()
    {
        if (_characterFollowTimer is not null) return;
        _services.CharacterCatalog.Loaded += (_, _) => Interlocked.Increment(ref _characterCatalogLoads);
        _shortcuts.CharacterFollowStatus = T("CharacterFollow.NotConfiguredReferencesRemainLocal");
        UpdateCharacterFollowSummary();
        // Off, or before the next look is due, nothing reaches the window's thread.
        _characterFollowTimer = new System.Threading.Timer(_ =>
        {
            if (!_shortcuts.CharacterFollowEnabled) return;
            WatchSquadKeys();
            if (Environment.TickCount64 >= Volatile.Read(ref _nextCharacterLook)) _dispatcher.TryEnqueue(() => _ = ObserveCharacterAsync());
        }, null, 100, 30);
    }

    // The pause after a look, in milliseconds: several times what the look itself took, so that a slow screen copy or text
    // recognition does not take the game's time, and shorter while it is not settled who is in the field. Three looks at a
    // region that agree are never less than half a second.
    private static long PauseAfterLook(long took, bool settled, bool squadBar)
        => (settled, squadBar) switch
        {
            (true, true) => Math.Clamp(20 * took, 100, 400),
            (false, true) => Math.Clamp(8 * took, 100, 250),
            (true, false) => Math.Clamp(12 * took, 250, 600),
            _ => Math.Clamp(4 * took, 250, 400)
        };

    // The switch: turning it on needs a region and references, else it turns itself back off.
    private void OnCharacterFollowToggled()
    {
        _characterMatcher.Reset();
        _nameConfirmation.Reset();
        _squadBar.Forget();
        (_blankSince, _lastRead, _nextPageRead) = (null, null, 0);
        Volatile.Write(ref _nextCharacterLook, 0);
        if (!_shortcuts.CharacterFollowEnabled) _shortcuts.UnnamedCharacter = null;
        if (_shortcuts.CharacterFollowEnabled && !CharacterFollowReady)
        {
            PauseFollow();
            _shortcuts.CharacterFollowStatus = T("CharacterFollow.SelectARegionAndSaveReferences");
            return;
        }
        RememberFollowing(_shortcuts.CharacterFollowEnabled);
        ResetFollowView();
        // Off, the display duplication is given back (the system allows only four at a time).
        if (!_shortcuts.CharacterFollowEnabled) DesktopDuplicationCapture.Shared.Release();
        _shortcuts.CharacterFollowStatus = _shortcuts.CharacterFollowEnabled
            ? T("CharacterFollow.WaitingForForegroundGameSwitchesAfter")
            : T("CharacterFollow.AutomaticFollowingPaused");
        UpdateCharacterFollowSummary();
    }

    private void ResetFollowView()
    {
        _followView.Reset();
        _followGuessed = null;
        _shortcuts.CharacterFollowLocked = false;
    }

    // A Mod chosen by hand while following: one of the character in the field is remembered for it, one of another
    // character locks the view there, as the next look at the game would leave it again (OV-07).
    private void OnModChosenWhileFollowing(string role)
    {
        _followGuessed = null;
        if (!_shortcuts.CharacterFollowEnabled) return;
        _followView.Choose(role);
        _shortcuts.CharacterFollowLocked = _followView.Locked;
        if (_followView.Locked) _shortcuts.CharacterFollowStatus = LockedStatus(role);
    }

    // The lock on the overlay and the Shortcuts page. Unlocked, the view goes to the character in the field at once.
    private void OnCharacterFollowLockToggled()
    {
        bool locked = _shortcuts.CharacterFollowLocked;
        if (locked && !_shortcuts.CharacterFollowEnabled) { _shortcuts.CharacterFollowLocked = false; return; }
        if (_followView.Locked == locked) return;
        string? shown = SelectedShortcutRole();
        string? target = _followView.SetLocked(locked, shown);
        _shortcuts.CharacterFollowStatus = locked && shown is not null ? LockedStatus(shown)
            : T("CharacterFollow.WaitingForForegroundGameSwitchesAfter");
        if (target is not null) ShowFollowedCharacter(target);
    }

    private string LockedStatus(string shown)
        => _followView.Recognized is { } field && !field.Equals(shown, StringComparison.OrdinalIgnoreCase)
            ? T("CharacterFollow.LockedWhile", shown, field) : T("CharacterFollow.LockedOn", shown);

    // Shows a Mod of the character, so the gallery, the slots and the keys all change together. Only what is shown
    // changes: nothing is enabled and no key is sent.
    private void ShowFollowedCharacter(string role)
    {
        ShortcutModOption[] mods = _shortcuts.ModOptions.Where(option => RoleOf(option).Equals(role, StringComparison.OrdinalIgnoreCase)).ToArray();
        string? preferred = _characterPreferredMods.TryGetValue(role, out string? path)
            ? mods.FirstOrDefault(option => string.Equals(option.Path, path, StringComparison.OrdinalIgnoreCase))?.Label : null;
        string[] recent = OverlayRecents.Of(_shortcuts.OverlayRecents, _services.Repositories.Selected?.Id).Select(use => use.ModPath).ToArray();
        (int index, bool guessed) = CharacterFollowView.ModFor([.. mods.Select(option => option.Label)],
            label => mods.Any(option => option.Label == label && IsShortcutModDeployed(option)), preferred, recent);
        if (index < 0) return;
        _followGuessed = guessed ? role : null;
        _characterAutoSelecting = true;
        try { _shortcuts.SelectedMod = mods[index]; }
        finally { _characterAutoSelecting = false; }
        if (guessed) _shortcuts.CharacterFollowStatus = GuessedStatus(role);
    }

    private string GuessedStatus(string role)
        => T("CharacterFollow.ShowingOneOfSeveral", role, Path.GetFileName(Path.TrimEndingDirectorySeparator(_shortcuts.SelectedMod?.Path ?? string.Empty)));

    // The one line shown on the folded row.
    private void UpdateCharacterFollowSummary()
    {
        _shortcuts.CanFollowSquadBar = CanFollowSquadBar;
        _shortcuts.FollowsSquadBar = FollowsSquadBar;
        _shortcuts.CharacterFollowSummary = _shortcuts.CharacterFollowEnabled
            ? T("CharacterFollow.SummaryFollowing")
            : FollowsSquadBar ? T("SquadBar.Summary", _characterProfile.Portraits.Count)
            : !CharacterFollowReady ? T("CharacterFollow.SummaryNotSetUp")
            : _characterProfile.References.Count > 0 ? T("CharacterFollow.SummaryReady", _characterProfile.References.Count)
            : T("CharacterFollow.SummaryReadyByName");
    }

    /// <summary>
    /// The squad bar, or a region and a way to tell characters apart in it: saved references, or names Windows can read.
    /// </summary>
    internal bool CharacterFollowReady => FollowsSquadBar || (_characterProfile.Region?.IsValid == true
        && (_characterProfile.References.Count > 0 || CharacterTextReader.IsAvailable));

    private string? SelectedShortcutRole() => _shortcuts.SelectedMod is ShortcutModOption mod ? RoleOf(mod) : null;

    // The character a Mod belongs to: the first folder of its label.
    private static string RoleOf(ShortcutModOption mod) => mod.Label.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];

    private void LoadCharacterFollowProfile(string repository)
    {
        if (_characterFollowTimer is null) return;
        string path = CharacterFollowProfilePath(repository);
        CharacterFollowProfile profile = new();
        string? unread = null;
        try
        {
            // Read and written with one limit; a file that cannot be read is kept, not replaced by the next save
            // (external review P2-20).
            if (CharacterFollowProfileFile.Read(path) is { } text)
                profile = JsonSerializer.Deserialize<CharacterFollowProfile>(text) ?? new();
            profile.Normalize();
        }
        catch (Exception ex)
        {
            unread = ex is CharacterFollowProfileTooLargeException tooLarge
                ? T("CharacterFollow.ProfileTooLarge", tooLarge.Path, tooLarge.Limit / 1024 / 1024)
                : T("CharacterFollow.ProfileNotRead", path, ex.Message);
            profile = new();
        }
        // The same repository is read again whenever the Shortcuts page opens. That is no reason to stop following, unless its
        // characters are others now, as after renaming one.
        bool again = path == _characterProfilePath && unread is null && _characterProfileUnread is null && profile.HasCharactersOf(_characterProfile);
        if (!again)
        {
            PauseFollow();
            ResetFollowView();
            _characterMatcher.Reset();
            _nameConfirmation.Reset();
            _squadBar.Forget();
            _regionShowsNames = false;
            _shortcuts.UnnamedCharacter = null;
        }
        _characterNames = null;
        (_characterProfile, _characterProfilePath, _characterProfileUnread) = (profile, path, unread);
        _characterPreferredMods.Clear();
        foreach (var pair in profile.PreferredMods) _characterPreferredMods[pair.Key] = pair.Value;
        if (!again)
            _shortcuts.CharacterFollowStatus = unread ?? (FollowsSquadBar ? T("SquadBar.Hint")
                : T("CharacterFollow.LoadedCharacterReferencesAutoFollowStarts", profile.References.Count));
        UpdateCharacterFollowSummary();
        if (!again) ResumeFollow();
    }

    // The manager stops following for a moment itself, to take a picture or to read another repository's settings. That is not the
    // user's choice, which is kept with the repository and goes on afterwards and the next time the manager runs.
    private bool _followPaused;

    private void PauseFollow() => SwitchFollow(false);

    private void SwitchFollow(bool on)
    {
        bool before = _followPaused;
        _followPaused = true;
        try { _shortcuts.CharacterFollowEnabled = on; }
        finally { _followPaused = before; }
    }

    // Goes on when the user had it on. A message said meanwhile stays for a few seconds instead of giving way to the next look.
    private void ResumeFollow(bool keepMessage = false)
    {
        if (_services.IsClosing || !_characterProfile.Following || _shortcuts.CharacterFollowEnabled || !CharacterFollowReady) return;
        string message = _shortcuts.CharacterFollowStatus;
        SwitchFollow(true);
        if (!keepMessage) return;
        _shortcuts.CharacterFollowStatus = message;
        Volatile.Write(ref _nextCharacterLook, Environment.TickCount64 + 5000);
    }

    private void RememberFollowing(bool on)
    {
        if (_followPaused || _characterProfile.Following == on || _characterProfilePath is null || _characterProfileUnread is not null) return;
        _characterProfile.Following = on;
        try { SaveCharacterFollowProfile(); }
        catch (Exception ex) { _log("Remember whether characters are recognised", ex); }
    }

    private void SaveCharacterFollowProfile()
    {
        if (_characterProfilePath is null) throw new InvalidOperationException(T("Common.SelectARepositoryFirst"));
        // A file that could not be read is never replaced by what this session holds, which lacks its references.
        if (_characterProfileUnread is not null) throw new InvalidOperationException(_characterProfileUnread);
        _characterProfile.PreferredMods = new(_characterPreferredMods, StringComparer.OrdinalIgnoreCase);
        try
        {
            CharacterFollowProfileFile.Write(_characterProfilePath, JsonSerializer.Serialize(_characterProfile));
        }
        catch (CharacterFollowProfileTooLargeException tooLarge)
        {
            throw new InvalidOperationException(T("CharacterFollow.ProfileWouldBeTooLarge", tooLarge.Limit / 1024 / 1024), tooLarge);
        }
        UpdateCharacterFollowSummary();
    }

    private async Task<CharacterFrame> CaptureCharacterReferenceAsync(CharacterScreenRegion? region = null)
    {
        if (_shortcuts.SelectedTarget is not ShortcutTarget target) throw new InvalidOperationException(T("CharacterFollow.SelectAGameWindow"));
        _overlay.Window?.AppWindow.Hide();
        if (!ShortcutInputService.FocusTarget(target)) throw new InvalidOperationException(T("CharacterFollow.CouldNotFocusTheGameWindow"));
        await Task.Delay(300);
        return await Task.Run(() => region is null
            ? CharacterScreenCapture.Capture(target, _services.Language.Current)
            : CharacterScreenCapture.CaptureRegion(target, region, _services.Language.Current));
    }

    // The references the matcher compares with: every character's, read-only.
    private IReadOnlyDictionary<string, IReadOnlyList<byte[]>> CharacterReferences()
        => _characterProfile.References.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<byte[]>)pair.Value, StringComparer.OrdinalIgnoreCase);

    private async Task SelectCharacterRegionAsync()
    {
        if (_characterCaptureBusy) return;
        _characterCaptureBusy = true;
        PauseFollow();
        try
        {
            while (_lookingAtCharacter) await Task.Delay(20);
            CharacterFrame frame = await CaptureCharacterReferenceAsync();
            if (_services.IsClosing) return;
            _activate();
            if (await CharacterRegionDialog.ChooseAsync(_services, frame.Bgra, frame.Width, frame.Height) is { } chosen)
            {
                _characterProfile.Region = chosen;
                // Different geometry invalidates all old references.
                _characterProfile.Templates.Clear();
                _characterProfile.References.Clear();
                _regionShowsNames = false;
                SaveCharacterFollowProfile();
                // Said at once whether the region will do by itself: a name that can be read needs no references.
                (CharacterNameMatch? named, _) = await FindCharacterNameAsync(Cut(frame, chosen));
                if (_services.IsClosing) return;
                _shortcuts.CharacterFollowStatus = named is null ? T("CharacterFollow.RegionSavedSaveReferencesForEach")
                    : T("CharacterFollow.RegionSavedReadsName", named.Name);
            }
        }
        catch (Exception ex) { if (!_services.IsClosing) _shortcuts.CharacterFollowStatus = ex.Message; }
        finally
        {
            _characterCaptureBusy = false;
            if (!_services.IsClosing && _shortcuts.OverlayVisible) _overlay.Window?.ShowPanel();
            ResumeFollow(keepMessage: true);
        }
    }

    // Adds what the game shows now as one more reference of the selected Mod's character (the newest six are kept).
    // From the overlay the main window stays behind and following starts, since teaching it there means using it.
    private async Task SaveCharacterReferenceAsync(bool fromOverlay = false)
    {
        if (_characterCaptureBusy) return;
        _characterCaptureBusy = true;
        PauseFollow();
        bool saved = false;
        try
        {
            string role = SelectedShortcutRole() ?? throw new InvalidOperationException(T("CharacterFollow.SelectAModForThisCharacter"));
            bool squadBar = FollowsSquadBar;
            CharacterScreenRegion region = (squadBar && _shortcuts.SelectedTarget is ShortcutTarget game ? FollowedRegion(game) : _characterProfile.Region)
                ?? throw new InvalidOperationException(squadBar ? T("CharacterFollow.SelectAGameWindow") : T("CharacterFollow.SelectAHUDRegionFirst"));
            while (_lookingAtCharacter) await Task.Delay(20);
            CharacterFrame frame = await CaptureCharacterReferenceAsync(region);
            if (_services.IsClosing) return;
            if (squadBar)
            {
                // Recognition goes on in any case: what was in the way may be gone at the next look.
                saved = true;
                string remembered = RememberPortrait(frame, role);
                if (_shortcuts.SelectedMod is ShortcutModOption portrayed) _characterPreferredMods[role] = portrayed.Path;
                if (!fromOverlay) _activate();
                _shortcuts.CharacterFollowStatus = remembered;
                return;
            }
            byte[] feature = CharacterImageMatcher.Extract(frame.Bgra, frame.Width, frame.Height, WholeArea);
            if (!CharacterImageMatcher.HasDetail(feature)) throw new InvalidOperationException(T("CharacterFollow.TheRegionIsTooUniformOr"));
            // The picture is kept for the chosen Mod's character. When the game shows another one's name, it would be kept for
            // the wrong one; the name is enough to follow that one anyway.
            (CharacterNameMatch? named, _) = await FindCharacterNameAsync(frame);
            if (_services.IsClosing) return;
            if (named is { Exact: true } && !named.Role.Equals(role, StringComparison.OrdinalIgnoreCase))
            {
                saved = true;
                throw new InvalidOperationException(T("CharacterFollow.RememberShowsAnother", named.Name, role));
            }
            // Kept for another character before: two with the same picture are never told apart, and this choice is the newer one.
            string[] movedFrom = CharacterImageMatcher.RemoveFromOthers(_characterProfile.References, role, feature);
            foreach (string other in movedFrom)
            {
                if (_characterProfile.References.TryGetValue(other, out List<byte[]>? left)) _characterProfile.Templates[other] = left[^1];
                else _characterProfile.Templates.Remove(other);
            }
            _characterProfile.References[role] = CharacterImageMatcher.AddReference(_characterProfile.References.GetValueOrDefault(role), feature);
            // Still written for older versions, which read one reference per character.
            _characterProfile.Templates[role] = feature;
            if (_shortcuts.SelectedMod is ShortcutModOption selected) _characterPreferredMods[role] = selected.Path;
            SaveCharacterFollowProfile();
            saved = true;
            if (!fromOverlay) _activate();
            _shortcuts.CharacterFollowStatus = movedFrom.Length > 0 ? T("CharacterFollow.SavedReferenceMoved", role, string.Join(", ", movedFrom))
                : T("CharacterFollow.SavedReferenceForCount", role, _characterProfile.References[role].Count, _characterProfile.References.Count);
        }
        catch (Exception ex) { if (!_services.IsClosing) _shortcuts.CharacterFollowStatus = ex.Message; }
        finally
        {
            _characterCaptureBusy = false;
            if (!_services.IsClosing && _shortcuts.OverlayVisible) _overlay.Window?.ShowPanel();
            _characterMatcher.Reset();
            if (saved && fromOverlay && !_services.IsClosing) _shortcuts.CharacterFollowEnabled = true;
            else ResumeFollow(keepMessage: true);
        }
    }

    // The name in the picture and the text read: first as it is, then, without a name in it, its light text cut out piece by
    // piece. That reads what the scene behind a HUD hides, and names of a single character.
    private async Task<(CharacterNameMatch? Match, string Text)> FindCharacterNameAsync(CharacterFrame frame)
    {
        if (!CharacterTextReader.IsAvailable) return (null, string.Empty);
        IReadOnlyDictionary<string, IReadOnlyList<string>> names = await CharacterNamesAsync();
        if (names.Count == 0) return (null, string.Empty);
        IEnumerable<string> all = names.Values.SelectMany(list => list);
        bool chinese = all.Any(IsChineseName), latin = all.Any(name => name.All(character => character < 128));
        string text = await _characterText.ReadAsync(frame, chinese, latin);
        if (CharacterNameReader.Find(text, names) is { } whole) return (whole, text);
        IReadOnlyList<HudTextPiece> pieces = await Task.Run(() => HudTextFinder.Find(frame.Bgra, frame.Width, frame.Height));
        string read = text;
        foreach (HudTextPiece piece in pieces)
            read += "\n" + await _characterText.ReadAsync(new(piece.Width, piece.Height, piece.Bgra), chinese, latin);
        return (CharacterNameReader.Find(read, names), text);
    }

    private static bool IsChineseName(string name) => name.Any(character => character >= '\u2E80');

    private static CharacterFrame Cut(CharacterFrame frame, CharacterScreenRegion region)
    {
        int left = Math.Clamp((int)(region.X * frame.Width), 0, frame.Width - 1), top = Math.Clamp((int)(region.Y * frame.Height), 0, frame.Height - 1);
        int width = Math.Clamp((int)(region.Width * frame.Width), 1, frame.Width - left), height = Math.Clamp((int)(region.Height * frame.Height), 1, frame.Height - top);
        var cut = new byte[width * height * 4];
        for (int y = 0; y < height; y++) Buffer.BlockCopy(frame.Bgra, ((top + y) * frame.Width + left) * 4, cut, y * width * 4, width * 4);
        return new(width, height, cut);
    }

    // The character whose name the region shows, once read the same three times; and what to show meanwhile
    // (null keeps the picture matcher's status).
    private async Task<(string? Role, string? Status)> ReadCharacterNameAsync(CharacterFrame frame, byte[] feature)
    {
        // The same picture says the same: reading it is by far the slowest part of a look.
        int catalogs = Volatile.Read(ref _characterCatalogLoads);
        if (_lastRead is not { } last || last.Catalogs != catalogs || !CharacterImageMatcher.IsStill(last.Feature, feature))
        {
            (CharacterNameMatch? found, string read) = await FindCharacterNameAsync(frame);
            _lastRead = last = (feature, catalogs, found, read);
        }
        (_, _, CharacterNameMatch? match, string text) = last;
        if (match is not null) _regionShowsNames = true;
        // Chinese names, but Windows cannot read Chinese here: say what to install rather than what was misread.
        bool chineseMissing = !_characterText.CanReadChinese && (await CharacterNamesAsync()).Values.Any(list => list.Any(IsChineseName));
        string? role = _nameConfirmation.Observe(match?.Role);
        string shown = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (shown.Length > 24) shown = shown[..24] + "…";
        string? status = role is not null ? T("CharacterFollow.CurrentCharacterByName", role, match!.Name)
            : match is not null ? T("CharacterFollow.ReadingName", match.Name)
            : chineseMissing ? T("CharacterFollow.InstallChineseTextRecognition")
            : shown.Length > 0 ? T("CharacterFollow.ReadTextWithoutName", shown)
            : _characterProfile.References.Count == 0 ? T("CharacterFollow.NoTextInRegion")
            : null;
        return (role, status);
    }

    // Each character's names: its folder's, and the catalog's (names in both languages and aliases) for the character
    // the folder is, as the workspace avatars match it. Read again when the repository's Mods are.
    private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CharacterNamesAsync()
    {
        WorkspaceRepository? selected = _services.Repositories.Selected;
        object? options = _shortcuts.ModOptions;
        string source = string.Join("|", System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(options ?? string.Empty), selected?.Id,
            Volatile.Read(ref _characterCatalogLoads),
            string.Join(",", (selected?.CharacterAvatarBindings ?? []).OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => pair.Key + "=" + pair.Value)));
        if (_characterNames is not null && source == _characterNamesSource) return _characterNames;
        _characterNamesSource = source;
        string[] roles = (options as ShortcutModOption[] ?? []).Select(RoleOf)
            .Where(role => role.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        IReadOnlyList<OnlineCharacterOption> catalog = [];
        var bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (selected is { } repository)
        {
            try { catalog = (await _services.Workspace.GetCharacterAvatarCatalogAsync(repository)).Characters; }
            catch (Exception ex) { _log("Character names for recognition", ex); }
            bindings = new(repository.CharacterAvatarBindings ?? [], StringComparer.OrdinalIgnoreCase);
        }
        var names = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string role in roles)
        {
            OnlineCharacterOption? character = bindings.TryGetValue(role, out string? key)
                ? catalog.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase))
                : null;
            names[role] = CharacterNameReader.NamesOf(role, character ?? CharacterFolderAvatars.Match(role, catalog));
        }
        return _characterNames = names;
    }

    // The whole of a frame that is already just the region.
    private static readonly CharacterScreenRegion WholeArea = new(0, 0, 1, 1);

    // The overlay's "remember this character": where a region is needed and there is none yet, choosing one comes first (in the main window).
    private Task RememberCharacterFromOverlayAsync()
        => FollowsSquadBar || _characterProfile.Region?.IsValid == true ? SaveCharacterReferenceAsync(fromOverlay: true) : SelectCharacterRegionAsync();

    private async Task ObserveCharacterAsync()
    {
        if (_characterCaptureBusy || _lookingAtCharacter || _wheels > 0 || _services.IsClosing || !_shortcuts.CharacterFollowEnabled
            || _shortcuts.SendInProgress || _shortcuts.SelectedTarget is not ShortcutTarget target
            || FollowedRegion(target) is not CharacterScreenRegion region) return;
        if (!ShortcutInputService.IsTargetForeground(target))
        {
            _characterMatcher.Reset();
            _squadBar.Reset();
            _shortcuts.CharacterFollowStatus = T("CharacterFollow.WaitingForTheSelectedGameTo");
            Volatile.Write(ref _nextCharacterLook, Environment.TickCount64 + 300);
            return;
        }
        _lookingAtCharacter = true;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        (bool settled, bool squadBar) = (false, FollowsSquadBar);
        try
        {
            // If our panel covers the chosen HUD region, never match the panel itself.
            if (CoveredByOverlay(target, region))
            { _characterMatcher.Reset(); _shortcuts.CharacterFollowStatus = T("CharacterFollow.MoveTheOverlayAwayFromThe"); return; }
            // Only the region is read, not the whole game: far less to copy at every look.
            CharacterFrame frame = await Task.Run(() => CharacterScreenCapture.CaptureRegion(target, region, _services.Language.Current));
            if (_services.IsClosing || !_shortcuts.CharacterFollowEnabled) return;
            if (_shortcuts.SelectedTarget is not ShortcutTarget current
                || current.Handle != target.Handle || current.StartTicks != target.StartTicks)
            { _characterMatcher.Reset(); return; }
            (string? role, string status, string? inField) = squadBar ? await ReadSquadBarAsync(frame, current) : await ReadRegionAsync(frame);
            // Turned off, or another repository or window chosen meanwhile.
            if (_services.IsClosing || !_shortcuts.CharacterFollowEnabled || !ReferenceEquals(_shortcuts.SelectedTarget, current) || squadBar != FollowsSquadBar) return;
            settled = role is not null && role.Equals(_followView.Recognized, StringComparison.OrdinalIgnoreCase);
            string? shown = SelectedShortcutRole();
            string? follow = _followView.Observe(role, shown);
            _shortcuts.CharacterFollowStatus = _followView.Locked && shown is not null ? LockedStatus(shown)
                : role is not null && _followGuessed is { } guessed && guessed.Equals(shown, StringComparison.OrdinalIgnoreCase) ? GuessedStatus(guessed)
                : status;
            if (follow is not null) ShowFollowedCharacter(follow);
            // Looking at a character's page brings nobody into the field.
            LookForEntrance(inField);
        }
        catch (Exception ex) { _characterMatcher.Reset(); if (!_services.IsClosing) _shortcuts.CharacterFollowStatus = ex.Message; }
        finally
        {
            _lookingAtCharacter = false;
            // A hidden bar shows again with the next fight or switch, and a switch has its key.
            long now = Environment.TickCount64;
            Volatile.Write(ref _nextCharacterLook, now + (squadBar && _squadBarHidden && !_nameConfirmation.Waiting && now > Volatile.Read(ref _squadKeyRecent)
                ? 400 : PauseAfterLook(watch.ElapsedMilliseconds, settled, squadBar)));
        }
    }

    // Who the region the user drew shows, by the pictures saved for it and the name in it.
    private async Task<(string? Role, string Status, string? InField)> ReadRegionAsync(CharacterFrame frame)
    {
        byte[] feature = CharacterImageMatcher.Extract(frame.Bgra, frame.Width, frame.Height, WholeArea);
        string? role = _characterMatcher.Observe(feature, CharacterReferences(), out double confidence);
        _blankSince = _characterMatcher.SeesOnlyBlankFrames ? _blankSince ?? Environment.TickCount64 : null;
        string status = role is not null ? T("CharacterFollow.CurrentCharacter", role, confidence)
            // A loading screen is blank for a moment as well.
            : _blankSince is { } blank && Environment.TickCount64 - blank > 2500 ? T("CharacterFollow.RegionIsBlank")
            : _characterMatcher.Undecided is { } two ? T("CharacterFollow.TwoLookAlike", two.First, two.Second)
            : T("CharacterFollow.WaitingForStableRecognition", confidence);
        // The name in the region, read as text: it says who it is, while a picture is mostly the scene behind the HUD and
        // may look alike for two characters. So it is read unless pictures alone have told the shown character here.
        if (!_characterMatcher.SeesOnlyBlankFrames && CharacterTextReader.IsAvailable
            && (role is null || _regionShowsNames || !role.Equals(_followView.Recognized, StringComparison.OrdinalIgnoreCase)))
        {
            (string? named, string? byName) = await ReadCharacterNameAsync(frame, feature);
            if (named is not null || _nameConfirmation.Waiting) (role, status) = (named, byName ?? status);
            else if (role is null && _characterMatcher.Undecided is null && byName is not null) status = byName;
        }
        else _nameConfirmation.Reset();
        return (role, status, role);
    }

    // The character-follow references of the repository: keyed by character name, with each character's preferred Mod.
    // Returns the file, its text before and after; the file is written by Save.
    public (string? File, string? Before, string? After) MigrateCharacterFollowProfile(WorkspaceRepository repository, CharacterRenamePlan plan, ReferenceUndoLog log)
    {
        string file = CharacterFollowProfilePath(repository.SourcePath);
        if (string.Equals(_characterProfilePath, file, StringComparison.OrdinalIgnoreCase))
        {
            log.Rekey(_characterProfile.Templates, plan.MapName);
            log.Rekey(_characterProfile.References, plan.MapName);
            log.Rekey(_characterProfile.Portraits, plan.MapName);
            log.Rekey(_characterPreferredMods, plan.MapName);
            foreach (string role in _characterPreferredMods.Keys.ToArray())
                log.Rewrite(() => _characterPreferredMods[role], value => _characterPreferredMods[role] = value, plan.MapFullPath);
        }

        if (!File.Exists(file)) return (null, null, null);
        string before = File.ReadAllText(file);
        CharacterFollowProfile profile = JsonSerializer.Deserialize<CharacterFollowProfile>(before) ?? new();
        var scratch = new ReferenceUndoLog();
        profile.Normalize();
        scratch.Rekey(profile.Templates, plan.MapName);
        scratch.Rekey(profile.References, plan.MapName);
        scratch.Rekey(profile.Portraits, plan.MapName);
        scratch.Rekey(profile.PreferredMods, plan.MapName);
        foreach (string role in profile.PreferredMods.Keys.ToArray())
            scratch.Rewrite(() => profile.PreferredMods[role], value => profile.PreferredMods[role] = value, plan.MapFullPath);
        return scratch.Count == 0 ? (null, null, null) : (file, before, JsonSerializer.Serialize(profile));
    }

    private static string CharacterFollowProfilePath(string repository)
    {
        string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(repository.ToUpperInvariant())))[..24];
        return Path.Combine(AppContext.BaseDirectory, "character-references", name + ".json");
    }
}

// The character follow profile (stage J7: a top-level type so the workspace page can use it through IWorkspaceHost).
internal sealed class CharacterFollowProfile
{
    // The user switched following on: it goes on the next time too.
    public bool Following { get; set; }
    public CharacterScreenRegion? Region { get; set; }
    // One reference per character: what versions before several references read and still write.
    public Dictionary<string, byte[]> Templates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // Every character's references, newest last (CharacterImageMatcher.MaxReferencesPerCharacter at most).
    public Dictionary<string, List<byte[]>> References { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> PreferredMods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // Whether the squad bar is followed instead of the region where the game has one; not chosen yet means yes.
    public bool? SquadBar { get; set; }
    // The portraits of the squad bar the user named, newest last, and those not to be asked about.
    public Dictionary<string, List<byte[]>> Portraits { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<byte[]> IgnoredPortraits { get; set; } = [];

    /// <summary>
    /// After reading a file: names compared without case, and a character an older version saved only in
    /// <see cref="Templates"/> gets that reference as its first.
    /// </summary>
    public void Normalize()
    {
        Templates = new(Templates ?? [], StringComparer.OrdinalIgnoreCase);
        PreferredMods = new(PreferredMods ?? [], StringComparer.OrdinalIgnoreCase);
        References = new((References ?? []).Where(pair => pair.Value is { Count: > 0 })
            .ToDictionary(pair => pair.Key, pair => pair.Value.Where(reference => reference?.Length == CharacterImageMatcher.FeatureBytes).ToList()),
            StringComparer.OrdinalIgnoreCase);
        Portraits = new((Portraits ?? []).Select(pair => new KeyValuePair<string, List<byte[]>>(pair.Key, [.. (pair.Value ?? []).Where(IsPortrait)]))
            .Where(pair => pair.Value.Count > 0), StringComparer.OrdinalIgnoreCase);
        IgnoredPortraits = [.. (IgnoredPortraits ?? []).Where(IsPortrait)];
        foreach (var (role, reference) in Templates)
            if (!References.ContainsKey(role) && reference?.Length == CharacterImageMatcher.FeatureBytes) References[role] = [reference];
        foreach (string role in References.Where(pair => pair.Value.Count == 0).Select(pair => pair.Key).ToArray()) References.Remove(role);
    }

    /// <summary>The same characters have a reference or a portrait in both.</summary>
    public bool HasCharactersOf(CharacterFollowProfile other)
        => References.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(other.References.Keys)
            && Portraits.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(other.Portraits.Keys);

    private static bool IsPortrait(byte[]? portrait) => portrait?.Length == IntegratedModManager.Core.Online.SquadBar.PortraitBytes;
}
