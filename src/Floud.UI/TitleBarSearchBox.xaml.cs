using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Floud.UI;

public sealed partial class TitleBarSearchBox : UserControl
{
    private const double MinOutwardGrowthWidth = 260;

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(TitleBarSearchBox),
        new PropertyMetadata(string.Empty, OnTextPropertyChanged));

    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText), typeof(string), typeof(TitleBarSearchBox),
        new PropertyMetadata(string.Empty, OnPlaceholderChanged));

    public static readonly DependencyProperty ScopeLabelProperty = DependencyProperty.Register(
        nameof(ScopeLabel), typeof(string), typeof(TitleBarSearchBox),
        new PropertyMetadata(string.Empty, OnScopeChanged));

    public static readonly DependencyProperty ScopeFlyoutProperty = DependencyProperty.Register(
        nameof(ScopeFlyout), typeof(FlyoutBase), typeof(TitleBarSearchBox),
        new PropertyMetadata(null, OnScopeFlyoutChanged));

    public static readonly DependencyProperty FilterFlyoutProperty = DependencyProperty.Register(
        nameof(FilterFlyout), typeof(FlyoutBase), typeof(TitleBarSearchBox),
        new PropertyMetadata(null, OnFilterFlyoutChanged));

    public static readonly DependencyProperty ActiveFilterCountProperty = DependencyProperty.Register(
        nameof(ActiveFilterCount), typeof(int), typeof(TitleBarSearchBox),
        new PropertyMetadata(0, OnActiveFilterCountChanged));

    public static readonly DependencyProperty ScopeTooltipProperty = DependencyProperty.Register(
        nameof(ScopeTooltip), typeof(string), typeof(TitleBarSearchBox),
        new PropertyMetadata(string.Empty, OnTooltipChanged));

    public static readonly DependencyProperty FilterTooltipProperty = DependencyProperty.Register(
        nameof(FilterTooltip), typeof(string), typeof(TitleBarSearchBox),
        new PropertyMetadata(string.Empty, OnTooltipChanged));

    public static readonly DependencyProperty ClearTooltipProperty = DependencyProperty.Register(
        nameof(ClearTooltip), typeof(string), typeof(TitleBarSearchBox),
        new PropertyMetadata(string.Empty, OnTooltipChanged));

    private bool isPointerOver;
    private bool hasFocus;
    private bool syncingText;
    private bool isUnloaded;

    public TitleBarSearchBox()
    {
        InitializeComponent();
        IsEnabledChanged += (_, _) =>
        {
            InputBox.IsEnabled = IsEnabled;
            ScopeButton.IsEnabled = IsEnabled;
            FilterButton.IsEnabled = IsEnabled;
            ClearButton.IsEnabled = IsEnabled;
            RefreshVisuals(useTransitions: false);
        };
        Loaded += (_, _) =>
        {
            isUnloaded = false;
            RefreshVisuals(useTransitions: false);
            UpdateTextInset();
        };
        Unloaded += (_, _) => isUnloaded = true;
        SizeChanged += (_, _) => UpdateTextInset();
    }

    public event EventHandler<string>? QuerySubmitted;
    public event EventHandler? QueryCleared;
    public event EventHandler? EscapePressed;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public string ScopeLabel
    {
        get => (string)GetValue(ScopeLabelProperty);
        set => SetValue(ScopeLabelProperty, value);
    }

    public FlyoutBase? ScopeFlyout
    {
        get => (FlyoutBase?)GetValue(ScopeFlyoutProperty);
        set => SetValue(ScopeFlyoutProperty, value);
    }

    public FlyoutBase? FilterFlyout
    {
        get => (FlyoutBase?)GetValue(FilterFlyoutProperty);
        set => SetValue(FilterFlyoutProperty, value);
    }

    public int ActiveFilterCount
    {
        get => (int)GetValue(ActiveFilterCountProperty);
        set => SetValue(ActiveFilterCountProperty, value);
    }

    public string ScopeTooltip
    {
        get => (string)GetValue(ScopeTooltipProperty);
        set => SetValue(ScopeTooltipProperty, value);
    }

    public string FilterTooltip
    {
        get => (string)GetValue(FilterTooltipProperty);
        set => SetValue(FilterTooltipProperty, value);
    }

    public string ClearTooltip
    {
        get => (string)GetValue(ClearTooltipProperty);
        set => SetValue(ClearTooltipProperty, value);
    }

    public void FocusInput()
    {
        InputBox.Focus(FocusState.Programmatic);
        InputBox.SelectAll();
    }

    private static void OnTextPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TitleBarSearchBox box)
            return;
        string value = e.NewValue as string ?? string.Empty;
        if (box.InputBox.Text != value)
        {
            box.syncingText = true;
            try
            {
                box.InputBox.Text = value;
            }
            finally
            {
                box.syncingText = false;
            }
        }
        box.RefreshVisuals();
    }

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSearchBox box)
        {
            string value = e.NewValue as string ?? string.Empty;
            box.InputBox.PlaceholderText = value;
            if (!string.IsNullOrWhiteSpace(value))
                AutomationProperties.SetName(box.InputBox, value);
        }
    }

    private static void OnScopeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TitleBarSearchBox box)
            return;
        box.ScopeLabelText.Text = box.ScopeLabel ?? string.Empty;
        box.RefreshVisuals();
    }

    private static void OnScopeFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TitleBarSearchBox box)
            return;

        if (e.OldValue is FlyoutBase oldFlyout)
        {
            oldFlyout.Opened -= box.OnFlyoutOpenedOrClosed;
            oldFlyout.Closed -= box.OnFlyoutOpenedOrClosed;
            oldFlyout.Hide();
        }

        if (e.NewValue is FlyoutBase newFlyout)
        {
            newFlyout.Opened += box.OnFlyoutOpenedOrClosed;
            newFlyout.Closed += box.OnFlyoutOpenedOrClosed;
        }

        box.RefreshVisuals();
    }

    private static void OnFilterFlyoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TitleBarSearchBox box)
            return;

        if (e.OldValue is FlyoutBase oldFlyout)
        {
            oldFlyout.Opened -= box.OnFlyoutOpenedOrClosed;
            oldFlyout.Closed -= box.OnFlyoutOpenedOrClosed;
            oldFlyout.Hide();
        }

        if (e.NewValue is FlyoutBase newFlyout)
        {
            newFlyout.Opened += box.OnFlyoutOpenedOrClosed;
            newFlyout.Closed += box.OnFlyoutOpenedOrClosed;
        }

        box.RefreshVisuals();
    }

    private static void OnActiveFilterCountChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TitleBarSearchBox box)
            box.UpdateFilterVisual();
    }

    private static void OnTooltipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TitleBarSearchBox box)
            return;
        ApplyTooltip(box.ScopeButton, string.IsNullOrWhiteSpace(box.ScopeTooltip) ? box.ScopeLabel : box.ScopeTooltip);
        ApplyTooltip(box.FilterButton, box.FilterTooltip);
        ApplyTooltip(box.ClearButton, box.ClearTooltip);
    }

    private static void ApplyTooltip(FrameworkElement target, string? text)
    {
        ToolTipService.SetToolTip(target, string.IsNullOrWhiteSpace(text) ? null : text);
        if (!string.IsNullOrWhiteSpace(text))
            AutomationProperties.SetName(target, text);
    }

    private void OnFlyoutOpenedOrClosed(object? sender, object e) =>
        DispatcherQueue.TryEnqueue(UpdateFocusState);

    private void OuterChrome_GotFocus(object sender, RoutedEventArgs e)
    {
        if (hasFocus)
            return;
        hasFocus = true;
        RefreshVisuals();
    }

    // Focus moving between inner parts raises LostFocus before the next GotFocus, and opening
    // either flyout moves focus outside the field while the field should stay expanded.
    private void OuterChrome_LostFocus(object sender, RoutedEventArgs e) =>
        DispatcherQueue.TryEnqueue(UpdateFocusState);

    private void UpdateFocusState()
    {
        if (isUnloaded || XamlRoot is null)
            return;

        bool focused = IsWithin(FocusManager.GetFocusedElement(XamlRoot) as DependencyObject, OuterChrome)
            || ScopeFlyout?.IsOpen == true
            || FilterFlyout?.IsOpen == true;

        if (focused == hasFocus)
            return;

        hasFocus = focused;
        RefreshVisuals();
    }

    // Focus-only buttons are collapsed until focused, so Shift+Tab into the field would skip them.
    // Reveal them first and direct Shift+Tab to the rightmost visible button, matching WinoSearchBar.
    private void OuterChrome_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (hasFocus
            || args.Direction != FocusNavigationDirection.Previous
            || args.InputDevice != FocusInputDeviceKind.Keyboard
            || IsWithin(args.OldFocusedElement, OuterChrome))
            return;

        hasFocus = true;
        RefreshVisuals();

        Control? last = FilterButton.Visibility == Visibility.Visible ? FilterButton
            : ClearButton.Visibility == Visibility.Visible ? ClearButton
            : ScopeHost.Visibility == Visibility.Visible ? ScopeButton
            : null;

        if (last is null || args.TrySetNewFocusedElement(last))
            return;

        DispatcherQueue.TryEnqueue(() => last.Focus(FocusState.Keyboard));
    }

    private void OuterChrome_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        isPointerOver = true;
        UpdateChromeState();
    }

    private void OuterChrome_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        isPointerOver = false;
        UpdateChromeState();
    }

    private void OuterChrome_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && !IsWithin(source, ScopeButton)
            && !IsWithin(source, ClearButton)
            && !IsWithin(source, FilterButton)
            && !IsWithin(source, InputBox))
        {
            InputBox.Focus(FocusState.Pointer);
        }
    }

    private void EdgeHost_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTextInset();

    // Keeps the query text clear of leading/trailing overlay hosts and grows OuterChrome outward
    // by the focus-only Scope/Filter buttons so the text itself never shifts horizontally on focus.
    private void UpdateTextInset()
    {
        bool allowOutwardGrowth = ActualWidth >= MinOutwardGrowthWidth;
        double growLeft = allowOutwardGrowth ? VisibleWidth(ScopeHost) : 0;
        double growRight = allowOutwardGrowth ? VisibleWidth(FilterButton) : 0;
        var nextMargin = new Thickness(-growLeft, 0, -growRight, 0);
        if (OuterChrome.Margin != nextMargin)
        {
            OuterChrome.Margin = nextMargin;
            DispatcherQueue.TryEnqueue(() => FindAncestorTitleBar()?.RecomputeDragRegions());
        }

        double left = LeadingHost.Margin.Left + LeadingHost.ActualWidth;
        double right = TrailingHost.Margin.Right + TrailingHost.ActualWidth;
        InputBox.Padding = new Thickness(left, 0, Math.Max(12, right + 4), 0);
    }

    private TitleBar? FindAncestorTitleBar()
    {
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is TitleBar titleBar)
                return titleBar;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private static double VisibleWidth(FrameworkElement element) =>
        element.Visibility == Visibility.Visible
            ? element.ActualWidth + element.Margin.Left + element.Margin.Right
            : 0;

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (syncingText)
            return;
        bool wasNonEmpty = !string.IsNullOrEmpty(Text);
        Text = InputBox.Text;
        RefreshVisuals();
        if (wasNonEmpty && string.IsNullOrEmpty(Text))
            QueryCleared?.Invoke(this, EventArgs.Empty);
    }

    private void InputBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            QuerySubmitted?.Invoke(this, InputBox.Text);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape)
        {
            if (!string.IsNullOrEmpty(Text))
            {
                Text = string.Empty;
                QueryCleared?.Invoke(this, EventArgs.Empty);
            }
            EscapePressed?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        Text = string.Empty;
        QueryCleared?.Invoke(this, EventArgs.Empty);
        InputBox.Focus(FocusState.Programmatic);
    }

    private void ScopeButton_Click(object sender, RoutedEventArgs e)
    {
        ScopeFlyout?.ShowAt(ScopeButton, new FlyoutShowOptions
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
        });
    }

    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        FilterFlyout?.ShowAt(FilterButton, new FlyoutShowOptions
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedRight,
        });
    }

    private void RefreshVisuals(bool useTransitions = true)
    {
        bool showScope = hasFocus && ScopeFlyout is not null && !string.IsNullOrWhiteSpace(ScopeLabel);
        ScopeHost.Visibility = showScope ? Visibility.Visible : Visibility.Collapsed;

        ClearButton.Visibility = string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;

        bool showFilter = hasFocus && FilterFlyout is not null;
        FilterButton.Visibility = showFilter ? Visibility.Visible : Visibility.Collapsed;

        UpdateFilterVisual(useTransitions);
        UpdateChromeState(useTransitions);
        UpdateTextInset();
    }

    private void UpdateChromeState(bool useTransitions = false)
    {
        string state = !IsEnabled
            ? "Disabled"
            : hasFocus
                ? "Focused"
                : isPointerOver
                    ? "PointerOver"
                    : "Normal";
        VisualStateManager.GoToState(this, state, useTransitions);
    }

    private void UpdateFilterVisual(bool useTransitions = false)
    {
        bool active = ActiveFilterCount > 0;
        FilterCountText.Text = active ? ActiveFilterCount.ToString(CultureInfo.InvariantCulture) : string.Empty;
        VisualStateManager.GoToState(this, active ? "FilterActive" : "FilterInactive", useTransitions);
    }

    private static bool IsWithin(DependencyObject? child, DependencyObject ancestor)
    {
        while (child is not null)
        {
            if (ReferenceEquals(child, ancestor))
                return true;
            child = VisualTreeHelper.GetParent(child);
        }
        return false;
    }
}
