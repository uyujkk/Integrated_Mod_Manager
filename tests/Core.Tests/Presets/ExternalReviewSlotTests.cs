using IntegratedModManager.Core.Online;
using IntegratedModManager.Core.Presets;

namespace IntegratedModManager.Core.Tests;

// External review of PR #200 (8fb2e2a), P2 findings about state slots, the hot reload and loader settings: P2-15 to
// P2-20.
public sealed class ExternalReviewSlotTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "imm-review-slots-" + Guid.NewGuid().ToString("N"));

    public ExternalReviewSlotTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (string file in Directory.Exists(_root) ? Directory.GetFiles(_root, "*", SearchOption.AllDirectories) : [])
            File.SetAttributes(file, FileAttributes.Normal);
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    // P2-17: a second reload that began while the first held the file read-only took that flag for the file's own,
    // and put it back at the end: the file stayed read-only, and the loader could no longer save to it.
    [Fact]
    public async Task OverlappingReloads_LeaveTheFileWithItsOwnAttributes()
    {
        string ini = Path.Combine(_root, "d3dx_user.ini");
        File.WriteAllText(ini, "$a = 1");
        FileAttributes original = File.GetAttributes(ini);
        var firstSending = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();

        Task<LoaderHotReloadResult> first = LoaderHotReload.ReloadAsync(ini, async _ =>
        {
            firstSending.SetResult();
            await releaseFirst.Task;
        }, TimeSpan.Zero);
        await firstSending.Task;
        Task<LoaderHotReloadResult> second = LoaderHotReload.ReloadAsync(ini, _ => Task.CompletedTask, TimeSpan.Zero);
        await Task.Delay(100);
        releaseFirst.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(original, File.GetAttributes(ini));
        Assert.False(File.GetAttributes(ini).HasFlag(FileAttributes.ReadOnly));
        Assert.True((await first).ReloadSent && (await second).ReloadSent);
    }

    // P2-18: the new d3dx.ini was made before the question and written after it, over anything changed meanwhile.
    [Fact]
    public void ReplaceIfUnchanged_KeepsAFileChangedWhileTheUserWasAsked()
    {
        string ini = Path.Combine(_root, "d3dx.ini");
        string seen = "[System]\nsettings_auto_save_interval = 5\n";
        File.WriteAllText(ini, seen);
        string updated = LoaderAutoSaveSetting.Write(seen, 30)!;
        File.WriteAllText(ini, seen + "; edited meanwhile\n");
        string backup = ini + ".bak";

        Assert.False(LoaderAutoSaveSetting.ReplaceIfUnchanged(ini, seen, updated, backup));

        Assert.Equal(seen + "; edited meanwhile\n", File.ReadAllText(ini));
        Assert.False(File.Exists(backup));
        Assert.Single(Directory.GetFiles(_root));
    }

    [Fact]
    public void ReplaceIfUnchanged_WritesAndBacksUpAnUnchangedFile()
    {
        string ini = Path.Combine(_root, "d3dx.ini");
        string seen = "[System]\r\nsettings_auto_save_interval = 5\r\n";
        File.WriteAllText(ini, seen);
        string backup = ini + ".bak";

        Assert.True(LoaderAutoSaveSetting.ReplaceIfUnchanged(ini, seen, LoaderAutoSaveSetting.Write(seen, 30)!, backup));

        Assert.Equal(30, LoaderAutoSaveSetting.Read(File.ReadAllText(ini)));
        Assert.Equal(seen, File.ReadAllText(backup));
        string slots = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Slots", "SlotService.cs"));
        Assert.Contains("LoaderAutoSaveSetting.ReplaceIfUnchanged(path, text, updated, backup)", slots, StringComparison.Ordinal);
        Assert.DoesNotContain("await File.WriteAllTextAsync(path, updated", slots, StringComparison.Ordinal);
    }

    // P2-20: the references were read only below 2 MiB but written at any size; a file past that read back as empty,
    // and the next reference saved replaced all of them.
    [Fact]
    public void CharacterFollowProfileFile_UsesOneLimitBothWays()
    {
        string path = Path.Combine(_root, "refs", "profile.json");
        CharacterFollowProfileFile.Write(path, new string('a', 100), 100);
        Assert.Equal(100, CharacterFollowProfileFile.Read(path, 100)!.Length);

        Assert.Throws<CharacterFollowProfileTooLargeException>(() => CharacterFollowProfileFile.Write(path, new string('b', 101), 100));
        Assert.Equal(new string('a', 100), File.ReadAllText(path));

        File.WriteAllText(path, new string('c', 101));
        Assert.Throws<CharacterFollowProfileTooLargeException>(() => CharacterFollowProfileFile.Read(path, 100));
        Assert.Null(CharacterFollowProfileFile.Read(Path.Combine(_root, "missing.json")));
        Assert.True(CharacterFollowProfileFile.MaxBytes > 2 * 1024 * 1024);
    }

    [Fact]
    public void CharacterFollow_NeverSavesOverAFileItCouldNotRead()
    {
        string follow = File.ReadAllText(Path.Combine(ExternalReviewBackupTests.RepositoryRoot(), "src", "WinUI3", "Services", "Shortcuts", "ShortcutPanelService.CharacterFollow.cs"));
        Assert.DoesNotContain("2 * 1024 * 1024", follow, StringComparison.Ordinal);
        Assert.Contains("CharacterFollowProfileFile.Read(path)", follow, StringComparison.Ordinal);
        // Why it could not be read is kept together with the empty settings that stand in for it.
        Assert.Contains("(_characterProfile, _characterProfilePath, _characterProfileUnread) = (profile, path, unread);", follow, StringComparison.Ordinal);
        // Remembering the switch saves through the same guard, and does not try to in that case.
        string remember = follow[follow.IndexOf("private void RememberFollowing(", StringComparison.Ordinal)..follow.IndexOf("private void SaveCharacterFollowProfile()", StringComparison.Ordinal)];
        Assert.Contains("_characterProfileUnread is not null) return;", remember, StringComparison.Ordinal);
        Assert.DoesNotContain("CharacterFollowProfileFile.Write(", remember, StringComparison.Ordinal);
        Assert.Contains("CharacterFollowProfileFile.Write(_characterProfilePath", follow, StringComparison.Ordinal);
        string save = follow[follow.IndexOf("private void SaveCharacterFollowProfile()", StringComparison.Ordinal)..];
        Assert.True(save.IndexOf("if (_characterProfileUnread is not null) throw", StringComparison.Ordinal) is > 0 and var guard
            && guard < save.IndexOf("CharacterFollowProfileFile.Write(", StringComparison.Ordinal));
    }

    // P2-15, P2-16, P2-19: page and service code that a test cannot drive.
    [Fact]
    public void Slots_TakeBackFailedSavesAndDoNotMarkAKeyWhoseReleaseFailed()
    {
        string root = ExternalReviewBackupTests.RepositoryRoot();
        string page = File.ReadAllText(Path.Combine(root, "src", "WinUI3", "Pages", "Workspace", "WorkspacePage.StateSlots.cs"));
        // P2-15: a slot that could not be saved takes back the default slot made for it, the default-slot note and the
        // loader file, not only itself.
        int before = page.IndexOf("ModPersistentSlot[] slotsBefore = [.. _services.Slots.Items];", StringComparison.Ordinal);
        Assert.True(before > 0 && before < page.IndexOf("await _services.Slots.EnsureDefaultSlotAsync(", StringComparison.Ordinal));
        Assert.Contains("_services.Slots.Items.RemoveAll(item => !slotsBefore.Contains(item));", page, StringComparison.Ordinal);
        Assert.Contains("repository.PersistentUserIniPath = userIniBefore;", page, StringComparison.Ordinal);
        Assert.Contains("seeds.Remove(relative)", page, StringComparison.Ordinal);
        // P2-19: the picture goes only after a strict save.
        string delete = page[page.IndexOf("private async void OnDeletePersistentSlotClicked(", StringComparison.Ordinal)..];
        delete = delete[..delete.IndexOf("private void RefreshPersistentSlotMoreMenu(", StringComparison.Ordinal)];
        Assert.DoesNotContain("_host.SaveShellConfig();", delete, StringComparison.Ordinal);
        Assert.True(delete.IndexOf("SaveShell(throwOnError: true)", StringComparison.Ordinal) is > 0 and var saved
            && saved < delete.IndexOf("DeletePresetPreview(", StringComparison.Ordinal));
        Assert.Contains("_services.Slots.Items.Insert(", delete, StringComparison.Ordinal);
        // P2-16: the reload key is sent so that a rejected release throws; LoaderHotReload then reports it not sent.
        string slots = File.ReadAllText(Path.Combine(root, "src", "WinUI3", "Services", "Slots", "SlotService.cs"));
        Assert.Contains("_shortcutInput.SendCompletelyAsync(target, plan, 120", slots, StringComparison.Ordinal);
        string input = File.ReadAllText(Path.Combine(root, "src", "WinUI3", "ShortcutInputService.cs"));
        Assert.Contains("if (!released) throw new InvalidOperationException(report);", input, StringComparison.Ordinal);
        Assert.Contains("released = false;", input, StringComparison.Ordinal);
    }

    // P2-16: with the key reported not sent, the reload says so and the caller does not mark the slot current.
    [Fact]
    public async Task Reload_ReportsAKeyThatFailedAsNotSent()
    {
        string ini = Path.Combine(_root, "d3dx_user.ini");
        File.WriteAllText(ini, "$a = 1");

        LoaderHotReloadResult result = await LoaderHotReload.ReloadAsync(ini,
            _ => throw new InvalidOperationException("Windows rejected the key release"), TimeSpan.Zero);

        Assert.False(result.ReloadSent);
        Assert.Equal("Windows rejected the key release", result.SendError);
    }
}
