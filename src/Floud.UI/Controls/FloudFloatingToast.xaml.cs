using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Floud.UI.Controls;

public sealed partial class FloudFloatingToast : UserControl
{
    private readonly DispatcherQueueTimer autoDismissTimer;
    private int animationVersion;
    private bool isClosing;
    private Action? currentAction;
    private Action? currentDismissed;

    public FloudFloatingToast()
    {
        InitializeComponent();
        autoDismissTimer = DispatcherQueue.CreateTimer();
        autoDismissTimer.IsRepeating = false;
        autoDismissTimer.Tick += (_, _) => Dismiss();
        Loaded += (_, _) =>
        {
            if (ToastHost.Shadow is null && Parent is UIElement parent)
            {
                var shadow = new ThemeShadow();
                shadow.Receivers.Add(parent);
                ToastHost.Shadow = shadow;
                ToastHost.Translation = new Vector3(0, 0, 32);
            }
        };
    }

    public void Show(
        string message,
        InfoBarSeverity severity = InfoBarSeverity.Informational,
        string? actionLabel = null,
        Action? onAction = null,
        Action? onDismissed = null,
        TimeSpan? autoDismissAfter = null)
    {
        autoDismissTimer.Stop();
        isClosing = false;
        currentAction = onAction;
        currentDismissed = onDismissed;

        ToastBar.Severity = severity;
        ToastBar.Message = message;
        if (!string.IsNullOrWhiteSpace(actionLabel) && onAction is not null)
        {
            var btn = new Button { Content = actionLabel };
            btn.Click += (_, _) =>
            {
                var action = currentAction;
                Dismiss(notifyDismissed: false);
                action?.Invoke();
            };
            ToastBar.ActionButton = btn;
        }
        else
        {
            ToastBar.ActionButton = null;
        }

        bool wasVisible = Visibility == Visibility.Visible && ToastBar.IsOpen;
        Visibility = Visibility.Visible;
        ToastBar.IsOpen = true;

        if (!wasVisible)
            AnimateIn();

        TimeSpan delay = autoDismissAfter ?? TimeSpan.FromSeconds(actionLabel is not null ? 6 : 3.5);
        if (delay > TimeSpan.Zero)
        {
            autoDismissTimer.Interval = delay;
            autoDismissTimer.Start();
        }
    }

    public void Dismiss(bool notifyDismissed = true)
    {
        autoDismissTimer.Stop();
        if (Visibility != Visibility.Visible || isClosing)
            return;

        isClosing = true;
        int version = ++animationVersion;
        if (!notifyDismissed)
            currentDismissed = null;

        ElementCompositionPreview.SetIsTranslationEnabled(ToastHost, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(ToastHost);
        Compositor compositor = visual.Compositor;

        CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.7f, 0.0f),
            new Vector2(1.0f, 0.5f));

        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

        Vector3KeyFrameAnimation slideOut = compositor.CreateVector3KeyFrameAnimation();
        slideOut.Target = "Translation";
        slideOut.Duration = TimeSpan.FromMilliseconds(160);
        slideOut.InsertKeyFrame(1.0f, new Vector3(0f, 16f, 32f), ease);

        ScalarKeyFrameAnimation fadeOut = compositor.CreateScalarKeyFrameAnimation();
        fadeOut.Target = "Opacity";
        fadeOut.Duration = TimeSpan.FromMilliseconds(150);
        fadeOut.InsertKeyFrame(1.0f, 0.0f, ease);

        visual.StartAnimation("Translation", slideOut);
        visual.StartAnimation("Opacity", fadeOut);

        batch.End();
        batch.Completed += (_, _) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (version != animationVersion)
                    return;
                ToastBar.IsOpen = false;
                Visibility = Visibility.Collapsed;
                isClosing = false;
                visual.Properties.InsertVector3("Translation", new Vector3(0f, 0f, 32f));
                visual.Opacity = 1.0f;
                var dismissed = currentDismissed;
                currentDismissed = null;
                currentAction = null;
                dismissed?.Invoke();
            });
        };
    }

    private void AnimateIn()
    {
        ++animationVersion;
        ElementCompositionPreview.SetIsTranslationEnabled(ToastHost, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(ToastHost);
        Compositor compositor = visual.Compositor;

        CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        Vector3KeyFrameAnimation slideIn = compositor.CreateVector3KeyFrameAnimation();
        slideIn.Target = "Translation";
        slideIn.Duration = TimeSpan.FromMilliseconds(200);
        slideIn.InsertKeyFrame(0.0f, new Vector3(0f, 16f, 32f));
        slideIn.InsertKeyFrame(1.0f, new Vector3(0f, 0f, 32f), ease);

        ScalarKeyFrameAnimation fadeIn = compositor.CreateScalarKeyFrameAnimation();
        fadeIn.Target = "Opacity";
        fadeIn.Duration = TimeSpan.FromMilliseconds(180);
        fadeIn.InsertKeyFrame(0.0f, 0.0f);
        fadeIn.InsertKeyFrame(1.0f, 1.0f, ease);

        visual.StartAnimation("Translation", slideIn);
        visual.StartAnimation("Opacity", fadeIn);
    }

    private void ToastBar_Closing(InfoBar sender, InfoBarClosingEventArgs args)
    {
        if (isClosing)
            return;
        args.Cancel = true;
        Dismiss(notifyDismissed: true);
    }

    private void ToastBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (!isClosing)
            Visibility = Visibility.Collapsed;
    }
}
