using System.Globalization;
using Floud.Reminders.Controls;
using Floud.Reminders.Library;
using Floud.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspacePage
{
    private async Task ShowDetailsDialogAsync(ReminderEntry entry)
    {
        await ViewModel.OpenDetailsAsync(entry, openPane: false);
        double scrollMaxHeight = ActualHeight > 0 ? Math.Clamp(ActualHeight - 230, 260, 560) : 480;
        var editor = new ReminderDetailPaneControl { ShowChrome = false, DialogScrollMaxHeight = scrollMaxHeight };
        editor.Bind(ViewModel);

        var dialog = Dialog("Details", "Save", editor);
        dialog.Title = new TextBlock { Text = ViewModel.Text("Details"), Margin = new Thickness(24, 0, 24, 0) };
        dialog.Padding = new Thickness(0, 24, 0, 0);
        dialog.Resources["ContentDialogMinWidth"] = 420.0;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = !await editor.CommitAsync();
            }
            finally { deferral.Complete(); }
        };
        await dialog.ShowAsync();
        ViewModel.CloseDetails();
    }

    private async Task ShowNewDraftDialogAsync()
    {
        ViewModel.OpenNewDraft(ViewModel.DraftTitle, openPane: false);
        double scrollMaxHeight = ActualHeight > 0 ? Math.Clamp(ActualHeight - 230, 260, 560) : 480;
        var editor = new ReminderDetailPaneControl { ShowChrome = false, DialogScrollMaxHeight = scrollMaxHeight };
        editor.Bind(ViewModel);

        var dialog = Dialog("NewReminderDetails", "Save", editor);
        dialog.Title = new TextBlock { Text = ViewModel.Text("NewReminderDetails"), Margin = new Thickness(24, 0, 24, 0) };
        dialog.Padding = new Thickness(0, 24, 0, 0);
        dialog.Resources["ContentDialogMinWidth"] = 420.0;
        dialog.Opened += (_, _) => editor.FocusTitle();
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = !await editor.CommitAsync();
            }
            finally { deferral.Complete(); }
        };
        await dialog.ShowAsync();
        ViewModel.CloseDetails();
    }

    private async Task ConfirmAndDeleteReminderAsync(ReminderEntry entry)
    {
        string message = ViewModel.IsPreview ? entry.Title
            : string.Format(CultureInfo.CurrentCulture, ViewModel.Text("CloudDeleteReminderMessage"), entry.Title);
        if (await ConfirmDeleteAsync("DeleteReminder", message))
            await ViewModel.DeleteAsync(entry);
    }

    private async Task AddSubtaskDialogAsync(ReminderEntry parent)
    {
        var input = Label(new TextBox
        {
            PlaceholderText = ViewModel.Text("SubtaskTitlePlaceholder"),
            MaxLength = 200,
        }, "SubtaskTitleInput");
        var dialog = Dialog("AddSubtask", "Save", input);
        dialog.IsPrimaryButtonEnabled = false;
        input.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(input.Text);
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.CreateSubtaskAsync(parent, input.Text.Trim());
    }

    private void ListActions_Opening(object sender, object args)
    {
        DeleteListItem.IsEnabled = ViewModel.ActiveList is { } list && ViewModel.CanDeleteList(list);
        string activeSort = ViewModel.ActiveListSorting;
        foreach (var item in SortBySubMenu.Items.OfType<ToggleMenuFlyoutItem>())
            item.IsChecked = string.Equals(item.Tag as string, activeSort, StringComparison.Ordinal);
    }

    private async void SortByList_Click(object sender, RoutedEventArgs args)
    {
        if (sender is ToggleMenuFlyoutItem { Tag: string sorting })
            await ViewModel.SetActiveListSortingAsync(sorting);
    }

    private async void NewSection_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.ActiveList is not { } list)
            return;

        var input = Label(new TextBox { PlaceholderText = ViewModel.Text("SectionName"), MaxLength = 80 }, "SectionNameInput");
        var dialog = Dialog("NewSection", "Save", input);
        dialog.IsPrimaryButtonEnabled = false;
        input.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(input.Text);
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.CreateSectionAsync(list.Id, input.Text.Trim());
    }

    private void SectionActionsButton_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string sectionId } button)
            return;
        var currentSections = ViewModel.CurrentSections.ToList();
        int idx = currentSections.FindIndex(s => s.Id == sectionId);
        if (idx < 0)
            return;
        var current = currentSections[idx];

        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };

        var renameItem = new MenuFlyoutItem
        {
            Text = ViewModel.Text("RenameSection"),
            Icon = new FontIcon { Glyph = "\uE70F" },
        };
        renameItem.Click += async (_, _) => await ShowRenameSectionDialogAsync(current);
        menu.Items.Add(renameItem);

        if (currentSections.Count > 1)
        {
            menu.Items.Add(new MenuFlyoutSeparator());

            var moveUpItem = new MenuFlyoutItem
            {
                Text = ViewModel.Text("MoveSectionUp"),
                Icon = new FontIcon { Glyph = "\uE74A" },
                IsEnabled = idx > 0,
            };
            moveUpItem.Click += async (_, _) => await ViewModel.MoveSectionAsync(sectionId, -1);
            menu.Items.Add(moveUpItem);

            var moveDownItem = new MenuFlyoutItem
            {
                Text = ViewModel.Text("MoveSectionDown"),
                Icon = new FontIcon { Glyph = "\uE74B" },
                IsEnabled = idx < currentSections.Count - 1,
            };
            moveDownItem.Click += async (_, _) => await ViewModel.MoveSectionAsync(sectionId, 1);
            menu.Items.Add(moveDownItem);

            var reorderItem = new MenuFlyoutItem
            {
                Text = ViewModel.Text("ReorderSections"),
                Icon = new FontIcon { Glyph = "\uE8CB" },
            };
            reorderItem.Click += async (_, _) => await ShowReorderSectionsDialogAsync();
            menu.Items.Add(reorderItem);
        }

        menu.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem
        {
            Text = ViewModel.Text("DeleteSection"),
            Icon = new FontIcon { Glyph = "\uE74D" },
        };
        deleteItem.Click += async (_, _) => await ConfirmDeleteSectionAsync(current);
        menu.Items.Add(deleteItem);

        menu.ShowAt(button);
    }

    private async Task ShowRenameSectionDialogAsync(ReminderSectionInfo current)
    {
        var input = Label(new TextBox
        {
            PlaceholderText = ViewModel.Text("SectionName"),
            Text = current.Title,
            MaxLength = 80,
        }, "RenameSectionInput");
        var dialog = Dialog("RenameSection", "Save", input);
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(input.Text);
        input.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(input.Text);
        dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.RenameSectionAsync(current.Id, input.Text.Trim());
    }

    private async Task ConfirmDeleteSectionAsync(ReminderSectionInfo current)
    {
        string message = ViewModel.IsPreview
            ? current.Title
            : string.Format(CultureInfo.CurrentCulture, ViewModel.Text("DeleteSectionConfirm"), current.Title);
        if (await ConfirmDeleteAsync("DeleteSection", message))
            await ViewModel.DeleteSectionAsync(current.Id);
    }

    private async Task ShowReorderSectionsDialogAsync()
    {
        var items = new System.Collections.ObjectModel.ObservableCollection<ReminderSectionInfo>(ViewModel.CurrentSections);
        if (items.Count < 2)
            return;

        var listView = new ListView
        {
            ItemsSource = items,
            CanDragItems = true,
            CanReorderItems = true,
            AllowDrop = true,
            SelectionMode = ListViewSelectionMode.Single,
            MaxHeight = 320,
            MinWidth = 300,
        };
        listView.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Orientation="Horizontal" Spacing="10" Padding="4,6">
                    <FontIcon FontSize="12" Glyph="&#xE700;" Foreground="{ThemeResource TextFillColorSecondaryBrush}" VerticalAlignment="Center" />
                    <TextBlock Text="{Binding Title}" VerticalAlignment="Center" />
                </StackPanel>
            </DataTemplate>
            """);

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = ViewModel.Text("ReorderSectionsHint"),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        });
        panel.Children.Add(listView);

        var dialog = Dialog("ReorderSections", "Save", panel);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.ReorderSectionsAsync(items.Select(s => s.Id).ToList());
    }

    private async void ClearCompleted_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not MenuFlyoutItem { Tag: string scope })
            return;

        DateTimeOffset? cutoff = scope switch
        {
            "1m" => DateTimeOffset.UtcNow.AddMonths(-1),
            "6m" => DateTimeOffset.UtcNow.AddMonths(-6),
            "1y" => DateTimeOffset.UtcNow.AddYears(-1),
            _ => null,
        };
        if (await ConfirmDeleteAsync("ClearCompleted", ViewModel.Text("ClearCompletedConfirm")))
            await ViewModel.ClearCompletedAsync(cutoff);
    }

    private async void EditList_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.ActiveList is { } list)
            await EditListAsync(list);
    }

    private async void DeleteList_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.ActiveList is { } list && ViewModel.CanDeleteList(list))
        {
            string message = ViewModel.IsPreview
                ? list.Name
                : string.Format(CultureInfo.CurrentCulture, ViewModel.Text("DeleteListConfirmWithItems"), list.Name);
            if (await ConfirmDeleteAsync("DeleteListText", message))
                await ViewModel.DeleteListAsync(list);
        }
    }

    private async Task EditListAsync(PreviewList? list)
    {
        var name = Label(new TextBox
        {
            Header = ViewModel.Text("ListName"),
            Text = list?.Name ?? string.Empty,
            MaxLength = 80,
        }, "ListNameInput");

        var colorCombo = Label(new ComboBox
        {
            Header = ViewModel.Text("ListColor"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        }, "ListColorInput");

        foreach (var option in ReminderAppearance.Colors12)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(new Ellipse
            {
                Width = 12,
                Height = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(option.Color),
            });
            row.Children.Add(new TextBlock
            {
                Text = ViewModel.Text(option.ResourceKey),
                VerticalAlignment = VerticalAlignment.Center,
            });
            colorCombo.Items.Add(new ComboBoxItem { Content = row });
        }
        colorCombo.SelectedIndex = list is not null
            ? Math.Clamp(list.ColorIndex, 0, ReminderAppearance.Colors12.Count - 1)
            : 5; // Apple blue default

        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(name);
        content.Children.Add(colorCombo);

        var dialog = Dialog(list is null ? "NewListText" : "EditListText", "Save", content);
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        dialog.Opened += (_, _) => name.Focus(FocusState.Programmatic);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.SaveListAsync(list, name.Text.Trim(), colorCombo.SelectedIndex);
    }

    private async Task ShowAppearanceAsync()
    {
        ElementTheme[] themes = [ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark];
        var picker = Choice("Appearance", "RemindersTheme", ["ThemeSystem", "ThemeLight", "ThemeDark"],
            Array.IndexOf(themes, RequestedTheme));
        var dialog = Dialog("Settings", "Apply", picker);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            RequestedTheme = themes[picker.SelectedIndex];
    }

    private async Task<bool> ConfirmDeleteAsync(string key, string name) =>
        await Dialog(key, "Delete", name).ShowAsync() == ContentDialogResult.Primary;

    private ComboBox Choice(string header, string automationId, string[] keys, int index) => Label(new ComboBox
    {
        Header = ViewModel.Text(header),
        ItemsSource = keys.Select(ViewModel.Text).ToArray(),
        SelectedIndex = index,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    }, automationId);

    private static T Label<T>(T control, string automationId) where T : UIElement
    {
        AutomationProperties.SetAutomationId(control, automationId);
        return control;
    }

    private ContentDialog Dialog(string title, string primaryButton, object content) => new ContentDialog
    {
        XamlRoot = XamlRoot,
        RequestedTheme = ActualTheme,
        Title = ViewModel.Text(title),
        PrimaryButtonText = ViewModel.Text(primaryButton),
        CloseButtonText = ViewModel.Text("Cancel"),
        Content = content,
        DefaultButton = ContentDialogButton.Close,
    }.EnableEscapeClose();
}
