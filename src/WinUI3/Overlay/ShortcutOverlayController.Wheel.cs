using IntegratedModManager.Core.Layout;
using IntegratedModManager.Core.Shortcuts;
using Microsoft.UI.Xaml.Media;

namespace ModFolderCopier.WinUI;

// OV-37: the wheel in the overlay's style, colours and language. It is a window of its own, there only while its hotkey is held, so
// it works with the overlay closed and changes nothing about it.
internal sealed partial class ShortcutOverlayController
{
    /// <param name="empty">What an empty wheel says.</param>
    /// <param name="bounds">Its place on the screen (OverlayWheel.Bounds).</param>
    /// <param name="mod">The Mod whose presets these are, when they are; before the pointer moves, letting go uses it as it is.</param>
    /// <param name="more">How many presets have no place on the wheel.</param>
    public OverlayWheelWindow ShowWheel(IReadOnlyList<OverlayWheelEntry> entries, string empty, WindowRect bounds, OverlayWheelEntry? mod = null, int more = 0) => new(
        entries,
        new OverlayWheelTexts(T("Wheel.Title"), T("Wheel.Cancel"), T("Wheel.Current"), T("Wheel.Outfit"), empty, count => T("Wheel.StayForPresets", count),
            mod is null ? null : (mod.Name, T("Wheel.ModOnly") + (more > 0 ? "\n" + T("Wheel.MorePresets", more) : string.Empty)),
            mod is null ? string.Empty : T("Wheel.StayToGoBack")),
        new OverlayWheelDrawing(Look, _appearance.IsDark, TokenColor("AppElevatedBackgroundBrush"), TokenColor("AppSecondaryDefaultBrush"), UserTextColor()),
        Theme, Animate, WheelPictureAsync, bounds);

    private async Task<ImageSource?> WheelPictureAsync(OverlayWheelEntry entry)
    {
        const int Width = (int)OverlayWheel.EntryWidth;
        // A preset without a picture keeps the icon: the Mod's own would make them all look alike.
        if (entry.Preset is { } preset) return _actions.CreatePresetPreviewImage(preset.PreviewFile, Width, OverlayWheel.EntryHeight)?.Source;
        if (entry.Outfit is { } outfit) return _actions.CreatePresetPreviewImage(outfit.PreviewFile, Width, OverlayWheel.EntryHeight)?.Source;
        if (entry.Mod is not { } mod) return null;
        if (_modPictures.TryGetValue(mod.Path, out ImageSource? known)) return known;
        return await _actions.LoadModPictureAsync(mod.Path, Width * 2);
    }
}
