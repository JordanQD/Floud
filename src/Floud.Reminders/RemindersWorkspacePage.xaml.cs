using System.ComponentModel;
using System.Globalization;
using Floud.Reminders.Library;
using Floud.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspacePage : Page
{
    private const double InspectorInlineMinWidth = 960;
    private const double ShellTitleSyncButtonInset = 50;
    private const double ShellTitleNoSyncInset = 10;
    private bool syncingTargetList;
    private bool syncingFilterControls;
    private bool isSettingsOpen;
    private float? shellTitleOpacity;

    public RemindersWorkspacePage(RemindersWorkspaceViewModel viewModel)
    {
        ViewModel = viewModel;
        viewModel.AttachAccount();
        InitializeComponent();
        ShellTitleText.Text = ViewModel.Text("AppTitle");
        TitleBarSyncButton.Description = ViewModel.Text("CloudSyncRunning");
        SettingsView.Configure(this, ViewModel.Account, ViewModel.Text("AppTitle"), ViewModel.IsPreview);
        UpdateTitleHostSyncInset();
        SetShellTitleFaded(ViewModel.Account.IsSyncing);

        ApplyLocalizedMenuChrome();
        ConfigureSearchChrome();
        DetailPane.Bind(ViewModel);
        DetailPane.CloseRequested += (_, _) => ViewModel.CloseDetails();
        DetailPane.DeleteRequested += async (_, entry) => await ConfirmAndDeleteReminderAsync(entry);

        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Account.PropertyChanged += Account_PropertyChanged;
        ActualThemeChanged += (_, _) =>
        {
            if (ViewModel.IsReady)
                RefreshNavigation();
        };
        Loaded += Workspace_Loaded;
    }

    private void Account_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CloudAccountViewModel.IsSyncing))
            SetShellTitleFaded(ViewModel.Account.IsSyncing);
        else if (args.PropertyName == nameof(CloudAccountViewModel.ShowLibrary))
            UpdateTitleHostSyncInset();
    }

    private void UpdateTitleHostSyncInset()
    {
        var margin = new Thickness(ViewModel.Account.ShowLibrary ? ShellTitleSyncButtonInset : ShellTitleNoSyncInset, 0, 0, 0);
        if (ShellTitleHost.Margin == margin)
            return;
        ShellTitleHost.Margin = margin;
        WorkspaceTitleBar.RecomputeDragRegions();
    }

    private void SetShellTitleFaded(bool isFaded)
    {
        float targetOpacity = isFaded ? 0f : 1f;
        if (shellTitleOpacity is not null && Math.Abs(shellTitleOpacity.Value - targetOpacity) < 0.001f)
            return;

        shellTitleOpacity = targetOpacity;
        var visual = ElementCompositionPreview.GetElementVisual(ShellTitleHost);
        var compositor = visual.Compositor;

        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(1f, targetOpacity);
        animation.Duration = TimeSpan.FromMilliseconds(isFaded ? 140 : 220);
        if (!isFaded)
            animation.DelayTime = TimeSpan.FromMilliseconds(90);

        visual.StartAnimation("Opacity", animation);
    }

    public RemindersWorkspaceViewModel ViewModel { get; }
    public TitleBar AppTitleBar => WorkspaceTitleBar;

    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hide(bool value) => Show(!value);
    public static Visibility ShowText(string value) => Show(!string.IsNullOrWhiteSpace(value));
    public static double CompletedOpacity(bool completed) => completed ? 0.55 : 1.0;

    private void ApplyLocalizedMenuChrome()
    {
        ToolTipService.SetToolTip(DetailsToggleButton, ViewModel.Text("DetailsPaneTooltip"));
        SortBySubMenu.Text = ViewModel.Text("SortBy");
        SortManualItem.Text = ViewModel.Text("SortByManual");
        SortDueAscItem.Text = ViewModel.Text("SortByDueDateAsc");
        SortDueDescItem.Text = ViewModel.Text("SortByDueDateDesc");
        SortCreatedDescItem.Text = ViewModel.Text("SortByCreationDateDesc");
        SortCreatedAscItem.Text = ViewModel.Text("SortByCreationDateAsc");
        SortPriorityDescItem.Text = ViewModel.Text("SortByPriorityDesc");
        SortPriorityAscItem.Text = ViewModel.Text("SortByPriorityAsc");
        SortTitleAscItem.Text = ViewModel.Text("SortByTitleAsc");
        SortTitleDescItem.Text = ViewModel.Text("SortByTitleDesc");
        UndoDeleteButton.Content = ViewModel.Text("UndoAction");
        NewSectionMenuItem.Text = ViewModel.Text("NewSection");
        ClearCompletedSubMenu.Text = ViewModel.Text("ClearCompleted");
        ClearCompletedAllItem.Text = ViewModel.Text("ClearCompletedAll");
        ClearCompletedMonthItem.Text = ViewModel.Text("ClearCompletedMonth");
        ClearCompletedSixMonthsItem.Text = ViewModel.Text("ClearCompletedSixMonths");
        ClearCompletedYearItem.Text = ViewModel.Text("ClearCompletedYear");
        RefusedRetryButton.Content = ViewModel.Text("RefusedResend");
        RefusedManageButton.Content = ViewModel.Account.Text("CloudManageButton");
        ToolTipService.SetToolTip(TargetListCombo, ViewModel.Text("QuickAddTargetList"));
        ToolTipService.SetToolTip(QuickAddDetailsButton, ViewModel.Text("QuickAddWithDetailsTooltip"));
    }

    private async void Workspace_Loaded(object sender, RoutedEventArgs args)
    {
        Loaded -= Workspace_Loaded;
        if (ViewModel.IsPreview)
            await ViewModel.LoadAsync();
        UpdateInspectorLayout();
    }

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateInspectorLayout();

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) =>
        ListNavigation.IsPaneOpen = !ListNavigation.IsPaneOpen;

    private async void TitleBarSync_Click(object sender, RoutedEventArgs args) =>
        await ViewModel.Account.SyncAsync();

    private void ConfigureSearchChrome()
    {
        syncingFilterControls = true;
        try
        {
            SearchBox.PlaceholderText = ViewModel.Text("SearchPlaceholder");
            SearchBox.ScopeTooltip = ViewModel.Text("SearchScopeTooltip");
            SearchBox.FilterTooltip = ViewModel.Text("SearchFilterTooltip");
            SearchBox.ClearTooltip = ViewModel.Text("SearchClearTooltip");

            ScopeAllListsItem.Text = ViewModel.Text("SearchScopeAllLists");
            ScopeCurrentViewItem.Text = ViewModel.Text("SearchScopeCurrentView");

            FilterFlyoutTitle.Text = ViewModel.Text("FilterFlyoutTitle");
            FilterScopeLabel.Text = ViewModel.Text("FilterScopeLabel");
            FilterStatusLabel.Text = ViewModel.Text("FilterStatusLabel");
            FilterPriorityLabel.Text = ViewModel.Text("FilterPriorityLabel");
            FilterDateLabel.Text = ViewModel.Text("FilterDateLabel");
            FilterOnlyShowLabel.Text = ViewModel.Text("FilterOnlyShowLabel");
            FilterFlaggedCheckBox.Content = ViewModel.Text("FilterFlaggedOnly");
            FilterRepeatingCheckBox.Content = ViewModel.Text("FilterRepeatingOnly");
            ResetFiltersButton.Content = ViewModel.Text("FilterReset");
            CloseFiltersButton.Content = ViewModel.Text("FilterDone");

            FilterScopeCombo.ItemsSource = new[]
            {
                ViewModel.Text("SearchScopeAllLists"),
                ViewModel.Text("SearchScopeCurrentView"),
            };
            FilterScopeCombo.SelectedIndex = ViewModel.SearchScopeIndex;

            FilterStatusCombo.ItemsSource = new[]
            {
                ViewModel.Text("FilterStatusDefault"),
                ViewModel.Text("FilterStatusIncomplete"),
                ViewModel.Text("FilterStatusCompleted"),
            };
            FilterStatusCombo.SelectedIndex = ViewModel.FilterCompletionIndex;

            FilterPriorityCombo.ItemsSource = new[]
            {
                ViewModel.Text("FilterPriorityAny"),
                ViewModel.Text("Priority3"),
                ViewModel.Text("Priority2"),
                ViewModel.Text("Priority1"),
            };
            FilterPriorityCombo.SelectedIndex = ViewModel.FilterPriorityIndex;

            FilterDateCombo.ItemsSource = new[]
            {
                ViewModel.Text("FilterDateAny"),
                ViewModel.Text("FilterDateOverdue"),
                ViewModel.Text("FilterDateToday"),
                ViewModel.Text("FilterDateNext7Days"),
                ViewModel.Text("FilterDateNoDate"),
            };
            FilterDateCombo.SelectedIndex = ViewModel.FilterDateIndex;
        }
        finally
        {
            syncingFilterControls = false;
        }
    }

    private void ScopeAllLists_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSearchScope(ReminderSearchScope.AllLists);

    private void ScopeCurrentView_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSearchScope(ReminderSearchScope.CurrentView);

    private void FilterScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!syncingFilterControls && FilterScopeCombo.SelectedIndex is >= 0 and <= 1)
            ViewModel.SetSearchScope((ReminderSearchScope)FilterScopeCombo.SelectedIndex);
    }

    private void FilterStatusCombo_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!syncingFilterControls && FilterStatusCombo.SelectedIndex is >= 0 and <= 2)
            ViewModel.SetFilterCompletion((ReminderCompletionFilter)FilterStatusCombo.SelectedIndex);
    }

    private void FilterPriorityCombo_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!syncingFilterControls && FilterPriorityCombo.SelectedIndex is >= 0 and <= 3)
            ViewModel.SetFilterPriority((ReminderPriorityFilter)FilterPriorityCombo.SelectedIndex);
    }

    private void FilterDateCombo_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!syncingFilterControls && FilterDateCombo.SelectedIndex is >= 0 and <= 4)
            ViewModel.SetFilterDate((ReminderDateFilter)FilterDateCombo.SelectedIndex);
    }

    private void FilterFlaggedCheckBox_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetFilterFlaggedOnly(FilterFlaggedCheckBox.IsChecked == true);

    private void FilterRepeatingCheckBox_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetFilterRepeatingOnly(FilterRepeatingCheckBox.IsChecked == true);

    private void ResetFiltersButton_Click(object sender, RoutedEventArgs args) =>
        ViewModel.ResetFilters();

    private async void CloseFiltersButton_Click(object sender, RoutedEventArgs args)
    {
        SearchFilterFlyout.Hide();
        await ViewModel.CommitSearchAsync();
    }

    private async void Search_QuerySubmitted(object? sender, string query)
    {
        if (isSettingsOpen)
        {
            SetSettingsOpen(false);
            SelectCurrentDestination();
        }
        await ViewModel.CommitSearchAsync();
        if (ListNavigation.DisplayMode != NavigationViewDisplayMode.Expanded)
            ListNavigation.IsPaneOpen = false;
        (ViewModel.IsGroupedView ? GroupedReminderList : ReminderList).Focus(FocusState.Programmatic);
    }

    private async void Search_QueryCleared(object? sender, EventArgs args) =>
        await ViewModel.ClearCommittedSearchAsync();

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(RemindersWorkspaceViewModel.Destinations):
                RefreshNavigation();
                RefreshTargetListCombo();
                break;
            case nameof(RemindersWorkspaceViewModel.SelectedId):
                SelectCurrentDestination();
                break;
            case nameof(RemindersWorkspaceViewModel.QuickAddTargetListIndex):
                RefreshTargetListCombo();
                break;
            case nameof(RemindersWorkspaceViewModel.IsInspectorOpen):
                UpdateInspectorLayout();
                break;
            case nameof(RemindersWorkspaceViewModel.SelectedReminder):
                SyncListSelection();
                break;
            case nameof(RemindersWorkspaceViewModel.Rows):
            case nameof(RemindersWorkspaceViewModel.GroupedRows):
                DispatcherQueue.TryEnqueue(SyncListSelection);
                break;
        }
    }

    private void SyncListSelection()
    {
        string? selectedId = ViewModel.SelectedReminder?.Id;
        if (ViewModel.IsGroupedView)
        {
            ReminderList.SelectedItem = null;
            ReminderRow? match = selectedId is null
                ? null
                : ViewModel.GroupedRows.SelectMany(g => g).FirstOrDefault(r => r.Id == selectedId);
            if (!ReferenceEquals(GroupedReminderList.SelectedItem, match))
                GroupedReminderList.SelectedItem = match;
        }
        else
        {
            GroupedReminderList.SelectedItem = null;
            ReminderRow? match = selectedId is null
                ? null
                : ViewModel.Rows.FirstOrDefault(r => r.Id == selectedId);
            if (!ReferenceEquals(ReminderList.SelectedItem, match))
                ReminderList.SelectedItem = match;
        }
    }

    private void UpdateInspectorLayout()
    {
        bool wide = ActualWidth >= InspectorInlineMinWidth || ActualWidth <= 0;
        bool showInline = ViewModel.IsInspectorOpen && wide;
        DetailsHostColumn.Width = showInline ? new GridLength(348) : new GridLength(0);
        DetailPane.Visibility = showInline ? Visibility.Visible : Visibility.Collapsed;

        double listAvailableWidth = ActualWidth > 0
            ? ActualWidth - (ListNavigation.IsPaneOpen && ListNavigation.DisplayMode == NavigationViewDisplayMode.Expanded ? 242 : 0) - (showInline ? 348 : 0)
            : 1000;
        ListContentGrid.Padding = listAvailableWidth >= 720
            ? new Thickness(36, 16, 36, 16)
            : new Thickness(20, 12, 18, 14);

        ShellSubtitleText.Visibility = Show(ActualWidth <= 0 || ActualWidth >= 640);
        ShellTitleHost.Visibility = Show(ActualWidth <= 0 || ActualWidth >= 480);
    }

    private void RefreshTargetListCombo()
    {
        syncingTargetList = true;
        try
        {
            TargetListCombo.ItemsSource = ViewModel.Lists.Select(l => l.Name).ToArray();
            TargetListCombo.SelectedIndex = ViewModel.QuickAddTargetListIndex;
        }
        finally
        {
            syncingTargetList = false;
        }
    }

    private void TargetListCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncingTargetList && TargetListCombo.SelectedIndex >= 0)
            ViewModel.QuickAddTargetListIndex = TargetListCombo.SelectedIndex;
    }

    private void RefreshNavigation()
    {
        ListNavigation.MenuItems.Clear();

        bool listsHeader = false;
        bool tagsHeader = false;

        foreach (ReminderDestination destination in ViewModel.Destinations)
        {
            if (destination.Kind == ReminderDestinationKind.Tag)
            {
                if (!tagsHeader)
                {
                    ListNavigation.MenuItems.Add(new NavigationViewItemHeader { Content = ViewModel.Text("TagsHeader") });
                    tagsHeader = true;
                }
            }
            else if (!destination.Pinned)
            {
                if (!listsHeader)
                {
                    ListNavigation.MenuItems.Add(new NavigationViewItemHeader { Content = ViewModel.Text("MyLists") });
                    listsHeader = true;
                }
            }

            ListNavigation.MenuItems.Add(CreateDestinationItem(destination));
        }

        SelectCurrentDestination();
    }

    private NavigationViewItem CreateDestinationItem(ReminderDestination destination)
    {
        IconElement icon = destination.Kind switch
        {
            ReminderDestinationKind.Smart => CreateSmartIcon(destination.Id),
            ReminderDestinationKind.ListGroup => new FontIcon { Glyph = "\uE8B7", FontSize = 16 },
            ReminderDestinationKind.Tag => new FontIcon { Glyph = "\uE8EC", FontSize = 16 },
            _ => ReminderAppearance.CreateEmblemIcon(destination.Emblem, destination.CloudColor, destination.ColorIndex),
        };

        // Keep icon + label alignment consistent across all sidebar rows and overlay a subtle
        // Settings gear badge at the bottom-right of custom smart list icons.
        var iconHost = new Grid
        {
            Width = 22,
            Height = 22,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        iconHost.Children.Add(icon);

        if (destination.Kind == ReminderDestinationKind.CustomSmartList)
        {
            var badgeBg = new Border
            {
                Width = 11,
                Height = 11,
                CornerRadius = new CornerRadius(5.5),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -1, -1),
                Style = (Style)Resources["SmartListGearBadgeStyle"],
                Child = new FontIcon
                {
                    Glyph = "\uE713",
                    FontSize = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Style = (Style)Resources["SmartListGearIconStyle"],
                },
            };
            iconHost.Children.Add(badgeBg);
        }

        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var label = new TextBlock
        {
            Text = destination.Name,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(iconHost, 0);
        Grid.SetColumn(label, 1);
        row.Children.Add(iconHost);
        row.Children.Add(label);

        var item = new NavigationViewItem
        {
            Content = row,
            Tag = destination.Id,
            InfoBadge = destination.Count > 0 ? new InfoBadge { Value = destination.Count } : null,
            SelectsOnInvoked = destination.Kind != ReminderDestinationKind.ListGroup,
        };
        AutomationProperties.SetName(item, destination.Name);
        AutomationProperties.SetAutomationId(item, "Destination-" + destination.Id);

        if (destination.Kind == ReminderDestinationKind.ListGroup && destination.Children is { Count: > 0 } children)
        {
            item.IsExpanded = true;
            foreach (var child in children)
                item.MenuItems.Add(CreateDestinationItem(child));
        }

        return item;
    }

    private static FontIcon CreateSmartIcon(string id) => id switch
    {
        RemindersWorkspaceViewModel.Today => new FontIcon { Glyph = "\uE787", FontSize = 16, Foreground = ReminderAppearance.CreateBrush("#2A82E0", null) },
        RemindersWorkspaceViewModel.Scheduled => new FontIcon { Glyph = "\uE8BF", FontSize = 16, Foreground = ReminderAppearance.CreateBrush("#D84A3F", null) },
        RemindersWorkspaceViewModel.All => new FontIcon { Glyph = "\uE8FD", FontSize = 16, Foreground = ReminderAppearance.CreateBrush("#7A8796", null) },
        RemindersWorkspaceViewModel.Flagged => new FontIcon { Glyph = "\uE7C1", FontSize = 16, Foreground = ReminderAppearance.CreateBrush("#FF9500", null) },
        RemindersWorkspaceViewModel.Urgent => new FontIcon { Glyph = "\uEA8F", FontSize = 16, Foreground = ReminderAppearance.CreateBrush("#FF3B30", null) },
        RemindersWorkspaceViewModel.Completed => new FontIcon { Glyph = "\uE73E", FontSize = 16, Foreground = ReminderAppearance.CreateBrush("#778392", null) },
        _ => new FontIcon { Glyph = "\uE8FD", FontSize = 16 },
    };

    private void SelectCurrentDestination()
    {
        if (isSettingsOpen)
            return;

        NavigationViewItem? match = FindNavItem(ListNavigation.MenuItems, ViewModel.SelectedId);
        if (match is not null && !ReferenceEquals(ListNavigation.SelectedItem, match))
            ListNavigation.SelectedItem = match;
    }

    private static NavigationViewItem? FindNavItem(IList<object> items, string tag)
    {
        foreach (var obj in items)
        {
            if (obj is not NavigationViewItem nav)
                continue;
            if (Equals(nav.Tag, tag))
                return nav;
            if (nav.MenuItems.Count > 0 && FindNavItem(nav.MenuItems, tag) is { } child)
                return child;
        }
        return null;
    }

    private void SetSettingsOpen(bool open)
    {
        if (isSettingsOpen == open)
            return;

        isSettingsOpen = open;
        WorkspaceContentGrid.Visibility = Show(!open);
        SettingsView.Visibility = Show(open);
    }

    private async Task OpenSettingsAsync()
    {
        SetSettingsOpen(true);
        await SettingsView.RefreshAsync();
    }

    private async void ListNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            await OpenSettingsAsync();
            return;
        }

        if (args.SelectedItemContainer is { Tag: string id } && !id.StartsWith("group:", StringComparison.Ordinal))
        {
            SetSettingsOpen(false);
            if (id != ViewModel.SelectedId)
                ViewModel.Select(id);
        }
    }

    private async void ListNavigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is { Tag: "cloud-sync" })
        {
            await ViewModel.Account.SyncAsync();
            return;
        }

        if (args.IsSettingsInvoked)
        {
            if (!isSettingsOpen)
                await OpenSettingsAsync();
            return;
        }

        if (ViewModel.Account.CanAct && args.InvokedItemContainer is { Tag: "new-list" })
        {
            await EditListAsync(null);
            return;
        }

        if (isSettingsOpen && args.InvokedItemContainer is { Tag: string id } && !id.StartsWith("group:", StringComparison.Ordinal))
        {
            SetSettingsOpen(false);
            SelectCurrentDestination();
        }
    }

    private void QuickTitle_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter && ViewModel.QuickAddCommand.CanExecute(null))
        {
            ViewModel.QuickAddCommand.Execute(null);
            args.Handled = true;
        }
    }

    private void QuickParseToggle_Click(object sender, RoutedEventArgs e) => ViewModel.ToggleQuickAddVerbatim();

    private async void QuickAddDetails_Click(object sender, RoutedEventArgs e) => await OpenNewReminderDraftAsync();

    private async Task OpenNewReminderDraftAsync()
    {
        if (!ViewModel.CanQuickAdd || !ViewModel.Account.CanAct)
            return;

        if (ActualWidth >= InspectorInlineMinWidth)
        {
            ViewModel.OpenNewDraft(ViewModel.DraftTitle, openPane: true);
            UpdateInspectorLayout();
            DetailPane.FocusTitle();
            return;
        }

        await ShowNewDraftDialogAsync();
    }

    private void DetailsToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsInspectorOpen && !ViewModel.IsCreatingDraft)
        {
            ViewModel.CloseDetails();
        }
        else if (ViewModel.IsCreatingDraft)
        {
            ViewModel.CloseDetails();
            ViewModel.IsInspectorOpen = true;
        }
        else
        {
            ViewModel.IsInspectorOpen = true;
        }
        DetailsToggleButton.IsChecked = ViewModel.IsDetailsToggleChecked;
    }

    private void ToggleCompleted_Click(object sender, RoutedEventArgs e) => ViewModel.ToggleShowCompleted();

    private void ToggleSubtasks_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
            ViewModel.ToggleSubtasksExpanded(id);
    }

    private async void CompleteReminder_Click(object sender, RoutedEventArgs args)
    {
        if (sender is CheckBox { Tag: string id, IsChecked: bool completed } checkbox && ViewModel.Find(id) is { } entry)
        {
            checkbox.IsEnabled = false;
            try
            {
                if (!await ViewModel.UpdateAsync(entry with { IsCompleted = completed }))
                    checkbox.IsChecked = entry.IsCompleted;
            }
            finally { checkbox.IsEnabled = true; }
        }
    }

    private async void ReminderList_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (ViewModel.Account.CanAct && args.ClickedItem is ReminderRow row)
            await OpenReminderDetailsAsync(row.Entry);
    }

    private async void RowDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Account.CanAct && sender is Button { Tag: string id } && ViewModel.Find(id) is { } entry)
            await OpenReminderDetailsAsync(entry);
    }

    private async void RowUrl_Click(object sender, RoutedEventArgs e)
    {
        if (sender is HyperlinkButton { Tag: string url }
            && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && uri.Scheme is "http" or "https" or "mailto")
        {
            await Launcher.LaunchUriAsync(uri);
        }
    }

    private async Task OpenReminderDetailsAsync(ReminderEntry entry)
    {
        bool wide = ActualWidth >= InspectorInlineMinWidth;
        if (wide)
        {
            await ViewModel.OpenDetailsAsync(entry, openPane: true);
            UpdateInspectorLayout();
            return;
        }

        await ShowDetailsDialogAsync(entry);
    }

    private async void ReminderList_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (!ViewModel.CanReorderCurrentList || args.Items.FirstOrDefault() is not ReminderRow moved)
            return;

        int newIndex = ViewModel.Rows.IndexOf(moved);
        if (newIndex < 0)
            return;

        string? beforeId = newIndex + 1 < ViewModel.Rows.Count ? ViewModel.Rows[newIndex + 1].Id : null;
        await ViewModel.ReorderInManualListAsync(moved.Id, beforeId);
    }

    private void ReminderList_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!ViewModel.Account.CanAct)
            return;

        for (DependencyObject? element = args.OriginalSource as DependencyObject;
             element is not null && element != sender;
             element = VisualTreeHelper.GetParent(element))
        {
            if (element is not FrameworkElement { DataContext: ReminderRow row } anchor)
                continue;

            ReminderEntry entry = row.Entry;
            var menu = new MenuFlyout();
            AddAction(menu, "Details", () => OpenReminderDetailsAsync(entry));
            AddAction(menu, entry.IsCompleted ? "Reopen" : "Complete",
                async () => { await ViewModel.UpdateAsync(entry with { IsCompleted = !entry.IsCompleted }); });
            AddAction(menu, entry.IsFlagged ? "Unflag" : "Flag",
                async () => { await ViewModel.UpdateAsync(entry with { IsFlagged = !entry.IsFlagged }); });

            menu.Items.Add(new MenuFlyoutSeparator());
            if (entry.ParentId is null)
            {
                AddAction(menu, "AddSubtask", () => AddSubtaskDialogAsync(entry));
                if (ViewModel.CanIndent(entry))
                    AddAction(menu, "IndentSubtask", async () => { await ViewModel.IndentSubtaskAsync(entry); });
            }
            else
            {
                AddAction(menu, "OutdentSubtask", async () => { await ViewModel.OutdentSubtaskAsync(entry); });
            }

            var secs = ViewModel.CurrentSections;
            if (secs.Count > 0 && ViewModel.ActiveList?.Id == entry.ListId)
            {
                var moveSub = new MenuFlyoutSubItem { Text = ViewModel.Text("MoveToSection") };
                var noneItem = new MenuFlyoutItem { Text = ViewModel.Text("SectionNone") };
                noneItem.Click += async (_, _) => await ViewModel.MoveToSectionAsync(entry, null);
                moveSub.Items.Add(noneItem);
                foreach (var sec in secs)
                {
                    string secId = sec.Id;
                    var secItem = new MenuFlyoutItem { Text = sec.Title };
                    secItem.Click += async (_, _) => await ViewModel.MoveToSectionAsync(entry, secId);
                    moveSub.Items.Add(secItem);
                }
                menu.Items.Add(moveSub);
            }

            menu.Items.Add(new MenuFlyoutSeparator());
            AddAction(menu, "DeleteReminder", () => ConfirmAndDeleteReminderAsync(entry));

            if (args.TryGetPosition(anchor, out var position))
                menu.ShowAt(anchor, new FlyoutShowOptions { Position = position });
            else
                menu.ShowAt(anchor);
            args.Handled = true;
            break;
        }
    }

    private void AddAction(MenuFlyout menu, string key, Func<Task> action)
    {
        var item = new MenuFlyoutItem { Text = ViewModel.Text(key) };
        AutomationProperties.SetAutomationId(item, key);
        item.Click += async (_, _) => await action();
        menu.Items.Add(item);
    }

    private async void RefusedRetry_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.RefusedChanges.FirstOrDefault() is { } first)
            await ViewModel.ResendRefusedChangeAsync(first.Id);
    }

    private async void ManageSyncQueue_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsPreview && ViewModel.Account.ShowLibrary)
            await SyncChangesDialog.ShowAsync(this, ViewModel.Account);
    }

    private void TransientNotice_Closed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.DismissTransientNotice();

    private void UndoDeleteBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => ViewModel.DismissUndoDelete();

    private async void UndoDelete_Click(object sender, RoutedEventArgs e) => await ViewModel.UndoLastDeleteAsync();

    private async void UndoDelete_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!ViewModel.HasUndoDelete)
            return;
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox)
            return;
        args.Handled = true;
        await ViewModel.UndoLastDeleteAsync();
    }

    private void FocusQuickAdd_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ViewModel.CanQuickAdd)
        {
            QuickTitle.Focus(FocusState.Programmatic);
            args.Handled = true;
        }
    }

    private async void NewDraftWithDetails_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ViewModel.CanQuickAdd && ViewModel.Account.CanAct)
        {
            args.Handled = true;
            await OpenNewReminderDraftAsync();
        }
    }

    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ViewModel.IsReady)
        {
            SearchBox.FocusInput();
            args.Handled = true;
        }
    }

    private void Escape_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (isSettingsOpen)
        {
            SetSettingsOpen(false);
            SelectCurrentDestination();
            args.Handled = true;
            return;
        }

        if (ViewModel.IsInspectorOpen)
        {
            ViewModel.CloseDetails();
            args.Handled = true;
        }
    }
}
