using Floud.Core;
using Floud.UI;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Floud.Reminders.Library;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspaceViewModel(bool isPreview) : ObservableObject
{
    internal const string Today = "today";
    internal const string Scheduled = "scheduled";
    internal const string All = "all";
    internal const string Flagged = "flagged";
    internal const string Completed = "completed";

    private readonly ResourceLoader strings = new();
    private readonly List<PreviewList> lists = [];
    private readonly List<ReminderEntry> reminders = [];

    public bool IsPreview { get; } = isPreview;
    public CloudAccountViewModel Account { get; } = new(CloudLibrary.Reminders);
    public IReadOnlyList<PreviewList> Lists => lists;
    public PreviewList? ActiveList => lists.Find(list => list.Id == SelectedId);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanQuickAdd), nameof(CanManageList))]
    [NotifyCanExecuteChangedFor(nameof(QuickAddCommand))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoResults))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoResults))]
    public partial bool HasLoadError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanQuickAdd), nameof(CanManageList))]
    public partial string SelectedId { get; private set; } = All;

    [ObservableProperty]
    public partial string Heading { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ReminderDestination> Destinations { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoResults), nameof(CountLabel))]
    public partial IReadOnlyList<ReminderRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickAddCommand))]
    public partial string DraftTitle { get; set; } = string.Empty;

    public bool HasNoResults => !IsLoading && !HasLoadError && Rows.Count == 0;
    public bool CanQuickAdd => IsReady && SelectedId != Completed
        && (IsPreview || (SelectedId != Flagged && QuickAddList is not null));
    public bool CanManageList => IsReady && ActiveList is not null;
    private PreviewList? QuickAddList => ActiveList ?? (lists.Count == 1 ? lists[0] : null);
    public string EmptyMessage => Text(string.IsNullOrWhiteSpace(Query) ? "EmptyList" : "NoResults");
    public string CountLabel => Rows.Count == 1 ? Text("OneReminder") : Format("ReminderCount", Rows.Count);

    public string Text(string key) => strings.GetString(key);

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (IsLoading)
            return;
        if (!IsPreview)
        {
            await RefreshLiveAsync();
            return;
        }
        if (IsReady)
            return;

        IsLoading = true;
        HasLoadError = false;
        try
        {
            PreviewLibrary library = await PreviewLibrary.LoadAsync();
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);
            lists.AddRange(library.Lists);
            reminders.AddRange(library.Reminders.Select(item => new ReminderEntry(
                Guid.NewGuid().ToString("N"), item.ListId, item.Title, item.Notes,
                item.DayOffset is int day ? today.AddDays(day) : null,
                item.Hour is int hour ? new TimeOnly(hour, 0) : null,
                item.Priority, item.IsFlagged, item.IsCompleted)));
            IsReady = true;
            OnPropertyChanged(nameof(CanQuickAdd));
            QuickAddCommand.NotifyCanExecuteChanged();
            RefreshLibrary();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            HasLoadError = true;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void Select(string id)
    {
        if (Destinations.FirstOrDefault(destination => destination.Id == id) is not { } destination)
            return;

        bool changed = SelectedId != id;
        SelectedId = id;
        Heading = destination.Name;
        QuickAddCommand.NotifyCanExecuteChanged();
        if (IsPreview)
            RefreshRows();
        else
        {
            if (changed)
            {
                reminders.Clear();
                Rows = [];
            }
            _ = LoadLiveViewAsync(id);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task QuickAddAsync()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly? date = SelectedId switch { Today => today, Scheduled => today.AddDays(1), _ => null };
        if (!IsPreview)
        {
            if (QuickAddList is { } list)
            {
                string title = DraftTitle.Trim();
                if (await Account.WriteAsync(session => session.CreateReminderAsync(list.Id, title,
                    ToDueSeconds(date, null), date.HasValue)))
                {
                    DraftTitle = string.Empty;
                    Query = string.Empty;
                }
            }
            return;
        }

        var reminder = new ReminderEntry(Guid.NewGuid().ToString("N"),
            ActiveList?.Id ?? lists[0].Id, DraftTitle.Trim(), string.Empty, date,
            IsFlagged: SelectedId == Flagged);
        reminders.Insert(0, reminder);
        DraftTitle = string.Empty;
        Query = string.Empty;
        RefreshLibrary();
    }

    public ReminderEntry? Find(string id) => reminders.Find(entry => entry.Id == id);

    public async Task<bool> UpdateAsync(ReminderEntry revised)
    {
        int index = reminders.FindIndex(entry => entry.Id == revised.Id);
        if (index < 0)
            return false;

        var original = reminders[index];
        if (!IsPreview)
            return await UpdateLiveAsync(original, revised);

        reminders[index] = revised;
        RefreshLibrary();
        return true;
    }

    public async Task DeleteAsync(ReminderEntry entry)
    {
        if (!IsPreview)
        {
            await Account.WriteAsync(session => session.DeleteReminderAsync(entry.Id));
            return;
        }

        reminders.RemoveAll(item => item.Id == entry.Id);
        RefreshLibrary();
    }

    public async Task SaveListAsync(PreviewList? list, string name, int colorIndex)
    {
        if (!IsPreview)
        {
            await SaveLiveListAsync(list, name, colorIndex);
            return;
        }

        if (list is null)
        {
            var created = new PreviewList(Guid.NewGuid().ToString("N"), name, colorIndex);
            lists.Add(created);
            RefreshLibrary();
            Select(created.Id);
        }
        else
        {
            lists[lists.IndexOf(list)] = list with { Name = name, ColorIndex = colorIndex };
            RefreshLibrary();
        }
    }

    public bool CanDeleteList(PreviewList list) =>
        IsReady && Account.CanAct && lists.Count > 1 && (IsPreview
            ? reminders.All(item => item.ListId != list.Id)
            : Destinations.Any(destination => destination.Id == list.Id && destination.Count == 0));

    public async Task DeleteListAsync(PreviewList list)
    {
        if (!CanDeleteList(list))
            return;

        if (!IsPreview)
        {
            await Account.WriteAsync(session => session.DeleteEmptyReminderListAsync(list.Id), queued: false);
            return;
        }

        lists.Remove(list);
        SelectedId = All;
        RefreshLibrary();
    }

    partial void OnQueryChanged(string value) => RefreshRows();

    private bool CanSubmit() => CanQuickAdd && Account.CanAct && !string.IsNullOrWhiteSpace(DraftTitle);

    private void RefreshLibrary()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        string[] smartLists = [Today, Scheduled, All, Flagged, Completed];
        Destinations = smartLists.Select(id => new ReminderDestination(id, Text(id),
                reminders.Count(item => Matches(item, id, today))))
            .Concat(lists.Select(list => new ReminderDestination(list.Id, list.Name,
                reminders.Count(item => item.ListId == list.Id && !item.IsCompleted), list.ColorIndex)))
            .ToArray();
        Select(SelectedId);
    }

    private void RefreshRows()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        string query = Query.Trim();
        Rows = reminders.Where(item => (!IsPreview || Matches(item, SelectedId, today))
                && (query.Length == 0 || item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                   || item.Notes.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(item => IsPreview && item.IsCompleted)
            .ThenBy(item => IsPreview ? item.Date ?? DateOnly.MaxValue : DateOnly.MinValue)
            .ThenBy(item => IsPreview ? item.Time : null)
            .Select(ToRow)
            .ToArray();
    }

    private ReminderRow ToRow(ReminderEntry item)
    {
        var details = new List<string>();
        if (item.Date is DateOnly date)
        {
            string due = date.ToString("d", CultureInfo.CurrentCulture);
            if (item.Time is TimeOnly time)
                due += " " + time.ToString("t", CultureInfo.CurrentCulture);
            details.Add(due);
        }

        if (item.Priority != 0)
            details.Add(Text("Priority" + item.Priority.ToString(CultureInfo.InvariantCulture)));

        if (lists.FirstOrDefault(list => list.Id == item.ListId) is { } list)
            details.Add(list.Name);
        return new(item, string.Join(" · ", details), Format(item.IsCompleted ? "ReopenNamed" : "CompleteNamed", item.Title), true);
    }

    private string Format(string key, object value) => string.Format(CultureInfo.CurrentCulture, Text(key), value);

    private static bool Matches(ReminderEntry item, string id, DateOnly today) => id switch
    {
        Today => !item.IsCompleted && item.Date <= today,
        Scheduled => !item.IsCompleted && item.Date.HasValue,
        All => !item.IsCompleted,
        Flagged => !item.IsCompleted && item.IsFlagged,
        Completed => item.IsCompleted,
        _ => item.ListId == id,
    };
}
