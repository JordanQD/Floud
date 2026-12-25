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
        var editor = new ReminderDetailPaneControl { ShowChrome = false, MaxHeight = 500 };
        editor.Bind(ViewModel);

        var dialog = Dialog("Details", "Save", editor);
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
        var editor = new ReminderDetailPaneControl { ShowChrome = false, MaxHeight = 500 };
        editor.Bind(ViewModel);

        var dialog = Dialog("NewReminderDetails", "Save", editor);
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

    private async void RenameSectionButton_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string sectionId })
            return;
        var current = ViewModel.CurrentSections.FirstOrDefault(s => s.Id == sectionId);
        if (current is null)
            return;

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
            await ViewModel.RenameSectionAsync(sectionId, input.Text.Trim());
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
