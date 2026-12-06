using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Floud.UI;

public sealed partial class TitleBarSyncButton : UserControl
{
    public static readonly DependencyProperty IsSyncingProperty = DependencyProperty.Register(
        nameof(IsSyncing), typeof(bool), typeof(TitleBarSyncButton),
        new PropertyMetadata(false, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty CanSyncProperty = DependencyProperty.Register(
        nameof(CanSync), typeof(bool), typeof(TitleBarSyncButton),
        new PropertyMetadata(true, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty HasAttentionProperty = DependencyProperty.Register(
        nameof(HasAttention), typeof(bool), typeof(TitleBarSyncButton),
        new PropertyMetadata(false, OnVisualStatePropertyChanged));

    public static readonly DependencyProperty TooltipTextProperty = DependencyProperty.Register(
        nameof(TooltipText), typeof(string), typeof(TitleBarSyncButton),
        new PropertyMetadata(string.Empty, OnTooltipChanged));

    private bool spinning;

    public TitleBarSyncButton()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisuals();
        Unloaded += (_, _) => StopSpin();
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

    public string TooltipText
    {
        get => (string)GetValue(TooltipTextProperty);
        set => SetValue(TooltipTextProperty, value);
    }

    // Keep button visually bright while spinning; ignore re-entrant clicks in ActionButton_Click.
    private bool CanClick => CanSync || IsSyncing;

    private static void OnVisualStatePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSyncButton button)
            button.UpdateVisuals();
    }

    private static void OnTooltipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSyncButton button && e.NewValue is string text)
        {
            ToolTipService.SetToolTip(button.ActionButton, string.IsNullOrWhiteSpace(text) ? null : text);
            if (!string.IsNullOrWhiteSpace(text))
                AutomationProperties.SetName(button.ActionButton, text);
        }
    }

    private void UpdateVisuals()
    {
        ActionButton.IsEnabled = CanClick;
        AttentionDot.Visibility = HasAttention && !IsSyncing ? Visibility.Visible : Visibility.Collapsed;
        if (IsSyncing)
            StartSpin();
        else
            StopSpin();
    }

    private void StartSpin()
    {
        if (spinning)
            return;
        spinning = true;
        SpinStoryboard.Begin();
    }

    private void StopSpin()
    {
        if (!spinning)
            return;
        spinning = false;
        SpinStoryboard.Stop();
        SyncIconRotate.Angle = 0;
    }

    private void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsSyncing || !CanSync)
            return;
        Click?.Invoke(this, e);
    }
}
