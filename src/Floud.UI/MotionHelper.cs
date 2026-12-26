using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Floud.UI;

public static class MotionHelper
{
    /// <summary>
    /// Plays a lightweight Windows 11 Fluent entrance animation (vertical slide + fade-in)
    /// using the Composition layer, independent of CollectionViewSource/ListView container resets.
    /// </summary>
    public static void PlayEntrance(UIElement element, float offsetY = 14f, int durationMs = 200)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Compositor compositor = visual.Compositor;

        CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        Vector3KeyFrameAnimation slide = compositor.CreateVector3KeyFrameAnimation();
        slide.Target = "Translation";
        slide.Duration = TimeSpan.FromMilliseconds(durationMs);
        slide.InsertKeyFrame(0.0f, new Vector3(0f, offsetY, 0f));
        slide.InsertKeyFrame(1.0f, Vector3.Zero, ease);

        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Target = "Opacity";
        fade.Duration = TimeSpan.FromMilliseconds(Math.Max(120, durationMs - 30));
        fade.InsertKeyFrame(0.0f, 0.0f);
        fade.InsertKeyFrame(1.0f, 1.0f, ease);

        visual.StartAnimation("Translation", slide);
        visual.StartAnimation("Opacity", fade);
    }
}
