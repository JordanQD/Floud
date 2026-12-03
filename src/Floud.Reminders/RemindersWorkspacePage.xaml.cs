using Floud.UI;
using System.ComponentModel;
using System.Globalization;
using Floud.Reminders.Library;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspacePage : Page
{
    private static readonly Color[] ListColors =
        [Colors.DodgerBlue, Colors.MediumSeaGreen, Colors.MediumPurple, Colors.DarkOrange, Colors.HotPink];

    public RemindersWorkspacePage(RemindersWorkspaceViewModel viewModel)
    {
        ViewModel = viewModel;
        viewModel.AttachAccount();
        InitializeComponent();
        WorkspaceTitleBar.Title = ViewModel.Text("AppTitle");
        if (ViewModel.IsPreview)
            WorkspaceTitleBar.Subtitle = ViewModel.Text("PreviewLabel");
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Loaded += Workspace_Loaded;
    }

    public RemindersWorkspaceViewModel ViewModel { get; }
    public TitleBar AppTitleBar => WorkspaceTitleBar;

    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hide(bool value) => Show(!value);
    public static Visibility ShowText(string value) => Show(!string.IsNullOrWhiteSpace(value));

    private async void Workspace_Loaded(object sender, RoutedEventArgs args)
    {
        Loaded -= Workspace_Loaded;
        if (ViewModel.IsPreview)
            await ViewModel.LoadAsync();
    }

    private void ListNavigation_Loaded(object sender, RoutedEventArgs args)
    {
        if (ListNavigation.SettingsItem is NavigationViewItem settings)
            settings.SelectsOnInvoked = false;
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) =>
        ListNavigation.IsPaneOpen = !ListNavigation.IsPaneOpen;

    private void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (ListNavigation.DisplayMode != NavigationViewDisplayMode.Expanded)
            ListNavigation.IsPaneOpen = false;
        ReminderList.Focus(FocusState.Programmatic);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(RemindersWorkspaceViewModel.Destinations))
            RefreshNavigation();
        else if (args.PropertyName == nameof(RemindersWorkspaceViewModel.SelectedId))
            SelectCurrentDestination();
    }

    private void RefreshNavigation()
    {
        // Keep native item containers when only counts or labels changed.
        var items = ListNavigation.MenuItems.OfType<NavigationViewItem>()
            .ToDictionary(item => (string)item.Tag);
        var destinations = ViewModel.Destinations;
        if (items.Count != destinations.Count || destinations.Any(destination => !items.ContainsKey(destination.Id)))
        {
            bool listsHeaderAdded = false;
            ListNavigation.MenuItems.Clear();
            foreach (ReminderDestination destination in destinations)
            {
                if (destination.ColorIndex.HasValue && !listsHeaderAdded)
                {
                    ListNavigation.MenuItems.Add(new NavigationViewItemHeader { Content = ViewModel.Text("MyLists") });
                    listsHeaderAdded = true;
                }
                ListNavigation.MenuItems.Add(CreateDestination(destination));
            }
            SelectCurrentDestination();
            return;
        }

        foreach (ReminderDestination destination in destinations)
        {
            var item = items[destination.Id];
            item.Content = destination.Name;
            item.InfoBadge.Value = destination.Count;
            if (destination.ColorIndex is int color)
                ApplyListColor(item.Icon, destination, color);
        }
    }

    private NavigationViewItem CreateDestination(ReminderDestination destination)
    {
        Symbol symbol = destination.Id switch
        {
            RemindersWorkspaceViewModel.Today => Symbol.CalendarDay,
            RemindersWorkspaceViewModel.Scheduled => Symbol.Calendar,
            RemindersWorkspaceViewModel.All => Symbol.List,
            RemindersWorkspaceViewModel.Flagged => Symbol.Flag,
            RemindersWorkspaceViewModel.Completed => Symbol.Accept,
            _ => Symbol.List,
        };
        var icon = new SymbolIcon(symbol);
        if (destination.ColorIndex is int color)
            ApplyListColor(icon, destination, color);

        var item = new NavigationViewItem
        {
            Content = destination.Name,
            Icon = icon,
            Tag = destination.Id,
            InfoBadge = new InfoBadge { Value = destination.Count },
        };
        AutomationProperties.SetAutomationId(item, "Destination-" + destination.Id);
        return item;
    }

    private void ApplyListColor(IconElement icon, ReminderDestination destination, int previewColor)
    {
        if (ViewModel.IsPreview)
        {
            icon.Foreground = new SolidColorBrush(ListColors[previewColor]);
            return;
        }

        string? value = destination.CloudColor?.TrimStart('#');
        if (value is { Length: 6 or 8 }
            && uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            icon.Foreground = new SolidColorBrush(Color.FromArgb(255,
                (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }
    }

    private void SelectCurrentDestination() =>
        ListNavigation.SelectedItem = ListNavigation.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(item => Equals(item.Tag, ViewModel.SelectedId));

    private void ListNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is { Tag: string id } && id != ViewModel.SelectedId)
            ViewModel.Select(id);
    }

    private async void ListNavigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is { Tag: "cloud-sync" })
        {
            await ViewModel.Account.SyncAsync();
            return;
        }

        if (args.IsSettingsInvoked && !ViewModel.IsPreview)
        {
            await Task.Yield();
            await CloudSettings.ShowAsync(this, ViewModel.Account);
            return;
        }

        if (args.IsSettingsInvoked)
        {
            await Task.Yield();
            await ShowAppearanceAsync();
        }
        else if (ViewModel.Account.CanAct && args.InvokedItemContainer is { Tag: "new-list" })
        {
            await EditListAsync(null);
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
            await EditReminderAsync(row.Entry);
    }

    private void ReminderList_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!ViewModel.Account.CanAct)
            return;

        for (DependencyObject? element = args.OriginalSource as DependencyObject;
             element is not null && element != ReminderList;
             element = VisualTreeHelper.GetParent(element))
        {
            if (element is not FrameworkElement { DataContext: ReminderRow row } anchor)
                continue;

            ReminderEntry entry = row.Entry;
            var menu = new MenuFlyout();
            AddAction(menu, "Details", async () => await EditReminderAsync(entry));
            AddAction(menu, entry.IsCompleted ? "Reopen" : "Complete",
                async () => { await ViewModel.UpdateAsync(entry with { IsCompleted = !entry.IsCompleted }); });
            AddAction(menu, entry.IsFlagged ? "Unflag" : "Flag",
                async () => { await ViewModel.UpdateAsync(entry with { IsFlagged = !entry.IsFlagged }); });
            menu.Items.Add(new MenuFlyoutSeparator());
            AddAction(menu, "DeleteReminder", async () =>
            {
                string message = ViewModel.IsPreview ? entry.Title
                    : string.Format(CultureInfo.CurrentCulture, ViewModel.Text("CloudDeleteReminderMessage"), entry.Title);
                if (await ConfirmDeleteAsync("DeleteReminder", message))
                    await ViewModel.DeleteAsync(entry);
            });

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
}
