using System.Numerics;
using Floud.Core;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Floud.UI;

/// <summary>
/// Native in-window WinUI 3 launch splash overlay powered by <see cref="Microsoft.UI.Composition"/>.
/// Displays only the sub-app's brand icon with a subtle ambient glow and GPU-driven entrance/reveal
/// animations, without showing any "loading iCloud" text.
/// </summary>
public sealed partial class FloudLaunchOverlay : UserControl
{
    private const int MinimumDisplayMs = 260;
    private const int ProgressRevealDelayMs = 400;

    private readonly DispatcherQueueTimer progressTimer;
    private long shownAtTick;
    private bool dismissed;

    public FloudLaunchOverlay(CloudLibrary library)
    {
        InitializeComponent();

        bool isReminders = library == CloudLibrary.Reminders;
        string iconUri = isReminders
            ? "ms-appx:///Assets/Reminders/Square44x44Logo.targetsize-256_altform-unplated.png"
            : "ms-appx:///Assets/Notes/Square44x44Logo.targetsize-256_altform-unplated.png";
        Color brandColor = isReminders
            ? Color.FromArgb(255, 0, 120, 212)   // Reminders brand blue (#0078D4)
            : Color.FromArgb(255, 234, 184, 27); // Notes brand amber (#EAB81B)

        BrandIcon.Source = new BitmapImage(new Uri(iconUri))
        {
            DecodePixelType = DecodePixelType.Physical,
            DecodePixelWidth = 256,
        };
        AmbientHalo.Fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(140, brandColor.R, brandColor.G, brandColor.B), Offset = 0.0 },
                new GradientStop { Color = Color.FromArgb(0, brandColor.R, brandColor.G, brandColor.B), Offset = 1.0 },
            },
        };
        SubtleProgress.Foreground = new SolidColorBrush(brandColor);

        progressTimer = DispatcherQueue.CreateTimer();
        progressTimer.Interval = TimeSpan.FromMilliseconds(ProgressRevealDelayMs);
        progressTimer.IsRepeating = false;
        progressTimer.Tick += (_, _) => RevealSubtleProgress();

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (dismissed)
            return;

        shownAtTick = Environment.TickCount64;
        StartEntranceAnimations();
        progressTimer.Start();
    }

    private void StartEntranceAnimations()
    {
        Visual iconVisual = ElementCompositionPreview.GetElementVisual(BrandIcon);
        Visual haloVisual = ElementCompositionPreview.GetElementVisual(AmbientHalo);
        Compositor compositor = iconVisual.Compositor;

        iconVisual.CenterPoint = new Vector3(38f, 38f, 0f);
        haloVisual.CenterPoint = new Vector3(74f, 74f, 0f);

        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.16f, 1.0f), new Vector2(0.30f, 1.0f));

        Vector3KeyFrameAnimation scaleIn = compositor.CreateVector3KeyFrameAnimation();
        scaleIn.InsertKeyFrame(0f, new Vector3(0.82f, 0.82f, 1f));
        scaleIn.InsertKeyFrame(1f, new Vector3(1f, 1f, 1f), easeOut);
        scaleIn.Duration = TimeSpan.FromMilliseconds(380);

        ScalarKeyFrameAnimation fadeIn = compositor.CreateScalarKeyFrameAnimation();
        fadeIn.InsertKeyFrame(0f, 0f);
        fadeIn.InsertKeyFrame(1f, 1f, easeOut);
        fadeIn.Duration = TimeSpan.FromMilliseconds(320);

        BrandIcon.Opacity = 1;
        iconVisual.StartAnimation(nameof(Visual.Scale), scaleIn);
        iconVisual.StartAnimation(nameof(Visual.Opacity), fadeIn);

        CubicBezierEasingFunction breathEase = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.45f, 0f), new Vector2(0.55f, 1f));
        ScalarKeyFrameAnimation haloBreath = compositor.CreateScalarKeyFrameAnimation();
        haloBreath.InsertKeyFrame(0f, 0.14f);
        haloBreath.InsertKeyFrame(0.5f, 0.34f, breathEase);
        haloBreath.InsertKeyFrame(1f, 0.14f, breathEase);
        haloBreath.Duration = TimeSpan.FromMilliseconds(1800);
        haloBreath.IterationBehavior = AnimationIterationBehavior.Forever;

        AmbientHalo.Opacity = 1;
        haloVisual.StartAnimation(nameof(Visual.Opacity), haloBreath);
    }

    private void RevealSubtleProgress()
    {
        if (dismissed)
            return;

        SubtleProgress.IsIndeterminate = true;
        Visual progressVisual = ElementCompositionPreview.GetElementVisual(SubtleProgress);
        Compositor compositor = progressVisual.Compositor;

        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 0.55f);
        fade.Duration = TimeSpan.FromMilliseconds(260);

        SubtleProgress.Opacity = 1;
        progressVisual.StartAnimation(nameof(Visual.Opacity), fade);
    }

    /// <summary>
    /// Smoothly dismisses the launch overlay while optionally revealing <paramref name="revealTarget"/>
    /// underneath using synchronized GPU Composition animations.
    /// </summary>
    public async Task DismissAsync(UIElement? revealTarget = null)
    {
        if (dismissed)
            return;
        dismissed = true;
        progressTimer.Stop();

        if (shownAtTick > 0)
        {
            long elapsed = Environment.TickCount64 - shownAtTick;
            if (elapsed < MinimumDisplayMs)
                await Task.Delay((int)(MinimumDisplayMs - elapsed));
        }

        Visual rootVisual = ElementCompositionPreview.GetElementVisual(OverlayRoot);
        Visual iconVisual = ElementCompositionPreview.GetElementVisual(BrandIcon);
        Visual haloVisual = ElementCompositionPreview.GetElementVisual(AmbientHalo);
        Compositor compositor = rootVisual.Compositor;

        haloVisual.StopAnimation(nameof(Visual.Opacity));

        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.16f, 1.0f), new Vector2(0.30f, 1.0f));

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) => tcs.TrySetResult(true);

        ScalarKeyFrameAnimation fadeOut = compositor.CreateScalarKeyFrameAnimation();
        fadeOut.InsertKeyFrame(0f, 1f);
        fadeOut.InsertKeyFrame(1f, 0f, easeOut);
        fadeOut.Duration = TimeSpan.FromMilliseconds(240);
        rootVisual.StartAnimation(nameof(Visual.Opacity), fadeOut);

        Vector3KeyFrameAnimation scaleOut = compositor.CreateVector3KeyFrameAnimation();
        scaleOut.InsertKeyFrame(0f, new Vector3(1f, 1f, 1f));
        scaleOut.InsertKeyFrame(1f, new Vector3(1.08f, 1.08f, 1f), easeOut);
        scaleOut.Duration = TimeSpan.FromMilliseconds(240);
        iconVisual.StartAnimation(nameof(Visual.Scale), scaleOut);

        if (revealTarget is not null)
        {
            Visual targetVisual = ElementCompositionPreview.GetElementVisual(revealTarget);
            ScalarKeyFrameAnimation revealFade = compositor.CreateScalarKeyFrameAnimation();
            revealFade.InsertKeyFrame(0f, 0f);
            revealFade.InsertKeyFrame(1f, 1f, easeOut);
            revealFade.Duration = TimeSpan.FromMilliseconds(260);
            revealTarget.Opacity = 1;
            targetVisual.StartAnimation(nameof(Visual.Opacity), revealFade);
        }

        batch.End();
        await tcs.Task;

        SubtleProgress.IsIndeterminate = false;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
    }
}
