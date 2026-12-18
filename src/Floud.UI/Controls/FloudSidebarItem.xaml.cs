// Sidebar item interaction & drag-drop adapted from files-community/Files SidebarItem.cs (MIT License).
using System.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace Floud.UI.Controls;

public sealed partial class FloudSidebarItem : UserControl
{
    public static readonly DependencyProperty ModelProperty =
        DependencyProperty.Register(nameof(Model), typeof(FloudSidebarItemModel), typeof(FloudSidebarItem),
            new PropertyMetadata(null, OnModelChanged));

    public static readonly DependencyProperty OwnerProperty =
        DependencyProperty.Register(nameof(Owner), typeof(FloudSidebarView), typeof(FloudSidebarItem),
            new PropertyMetadata(null));

    private FloudSidebarItemModel? subscribedModel;
    private bool isPointerOver;
    private bool isPointerPressed;

    public FloudSidebarItem()
    {
        InitializeComponent();
        DragOver += OnDragOver;
        DragLeave += OnDragLeave;
        Drop += OnDrop;
        ActualThemeChanged += (_, _) => UpdateVisualSurface();
    }

    public FloudSidebarItemModel? Model
    {
        get => (FloudSidebarItemModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    public FloudSidebarView? Owner
    {
        get => (FloudSidebarView?)GetValue(OwnerProperty);
        set => SetValue(OwnerProperty, value);
    }

    private static void OnModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FloudSidebarItem control)
            control.BindModel(e.NewValue as FloudSidebarItemModel);
    }

    private void BindModel(FloudSidebarItemModel? model)
    {
        if (subscribedModel is not null)
            subscribedModel.PropertyChanged -= Model_PropertyChanged;

        subscribedModel = model;
        isPointerOver = false;
        isPointerPressed = false;
        ClearDropIndicators();

        if (model is null)
        {
            SeparatorLine.Visibility = Visibility.Collapsed;
            HeaderText.Visibility = Visibility.Collapsed;
            ElementGrid.Visibility = Visibility.Collapsed;
            CustomIconPresenter.Content = null;
            return;
        }

        model.PropertyChanged += Model_PropertyChanged;

        if (model.IsSeparator)
        {
            SeparatorLine.Visibility = Visibility.Visible;
            HeaderText.Visibility = Visibility.Collapsed;
            ElementGrid.Visibility = Visibility.Collapsed;
            CustomIconPresenter.Content = null;
            AllowDrop = false;
            return;
        }

        if (model.IsHeader)
        {
            SeparatorLine.Visibility = Visibility.Collapsed;
            HeaderText.Text = model.Text;
            HeaderText.Visibility = Visibility.Visible;
            ElementGrid.Visibility = Visibility.Collapsed;
            CustomIconPresenter.Content = null;
            AllowDrop = false;
            return;
        }

        SeparatorLine.Visibility = Visibility.Collapsed;
        HeaderText.Visibility = Visibility.Collapsed;
        ElementGrid.Visibility = Visibility.Visible;

        IndentSpacer.Width = model.IndentWidth;
        if (model.CustomIconFactory is not null)
        {
            ItemIcon.Visibility = Visibility.Collapsed;
            CustomIconPresenter.Content = model.CustomIconFactory();
            CustomIconPresenter.Visibility = Visibility.Visible;
        }
        else if (!string.IsNullOrEmpty(model.IconGlyph))
        {
            CustomIconPresenter.Content = null;
            CustomIconPresenter.Visibility = Visibility.Collapsed;
            ItemIcon.Glyph = model.IconGlyph;
            ItemIcon.Visibility = Visibility.Visible;
        }
        else
        {
            CustomIconPresenter.Content = null;
            CustomIconPresenter.Visibility = Visibility.Collapsed;
            ItemIcon.Visibility = Visibility.Collapsed;
        }

        SharedIcon.Visibility = model.IsShared ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsShared && !string.IsNullOrWhiteSpace(model.SharedBy))
            ToolTipService.SetToolTip(SharedIcon, model.SharedBy);

        ChevronIcon.Visibility = model.IsExpandable ? Visibility.Visible : Visibility.Collapsed;
        ElementGrid.CanDrag = model.CanReorder;
        AllowDrop = model.CanReorder;

        SyncDynamicFields(model);
        UpdateVisualSurface();
    }

    private void Model_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (subscribedModel is null)
            return;

        SyncDynamicFields(subscribedModel);
        UpdateVisualSurface();
    }

    private void SyncDynamicFields(FloudSidebarItemModel model)
    {
        ItemText.Text = model.Text;
        AutomationProperties.SetName(this, model.Text);
        if (model.Count > 0)
        {
            CountText.Text = model.Count.ToString();
            CountText.Visibility = Visibility.Visible;
        }
        else
        {
            CountText.Text = string.Empty;
            CountText.Visibility = Visibility.Collapsed;
        }

        SelectionIndicator.Opacity = model.IsSelected ? 1.0 : 0.0;
        ChevronRotate.Angle = model.IsExpanded ? 180.0 : 0.0;
    }

    private void UpdateVisualSurface()
    {
        bool selected = subscribedModel?.IsSelected == true;
        bool isDark = ActualTheme == ElementTheme.Dark;
        byte alpha = (selected, isPointerPressed, isPointerOver) switch
        {
            (true, true, _) => isDark ? (byte)11 : (byte)8,
            (true, false, true) => isDark ? (byte)22 : (byte)14,
            (true, false, false) => isDark ? (byte)15 : (byte)10,
            (false, true, _) => isDark ? (byte)11 : (byte)8,
            (false, false, true) => isDark ? (byte)15 : (byte)10,
            _ => (byte)0,
        };

        ElementGrid.Background = alpha == 0
            ? new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            : new SolidColorBrush(isDark
                ? Windows.UI.Color.FromArgb(alpha, 255, 255, 255)
                : Windows.UI.Color.FromArgb(alpha, 0, 0, 0));

        if (CustomIconPresenter.Content is AnimatedIcon animatedIcon)
        {
            string iconState = isPointerPressed
                ? "Pressed"
                : isPointerOver
                    ? "PointerOver"
                    : "Normal";
            AnimatedIcon.SetState(animatedIcon, iconState);
        }
    }

    private void ElementGrid_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        isPointerOver = true;
        UpdateVisualSurface();
    }

    private void ElementGrid_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        isPointerOver = false;
        isPointerPressed = false;
        UpdateVisualSurface();
    }

    private void ElementGrid_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        isPointerOver = false;
        isPointerPressed = false;
        UpdateVisualSurface();
    }

    private void ElementGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(ElementGrid);
        if (!point.Properties.IsLeftButtonPressed)
            return;

        isPointerPressed = true;
        UpdateVisualSurface();
    }

    private void ElementGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!isPointerPressed)
            return;

        isPointerPressed = false;
        UpdateVisualSurface();

        if (subscribedModel is not { IsSeparator: false } model)
            return;

        e.Handled = true;
        Owner?.RaiseItemInvoked(model);
    }

    private void ElementGrid_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (subscribedModel is { IsSeparator: false } model)
            Owner?.RaiseItemContextRequested(model, this, args);
    }

    private void ElementGrid_DragStarting(UIElement sender, DragStartingEventArgs args)
    {
        isPointerPressed = false;
        if (subscribedModel is not { CanReorder: true } model || Owner is null || !Owner.CanInteract)
        {
            args.Cancel = true;
            return;
        }

        Owner.DraggingItemId = model.Id;
        args.Data.RequestedOperation = DataPackageOperation.Move;
        args.Data.SetText(model.Id);

        // Give the dragged element a subtle elevated pill surface while the OS captures its drag visual.
        bool isDark = ActualTheme == ElementTheme.Dark;
        ElementGrid.Background = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(220, 50, 50, 54)
            : Windows.UI.Color.FromArgb(230, 244, 244, 248));
        DispatcherQueue.TryEnqueue(UpdateVisualSurface);
    }

    private void ElementGrid_DropCompleted(UIElement sender, DropCompletedEventArgs args)
    {
        ClearDropIndicators();
        if (Owner is not null)
            Owner.DraggingItemId = null;
        UpdateVisualSurface();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Owner is null
            || !Owner.CanInteract
            || subscribedModel is not { CanReorder: true } model
            || Owner.DraggingItemId is not { } sourceId
            || string.Equals(sourceId, model.Id, StringComparison.Ordinal))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            ClearDropIndicators();
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.IsGlyphVisible = true;
        e.DragUIOverride.IsCaptionVisible = true;
        e.DragUIOverride.IsContentVisible = true;

        bool insertAfter = e.GetPosition(this).Y >= ActualHeight / 2.0;
        TopDropIndicator.Visibility = insertAfter ? Visibility.Collapsed : Visibility.Visible;
        BottomDropIndicator.Visibility = insertAfter ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        ClearDropIndicators();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        ClearDropIndicators();
        if (Owner is null
            || subscribedModel is not { CanReorder: true } model
            || Owner.DraggingItemId is not { } sourceId
            || string.Equals(sourceId, model.Id, StringComparison.Ordinal))
            return;

        Owner.DraggingItemId = null;
        bool insertAfter = e.GetPosition(this).Y >= ActualHeight / 2.0;
        Owner.RaiseItemReordered(sourceId, model.Id, insertAfter);
        e.Handled = true;
    }

    private void ClearDropIndicators()
    {
        TopDropIndicator.Visibility = Visibility.Collapsed;
        BottomDropIndicator.Visibility = Visibility.Collapsed;
    }
}
