using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

// OV-37: the wheel in the overlay's colours and language. It is a window of its own, there only while its hotkey is held, so
// it works with the overlay closed and changes nothing about it.
internal sealed partial class ShortcutOverlayController
{
    /// <param name="empty">What an empty wheel says.</param>
    /// <param name="bounds">Its place on the screen (OverlayWheel.Bounds).</param>
    public OverlayWheelWindow ShowWheel(IReadOnlyList<OverlayWheelEntry> entries, string empty, WindowRect bounds) => new(
        entries,
        new OverlayWheelTexts(T("Wheel.Title"), T("Wheel.Cancel"), T("Wheel.Current"), T("Wheel.Outfit"), empty),
        new OverlayWheelColors(Theme, TokenColor("AppElevatedBackgroundBrush"), TokenColor("AppSecondaryDefaultBrush"), UserTextColor()),
        WheelPictureAsync, bounds);

    private async Task<ImageSource?> WheelPictureAsync(OverlayWheelEntry entry)
    {
        const int Width = (int)OverlayWheel.EntryWidth;
        if (entry.Outfit is { } outfit) return _actions.CreatePresetPreviewImage(outfit.PreviewFile, Width, OverlayWheel.EntryHeight)?.Source;
        if (entry.Mod is not { } mod) return null;
        if (_modPictures.TryGetValue(mod.Path, out ImageSource? known)) return known;
        return await _actions.LoadModPictureAsync(mod.Path, Width * 2);
    }
}
