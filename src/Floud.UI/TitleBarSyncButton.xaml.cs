using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI.ViewManagement;

namespace Floud.UI;

public sealed partial class TitleBarSyncButton : UserControl
{
    private const string SynchronizingStateName = "Synchronizing";
    private const string IdleStateName = "Idle";
    private const float IconSlotWidth = 40f;

    private static readonly TimeSpan RevealDuration = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan DescriptionShowDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan DescriptionHideDuration = TimeSpan.FromMilliseconds(110);
    private static readonly TimeSpan PillFadeInDuration = TimeSpan.FromMilliseconds(140);
    private static readonly TimeSpan PillFadeOutDuration = TimeSpan.FromMilliseconds(110);

    public static readonly DependencyProperty IsSyncingProperty = DependencyProperty.Register(
        nameof(IsSyncing), typeof(bool), typeof(TitleBarSyncButton),
        new PropertyMetadata(false, OnSyncStatePropertyChanged));

    public static readonly DependencyProperty CanSyncProperty = DependencyProperty.Register(
        nameof(CanSync), typeof(bool), typeof(TitleBarSyncButton),
        new PropertyMetadata(true, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty HasAttentionProperty = DependencyProperty.Register(
        nameof(HasAttention), typeof(bool), typeof(TitleBarSyncButton),
        new PropertyMetadata(false, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(TitleBarSyncButton),
        new PropertyMetadata(string.Empty, OnDescriptionChanged));

    public static readonly DependencyProperty TooltipTextProperty = DependencyProperty.Register(
        nameof(TooltipText), typeof(string), typeof(TitleBarSyncButton),
        new PropertyMetadata(string.Empty, OnTooltipChanged));

    private readonly UISettings uiSettings = new();

    private Border? pillBackground;
    private TextBlock? descriptionText;
    private FrameworkElement? overlayContent;
    private Ellipse? attentionDot;
    private ToolTip? toolTip;
    private bool isRevealPending;
    private bool templateAttached;

    public TitleBarSyncButton()
    {
        InitializeComponent();
        ActionButton.Loaded += ActionButton_Loaded;
        ActionButton.LostFocus += (_, _) => UpdateEnabledState();
        Unloaded += TitleBarSyncButton_Unloaded;
    }

    public event RoutedEventHandler? Click;

    public bool IsSyncing
    {
        get => (bool)GetValue(IsSyncingProperty);
        set => SetValue(IsSyncingProperty, value);
    }

    public bool CanSync
    {
        get => (bool)GetValue(CanSyncProperty);
        set => SetValue(CanSyncProperty, value);
    }

    public bool HasAttention
    {
        get => (bool)GetValue(HasAttentionProperty);
        set => SetValue(HasAttentionProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string TooltipText
    {
        get => (string)GetValue(TooltipTextProperty);
        set => SetValue(TooltipTextProperty, value);
    }

    private bool AreAnimationsEnabled => uiSettings.AnimationsEnabled;

    private static void OnSyncStatePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSyncButton button)
        {
            button.UpdateSynchronizationState(useTransitions: true);
            button.UpdateVisuals();
            button.UpdateToolTip();
        }
    }

    private static void OnVisualStatePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSyncButton button)
            button.UpdateVisuals();
    }

    private static void OnDescriptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSyncButton button)
        {
            if (button.descriptionText is not null)
                button.descriptionText.Text = button.Description ?? string.Empty;
            button.UpdateToolTip();
        }
    }

    private static void OnTooltipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSyncButton button)
            button.UpdateToolTip();
    }

    private void ActionButton_Loaded(object sender, RoutedEventArgs e)
    {
        AttachTemplateParts();
        UpdateSynchronizationState(useTransitions: false);
        UpdateVisuals();
        UpdateToolTip();
    }

    private void TitleBarSyncButton_Unloaded(object sender, RoutedEventArgs e)
    {
        if (overlayContent is not null)
            overlayContent.SizeChanged -= OverlayContent_SizeChanged;
        templateAttached = false;
    }

    private void AttachTemplateParts()
    {
        if (templateAttached)
            return;

        if (overlayContent is not null)
            overlayContent.SizeChanged -= OverlayContent_SizeChanged;

        pillBackground = FindVisualChild<Border>(ActionButton, "PART_PillBackground");
        descriptionText = FindVisualChild<TextBlock>(ActionButton, "PART_DescriptionText");
        overlayContent = FindVisualChild<FrameworkElement>(ActionButton, "PART_OverlayContent");
        attentionDot = FindVisualChild<Ellipse>(ActionButton, "PART_AttentionDot");

        if (pillBackground is null && overlayContent is null)
            return;

        templateAttached = true;

        if (descriptionText is not null)
            descriptionText.Text = Description ?? string.Empty;

        if (overlayContent is not null)
            overlayContent.SizeChanged += OverlayContent_SizeChanged;

        ConfigureImplicitAnimations();
    }

    private void UpdateVisuals()
    {
        UpdateEnabledState();
        if (attentionDot is not null)
            attentionDot.Visibility = HasAttention && !IsSyncing ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateEnabledState()
    {
        // Keep the button looking enabled while syncing (so the pill stays crisp) and while focused
        // (so disabling it never kicks keyboard focus into the search box).
        ActionButton.IsEnabled = CanSync || IsSyncing || ActionButton.FocusState != FocusState.Unfocused;
    }

    private void UpdateSynchronizationState(bool useTransitions)
    {
        isRevealPending = useTransitions && IsSyncing && AreAnimationsEnabled;

        VisualStateManager.GoToState(
            ActionButton,
            IsSyncing ? SynchronizingStateName : IdleStateName,
            useTransitions);

        if (IsSyncing)
            ResetDescriptionTranslation();
    }

    private void ResetDescriptionTranslation()
    {
        if (descriptionText is null)
            return;

        var visual = ElementCompositionPreview.GetElementVisual(descriptionText);
        visual.StopAnimation("Translation.X");
        visual.StopAnimation("Translation");
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }

    private void ConfigureImplicitAnimations()
    {
        if (pillBackground is not null)
        {
            var pillVisual = ElementCompositionPreview.GetElementVisual(pillBackground);
            var compositor = pillVisual.Compositor;

            ElementCompositionPreview.SetImplicitShowAnimation(
                pillBackground,
                CreateOpacityAnimation(compositor, 1f, PillFadeInDuration));

            ElementCompositionPreview.SetImplicitHideAnimation(
                pillBackground,
                CreateOpacityAnimation(compositor, 0f, PillFadeOutDuration));
        }

        if (descriptionText is null)
            return;

        ElementCompositionPreview.SetIsTranslationEnabled(descriptionText, true);

        var textCompositor = ElementCompositionPreview.GetElementVisual(descriptionText).Compositor;

        ElementCompositionPreview.SetImplicitShowAnimation(
            descriptionText,
            CreateOpacityAnimation(textCompositor, 1f, DescriptionShowDuration, TimeSpan.FromMilliseconds(60)));

        var hideGroup = textCompositor.CreateAnimationGroup();
        hideGroup.Add(CreateOpacityAnimation(textCompositor, 0f, DescriptionHideDuration));
        hideGroup.Add(CreateTranslationAnimation(textCompositor, null, -10f, DescriptionHideDuration));
        ElementCompositionPreview.SetImplicitHideAnimation(descriptionText, hideGroup);
    }

    private static ScalarKeyFrameAnimation CreateOpacityAnimation(
        Compositor compositor,
        float to,
        TimeSpan duration,
        TimeSpan? delay = null)
    {
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(1f, to);
        animation.Duration = duration;
        animation.Target = "Opacity";
        if (delay.HasValue)
            animation.DelayTime = delay.Value;
        return animation;
    }

    private static ScalarKeyFrameAnimation CreateTranslationAnimation(
        Compositor compositor,
        float? from,
        float to,
        TimeSpan duration)
    {
        var animation = compositor.CreateScalarKeyFrameAnimation();
        if (from.HasValue)
            animation.InsertKeyFrame(0f, from.Value);
        animation.InsertKeyFrame(1f, to, CreateStandardEasing(compositor));
        animation.Duration = duration;
        animation.Target = "Translation.X";
        return animation;
    }

    private static CompositionEasingFunction CreateStandardEasing(Compositor compositor)
        => compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));

    private void OverlayContent_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (pillBackground is not null)
            pillBackground.Width = Math.Max(IconSlotWidth, e.NewSize.Width);

        if (!isRevealPending)
            return;

        if (!IsSyncing)
        {
            isRevealPending = false;
            return;
        }

        float fromWidth = IconSlotWidth;
        float toWidth = (float)e.NewSize.Width;

        if (toWidth <= fromWidth || fromWidth <= 0f)
            return;

        isRevealPending = false;

        PlayPillReveal(fromWidth, toWidth);
        PlayDescriptionSlide(toWidth - fromWidth);
    }

    private void PlayPillReveal(float fromWidth, float toWidth)
    {
        if (pillBackground is null)
            return;

        var visual = ElementCompositionPreview.GetElementVisual(pillBackground);
        var compositor = visual.Compositor;

        var clip = compositor.CreateInsetClip();
        visual.Clip = clip;

        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0f, toWidth - fromWidth);
        animation.InsertKeyFrame(1f, 0f, CreateStandardEasing(compositor));
        animation.Duration = RevealDuration;

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) => visual.Clip = null;

        clip.StartAnimation("RightInset", animation);
        batch.End();
    }

    private void PlayDescriptionSlide(float distance)
    {
        if (descriptionText is null)
            return;

        var visual = ElementCompositionPreview.GetElementVisual(descriptionText);
        var compositor = visual.Compositor;

        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0f, -distance);
        animation.InsertKeyFrame(1f, 0f, CreateStandardEasing(compositor));
        animation.Duration = RevealDuration;
        animation.Target = "Translation.X";

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) =>
        {
            if (IsSyncing)
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
        };

        visual.StartAnimation("Translation.X", animation);
        batch.End();
    }

    private void UpdateToolTip()
    {
        string text = IsSyncing
            ? (string.IsNullOrWhiteSpace(Description) ? TooltipText : Description)
            : TooltipText;

        if (!string.IsNullOrWhiteSpace(text))
            AutomationProperties.SetName(ActionButton, text);

        if (string.IsNullOrWhiteSpace(text))
        {
            if (toolTip is not null)
            {
                ToolTipService.SetToolTip(ActionButton, null);
                toolTip = null;
            }
            return;
        }

        if (toolTip is null)
        {
            toolTip = new ToolTip();
            ToolTipService.SetToolTip(ActionButton, toolTip);
        }

        toolTip.Content = text;
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSyncing || !CanSync)
            return;
        Click?.Invoke(this, e);
    }

    private static T? FindVisualChild<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && match.Name == name)
                return match;
            if (FindVisualChild<T>(child, name) is { } nested)
                return nested;
        }
        return null;
    }
}
