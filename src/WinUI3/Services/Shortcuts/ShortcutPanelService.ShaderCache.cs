namespace ModFolderCopier.WinUI;

// The loader's shader cache, offered at the moment it helps: the game was just refreshed, and the user waits for a loader that
// compiles every shader again. Asked once; the Shortcuts page keeps the switch.
internal sealed partial class ShortcutPanelService
{
    private const string ShaderCacheOfferId = "loader-shader-cache";

    // One question at a time: the refresh itself comes first, and the wheel's waits.
    private void OfferShaderCacheAfterRefresh()
    {
        if (_services.IsClosing || _services.ShellSettings.ClosedPageHints.Contains(ShaderCacheOfferId)) return;
        // As the file is now: the user may have changed it by hand.
        _services.Slots.RefreshLoaderAutoSave();
        _shortcuts.OffersShaderCache = _shortcuts.LoaderCachesShaders == false && !_shortcuts.OffersRefreshAfterSwitch && !_shortcuts.OffersWheel;
    }

    async Task IShortcutOverlayActions.TurnOnShaderCacheAsync()
    {
        (bool done, string text) = await _services.Slots.WriteLoaderShaderCacheAsync(true);
        _shortcuts.OffersShaderCache = false;
        // Offered again after the next refresh when the file could not be changed.
        if (done) MarkShaderCacheOffered();
        if (_services.IsClosing) return;
        if (done) _shortcuts.StatusText = text;
        else _shortcuts.ReportError(text);
        RefreshShortcutOverlay();
    }

    void IShortcutOverlayActions.DeclineShaderCache()
    {
        _shortcuts.OffersShaderCache = false;
        MarkShaderCacheOffered();
    }

    private void MarkShaderCacheOffered()
    {
        if (_services.ShellSettings.ClosedPageHints.Add(ShaderCacheOfferId)) _services.Configuration.SaveShellDeferred();
    }
}
