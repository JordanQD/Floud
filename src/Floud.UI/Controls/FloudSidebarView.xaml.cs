// Sidebar view code-behind adapted from files-community/Files SidebarView.xaml.cs (MIT License).
using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Floud.UI.Controls;

public sealed class SidebarItemReorderedEventArgs(string sourceId, string targetId, bool insertAfter) : EventArgs
{
    public string SourceId { get; } = sourceId;
    public string TargetId { get; } = targetId;
    public bool InsertAfter { get; } = insertAfter;
}

public sealed class SidebarItemContextEventArgs(FloudSidebarItemModel item, FrameworkElement anchor, ContextRequestedEventArgs rawArgs) : EventArgs
{
    public FloudSidebarItemModel Item { get; } = item;
    public FrameworkElement Anchor { get; } = anchor;
    public ContextRequestedEventArgs RawArgs { get; } = rawArgs;
}

[ContentProperty(Name = nameof(InnerContent))]
public sealed partial class FloudSidebarView : UserControl
{
    public static readonly DependencyProperty InnerContentProperty =
        DependencyProperty.Register(nameof(InnerContent), typeof(object), typeof(FloudSidebarView),
            new PropertyMetadata(null));

    public static readonly DependencyProperty OpenPaneLengthProperty =
        DependencyProperty.Register(nameof(OpenPaneLength), typeof(double), typeof(FloudSidebarView),
            new PropertyMetadata(208.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ExpandedModeThresholdWidthProperty =
        DependencyProperty.Register(nameof(ExpandedModeThresholdWidth), typeof(double), typeof(FloudSidebarView),
            new PropertyMetadata(1060.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty IsPaneOpenProperty =
        DependencyProperty.Register(nameof(IsPaneOpen), typeof(bool), typeof(FloudSidebarView),
            new PropertyMetadata(true, OnLayoutPropertyChanged));

    public static readonly DependencyProperty CanInteractProperty =
        DependencyProperty.Register(nameof(CanInteract), typeof(bool), typeof(FloudSidebarView),
            new PropertyMetadata(true));

    private bool isExpandedMode = true;

    public FloudSidebarView()
    {
        InitializeComponent();
        MenuItemsHost.ItemsSource = MenuItems;
        FooterItemsHost.ItemsSource = FooterItems;
        SizeChanged += (_, _) => UpdatePaneDisplayMode();
        Loaded += (_, _) => UpdatePaneDisplayMode();
        ActualThemeChanged += (_, _) => UpdatePaneBackdrop();
    }

    public ObservableCollection<FloudSidebarItemModel> MenuItems { get; } = [];
    public ObservableCollection<FloudSidebarItemModel> FooterItems { get; } = [];

    internal string? DraggingItemId { get; set; }

    public object? InnerContent
    {
        get => GetValue(InnerContentProperty);
        set => SetValue(InnerContentProperty, value);
    }

    public double OpenPaneLength
    {
        get => (double)GetValue(OpenPaneLengthProperty);
        set => SetValue(OpenPaneLengthProperty, value);
    }

    public double ExpandedModeThresholdWidth
    {
        get => (double)GetValue(ExpandedModeThresholdWidthProperty);
        set => SetValue(ExpandedModeThresholdWidthProperty, value);
    }

    public bool IsPaneOpen
    {
        get => (bool)GetValue(IsPaneOpenProperty);
        set => SetValue(IsPaneOpenProperty, value);
    }

    public bool CanInteract
    {
        get => (bool)GetValue(CanInteractProperty);
        set => SetValue(CanInteractProperty, value);
    }

    public bool IsExpandedDisplayMode => isExpandedMode;

    public event EventHandler<FloudSidebarItemModel>? ItemInvoked;
    public event EventHandler<SidebarItemReorderedEventArgs>? ItemReordered;
    public event EventHandler<SidebarItemContextEventArgs>? ItemContextRequested;

    public void SelectById(string? id)
    {
        foreach (FloudSidebarItemModel item in MenuItems)
            item.IsSelected = !item.IsSeparator && item.IsSelectable && string.Equals(item.Id, id, StringComparison.Ordinal);
        foreach (FloudSidebarItemModel item in FooterItems)
            item.IsSelected = !item.IsSeparator && item.IsSelectable && string.Equals(item.Id, id, StringComparison.Ordinal);
    }

    internal void RaiseItemInvoked(FloudSidebarItemModel model)
    {
        if (!CanInteract)
            return;

        ItemInvoked?.Invoke(this, model);
    }

    internal void RaiseItemReordered(string sourceId, string targetId, bool insertAfter)
    {
        if (!CanInteract)
            return;

        ItemReordered?.Invoke(this, new SidebarItemReorderedEventArgs(sourceId, targetId, insertAfter));
    }

    internal void RaiseItemContextRequested(FloudSidebarItemModel model, FrameworkElement anchor, ContextRequestedEventArgs rawArgs)
    {
        if (!CanInteract)
            return;

        ItemContextRequested?.Invoke(this, new SidebarItemContextEventArgs(model, anchor, rawArgs));
    }

    private void MenuItemsHost_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is FloudSidebarItem item)
            item.Owner = this;
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FloudSidebarView view)
            view.UpdatePaneDisplayMode();
    }

    private void UpdatePaneDisplayMode()
    {
        bool shouldExpand = ActualWidth <= 0 || ActualWidth >= ExpandedModeThresholdWidth;
        if (shouldExpand != isExpandedMode)
        {
            isExpandedMode = shouldExpand;
            if (!shouldExpand)
                IsPaneOpen = false;
            else
                IsPaneOpen = true;
        }

        PaneGrid.Width = OpenPaneLength;
        if (isExpandedMode)
        {
            PaneColumn.Width = IsPaneOpen ? new GridLength(OpenPaneLength) : new GridLength(0);
            PaneGrid.Visibility = IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumnSpan(PaneGrid, 1);
            LightDismissLayer.Visibility = Visibility.Collapsed;
            ContentHostBorder.BorderThickness = IsPaneOpen ? new Thickness(1, 1, 0, 0) : new Thickness(0, 1, 0, 0);
            ContentHostBorder.CornerRadius = IsPaneOpen ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
        }
        else
        {
            PaneColumn.Width = new GridLength(0);
            PaneGrid.Visibility = IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumnSpan(PaneGrid, 2);
            LightDismissLayer.Visibility = IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
            ContentHostBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            ContentHostBorder.CornerRadius = new CornerRadius(0);
        }

        UpdatePaneBackdrop();
    }

    private void UpdatePaneBackdrop()
    {
        if (!isExpandedMode && IsPaneOpen)
        {
            bool isDark = ActualTheme == ElementTheme.Dark;
            PaneGrid.Background = new SolidColorBrush(isDark
                ? Windows.UI.Color.FromArgb(255, 32, 32, 32)
                : Windows.UI.Color.FromArgb(255, 243, 243, 243));
        }
        else
        {
            PaneGrid.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
    }

    private void LightDismissLayer_Tapped(object sender, TappedRoutedEventArgs e)
    {
        IsPaneOpen = false;
    }
}
