using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The game blurred behind the overlay (OV-38). WinUI's own acrylic turns into a flat colour while its window is not the active
/// one, and the overlay never is: this one always counts as active. The user's opacity is how strong the tint is.
/// </summary>
internal sealed class OverlayGlassBackdrop : SystemBackdrop
{
    private readonly SystemBackdropConfiguration configuration = new() { IsInputActive = true };
    private DesktopAcrylicController? controller;
    private bool dark = true;
    private double opacity = 1;

    /// <summary>
    /// Windows may stop blurring at any time (energy saver) or never begin (no graphics card). Then nothing is drawn here and
    /// the panel is painted like in the other styles.
    /// </summary>
    public bool Blurs => controller is null || controller.State is SystemBackdropState.Active;

    public event Action? BlursChanged;

    /// <summary>Not over a remote connection, on some virtual machines, or with transparency turned off in Windows.</summary>
    public static bool IsAvailable => DesktopAcrylicController.IsSupported() && new Windows.UI.ViewManagement.UISettings().AdvancedEffectsEnabled;

    public void Paint(bool dark, double opacity)
    {
        this.dark = dark;
        this.opacity = opacity;
        Tint();
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        ShortcutOverlayWindow.EnsureSystemDispatcherQueue();
        controller = new DesktopAcrylicController();
        Tint();
        controller.AddSystemBackdropTarget(connectedTarget);
        controller.SetSystemBackdropConfiguration(configuration);
        controller.StateChanged += (_, _) => BlursChanged?.Invoke();
        BlursChanged?.Invoke();
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        controller?.RemoveSystemBackdropTarget(disconnectedTarget);
        controller?.Dispose();
        controller = null;
        base.OnTargetDisconnected(disconnectedTarget);
    }

    // The window's theme is always dark and it is never activated; neither may reach the glass.
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot) { }

    private void Tint()
    {
        configuration.Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
        if (controller is null) return;
        Color tint = dark ? OverlayLook.Rgb(30, 35, 44) : OverlayLook.Rgb(240, 244, 250);
        controller.TintColor = tint;
        // The flat colour the system shows without blur ignores the opacity: only for a moment, until the panel is painted.
        controller.FallbackColor = Blurs ? OverlayLook.Alpha(tint, 255 * opacity) : Color.FromArgb(0, 0, 0, 0);
        // At full strength the game is still guessed behind the panel, which is the point of glass.
        controller.TintOpacity = (float)(.04 + (dark ? .36 : .46) * opacity);
        controller.LuminosityOpacity = (float)(.06 + (dark ? .56 : .66) * opacity);
    }
}
