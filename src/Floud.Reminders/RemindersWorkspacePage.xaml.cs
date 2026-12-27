using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Floud.Reminders.Library;
using Floud.UI;
using Floud.UI.Controls;
using Microsoft.UI.Composition;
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
    private bool isTagsExpanded;
    private sealed record GroupContainer(StackPanel Root, TextBlock TitleText, ListView InnerList);

    private readonly HashSet<string> collapsedListGroups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GroupContainer> groupContainers = new(StringComparer.Ordinal);
    private bool? wasWideLayout;
    private bool promptingUnsavedChanges;
    private float? shellTitleOpacity;

    public RemindersWorkspacePage(RemindersWorkspaceViewModel viewModel)
    {
        ViewModel = viewModel;
        viewModel.AttachAccount();
        viewModel.GroupedRowsApplied += ViewModel_GroupedRowsApplied;
        viewModel.ListTransitionRequested += ViewModel_ListTransitionRequested;
        InitializeComponent();
        ShellTitleText.Text = ViewModel.Text("AppTitle");
        TitleBarSyncButton.Description = ViewModel.Text("CloudSyncRunning");
        SettingsView.Configure(this, ViewModel.Account, ViewModel.Text("AppTitle"), ViewModel.IsPreview);
        AppUpdateCoordinator.StartBackgroundUpdateCheck(
            DispatcherQueue,
            ViewModel.IsPreview,
            ViewModel.Account.Text,
            FloatingToast,
            () => _ = OpenSettingsAsync());
        UpdateTitleHostSyncInset();
        SetShellTitleFaded(ViewModel.Account.IsSyncing);

        ApplyLocalizedMenuChrome();
        ConfigureSearchChrome();
        DetailPane.Bind(ViewModel);
        DetailPane.CloseRequested += (_, _) => ViewModel.CloseDetails();
        DetailPane.DeleteRequested += async (_, entry) => await ConfirmAndDeleteReminderAsync(entry);

        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Account.PropertyChanged += Account_PropertyChanged;
        ListContentGrid.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ListContentGrid.PointerPressed += ListContentGrid_PointerPressed;
        InitializeSidebarFooter();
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
        if (!ListNavigation.IsExpandedDisplayMode)
            ListNavigation.IsPaneOpen = false;
        (ViewModel.IsGroupedView ? (Control)GroupedReminderList : ReminderList).Focus(FocusState.Programmatic);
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
                DispatcherQueue.TryEnqueue(SyncListSelection);
                break;
            case nameof(RemindersWorkspaceViewModel.GroupedRows):
                SyncGroupedPanel();
                DispatcherQueue.TryEnqueue(SyncListSelection);
                break;
            case nameof(RemindersWorkspaceViewModel.UndoDeleteMessage):
                if (ViewModel.HasUndoDelete)
                {
                    FloatingToast.Show(
                        ViewModel.UndoDeleteMessage,
                        InfoBarSeverity.Informational,
                        actionLabel: ViewModel.Text("UndoAction"),
                        onAction: () => _ = ViewModel.UndoLastDeleteAsync(),
                        onDismissed: () => ViewModel.DismissUndoDelete());
                }
                break;
            case nameof(RemindersWorkspaceViewModel.TransientNotice):
                if (ViewModel.HasTransientNotice)
                {
                    FloatingToast.Show(
                        ViewModel.TransientNotice,
                        InfoBarSeverity.Success,
                        onDismissed: () => ViewModel.DismissTransientNotice());
                }
                break;
        }
    }

    private void SyncListSelection()
    {
        string? selectedId = ViewModel.SelectedReminder?.Id;
        if (ViewModel.IsGroupedView)
        {
            ReminderList.SelectedItem = null;
            foreach (var group in ViewModel.GroupedRows)
            {
                if (!groupContainers.TryGetValue(group.Key, out var container))
                    continue;
                ReminderRow? match = selectedId is null
                    ? null
                    : group.FirstOrDefault(r => r.Id == selectedId);
                if (!ReferenceEquals(container.InnerList.SelectedItem, match))
                    container.InnerList.SelectedItem = match;
            }
        }
        else
        {
            foreach (var container in groupContainers.Values)
            {
                if (container.InnerList.SelectedItem is not null)
                    container.InnerList.SelectedItem = null;
            }
            ReminderRow? match = selectedId is null
                ? null
                : ViewModel.Rows.FirstOrDefault(r => r.Id == selectedId);
            if (!ReferenceEquals(ReminderList.SelectedItem, match))
                ReminderList.SelectedItem = match;
        }
    }

    private void ViewModel_GroupedRowsApplied(object? sender, EventArgs args)
    {
        SyncGroupedPanel();
        SyncListSelection();
    }

    private void ViewModel_ListTransitionRequested(object? sender, EventArgs args)
    {
        UIElement target = ViewModel.IsGroupedView ? GroupedReminderList : ReminderList;
        MotionHelper.PlayEntrance(target);
    }

    private void SyncGroupedPanel()
    {
        var groups = ViewModel.GroupedRows;
        if (groups.Count == 0)
        {
            if (GroupedReminderPanel.Children.Count > 0)
                GroupedReminderPanel.Children.Clear();
            groupContainers.Clear();
            return;
        }

        var activeKeys = groups.Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        foreach (string staleKey in groupContainers.Keys.Where(k => !activeKeys.Contains(k)).ToList())
        {
            GroupedReminderPanel.Children.Remove(groupContainers[staleKey].Root);
            groupContainers.Remove(staleKey);
        }

        for (int i = 0; i < groups.Count; i++)
        {
            ReminderRowGroup group = groups[i];
            if (groupContainers.TryGetValue(group.Key, out var existing))
            {
                if (!string.Equals(existing.TitleText.Text, group.Title, StringComparison.Ordinal))
                    existing.TitleText.Text = group.Title;
                if (!ReferenceEquals(existing.InnerList.ItemsSource, group))
                    existing.InnerList.ItemsSource = group;

                int currentIdx = GroupedReminderPanel.Children.IndexOf(existing.Root);
                if (currentIdx >= 0 && currentIdx != i)
                    GroupedReminderPanel.Children.Move((uint)currentIdx, (uint)i);
            }
            else
            {
                var created = CreateGroupContainer(group);
                groupContainers[group.Key] = created;
                GroupedReminderPanel.Children.Insert(i, created.Root);
            }
        }
    }

    private GroupContainer CreateGroupContainer(ReminderRowGroup group)
    {
        var headerBorder = (Border)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Margin="12,12,12,4"
                    Padding="0,0,0,4"
                    BorderBrush="{ThemeResource DividerStrokeColorDefaultBrush}"
                    BorderThickness="0,0,0,1">
                <Grid ColumnDefinitions="Auto,*,Auto">
                    <Ellipse Width="10" Height="10" Margin="0,0,8,0" VerticalAlignment="Center" Visibility="Collapsed" />
                    <TextBlock Grid.Column="1" VerticalAlignment="Center" FontSize="14" FontWeight="SemiBold"
                               Foreground="{ThemeResource TextFillColorPrimaryBrush}" />
                    <Button Grid.Column="2" Height="24" Padding="6,0" FontSize="12" VerticalAlignment="Center"
                            Background="Transparent" BorderThickness="0" Visibility="Collapsed">
                        <FontIcon FontSize="12" Foreground="{ThemeResource TextFillColorSecondaryBrush}" Glyph="&#xE712;" />
                    </Button>
                </Grid>
            </Border>
            """);

        var headerGrid = (Grid)headerBorder.Child;
        var dot = (Microsoft.UI.Xaml.Shapes.Ellipse)headerGrid.Children[0];
        var titleText = (TextBlock)headerGrid.Children[1];
        var actionsBtn = (Button)headerGrid.Children[2];

        if (group.HasColorDot)
        {
            dot.Fill = group.ColorBrush;
            dot.Visibility = Visibility.Visible;
        }
        titleText.Text = group.Title;
        if (group.CanRenameSection)
        {
            actionsBtn.Tag = group.SectionId;
            actionsBtn.Visibility = Visibility.Visible;
            actionsBtn.Click += SectionActionsButton_Click;
        }

        var innerList = new ListView
        {
            IsItemClickEnabled = true,
            SelectionMode = ListViewSelectionMode.Single,
            ItemContainerStyle = (Style)Resources["ReminderListViewItemStyle"],
            ItemTemplate = (DataTemplate)Resources["ReminderRowTemplate"],
            ItemsSource = group,
            ItemContainerTransitions = [],
        };
        ScrollViewer.SetVerticalScrollMode(innerList, ScrollMode.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(innerList, ScrollBarVisibility.Disabled);
        ScrollViewer.SetHorizontalScrollMode(innerList, ScrollMode.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(innerList, ScrollBarVisibility.Disabled);
        innerList.ItemClick += ReminderList_ItemClick;
        innerList.ContextRequested += ReminderList_ContextRequested;

        var root = new StackPanel { Tag = group.Key };
        root.Children.Add(headerBorder);
        root.Children.Add(innerList);
        root.Loaded += GroupRoot_Loaded;
        return new GroupContainer(root, titleText, innerList);
    }

    private void GroupRoot_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
            return;
        element.Loaded -= GroupRoot_Loaded;

        // Attach Composition Offset ImplicitAnimation after first layout pass so initial load doesn't fly in,
        // while subsequent moves / removals / expansions animate smoothly at 60fps.
        DispatcherQueue.TryEnqueue(() =>
        {
            Visual visual = ElementCompositionPreview.GetElementVisual(element);
            Compositor compositor = visual.Compositor;

            Vector3KeyFrameAnimation offsetAnim = compositor.CreateVector3KeyFrameAnimation();
            offsetAnim.Target = "Offset";
            offsetAnim.Duration = TimeSpan.FromMilliseconds(260);
            CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 1.0f));
            offsetAnim.InsertExpressionKeyFrame(1.0f, "this.FinalValue", ease);

            ImplicitAnimationCollection implicitAnims = compositor.CreateImplicitAnimationCollection();
            implicitAnims["Offset"] = offsetAnim;
            visual.ImplicitAnimations = implicitAnims;
        });
    }

    private void UpdateInspectorLayout()
    {
        bool wide = ActualWidth >= InspectorInlineMinWidth || ActualWidth <= 0;
        bool shrunkFromWide = wasWideLayout == true && !wide;
        wasWideLayout = wide;

        DetailsHostColumn.Width = wide ? new GridLength(348) : new GridLength(0);
        DetailPane.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;

        ListContentGrid.Padding = wide
            ? new Thickness(36, 16, 36, 16)
            : new Thickness(20, 12, 20, 14);

        ShellSubtitleText.Visibility = Show(ActualWidth <= 0 || ActualWidth >= 640);
        ShellTitleHost.Visibility = Show(ActualWidth <= 0 || ActualWidth >= 480);

        if (shrunkFromWide && DetailPane.HasUnsavedChanges() && !promptingUnsavedChanges)
            _ = PromptUnsavedChangesOnShrinkAsync();
    }

    private async Task PromptUnsavedChangesOnShrinkAsync()
    {
        if (promptingUnsavedChanges || XamlRoot is null)
            return;
        promptingUnsavedChanges = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = ViewModel.Text("UnsavedChangesTitle"),
                Content = ViewModel.Text("UnsavedChangesMessage"),
                PrimaryButtonText = ViewModel.Text("Save"),
                SecondaryButtonText = ViewModel.Text("DiscardChanges"),
                CloseButtonText = ViewModel.Text("Cancel"),
                DefaultButton = ContentDialogButton.Primary,
            }.EnableEscapeClose();

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
                await DetailPane.CommitAsync();
            else if (result == ContentDialogResult.Secondary)
                ViewModel.CloseDetails();
        }
        finally
        {
            promptingUnsavedChanges = false;
        }
    }

    private void QuickTitle_GotFocus(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanQuickAdd || !ViewModel.Account.CanAct)
            return;
        if (ActualWidth >= InspectorInlineMinWidth && !ViewModel.IsCreatingDraft)
            ViewModel.OpenNewDraft(QuickTitle.Text, openPane: true);
    }

    private void QuickTitle_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ActualWidth < InspectorInlineMinWidth || !ViewModel.CanQuickAdd || !ViewModel.Account.CanAct)
            return;
        if (!ViewModel.IsCreatingDraft && !string.IsNullOrEmpty(QuickTitle.Text))
            ViewModel.OpenNewDraft(QuickTitle.Text, openPane: true);
        if (ViewModel.IsCreatingDraft)
            DetailPane.SyncDraftTitle(QuickTitle.Text);
    }

    private void ListContentGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!ViewModel.HasSelectedReminder)
            return;

        for (DependencyObject? current = e.OriginalSource as DependencyObject;
             current is not null && !ReferenceEquals(current, ListContentGrid);
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is ListViewItem or ButtonBase or TextBox or ComboBox or CheckBox)
                return;
        }

        ViewModel.CloseDetails();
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

    private void InitializeSidebarFooter()
    {
        ListNavigation.FooterItems.Clear();
        ListNavigation.FooterItems.Add(new FloudSidebarItemModel
        {
            Id = "new-list",
            Text = ViewModel.Text("NewListText"),
            IconGlyph = "\uE710",
            IsSelectable = false,
        });
        ListNavigation.FooterItems.Add(new FloudSidebarItemModel
        {
            Id = "settings",
            Text = ViewModel.Text("Settings"),
            CustomIconFactory = () => new AnimatedIcon
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(2, 0, 2, 0),
                Source = new Microsoft.UI.Xaml.Controls.AnimatedVisuals.AnimatedSettingsVisualSource(),
                FallbackIconSource = new SymbolIconSource { Symbol = Symbol.Setting },
            },
            IsSelectable = true,
        });
    }

    private void RefreshNavigation()
    {
        ListNavigation.MenuItems.Clear();

        bool listsHeader = false;
        List<ReminderDestination> tagDestinations = [];

        foreach (ReminderDestination destination in ViewModel.Destinations)
        {
            if (destination.Kind == ReminderDestinationKind.Tag)
            {
                tagDestinations.Add(destination);
                continue;
            }

            if (!destination.Pinned && !listsHeader)
            {
                ListNavigation.MenuItems.Add(new FloudSidebarItemModel
                {
                    Id = "header:my-lists",
                    Text = ViewModel.Text("MyLists"),
                    IsHeader = true,
                    IsSelectable = false,
                });
                listsHeader = true;
            }

            if (destination.Kind == ReminderDestinationKind.ListGroup && destination.Children is { Count: > 0 } children)
            {
                bool expanded = !collapsedListGroups.Contains(destination.Id)
                    || children.Any(child => child.Id == ViewModel.SelectedId);
                ListNavigation.MenuItems.Add(new FloudSidebarItemModel
                {
                    Id = destination.Id,
                    Text = destination.Name,
                    Count = destination.Count,
                    IconGlyph = "\uE8B7",
                    IsExpandable = true,
                    IsSelectable = false,
                    IsExpanded = expanded,
                    Tag = destination,
                });

                if (expanded)
                {
                    foreach (ReminderDestination child in children)
                        ListNavigation.MenuItems.Add(CreateDestinationModel(child, indentWidth: 20));
                }
            }
            else
            {
                ListNavigation.MenuItems.Add(CreateDestinationModel(destination));
            }
        }

        if (tagDestinations.Count > 0)
        {
            ListNavigation.MenuItems.Add(new FloudSidebarItemModel { Id = "sep:tags", IsSeparator = true });
            bool selectedIsTag = tagDestinations.Any(t => t.Id == ViewModel.SelectedId);
            bool expanded = isTagsExpanded || selectedIsTag;
            isTagsExpanded = expanded;
            ListNavigation.MenuItems.Add(new FloudSidebarItemModel
            {
                Id = "group:tags",
                Text = ViewModel.Text("TagsHeader"),
                IconGlyph = "\uE8EC",
                IsExpandable = true,
                IsSelectable = false,
                IsExpanded = expanded,
            });

            if (expanded)
            {
                foreach (ReminderDestination tagDestination in tagDestinations)
                {
                    ListNavigation.MenuItems.Add(new FloudSidebarItemModel
                    {
                        Id = tagDestination.Id,
                        Text = tagDestination.Name,
                        Count = tagDestination.Count,
                        IndentWidth = 28,
                        Tag = tagDestination,
                    });
                }
            }
        }

        SelectCurrentDestination();
    }

    private FloudSidebarItemModel CreateDestinationModel(ReminderDestination destination, double indentWidth = 0)
    {
        return new FloudSidebarItemModel
        {
            Id = destination.Id,
            Text = destination.Name,
            Count = destination.Count,
            IndentWidth = indentWidth,
            CustomIconFactory = () => BuildDestinationIcon(destination),
            Tag = destination,
        };
    }

    private UIElement BuildDestinationIcon(ReminderDestination destination)
    {
        IconElement icon = destination.Kind switch
        {
            ReminderDestinationKind.Smart => CreateSmartIcon(destination.Id),
            ReminderDestinationKind.ListGroup => new FontIcon { Glyph = "\uE8B7", FontSize = 16 },
            _ => ReminderAppearance.CreateEmblemIcon(destination.Emblem, destination.CloudColor, destination.ColorIndex),
        };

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

        return iconHost;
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
        {
            ListNavigation.SelectById("settings");
            return;
        }

        ListNavigation.SelectById(ViewModel.SelectedId);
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
        SelectCurrentDestination();
        await SettingsView.RefreshAsync();
    }

    private async void ListNavigation_ItemInvoked(object? sender, FloudSidebarItemModel item)
    {
        if (item.Id == "group:tags")
        {
            isTagsExpanded = !isTagsExpanded;
            RefreshNavigation();
            return;
        }

        if (item.Id.StartsWith("group:", StringComparison.Ordinal))
        {
            if (!collapsedListGroups.Add(item.Id))
                collapsedListGroups.Remove(item.Id);
            RefreshNavigation();
            return;
        }

        if (item.Id == "settings")
        {
            if (!isSettingsOpen)
                await OpenSettingsAsync();
            if (!ListNavigation.IsExpandedDisplayMode)
                ListNavigation.IsPaneOpen = false;
            return;
        }

        if (item.Id == "new-list")
        {
            if (ViewModel.Account.CanAct)
                await EditListAsync(null);
            return;
        }

        SetSettingsOpen(false);
        if (item.Id != ViewModel.SelectedId)
            ViewModel.Select(item.Id);
        SelectCurrentDestination();
        if (!ListNavigation.IsExpandedDisplayMode)
            ListNavigation.IsPaneOpen = false;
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
