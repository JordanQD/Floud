using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Floud.UI;

public sealed partial class TitleBarSearchBox : UserControl
{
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
        new PropertyMetadata(null, OnScopeChanged));

    public static readonly DependencyProperty FilterFlyoutProperty = DependencyProperty.Register(
        nameof(FilterFlyout), typeof(FlyoutBase), typeof(TitleBarSearchBox),
        new PropertyMetadata(null, OnFilterChanged));

    public static readonly DependencyProperty ActiveFilterCountProperty = DependencyProperty.Register(
        nameof(ActiveFilterCount), typeof(int), typeof(TitleBarSearchBox),
        new PropertyMetadata(0, OnFilterChanged));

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
    private bool isInputFocused;
    private bool syncingText;

    public TitleBarSearchBox()
    {
        InitializeComponent();
        IsEnabledChanged += (_, _) =>
        {
            InputBox.IsEnabled = IsEnabled;
            ScopeButton.IsEnabled = IsEnabled;
            FilterButton.IsEnabled = IsEnabled;
            UnfocusedClearButton.IsEnabled = IsEnabled;
            UpdateChromeState();
        };
        Loaded += (_, _) =>
        {
            UpdateChromeState();
            UpdateFilterVisual();
            UpdateClearButton();
        };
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
        box.UpdateClearButton();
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
        bool visible = !string.IsNullOrWhiteSpace(box.ScopeLabel) && box.ScopeFlyout is not null;
        box.ScopeLabelText.Text = box.ScopeLabel ?? string.Empty;
        box.ScopeButton.Flyout = box.ScopeFlyout;
        box.ScopeButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        box.ScopeDivider.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void OnFilterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TitleBarSearchBox box)
            return;
        box.FilterButton.Flyout = box.FilterFlyout;
        box.FilterButton.Visibility = box.FilterFlyout is not null ? Visibility.Visible : Visibility.Collapsed;
        box.UpdateFilterVisual();
    }

    private static void OnTooltipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TitleBarSearchBox box)
            return;
        ApplyTooltip(box.ScopeButton, box.ScopeTooltip);
        ApplyTooltip(box.FilterButton, box.FilterTooltip);
        ApplyTooltip(box.UnfocusedClearButton, box.ClearTooltip);
    }

    private static void ApplyTooltip(FrameworkElement target, string? text)
    {
        ToolTipService.SetToolTip(target, string.IsNullOrWhiteSpace(text) ? null : text);
        if (!string.IsNullOrWhiteSpace(text))
            AutomationProperties.SetName(target, text);
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (syncingText)
            return;
        bool wasNonEmpty = !string.IsNullOrEmpty(Text);
        Text = InputBox.Text;
        UpdateClearButton();
        if (wasNonEmpty && string.IsNullOrEmpty(Text))
            QueryCleared?.Invoke(this, EventArgs.Empty);
    }

    private void InputBox_GotFocus(object sender, RoutedEventArgs e)
    {
        isInputFocused = true;
        UpdateChromeState();
        UpdateClearButton();
    }

    private void InputBox_LostFocus(object sender, RoutedEventArgs e)
    {
        isInputFocused = false;
        UpdateChromeState();
        UpdateClearButton();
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

    private void ChromeHost_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        isPointerOver = true;
        UpdateChromeState();
    }

    private void ChromeHost_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        isPointerOver = false;
        UpdateChromeState();
    }

    private void UpdateClearButton()
    {
        // When focused, TextBox natively renders its own Fluent clear (✕) button.
        // When unfocused with active text, render our clear button so there is always exactly one.
        UnfocusedClearButton.Visibility = !isInputFocused && !string.IsNullOrEmpty(Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateChromeState()
    {
        string state = !IsEnabled
            ? "Disabled"
            : isInputFocused
                ? "Focused"
                : isPointerOver
                    ? "PointerOver"
                    : "Normal";
        VisualStateManager.GoToState(this, state, useTransitions: false);
    }

    private void UpdateFilterVisual()
    {
        bool active = ActiveFilterCount > 0;
        FilterCountText.Text = active ? ActiveFilterCount.ToString(CultureInfo.InvariantCulture) : string.Empty;
        VisualStateManager.GoToState(this, active ? "FilterActive" : "FilterInactive", useTransitions: false);
    }
}
