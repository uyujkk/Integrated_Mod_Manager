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
        _characterFollowTimer = new System.Threading.Timer(_ =>
            _dispatcher.TryEnqueue(() => _ = ObserveCharacterAsync()), null, 700, 700);
    }

    // The switch: turning it on needs a region and references, else it turns itself back off.
    private void OnCharacterFollowToggled()
    {
        _characterMatcher.Reset();
        _nameConfirmation.Reset();
        if (_shortcuts.CharacterFollowEnabled && !CharacterFollowReady)
        {
            _shortcuts.CharacterFollowEnabled = false;
            _shortcuts.CharacterFollowStatus = T("CharacterFollow.SelectARegionAndSaveReferences");
            return;
        }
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
        _shortcuts.CharacterFollowSummary = _shortcuts.CharacterFollowEnabled
            ? T("CharacterFollow.SummaryFollowing")
            : !CharacterFollowReady ? T("CharacterFollow.SummaryNotSetUp")
            : _characterProfile.References.Count > 0 ? T("CharacterFollow.SummaryReady", _characterProfile.References.Count)
            : T("CharacterFollow.SummaryReadyByName");
    }

    /// <summary>
    /// A region, and a way to tell characters apart in it: saved references, or names Windows can read.
    /// </summary>
    internal bool CharacterFollowReady => _characterProfile.Region?.IsValid == true
        && (_characterProfile.References.Count > 0 || CharacterTextReader.IsAvailable);

    private string? SelectedShortcutRole() => _shortcuts.SelectedMod is ShortcutModOption mod ? RoleOf(mod) : null;

    // The character a Mod belongs to: the first folder of its label.
    private static string RoleOf(ShortcutModOption mod) => mod.Label.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];

    private void LoadCharacterFollowProfile(string repository)
    {
        if (_characterFollowTimer is null) return;
        _shortcuts.CharacterFollowEnabled = false;
        ResetFollowView();
        _characterMatcher.Reset();
        _nameConfirmation.Reset();
        _regionShowsNames = false;
        _characterNames = null;
        _characterProfile = new();
        _characterPreferredMods.Clear();
        _characterProfilePath = CharacterFollowProfilePath(repository);
        _characterProfileUnread = null;
        try
        {
            // Read and written with one limit; a file that cannot be read is kept, not replaced by the next save
            // (external review P2-20).
            if (CharacterFollowProfileFile.Read(_characterProfilePath) is { } text)
                _characterProfile = JsonSerializer.Deserialize<CharacterFollowProfile>(text) ?? new();
            _characterProfile.Normalize();
            foreach (var pair in _characterProfile.PreferredMods) _characterPreferredMods[pair.Key] = pair.Value;
            _shortcuts.CharacterFollowStatus = T("CharacterFollow.LoadedCharacterReferencesAutoFollowStarts", _characterProfile.References.Count);
        }
        catch (Exception ex)
        {
            _characterProfileUnread = ex is CharacterFollowProfileTooLargeException tooLarge
                ? T("CharacterFollow.ProfileTooLarge", tooLarge.Path, tooLarge.Limit / 1024 / 1024)
                : T("CharacterFollow.ProfileNotRead", _characterProfilePath, ex.Message);
            _shortcuts.CharacterFollowStatus = _characterProfileUnread;
            _characterProfile = new();
            _characterPreferredMods.Clear();
        }
        UpdateCharacterFollowSummary();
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
        _shortcuts.CharacterFollowEnabled = false;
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
        finally { _characterCaptureBusy = false; if (!_services.IsClosing && _shortcuts.OverlayVisible) _overlay.Window?.ShowPanel(); }
    }

    // Adds what the game shows now as one more reference of the selected Mod's character (the newest six are kept).
    // From the overlay the main window stays behind and following starts, since teaching it there means using it.
    private async Task SaveCharacterReferenceAsync(bool fromOverlay = false)
    {
        if (_characterCaptureBusy) return;
        _characterCaptureBusy = true;
        _shortcuts.CharacterFollowEnabled = false;
        bool saved = false;
        try
        {
            string role = SelectedShortcutRole() ?? throw new InvalidOperationException(T("CharacterFollow.SelectAModForThisCharacter"));
            CharacterScreenRegion region = _characterProfile.Region ?? throw new InvalidOperationException(T("CharacterFollow.SelectAHUDRegionFirst"));
            while (_lookingAtCharacter) await Task.Delay(20);
            CharacterFrame frame = await CaptureCharacterReferenceAsync(region);
            if (_services.IsClosing) return;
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
    private async Task<(string? Role, string? Status)> ReadCharacterNameAsync(CharacterFrame frame)
    {
        (CharacterNameMatch? match, string text) = await FindCharacterNameAsync(frame);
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

    // The overlay's "remember this character": without a region yet, choosing one comes first (in the main window).
    private Task RememberCharacterFromOverlayAsync()
        => _characterProfile.Region?.IsValid == true ? SaveCharacterReferenceAsync(fromOverlay: true) : SelectCharacterRegionAsync();

    private async Task ObserveCharacterAsync()
    {
        if (_characterCaptureBusy || _lookingAtCharacter || _wheels > 0 || _services.IsClosing || !_shortcuts.CharacterFollowEnabled
            || _shortcuts.SendInProgress || _shortcuts.SelectedTarget is not ShortcutTarget target
            || _characterProfile.Region is not CharacterScreenRegion region) return;
        if (!ShortcutInputService.IsTargetForeground(target))
        {
            _characterMatcher.Reset();
            _shortcuts.CharacterFollowStatus = T("CharacterFollow.WaitingForTheSelectedGameTo");
            return;
        }
        _lookingAtCharacter = true;
        try
        {
            // If our panel covers the chosen HUD region, never match the panel itself.
            if (_shortcuts.OverlayVisible && _overlay.Window is not null
                && CharacterScreenCapture.OverlapsRegion(WinRT.Interop.WindowNative.GetWindowHandle(_overlay.Window), target, region))
            { _characterMatcher.Reset(); _shortcuts.CharacterFollowStatus = T("CharacterFollow.MoveTheOverlayAwayFromThe"); return; }
            // Only the region is read, not the whole game: far less to copy every 0.7 seconds.
            CharacterFrame frame = await Task.Run(() => CharacterScreenCapture.CaptureRegion(target, region, _services.Language.Current));
            if (_services.IsClosing || !_shortcuts.CharacterFollowEnabled) return;
            if (_shortcuts.SelectedTarget is not ShortcutTarget current
                || current.Handle != target.Handle || current.StartTicks != target.StartTicks)
            { _characterMatcher.Reset(); return; }
            byte[] feature = CharacterImageMatcher.Extract(frame.Bgra, frame.Width, frame.Height, WholeArea);
            string? role = _characterMatcher.Observe(feature, CharacterReferences(), out double confidence);
            string status = role is not null ? T("CharacterFollow.CurrentCharacter", role, confidence)
                : _characterMatcher.SeesOnlyBlankFrames ? T("CharacterFollow.RegionIsBlank")
                : _characterMatcher.Undecided is { } two ? T("CharacterFollow.TwoLookAlike", two.First, two.Second)
                : T("CharacterFollow.WaitingForStableRecognition", confidence);
            // The name in the region, read as text: it says who it is, while a picture is mostly the scene behind the HUD and
            // may look alike for two characters. So it is read unless pictures alone have told the shown character here.
            if (!_characterMatcher.SeesOnlyBlankFrames && CharacterTextReader.IsAvailable
                && (role is null || _regionShowsNames || !role.Equals(_followView.Recognized, StringComparison.OrdinalIgnoreCase)))
            {
                (string? named, string? byName) = await ReadCharacterNameAsync(frame);
                if (_services.IsClosing || !_shortcuts.CharacterFollowEnabled || !ReferenceEquals(_shortcuts.SelectedTarget, current)) return;
                if (named is not null || _nameConfirmation.Waiting) (role, status) = (named, byName ?? status);
                else if (role is null && _characterMatcher.Undecided is null && byName is not null) status = byName;
            }
            else _nameConfirmation.Reset();
            string? shown = SelectedShortcutRole();
            string? follow = _followView.Observe(role, shown);
            _shortcuts.CharacterFollowStatus = _followView.Locked && shown is not null ? LockedStatus(shown)
                : role is not null && _followGuessed is { } guessed && guessed.Equals(shown, StringComparison.OrdinalIgnoreCase) ? GuessedStatus(guessed)
                : status;
            if (follow is not null) ShowFollowedCharacter(follow);
            LookForEntrance(role);
        }
        catch (Exception ex) { _characterMatcher.Reset(); if (!_services.IsClosing) _shortcuts.CharacterFollowStatus = ex.Message; }
        finally { _lookingAtCharacter = false; }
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
    public CharacterScreenRegion? Region { get; set; }
    // One reference per character: what versions before several references read and still write.
    public Dictionary<string, byte[]> Templates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    // Every character's references, newest last (CharacterImageMatcher.MaxReferencesPerCharacter at most).
    public Dictionary<string, List<byte[]>> References { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> PreferredMods { get; set; } = new(StringComparer.OrdinalIgnoreCase);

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
        foreach (var (role, reference) in Templates)
            if (!References.ContainsKey(role) && reference?.Length == CharacterImageMatcher.FeatureBytes) References[role] = [reference];
        foreach (string role in References.Where(pair => pair.Value.Count == 0).Select(pair => pair.Key).ToArray()) References.Remove(role);
    }
}
