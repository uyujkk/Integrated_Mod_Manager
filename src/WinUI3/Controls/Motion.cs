using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace ModFolderCopier.WinUI;

/// <summary>
/// The entrance of content that has just been put on screen (a page, a view, a tab, a new page of results): it fades in
/// while it comes up a little and settles gently, so the change reads as a transition instead of a cut. A page that is
/// left fades out meanwhile. Both run on the composition thread; reduced motion shows the end at once.
/// </summary>
internal static class Motion
{
    /// <summary>How long a page that is left is still seen.</summary>
    public const int LeaveMs = 120;

    public static void Enter(UIElement element, bool reduced, float rise = 12, int fadeMs = 180, int moveMs = 320)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Translation");
        if (reduced)
        {
            visual.Opacity = 1;
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            return;
        }
        Compositor compositor = visual.Compositor;
        // Slows down all the way. The steeper curve before had a quarter of the way behind it in the first frame,
        // which was seen as a jump.
        CompositionEasingFunction ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.22f, 0.61f), new Vector2(0.36f, 1f));
        Vector3KeyFrameAnimation move = compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0, new Vector3(0, rise, 0));
        move.InsertKeyFrame(1, Vector3.Zero, ease);
        move.Duration = TimeSpan.FromMilliseconds(moveMs);
        visual.StartAnimation("Opacity", Fade(compositor, 0, 1, fadeMs, ease));
        visual.StartAnimation("Translation", move);
    }

    /// <summary>Fades the element out; who calls it takes it away after <see cref="LeaveMs"/> and calls <see cref="Restore"/>.</summary>
    public static void Leave(UIElement element)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Compositor compositor = visual.Compositor;
        visual.StopAnimation("Opacity");
        visual.StartAnimation("Opacity", Fade(compositor, 1, 0, LeaveMs, compositor.CreateLinearEasingFunction()));
    }

    /// <summary>Fully shown and in its place again, for the next time.</summary>
    public static void Restore(UIElement element) => Enter(element, reduced: true);

    private static ScalarKeyFrameAnimation Fade(Compositor compositor, float from, float to, int milliseconds, CompositionEasingFunction ease)
    {
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, from);
        fade.InsertKeyFrame(1, to, ease);
        fade.Duration = TimeSpan.FromMilliseconds(milliseconds);
        return fade;
    }
}
