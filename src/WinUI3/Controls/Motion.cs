using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace ModFolderCopier.WinUI;

/// <summary>
/// Windows 11's entrance for content that has just been put on screen (a page, a view, a tab, a new page of results):
/// it fades in quickly and comes up a little, fast at first and slow at the end, so the change reads as a transition
/// instead of a cut. It runs on the composition thread and always ends fully shown; reduced motion shows it at once.
/// </summary>
internal static class Motion
{
    public static void Enter(UIElement element, bool reduced, float rise = 16, int fadeMs = 160, int moveMs = 280)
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
        CompositionEasingFunction ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, ease);
        fade.Duration = TimeSpan.FromMilliseconds(fadeMs);
        Vector3KeyFrameAnimation move = compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0, new Vector3(0, rise, 0));
        move.InsertKeyFrame(1, Vector3.Zero, ease);
        move.Duration = TimeSpan.FromMilliseconds(moveMs);
        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Translation", move);
    }
}
