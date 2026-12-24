using IntegratedModManager.Core.Repository;

namespace ModFolderCopier.WinUI;

/// <summary>
/// One feature in the search's feature directory: what it is called, where it is in the window, other words it is
/// found by and its shortcut. Picking it goes to <see cref="Section"/>, makes the page ready (<see cref="Prepare"/>),
/// opens <see cref="Container"/> when the place is folded inside it, and points at <see cref="Target"/> (an x:Name or an
/// automation id). Without a target the location text is the guide, for places that need a selection first.
/// </summary>
internal sealed record FeatureEntry(string Id, int Area, PrimarySection? Section, string Glyph, string Title, string Where,
    string Words, string? Target, string? Container, string Shortcut, string? Prepare, bool Wide = false)
{
    public CommandPaletteEntry ToPaletteEntry() => new(CommandPaletteKind.Feature, Title, Where, "feature:" + Id, Words, Shortcut, Area);
}

/// <summary>
/// Every feature the window has and where it is, for the search (Ctrl+K). Users said many features were hard to find
/// because they sat in a second-level or right-click menu; the detailed search lists them all, area by area, before
/// anything is typed, and every one is found by its name, its place or another word for it.
/// Generated from the feature table used for the strings; keep the ids, targets and texts in step.
/// </summary>
internal static class FeatureCatalog
{
    public const int AreaCount = 7;

    /// <summary>The Settings area: found by typing, but not a group on the start screen (the Settings page lists it).</summary>
    public const int SettingsArea = 7;

    /// <summary>The heading of an area in the detailed search, numbered from 1 in the order of the directory.</summary>
    public static string AreaName(int area, Func<string, string> T) => area switch
    {
        1 => T("Features.Area.General"),
        2 => T("Features.Area.Dashboard"),
        3 => T("Features.Area.Workspace"),
        4 => T("Features.Area.Online"),
        5 => T("Features.Area.Updates"),
        6 => T("Features.Area.Shortcuts"),
        _ => T("Features.Area.Settings")
    };

    public static IReadOnlyList<FeatureEntry> Build(Func<string, string> T) =>
    [
        new("GetStarted", 1, PrimarySection.Dashboard, "\uE82F", T("Features.GetStarted"), T("Features.GetStarted.Where"), T("Features.GetStarted.Words"),
            "GettingStartedCard", null, "", "getstarted", Wide: true),
        new("Downloads", 1, null, "\uE896", T("Features.Downloads"), T("Features.Downloads.Where"), T("Features.Downloads.Words"),
            "NavTasksButton", null, "", null),
        new("PageKeys", 1, null, "\uE765", T("Features.PageKeys"), T("Features.PageKeys.Where"), T("Features.PageKeys.Words"),
            null, null, "Alt+1…5", null),
        new("Feedback", 1, PrimarySection.Settings, "\uE939", T("Features.Feedback"), T("Features.Feedback.Where"), T("Features.Feedback.Words"),
            "SubmitDiagnosticsButton", null, "", null),
        new("WhatsNew", 1, PrimarySection.Settings, "\uE789", T("Features.WhatsNew"), T("Features.WhatsNew.Where"), T("Features.WhatsNew.Words"),
            "ReleaseNotesExpander", null, "", null),
        new("DeveloperTools", 1, PrimarySection.Settings, "\uEC7A", T("Features.DeveloperTools"), T("Features.DeveloperTools.Where"), T("Features.DeveloperTools.Words"),
            "DeveloperToolsSettingsCard", null, "", null),
        new("NewRepository", 2, PrimarySection.Dashboard, "\uE710", T("Features.NewRepository"), T("Features.NewRepository.Where"), T("Features.NewRepository.Words"),
            "AddRepositoryButton", null, "", null),
        new("SwitchRepository", 2, PrimarySection.Dashboard, "\uE8AB", T("Features.SwitchRepository"), T("Features.SwitchRepository.Where"), T("Features.SwitchRepository.Words"),
            "DashboardRepositorySwitcher", null, "", null),
        new("EditRepository", 2, PrimarySection.Dashboard, "\uE70F", T("Features.EditRepository"), T("Features.EditRepository.Where"), T("Features.EditRepository.Words"),
            "RenameRepositoryButton", null, "", null),
        new("Paths", 2, PrimarySection.Dashboard, "\uE8B7", T("Features.Paths"), T("Features.Paths.Where"), T("Features.Paths.Words"),
            "DashboardPathsExpander", null, "", null, Wide: true),
        new("DeployMode", 2, PrimarySection.Dashboard, "\uE71B", T("Features.DeployMode"), T("Features.DeployMode.Where"), T("Features.DeployMode.Words"),
            "LinkDeploymentSettingsCard", "DashboardPathsExpander", "", null),
        new("EndfieldLaunch", 2, PrimarySection.Dashboard, "\uE7FC", T("Features.EndfieldLaunch"), T("Features.EndfieldLaunch.Where"), T("Features.EndfieldLaunch.Words"),
            "BridgeOptionsButton", "DashboardPathsExpander", "", null),
        new("RunLauncher", 2, PrimarySection.Dashboard, "\uE768", T("Features.RunLauncher"), T("Features.RunLauncher.Where"), T("Features.RunLauncher.Words"),
            "DashboardRunLauncherButton", null, "", null),
        new("Import", 3, PrimarySection.Repository, "\uE8E5", T("Features.Import"), T("Features.Import.Where"), T("Features.Import.Words"),
            "ImportZipButton", null, "", null, Wide: true),
        new("Refresh", 3, PrimarySection.Repository, "\uE72C", T("Features.Refresh"), T("Features.Refresh.Where"), T("Features.Refresh.Words"),
            "RefreshButton", null, "F5", null),
        new("NewCharacter", 3, PrimarySection.Repository, "\uE8F4", T("Features.NewCharacter"), T("Features.NewCharacter.Where"), T("Features.NewCharacter.Words"),
            "CreateFirstLevelButton", null, "", null),
        new("SearchCharacters", 3, PrimarySection.Repository, "\uE721", T("Features.SearchCharacters"), T("Features.SearchCharacters.Where"), T("Features.SearchCharacters.Words"),
            "FirstLevelSearchTextBox", null, "Ctrl+F", null),
        new("Avatar", 3, PrimarySection.Repository, "\uE77B", T("Features.Avatar"), T("Features.Avatar.Where"), T("Features.Avatar.Words"),
            "CharacterAvatarButton", null, "", null),
        new("RenameCharacter", 3, PrimarySection.Repository, "\uE70F", T("Features.RenameCharacter"), T("Features.RenameCharacter.Where"), T("Features.RenameCharacter.Words"),
            "RenameFirstLevelButton", null, "", null),
        new("CharacterFolder", 3, PrimarySection.Repository, "\uE838", T("Features.CharacterFolder"), T("Features.CharacterFolder.Where"), T("Features.CharacterFolder.Words"),
            "OpenCharacterFolderButton", null, "", null),
        new("SeveralMods", 3, PrimarySection.Repository, "\uE71D", T("Features.SeveralMods"), T("Features.SeveralMods.Where"), T("Features.SeveralMods.Words"),
            "CharacterMultipleModsToggle", null, "", null),
        new("Deploy", 3, PrimarySection.Repository, "\uE8B0", T("Features.Deploy"), T("Features.Deploy.Where"), T("Features.Deploy.Words"),
            "ToggleCopyButton", null, "Enter", null, Wide: true),
        new("ModDetails", 3, PrimarySection.Repository, "\uE8A5", T("Features.ModDetails"), T("Features.ModDetails.Where"), T("Features.ModDetails.Words"),
            "RepositoryOpenDetailsButton", null, "", null),
        new("ModFolder", 3, PrimarySection.Repository, "\uE838", T("Features.ModFolder"), T("Features.ModFolder.Where"), T("Features.ModFolder.Words"),
            "RepositoryOpenModFolderButton", null, "", null),
        new("DeleteMod", 3, PrimarySection.Repository, "\uE74D", T("Features.DeleteMod"), T("Features.DeleteMod.Where"), T("Features.DeleteMod.Words"),
            "DeleteSecondLevelButton", null, "", null),
        new("SearchMods", 3, PrimarySection.Repository, "\uE721", T("Features.SearchMods"), T("Features.SearchMods.Where"), T("Features.SearchMods.Words"),
            "RepositoryModSearchBox", null, "", null),
        new("Tags", 3, PrimarySection.Repository, "\uE8EC", T("Features.Tags"), T("Features.Tags.Where"), T("Features.Tags.Words"),
            "LocalTagsButton", null, "", null),
        new("TagFilters", 3, PrimarySection.Repository, "\uE71C", T("Features.TagFilters"), T("Features.TagFilters.Where"), T("Features.TagFilters.Words"),
            "LocalFiltersButton", null, "", null),
        new("Batch", 3, PrimarySection.Repository, "\uE762", T("Features.Batch"), T("Features.Batch.Where"), T("Features.Batch.Words"),
            "BatchModsButton", null, "", null),
        new("Covers", 3, PrimarySection.Repository, "\uE8B9", T("Features.Covers"), T("Features.Covers.Where"), T("Features.Covers.Words"),
            "RepositoryViewCovers", null, "", null),
        new("OrganizeImport", 3, PrimarySection.Repository, "\uE8B5", T("Features.OrganizeImport"), T("Features.OrganizeImport.Where"), T("Features.OrganizeImport.Words"),
            "ExistingModImportButton", null, "", null),
        new("EndfieldCompatibility", 3, PrimarySection.Repository, "\uE9D9", T("Features.EndfieldCompatibility"), T("Features.EndfieldCompatibility.Where"), T("Features.EndfieldCompatibility.Words"),
            "EndfieldCompatibilityButton", null, "", null),
        new("SaveSlot", 3, PrimarySection.Repository, "\uE792", T("Features.SaveSlot"), T("Features.SaveSlot.Where"), T("Features.SaveSlot.Words"),
            "CapturePersistentSlotButton", null, "", null, Wide: true),
        new("SwitchSlot", 3, PrimarySection.Repository, "\uE8AB", T("Features.SwitchSlot"), T("Features.SwitchSlot.Where"), T("Features.SwitchSlot.Words"),
            "PersistentSlotComboBox", null, "", null),
        new("Presets", 3, PrimarySection.Repository, "\uE8F1", T("Features.Presets"), T("Features.Presets.Where"), T("Features.Presets.Words"),
            "RepositoryViewPresets", null, "", null, Wide: true),
        new("SharePreset", 3, PrimarySection.Repository, "\uE72D", T("Features.SharePreset"), T("Features.SharePreset.Where"), T("Features.SharePreset.Words"),
            "PresetShareExportButton", null, "", "workspace:presets"),
        new("ModKeys", 3, PrimarySection.Repository, "\uE765", T("Features.ModKeys"), T("Features.ModKeys.Where"), T("Features.ModKeys.Words"),
            "AddShortcutRowButton", null, "", null),
        new("Category", 4, PrimarySection.Online, "\uE8FD", T("Features.Category"), T("Features.Category.Where"), T("Features.Category.Words"),
            "OnlineCategorySelectorBar", null, "", null),
        new("SearchOnline", 4, PrimarySection.Online, "\uE721", T("Features.SearchOnline"), T("Features.SearchOnline.Where"), T("Features.SearchOnline.Words"),
            "OnlineSearchTextBox", null, "Ctrl+F", null, Wide: true),
        new("Sort", 4, PrimarySection.Online, "\uE8CB", T("Features.Sort"), T("Features.Sort.Where"), T("Features.Sort.Words"),
            "OnlineSortComboBox", null, "", null),
        new("ShowFilter", 4, PrimarySection.Online, "\uE71C", T("Features.ShowFilter"), T("Features.ShowFilter.Where"), T("Features.ShowFilter.Words"),
            "OnlineWorkFilterButton", null, "", null),
        new("Layout", 4, PrimarySection.Online, "\uF0E2", T("Features.Layout"), T("Features.Layout.Where"), T("Features.Layout.Words"),
            "OnlineLayoutTogglePanel", null, "", null),
        new("SaveForLater", 4, PrimarySection.Online, "\uE823", T("Features.SaveForLater"), T("Features.SaveForLater.Where"), T("Features.SaveForLater.Words"),
            "OnlineSaveForLaterButton", null, "", null, Wide: true),
        new("SavedList", 4, PrimarySection.Online, "\uE734", T("Features.SavedList"), T("Features.SavedList.Where"), T("Features.SavedList.Words"),
            "OnlineSavedItemsButton", null, "", null),
        new("SaveAuthor", 4, PrimarySection.Online, "\uE734", T("Features.SaveAuthor"), T("Features.SaveAuthor.Where"), T("Features.SaveAuthor.Words"),
            null, null, "", null),
        new("Like", 4, PrimarySection.Online, "\uEB51", T("Features.Like"), T("Features.Like.Where"), T("Features.Like.Words"),
            null, null, "", null),
        new("DownloadOptions", 4, PrimarySection.Online, "\uE713", T("Features.DownloadOptions"), T("Features.DownloadOptions.Where"), T("Features.DownloadOptions.Words"),
            "OnlineDownloadOptionsButton", null, "", null),
        new("CheckUpdates", 5, PrimarySection.Updates, "\uE895", T("Features.CheckUpdates"), T("Features.CheckUpdates.Where"), T("Features.CheckUpdates.Words"),
            "CheckModUpdatesButton", null, "", null, Wide: true),
        new("UpdateInterval", 5, PrimarySection.Updates, "\uE823", T("Features.UpdateInterval"), T("Features.UpdateInterval.Where"), T("Features.UpdateInterval.Words"),
            "ModUpdateIntervalSettingsCard", null, "", "updates:mods"),
        new("DownloadHistory", 5, PrimarySection.Updates, "\uE81C", T("Features.DownloadHistory"), T("Features.DownloadHistory.Where"), T("Features.DownloadHistory.Words"),
            "UpdatesViewDownloads", null, "", "updates:downloads", Wide: true),
        new("Rollback", 5, PrimarySection.Updates, "\uE7A7", T("Features.Rollback"), T("Features.Rollback.Where"), T("Features.Rollback.Words"),
            "RollbackLastInstallButton", null, "", "updates:recovery"),
        new("Backups", 5, PrimarySection.Updates, "\uE81C", T("Features.Backups"), T("Features.Backups.Where"), T("Features.Backups.Words"),
            "BackupHistoryExpander", null, "", "updates:recovery"),
        new("Conflicts", 5, PrimarySection.Updates, "\uE7BA", T("Features.Conflicts"), T("Features.Conflicts.Where"), T("Features.Conflicts.Words"),
            "ConflictDetectionSettingsCard", null, "", "updates:recovery"),
        new("Overlay", 6, PrimarySection.Shortcuts, "\uE7F4", T("Features.Overlay"), T("Features.Overlay.Where"), T("Features.Overlay.Words"),
            "ShortcutsOpenOverlayButton", "ShortcutsOverlayExpander", "", null, Wide: true),
        new("OverlayHotkey", 6, PrimarySection.Shortcuts, "\uE765", T("Features.OverlayHotkey"), T("Features.OverlayHotkey.Where"), T("Features.OverlayHotkey.Words"),
            "ShortcutsHotkeyCard", "ShortcutsOverlayExpander", "", null),
        new("Wheel", 6, PrimarySection.Shortcuts, "\uE7C9", T("Features.Wheel"), T("Features.Wheel.Where"), T("Features.Wheel.Words"),
            "ShortcutActionHotkeyWheel", "ShortcutsOverlayExpander", "", null),
        new("ActionHotkeys", 6, PrimarySection.Shortcuts, "\uE92E", T("Features.ActionHotkeys"), T("Features.ActionHotkeys.Where"), T("Features.ActionHotkeys.Words"),
            "ShortcutsActionHotkeysExpander", null, "", null),
        new("OverlayLook", 6, PrimarySection.Shortcuts, "\uE790", T("Features.OverlayLook"), T("Features.OverlayLook.Where"), T("Features.OverlayLook.Words"),
            "ShortcutsOverlayLookExpander", null, "", null),
        new("OverlaySlots", 6, PrimarySection.Shortcuts, "\uE8AB", T("Features.OverlaySlots"), T("Features.OverlaySlots.Where"), T("Features.OverlaySlots.Words"),
            "ShortcutsSlotsExpander", null, "", null),
        new("CharacterFollow", 6, PrimarySection.Shortcuts, "\uE7B3", T("Features.CharacterFollow"), T("Features.CharacterFollow.Where"), T("Features.CharacterFollow.Words"),
            "ShortcutsFollowExpander", null, "", null),
        new("KeySending", 6, PrimarySection.Shortcuts, "\uE92E", T("Features.KeySending"), T("Features.KeySending.Where"), T("Features.KeySending.Words"),
            "ShortcutsSendingExpander", null, "", null),
        new("Elevate", 6, PrimarySection.Shortcuts, "\uE7EF", T("Features.Elevate"), T("Features.Elevate.Where"), T("Features.Elevate.Words"),
            "ShortcutsElevateButton", null, "", null),
        new("TargetWindow", 6, PrimarySection.Shortcuts, "\uE7C4", T("Features.TargetWindow"), T("Features.TargetWindow.Where"), T("Features.TargetWindow.Words"),
            "ShortcutsTargetCard", null, "", null),
        new("Language", 7, PrimarySection.Settings, "\uF2B7", T("Features.Language"), T("Features.Language.Where"), T("Features.Language.Words"),
            "LanguageSettingsCard", null, "", null),
        new("Theme", 7, PrimarySection.Settings, "\uE790", T("Features.Theme"), T("Features.Theme.Where"), T("Features.Theme.Words"),
            "ThemeSettingsCard", null, "", null),
        new("Density", 7, PrimarySection.Settings, "\uE8A9", T("Features.Density"), T("Features.Density.Where"), T("Features.Density.Words"),
            "DensitySettingsCard", null, "", null),
        new("SearchStyle", 7, PrimarySection.Settings, "\uE721", T("Features.SearchStyle"), T("Features.SearchStyle.Where"), T("Features.SearchStyle.Words"),
            "SearchStyleSettingsCard", null, "", null),
        new("Tray", 7, PrimarySection.Settings, "\uE8B7", T("Features.Tray"), T("Features.Tray.Where"), T("Features.Tray.Words"),
            "TraySettingsCard", null, "", null),
        new("AppUpdate", 7, PrimarySection.Settings, "\uE777", T("Features.AppUpdate"), T("Features.AppUpdate.Where"), T("Features.AppUpdate.Words"),
            "CheckUpdatesButton", null, "", null),
        new("NetworkProxy", 7, PrimarySection.Settings, "\uE909", T("Features.NetworkProxy"), T("Features.NetworkProxy.Where"), T("Features.NetworkProxy.Words"),
            "NetworkProxySettingsCard", null, "", null),
        new("OnlineSource", 7, PrimarySection.Settings, "\uE774", T("Features.OnlineSource"), T("Features.OnlineSource.Where"), T("Features.OnlineSource.Words"),
            "SettingsOnlineExpander", null, "", null),
        new("ClearSignIn", 7, PrimarySection.Settings, "\uE8F8", T("Features.ClearSignIn"), T("Features.ClearSignIn.Where"), T("Features.ClearSignIn.Words"),
            "ClearGameBananaSignInButton", null, "", null),
        new("Community", 7, PrimarySection.Settings, "\uE8F2", T("Features.Community"), T("Features.Community.Where"), T("Features.Community.Words"),
            "FeedbackGroupSettingsCard", null, "", null),
        new("About", 7, PrimarySection.Settings, "\uE946", T("Features.About"), T("Features.About.Where"), T("Features.About.Words"),
            "AboutExpander", null, "", null),
        new("OpenModStorage", 2, PrimarySection.Dashboard, "\uE838", T("Features.OpenModStorage"), T("Features.OpenModStorage.Where"), T("Features.OpenModStorage.Words"),
            "OpenSourceButton", "DashboardPathsExpander", "", null),
        new("RestoreLoader", 3, PrimarySection.Repository, "\uE777", T("Features.RestoreLoader"), T("Features.RestoreLoader.Where"), T("Features.RestoreLoader.Words"),
            "RestorePersistentRuntimeButton", null, "", null),
        new("SlotMore", 3, PrimarySection.Repository, "\uE712", T("Features.SlotMore"), T("Features.SlotMore.Where"), T("Features.SlotMore.Words"),
            "PersistentSlotMoreButton", null, "", null),
        new("NewPreset", 3, PrimarySection.Repository, "\uE710", T("Features.NewPreset"), T("Features.NewPreset.Where"), T("Features.NewPreset.Words"),
            "CreateConfigurationProfileButton", null, "", "workspace:presets"),
        new("ApplyPreset", 3, PrimarySection.Repository, "\uE768", T("Features.ApplyPreset"), T("Features.ApplyPreset.Where"), T("Features.ApplyPreset.Words"),
            "ApplyConfigurationProfileButton", null, "", "workspace:presets"),
        new("OnlineCharacter", 4, PrimarySection.Online, "\uE77B", T("Features.OnlineCharacter"), T("Features.OnlineCharacter.Where"), T("Features.OnlineCharacter.Words"),
            "OnlineCharacterComboBox", null, "", null),
        new("OnlineDetails", 4, PrimarySection.Online, "\uE8A5", T("Features.OnlineDetails"), T("Features.OnlineDetails.Where"), T("Features.OnlineDetails.Words"),
            null, null, "Esc", null),
        new("OnlineDownload", 4, PrimarySection.Online, "\uE896", T("Features.OnlineDownload"), T("Features.OnlineDownload.Where"), T("Features.OnlineDownload.Words"),
            null, null, "", null, Wide: true),
        new("BatchDownload", 4, PrimarySection.Online, "\uE896", T("Features.BatchDownload"), T("Features.BatchDownload.Where"), T("Features.BatchDownload.Words"),
            "OnlineSavedItemsButton", null, "", null),
        new("ReplaceUpdate", 5, PrimarySection.Updates, "\uE896", T("Features.ReplaceUpdate"), T("Features.ReplaceUpdate.Where"), T("Features.ReplaceUpdate.Words"),
            null, null, "", "updates:mods"),
        new("SendKeys", 6, PrimarySection.Shortcuts, "\uE765", T("Features.SendKeys"), T("Features.SendKeys.Where"), T("Features.SendKeys.Words"),
            "ShortcutsModCard", null, "", null, Wide: true),
        new("OverlayOpacity", 6, PrimarySection.Shortcuts, "\uE790", T("Features.OverlayOpacity"), T("Features.OverlayOpacity.Where"), T("Features.OverlayOpacity.Words"),
            "ShortcutsOverlayOpacityCard", "ShortcutsOverlayLookExpander", "", null),
        new("OverlayGuide", 6, PrimarySection.Shortcuts, "\uE897", T("Features.OverlayGuide"), T("Features.OverlayGuide.Where"), T("Features.OverlayGuide.Words"),
            null, null, "", "overlay:guide")
    ];

    // What most people come for (core) and what they reach for often (common): marked in the search and on its tiles,
    // and the overlay's tour marks its parts the same way.
    private static readonly Dictionary<string, FeatureRank> Ranks = new(StringComparer.Ordinal)
    {
        ["Import"] = FeatureRank.Core, ["Deploy"] = FeatureRank.Core, ["Presets"] = FeatureRank.Core,
        ["OnlineDownload"] = FeatureRank.Core, ["CheckUpdates"] = FeatureRank.Core, ["Overlay"] = FeatureRank.Core,
        ["SwitchRepository"] = FeatureRank.Common, ["SearchMods"] = FeatureRank.Common, ["SwitchSlot"] = FeatureRank.Common,
        ["Covers"] = FeatureRank.Common, ["SearchOnline"] = FeatureRank.Common, ["SaveForLater"] = FeatureRank.Common,
        ["Rollback"] = FeatureRank.Common, ["OverlayHotkey"] = FeatureRank.Common, ["OverlaySlots"] = FeatureRank.Common,
        ["CharacterFollow"] = FeatureRank.Common, ["SendKeys"] = FeatureRank.Common
    };

    public static FeatureRank RankOf(string id) => Ranks.TryGetValue(id, out FeatureRank rank) ? rank : FeatureRank.None;
}
