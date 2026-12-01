using Floud.Reminders.Library;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspacePage
{
    private async Task EditReminderAsync(ReminderEntry entry)
    {
        var title = Label(new TextBox { Header = ViewModel.Text("Title"), Text = entry.Title }, "DetailTitle");
        var notes = Label(new TextBox
        {
            Header = ViewModel.Text("Notes"),
            Text = entry.Notes,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 64,
        }, "DetailNotes");
        var date = Label(new CalendarDatePicker
        {
            Header = ViewModel.Text("DueDate"),
            Date = entry.Date is DateOnly due ? new DateTimeOffset(due.ToDateTime(TimeOnly.MinValue)) : null,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        }, "DetailDate");
        var allDay = Label(new CheckBox
        {
            Content = ViewModel.Text("AllDay"),
            IsChecked = entry.Time is null,
            IsEnabled = entry.Date.HasValue,
        }, "DetailAllDay");
        var time = Label(new TimePicker
        {
            Header = ViewModel.Text("DueTime"),
            Time = entry.Time?.ToTimeSpan() ?? TimeSpan.FromHours(9),
            IsEnabled = entry.Date.HasValue && entry.Time.HasValue,
        }, "DetailTime");

        void UpdateTimeControls()
        {
            allDay.IsEnabled = date.Date.HasValue;
            time.IsEnabled = date.Date.HasValue && allDay.IsChecked == false;
        }

        date.DateChanged += (_, _) => UpdateTimeControls();
        allDay.Click += (_, _) => UpdateTimeControls();

        var priority = Choice("Priority", "DetailPriority",
            ["Priority0", "Priority1", "Priority2", "Priority3"], entry.Priority);
        var flag = Label(new CheckBox { Content = ViewModel.Text("Flag"), IsChecked = entry.IsFlagged }, "DetailFlag");
        var lists = ViewModel.Lists.ToList();
        int listIndex = lists.FindIndex(list => list.Id == entry.ListId);
        var destination = Label(new ComboBox
        {
            Header = ViewModel.Text("MoveToList"),
            ItemsSource = lists.Select(list => list.Name).ToArray(),
            SelectedIndex = listIndex,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        }, "DetailList");
        var body = new StackPanel { Spacing = 10 };
        foreach (UIElement input in new UIElement[] { title, notes, date, allDay, time, priority, flag, destination })
            body.Children.Add(input);

        var dialog = Dialog("Details", "Save", new ScrollViewer { Content = body, MaxHeight = 460 });
        title.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(title.Text);
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        body.Children.Add(error);
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                DateOnly? selectedDate = date.Date is DateTimeOffset picked ? DateOnly.FromDateTime(picked.DateTime) : null;
                args.Cancel = !await ViewModel.UpdateAsync(entry with
                {
                    Title = title.Text.Trim(),
                    Notes = notes.Text,
                    Date = selectedDate,
                    Time = selectedDate.HasValue && allDay.IsChecked == false ? TimeOnly.FromTimeSpan(time.Time) : null,
                    Priority = priority.SelectedIndex,
                    IsFlagged = flag.IsChecked == true,
                    ListId = destination.SelectedIndex >= 0 ? lists[destination.SelectedIndex].Id : entry.ListId,
                });
                error.Message = ViewModel.Text("CloudWriteFailed");
                error.IsOpen = args.Cancel;
            }
            finally { deferral.Complete(); }
        };
        await dialog.ShowAsync();
    }

    private void ListActions_Opening(object sender, object args) =>
        DeleteListItem.IsEnabled = ViewModel.ActiveList is { } list && ViewModel.CanDeleteList(list);

    private async void EditList_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.ActiveList is { } list)
            await EditListAsync(list);
    }

    private async void DeleteList_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.ActiveList is { } list && ViewModel.CanDeleteList(list)
            && await ConfirmDeleteAsync("DeleteListText", ViewModel.IsPreview ? list.Name : ViewModel.Text("CloudDeleteListMessage")))
            await ViewModel.DeleteListAsync(list);
    }

    private async Task EditListAsync(PreviewList? list)
    {
        var name = Label(new TextBox
        {
            Header = ViewModel.Text("ListName"),
            Text = list?.Name ?? string.Empty,
            MaxLength = 80,
        }, "ListNameInput");
        var color = Choice("ListColor", "ListColorInput",
            ["ColorBlue", "ColorGreen", "ColorPurple", "ColorOrange", "ColorPink"], list?.ColorIndex ?? (ViewModel.IsPreview ? 0 : -1));
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(name);
        if (ViewModel.IsPreview || list is not null)
            content.Children.Add(color);

        var dialog = Dialog(list is null ? "NewListText" : "EditListText", "Save", content);
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        dialog.Opened += (_, _) => name.Focus(FocusState.Programmatic);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.SaveListAsync(list, name.Text.Trim(), color.SelectedIndex);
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

    private ContentDialog Dialog(string title, string primaryButton, object content) => new()
    {
        XamlRoot = XamlRoot,
        Title = ViewModel.Text(title),
        PrimaryButtonText = ViewModel.Text(primaryButton),
        CloseButtonText = ViewModel.Text("Cancel"),
        Content = content,
        DefaultButton = ContentDialogButton.Close,
    };
}
