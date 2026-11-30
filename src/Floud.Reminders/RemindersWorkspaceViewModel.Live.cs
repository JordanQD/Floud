using System.ComponentModel;
using Floud.Reminders.Library;
using Floud.UI;
using Skykeep.Sdk;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspaceViewModel
{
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
        if (args.PropertyName != nameof(CloudAccountViewModel.ShowLibrary))
            return;

        if (!Account.ShowLibrary)
        {
            IsReady = false;
            ++liveRequest;
            reminders.Clear();
            lists.Clear();
            Rows = [];
            Destinations = [];
            SelectedId = All;
            Query = string.Empty;
        }
    }

    private async void Account_LibraryRefreshed(object? sender, EventArgs args)
    {
        var data = await Account.ReadAsync(async session =>
        {
            var localLists = await session.ReminderListsAsync();
            var counts = await session.ReminderCountsAsync();
            return new LiveLibrary(localLists, counts);
        });
        if (!Account.ShowLibrary)
            return;

        IsReady = true;
        if (data is null)
            return;

        lists.Clear();
        lists.AddRange(data.Lists.Select(list => new PreviewList(list.Id, list.Title, 0)));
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
    }

    private async Task LoadLiveViewAsync(string id)
    {
        if (!Account.ShowLibrary)
            return;

        int request = ++liveRequest;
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

        reminders.Clear();
        if (entries is not null)
            reminders.AddRange(entries.Select(ToEntry));
        RefreshRows();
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
}
