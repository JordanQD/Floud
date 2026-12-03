using System.ComponentModel;
using Floud.Reminders.Library;
using Floud.UI;
using Skykeep.Sdk;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspaceViewModel
{
    private static readonly string[] CloudColourNames = ["blue", "green", "purple", "orange", "pink"];
    private static readonly string[] CloudColourHex = ["#007AFF", "#34C759", "#C077DB", "#FF9500", "#EA426A"];
    private sealed record LiveLibrary(IReadOnlyList<ReminderList> Lists, ReminderCounts Counts);

    private int liveRequest;
    private bool accountAttached;

    public void AttachAccount()
    {
        if (IsPreview || accountAttached)
            return;

        accountAttached = true;
        Account.LibraryRefreshed += Account_LibraryRefreshed;
        Account.PropertyChanged += Account_PropertyChanged;
    }

    private void Account_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CloudAccountViewModel.CanAct))
            QuickAddCommand.NotifyCanExecuteChanged();
        if (args.PropertyName != nameof(CloudAccountViewModel.ShowLibrary))
            return;

        if (!Account.ShowLibrary)
        {
            IsReady = false;
            IsLoading = false;
            HasLoadError = false;
            ++liveRequest;
            reminders.Clear();
            lists.Clear();
            Rows = [];
            Destinations = [];
            SelectedId = All;
            Query = string.Empty;
            DraftTitle = string.Empty;
        }
    }

    private async void Account_LibraryRefreshed(object? sender, EventArgs args) => await RefreshLiveAsync();

    private async Task RefreshLiveAsync()
    {
        if (!Account.ShowLibrary)
            return;

        int request = ++liveRequest;
        IsLoading = true;
        HasLoadError = false;
        var data = await Account.ReadAsync(async session =>
        {
            var localLists = await session.ReminderListsAsync();
            var counts = await session.ReminderCountsAsync();
            return new LiveLibrary(localLists, counts);
        });
        if (request != liveRequest || !Account.ShowLibrary)
            return;

        if (data is null)
        {
            HasLoadError = true;
            IsLoading = false;
            return;
        }

        lists.Clear();
        lists.AddRange(data.Lists.Select(list => new PreviewList(list.Id, list.Title, ColourIndex(list.Colour))));
        var counts = data.Counts;
        Destinations = (ReminderDestination[])[
            new(Today, Text(Today), (int)counts.Today),
            new(Scheduled, Text(Scheduled), (int)counts.Scheduled),
            new(All, Text(All), (int)counts.All),
            new(Flagged, Text(Flagged), (int)counts.Flagged),
            new(Completed, Text(Completed), (int)counts.Completed),
            .. data.Lists.Select(list => new ReminderDestination(list.Id, list.Title, (int)list.Open, 0, list.Colour)),
        ];
        Select(Destinations.Any(destination => destination.Id == SelectedId) ? SelectedId : All);
        IsReady = true;
        OnPropertyChanged(nameof(CanQuickAdd));
        OnPropertyChanged(nameof(CanManageList));
    }

    private async Task LoadLiveViewAsync(string id)
    {
        if (!Account.ShowLibrary)
            return;

        int request = ++liveRequest;
        IsLoading = true;
        HasLoadError = false;
        ReminderView? view = id switch
        {
            Today => ReminderView.Today,
            Scheduled => ReminderView.Scheduled,
            All => ReminderView.All,
            Flagged => ReminderView.Flagged,
            Completed => ReminderView.Completed,
            _ => null,
        };
        var entries = await Account.ReadAsync(session => view is ReminderView smart
            ? session.RemindersAsync(smart) : session.ListRemindersAsync(id));
        if (request != liveRequest || !Account.ShowLibrary)
            return;

        if (entries is not null)
        {
            reminders.Clear();
            reminders.AddRange(entries.Select(ToEntry));
            RefreshRows();
        }
        else
            HasLoadError = true;
        IsLoading = false;
    }

    private static ReminderEntry ToEntry(ReminderItem item)
    {
        var due = item.DueUnixSeconds is long seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : (DateTimeOffset?)null;
        DateOnly? date = due is DateTimeOffset value
            ? DateOnly.FromDateTime(item.AllDay ? value.UtcDateTime : value.LocalDateTime) : null;
        TimeOnly? time = due is DateTimeOffset timed && !item.AllDay ? TimeOnly.FromDateTime(timed.LocalDateTime) : null;
        int priority = item.Priority switch { 1 => 3, 5 => 2, 9 => 1, _ => 0 };
        return new(item.Id, item.ListId, item.Title, item.Notes ?? string.Empty, date, time, priority,
            item.Flagged, item.CompletedUnixSeconds.HasValue);
    }

    private async Task<bool> UpdateLiveAsync(ReminderEntry original, ReminderEntry revised)
    {
        if (original.IsCompleted != revised.IsCompleted)
            return await Account.WriteAsync(session => session.CompleteReminderAsync(original.Id, revised.IsCompleted));
        if (original == revised)
            return true;

        bool dueChanged = original.Date != revised.Date || original.Time != revised.Time;
        return await Account.WriteAsync(session => session.UpdateReminderAsync(original.Id, new ReminderUpdate(
            Title: original.Title != revised.Title ? revised.Title : null,
            Notes: original.Notes != revised.Notes && revised.Notes.Length != 0 ? revised.Notes : null,
            ClearNotes: original.Notes.Length != 0 && revised.Notes.Length == 0,
            DueUnixSeconds: dueChanged ? ToDueSeconds(revised.Date, revised.Time) : null,
            AllDay: dueChanged && revised.Date.HasValue ? revised.Time is null : null,
            ClearDue: dueChanged && !revised.Date.HasValue,
            Flagged: original.IsFlagged != revised.IsFlagged ? revised.IsFlagged : null,
            Priority: original.Priority != revised.Priority ? revised.Priority switch { 3 => 1, 2 => 5, 1 => 9, _ => 0 } : null,
            ListId: original.ListId != revised.ListId ? revised.ListId : null)));
    }

    private static long? ToDueSeconds(DateOnly? date, TimeOnly? time) => date is not DateOnly day ? null
        : time is TimeOnly clock ? new DateTimeOffset(day.ToDateTime(clock)).ToUnixTimeSeconds()
        : new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();

    private async Task SaveLiveListAsync(PreviewList? list, string name, int colorIndex)
    {
        if (list is null)
        {
            await Account.WriteAsync(session => session.CreateReminderListAsync(name), queued: false);
            return;
        }

        if (name == list.Name && (colorIndex < 0 || colorIndex == list.ColorIndex))
            return;
        await Account.WriteAsync(async session =>
        {
            if (name != list.Name)
                await session.RenameReminderListAsync(list.Id, name);
            if (colorIndex >= 0 && colorIndex != list.ColorIndex)
                await session.ColourReminderListAsync(list.Id, CloudColourNames[colorIndex]);
        }, queued: false);
    }

    private static int ColourIndex(string? colour)
    {
        int index = Array.FindIndex(CloudColourNames, name => string.Equals(name, colour, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : Array.FindIndex(CloudColourHex, hex => string.Equals(hex, colour, StringComparison.OrdinalIgnoreCase));
    }
}
