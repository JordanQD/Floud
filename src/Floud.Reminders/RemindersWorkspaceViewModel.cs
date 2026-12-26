using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Floud.Core;
using Floud.Reminders.Library;
using Floud.UI;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Floud.Reminders;

public enum ReminderSearchScope
{
    AllLists,
    CurrentView,
}

public enum ReminderCompletionFilter
{
    Default,
    IncompleteOnly,
    CompletedOnly,
}

public enum ReminderPriorityFilter
{
    Any,
    High,
    Medium,
    Low,
}

public enum ReminderDateFilter
{
    Any,
    Overdue,
    Today,
    Next7Days,
    NoDate,
}

public sealed partial class RemindersWorkspaceViewModel(bool isPreview) : ObservableObject
{
    internal const string Today = "today";
    internal const string Scheduled = "scheduled";
    internal const string All = "all";
    internal const string Flagged = "flagged";
    internal const string Urgent = "urgent";
    internal const string Completed = "completed";
    internal const string SmartPrefix = "smart:";
    internal const string TagPrefix = "tag:";
    internal const string PinnedPrefix = "pinned:";

    private readonly ResourceLoader strings = new(ResourceLoader.GetDefaultResourceFilePath(), "Floud.Reminders/Resources");
    private readonly List<PreviewGroup> groups = [];
    private readonly List<PreviewList> lists = [];
    private readonly List<ReminderSectionInfo> sections = [];
    private readonly List<PreviewSmartList> smartLists = [];
    private string? lastDeleteUndoToken;
    private List<ReminderEntry>? lastPreviewDeleted;
    private readonly Dictionary<string, bool> builtInSmartPinned = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ReminderEntry> reminders = [];
    private readonly Dictionary<string, List<string>> tagsByReminder = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> customSmartCounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RowExtraMeta> rowMeta = new(StringComparer.Ordinal);
    private readonly HashSet<string> collapsedSubtaskParents = new(StringComparer.Ordinal);
    private readonly HashSet<string> endingRepeatingIds = new(StringComparer.Ordinal);
    private readonly List<(string Name, int Count)> allTags = [];
    private string committedQuery = string.Empty;
    private ReminderSearchScope committedScope = ReminderSearchScope.AllLists;

    private sealed record RowExtraMeta(
        IReadOnlyList<long> DaysOfWeek,
        bool Urgent,
        string? LocationText,
        string? MessagingText,
        string? Url,
        long? EarlyAlertCount = null,
        long? EarlyAlertUnit = null);

    public bool IsPreview { get; } = isPreview;
    public CloudAccountViewModel Account { get; } = new(CloudLibrary.Reminders);
    public IReadOnlyList<PreviewList> Lists => lists;
    public IReadOnlyList<ReminderSectionInfo> CurrentSections => ActiveList is { } list
        ? sections.Where(s => s.ListId == list.Id).ToArray()
        : [];
    public IReadOnlyList<string> AvailableTagNames => allTags.Select(t => t.Name).ToArray();
    public PreviewList? ActiveList => lists.Find(list => list.Id == EffectiveListId(SelectedId));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanQuickAdd), nameof(CanManageList), nameof(ShowTargetListPicker), nameof(ShowInitialLoading))]
    [NotifyCanExecuteChangedFor(nameof(QuickAddCommand))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoResults), nameof(ShowInitialLoading))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoResults))]
    public partial bool HasLoadError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanQuickAdd), nameof(CanManageList), nameof(ShowTargetListPicker), nameof(CanReorderCurrentList), nameof(ShowCompletedToggleText))]
    public partial string SelectedId { get; private set; } = All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleBarSubtitle))]
    public partial string Heading { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ReminderDestination> Destinations { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoResults), nameof(CountLabel), nameof(CanReorderCurrentList))]
    public partial ObservableCollection<ReminderRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGroupedView), nameof(IsFlatView), nameof(HasNoResults), nameof(CountLabel), nameof(CanReorderCurrentList))]
    public partial ObservableCollection<ReminderRowGroup> GroupedRows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyMessage), nameof(IsSearching), nameof(CanQuickAdd), nameof(CanReorderCurrentList))]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchScopeLabel), nameof(SearchScopeIndex), nameof(IsScopeAllLists), nameof(IsScopeCurrentView))]
    public partial ReminderSearchScope SearchScope { get; private set; } = ReminderSearchScope.AllLists;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterCompletionIndex), nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyMessage))]
    public partial ReminderCompletionFilter FilterCompletion { get; private set; } = ReminderCompletionFilter.Default;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterPriorityIndex), nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyMessage))]
    public partial ReminderPriorityFilter FilterPriority { get; private set; } = ReminderPriorityFilter.Any;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterDateIndex), nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyMessage))]
    public partial ReminderDateFilter FilterDate { get; private set; } = ReminderDateFilter.Any;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyMessage))]
    public partial bool FilterFlaggedOnly { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyMessage))]
    public partial bool FilterRepeatingOnly { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ParsedQuickPreview), nameof(ShowQuickParseBar), nameof(QuickParseSummary))]
    [NotifyCanExecuteChangedFor(nameof(QuickAddCommand))]
    public partial string DraftTitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuickParseBar), nameof(QuickParseSummary), nameof(QuickParseToggleText))]
    public partial bool QuickAddVerbatim { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuickAddTargetListIndex))]
    public partial string? QuickAddTargetListId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompletedToggleText))]
    public partial bool ShowCompletedInList { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmartFilterNotice), nameof(HasAnyBanner))]
    public partial string SmartFilterNotice { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefusedChanges), nameof(RefusedBannerTitle), nameof(FirstRefusedSummary), nameof(HasAnyBanner))]
    public partial IReadOnlyList<RefusedReminderChange> RefusedChanges { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTransientNotice), nameof(HasAnyBanner))]
    public partial string TransientNotice { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUndoDelete), nameof(HasAnyBanner))]
    public partial string UndoDeleteMessage { get; private set; } = string.Empty;

    public bool ShowInitialLoading => !IsReady && IsLoading;
    public bool IsSearching => committedQuery.Length > 0;
    public int SearchScopeIndex => (int)SearchScope;
    public bool IsScopeAllLists => SearchScope == ReminderSearchScope.AllLists;
    public bool IsScopeCurrentView => SearchScope == ReminderSearchScope.CurrentView;
    public string SearchScopeLabel => SearchScope == ReminderSearchScope.CurrentView
        ? Text("SearchScopeCurrentView")
        : Text("SearchScopeAllLists");
    public int FilterCompletionIndex => (int)FilterCompletion;
    public int FilterPriorityIndex => (int)FilterPriority;
    public int FilterDateIndex => (int)FilterDate;
    public int ActiveFilterCount =>
        (FilterCompletion != ReminderCompletionFilter.Default ? 1 : 0)
        + (FilterPriority != ReminderPriorityFilter.Any ? 1 : 0)
        + (FilterDate != ReminderDateFilter.Any ? 1 : 0)
        + (FilterFlaggedOnly ? 1 : 0)
        + (FilterRepeatingOnly ? 1 : 0);
    public bool HasActiveFilters => ActiveFilterCount > 0;
    public string TitleBarSubtitle => IsPreview
        ? (string.IsNullOrWhiteSpace(Heading) ? Text("PreviewLabel") : $"{Text("PreviewLabel")} · {Heading}")
        : Heading;
    public bool HasSyncAttention => Account.PendingCount > 0 || Account.HasRefusedChanges;
    public string SyncTooltip
    {
        get
        {
            if (Account.IsSyncing)
                return Text("CloudSyncRunning");
            var parts = new List<string>(3) { Text("CloudSyncTooltip") };
            if (!string.IsNullOrWhiteSpace(Account.ChannelStatusLabel))
                parts.Add(Account.ChannelStatusLabel);
            if (!string.IsNullOrWhiteSpace(Account.StatusLine))
                parts.Add(Account.StatusLine);
            return string.Join(" · ", parts);
        }
    }
    public bool IsGroupedView => GroupedRows.Count > 0;
    public bool IsFlatView => !IsGroupedView;
    public int TotalVisibleCount => IsGroupedView ? GroupedRows.Sum(g => g.Count) : Rows.Count;
    public bool HasNoResults => !IsLoading && !HasLoadError && TotalVisibleCount == 0;
    public bool HasSmartFilterNotice => SmartFilterNotice.Length > 0;
    public bool HasRefusedChanges => RefusedChanges.Count > 0;
    public bool HasTransientNotice => TransientNotice.Length > 0;
    public bool HasUndoDelete => UndoDeleteMessage.Length > 0
        && (IsPreview ? lastPreviewDeleted is { Count: > 0 } : !string.IsNullOrEmpty(lastDeleteUndoToken));
    public bool HasAnyBanner => HasRefusedChanges || HasSmartFilterNotice;
    public string ActiveListSorting => string.IsNullOrWhiteSpace(ActiveList?.Sorting) ? "manual" : ActiveList.Sorting;
    public string RefusedBannerTitle => Format("RefusedBannerTitle", RefusedChanges.Count);
    public string FirstRefusedSummary => RefusedChanges.Count > 0
        ? $"{RefusedChanges[0].What} — {RefusedChanges[0].Reason}"
        : string.Empty;

    public bool CanManageList => IsReady && !IsSearching && ActiveList is not null;
    public bool CanQuickAdd => IsReady && !IsSearching && SelectedId is not (Completed or Urgent)
        && !SelectedId.StartsWith(SmartPrefix, StringComparison.Ordinal)
        && QuickAddList is not null;
    public bool ShowTargetListPicker => CanQuickAdd && ActiveList is null && lists.Count > 1;
    public bool CanReorderCurrentList => !IsPreview && IsReady && !IsSearching && IsFlatView
        && ActiveList is { } list && (string.IsNullOrEmpty(list.Sorting) || list.Sorting == "manual")
        && CurrentSections.Count == 0 && Rows.Count > 1;

    public string ShowCompletedToggleText => Text(ShowCompletedInList ? "HideCompleted" : "ShowCompleted");
    public QuickReminderParseResult ParsedQuickPreview => ReminderQuickParser.Parse(DraftTitle);
    public bool ShowQuickParseBar => CanQuickAdd && ParsedQuickPreview.Understood;
    public string QuickParseToggleText => Text(QuickAddVerbatim ? "QuickAddUseParsed" : "QuickAddAsTyped");

    public string QuickParseSummary
    {
        get
        {
            var p = ParsedQuickPreview;
            if (!p.Understood)
                return string.Empty;
            if (QuickAddVerbatim)
                return $"{Text("QuickAddAsTyped")}: {DraftTitle.Trim()}";

            var chips = new List<string>();
            if (p.Date is DateOnly d)
            {
                string due = d.ToString("d", CultureInfo.CurrentCulture);
                if (p.Time is TimeOnly t)
                    due += " " + t.ToString("t", CultureInfo.CurrentCulture);
                chips.Add(due);
            }
            if (p.RepeatFrequency.HasValue)
            {
                string rep = ReminderRepeatHelper.FormatRepeatShort(p.RepeatFrequency, p.RepeatInterval, p.DaysOfWeek, Text);
                if (rep.Length > 0)
                    chips.Add("↻ " + rep);
            }
            if (p.Priority > 0)
                chips.Add(Text("Priority" + p.Priority.ToString(CultureInfo.InvariantCulture)));
            return string.Join(" · ", chips);
        }
    }

    public int QuickAddTargetListIndex
    {
        get
        {
            if (lists.Count == 0) return -1;
            string? id = QuickAddTargetListId;
            int idx = id is null ? -1 : lists.FindIndex(l => l.Id == id);
            return idx >= 0 ? idx : 0;
        }
        set
        {
            if (value >= 0 && value < lists.Count)
                QuickAddTargetListId = lists[value].Id;
        }
    }

    private PreviewList? QuickAddList => ActiveList
        ?? lists.Find(l => l.Id == QuickAddTargetListId)
        ?? lists.FirstOrDefault();

    public string EmptyMessage => Text(IsSearching || HasActiveFilters ? "NoResults" : "EmptyList");
    public string CountLabel => TotalVisibleCount == 1 ? Text("OneReminder") : Format("ReminderCount", TotalVisibleCount);

    public string Text(string key) => strings.GetString(key);

    internal static string EffectiveListId(string destinationId) =>
        destinationId.StartsWith(PinnedPrefix, StringComparison.Ordinal)
            ? destinationId[PinnedPrefix.Length..]
            : destinationId;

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
            groups.Clear();
            if (library.Groups is not null)
                groups.AddRange(library.Groups);
            lists.Clear();
            lists.AddRange(library.Lists);
            sections.Clear();
            if (library.Sections is not null)
                sections.AddRange(library.Sections.Select(s => new ReminderSectionInfo(s.Id, s.ListId, s.Title)));
            smartLists.Clear();
            if (library.SmartLists is not null)
                smartLists.AddRange(library.SmartLists);

            reminders.Clear();
            tagsByReminder.Clear();
            rowMeta.Clear();
            foreach (var item in library.Reminders)
            {
                string id = item.Id ?? Guid.NewGuid().ToString("N");
                long? completedAt = item.IsCompleted ? DateTimeOffset.UtcNow.AddDays(item.DayOffset ?? -1).ToUnixTimeSeconds() : null;
                reminders.Add(new ReminderEntry(
                    id, item.ListId, item.Title, item.Notes,
                    item.DayOffset is int day ? today.AddDays(day) : null,
                    item.Hour is int hour ? new TimeOnly(hour, 0) : null,
                    item.Priority, item.IsFlagged, item.IsCompleted, completedAt,
                    item.ParentId, item.SectionId, item.RecurFrequency, item.RecurInterval,
                    null, item.RecurFrequency.HasValue));
                if (item.Tags is { Length: > 0 })
                    tagsByReminder[id] = [.. item.Tags];
                if (item.DaysOfWeek is { Length: > 0 } || item.IsUrgent || item.LocationText is not null
                    || item.MessagingText is not null || item.Url is not null || item.EarlyAlertCount.HasValue)
                {
                    rowMeta[id] = new(
                        item.DaysOfWeek ?? [],
                        item.IsUrgent,
                        item.LocationText,
                        item.MessagingText,
                        item.Url,
                        item.EarlyAlertCount,
                        item.EarlyAlertUnit);
                }
            }
            EnsureQuickAddTargetList();
            IsReady = true;
            OnPropertyChanged(nameof(CanQuickAdd));
            OnPropertyChanged(nameof(ShowTargetListPicker));
            QuickAddCommand.NotifyCanExecuteChanged();
            RefreshPreviewLibrary();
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
        if (FindDestination(id) is not { } destination || destination.Kind == ReminderDestinationKind.ListGroup)
            return;

        bool changed = SelectedId != id;
        if (changed)
            CloseDetails();
        SelectedId = id;
        committedScope = ReminderSearchScope.CurrentView;
        SmartFilterNotice = string.Empty;
        Heading = IsSearching ? Format("SearchResultsHeading", committedQuery) : destination.Name;
        if (ActiveList is { } active)
            QuickAddTargetListId = active.Id;
        OnPropertyChanged(nameof(CurrentSections));
        OnPropertyChanged(nameof(CanQuickAdd));
        OnPropertyChanged(nameof(ShowTargetListPicker));
        OnPropertyChanged(nameof(CanManageList));
        QuickAddCommand.NotifyCanExecuteChanged();

        if (IsPreview)
        {
            if (changed)
                animateNextListTransition = true;
            RefreshRows();
            return;
        }

        if (changed)
        {
            animateNextListTransition = true;
            reminders.Clear();
            Rows = [];
            GroupedRows = [];
        }
        if (IsSearching)
            _ = SearchLiveAsync(committedQuery);
        else
            _ = LoadLiveViewAsync(id);
    }

    public void ToggleQuickAddVerbatim() => QuickAddVerbatim = !QuickAddVerbatim;

    public void ToggleShowCompleted()
    {
        ShowCompletedInList = !ShowCompletedInList;
        if (IsPreview)
            RefreshRows();
        else if (ActiveList is not null && !IsSearching)
            _ = LoadLiveViewAsync(SelectedId);
    }

    public void ToggleSubtasksExpanded(string parentId)
    {
        if (!collapsedSubtaskParents.Add(parentId))
            collapsedSubtaskParents.Remove(parentId);
        RefreshRows();
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task QuickAddAsync()
    {
        if (QuickAddList is not { } targetList)
            return;

        string raw = DraftTitle.Trim();
        if (raw.Length == 0)
            return;

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        QuickReminderParseResult parsed = QuickAddVerbatim
            ? new(raw, null, null, 0, null, null, null)
            : ReminderQuickParser.Parse(raw);

        DateOnly? date = parsed.Date ?? SelectedId switch
        {
            Today => today,
            Scheduled => today.AddDays(1),
            _ => null,
        };
        TimeOnly? time = parsed.Date.HasValue ? parsed.Time : null;
        int priority = parsed.Priority;
        bool flagged = SelectedId == Flagged;
        string? tagToAdd = SelectedId.StartsWith(TagPrefix, StringComparison.Ordinal)
            ? SelectedId[TagPrefix.Length..]
            : null;
        string title = parsed.Title;

        if (!IsPreview)
        {
            bool saved = await QuickAddLiveAsync(targetList.Id, title, date, time, priority, flagged,
                parsed.RepeatFrequency, parsed.RepeatInterval, parsed.DaysOfWeek, tagToAdd);
            if (saved)
            {
                DraftTitle = string.Empty;
                QuickAddVerbatim = false;
            }
            return;
        }

        string id = Guid.NewGuid().ToString("N");
        var reminder = new ReminderEntry(
            id, targetList.Id, title, string.Empty, date, time, priority, flagged, false, null, null, null,
            parsed.RepeatFrequency, parsed.RepeatInterval, null, parsed.RepeatFrequency.HasValue);
        reminders.Insert(0, reminder);
        if (tagToAdd is not null)
            tagsByReminder[id] = [tagToAdd];
        if (parsed.DaysOfWeek is { Length: > 0 })
            rowMeta[id] = new(parsed.DaysOfWeek, false, null, null, null);
        DraftTitle = string.Empty;
        QuickAddVerbatim = false;
        RefreshPreviewLibrary();
    }

    public async Task<bool> CreateSubtaskAsync(ReminderEntry parent, string title)
    {
        string clean = title.Trim();
        if (clean.Length == 0)
            return false;

        collapsedSubtaskParents.Remove(parent.Id);
        if (!IsPreview)
            return await CreateSubtaskLiveAsync(parent, clean);

        string id = Guid.NewGuid().ToString("N");
        reminders.Add(new ReminderEntry(id, parent.ListId, clean, string.Empty,
            ParentId: parent.Id, SectionId: parent.SectionId));
        RefreshPreviewLibrary();
        return true;
    }

    public async Task<bool> IndentSubtaskAsync(ReminderEntry entry)
    {
        if (entry.ParentId is not null)
            return false;

        // Find the nearest preceding top-level sibling in the same list & section.
        var flat = GetOrderedFlatRows();
        int idx = flat.FindIndex(r => r.Id == entry.Id);
        ReminderEntry? parent = null;
        for (int i = idx - 1; i >= 0; i--)
        {
            if (flat[i].Entry.ParentId is null && flat[i].Entry.ListId == entry.ListId
                && flat[i].Entry.SectionId == entry.SectionId && !flat[i].Entry.IsCompleted)
            {
                parent = flat[i].Entry;
                break;
            }
        }
        if (parent is null)
            return false;

        collapsedSubtaskParents.Remove(parent.Id);
        return await UpdateAsync(entry with { ParentId = parent.Id });
    }

    public Task<bool> OutdentSubtaskAsync(ReminderEntry entry) =>
        entry.ParentId is null ? Task.FromResult(false) : UpdateAsync(entry with { ParentId = null });

    public bool CanIndent(ReminderEntry entry)
    {
        if (entry.ParentId is not null || entry.IsCompleted)
            return false;
        var flat = GetOrderedFlatRows();
        int idx = flat.FindIndex(r => r.Id == entry.Id);
        for (int i = idx - 1; i >= 0; i--)
        {
            if (flat[i].Entry.ParentId is null && flat[i].Entry.ListId == entry.ListId
                && flat[i].Entry.SectionId == entry.SectionId && !flat[i].Entry.IsCompleted)
                return true;
        }
        return false;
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

        if (original.IsCompleted != revised.IsCompleted)
        {
            revised = revised with
            {
                CompletedUnixSeconds = revised.IsCompleted ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() : null,
            };
        }
        reminders[index] = revised;
        if (SelectedReminder?.Id == revised.Id)
            SelectedReminder = revised;
        RefreshPreviewLibrary();
        return true;
    }

    public async Task DeleteAsync(ReminderEntry entry)
    {
        if (SelectedReminder?.Id == entry.Id)
            CloseDetails();

        if (!IsPreview)
        {
            await DeleteLiveAsync(entry);
            return;
        }

        lastPreviewDeleted = reminders.Where(item => item.Id == entry.Id || item.ParentId == entry.Id).ToList();
        reminders.RemoveAll(item => item.Id == entry.Id || item.ParentId == entry.Id);
        tagsByReminder.Remove(entry.Id);
        rowMeta.Remove(entry.Id);
        UndoDeleteMessage = Format("DeletedReminderNotice", entry.Title);
        RefreshPreviewLibrary();
    }

    public void DismissUndoDelete()
    {
        lastDeleteUndoToken = null;
        lastPreviewDeleted = null;
        UndoDeleteMessage = string.Empty;
    }

    public async Task UndoLastDeleteAsync()
    {
        if (!HasUndoDelete)
            return;

        if (IsPreview)
        {
            if (lastPreviewDeleted is { Count: > 0 } restored)
            {
                reminders.AddRange(restored);
                DismissUndoDelete();
                RefreshPreviewLibrary();
            }
            return;
        }

        string? token = lastDeleteUndoToken;
        if (string.IsNullOrEmpty(token))
            return;

        DismissUndoDelete();
        bool ok = await Account.SaveQueuedAsync(session => session.RestoreDeletedReminderAsync(token));
        if (ok)
            await RefreshLiveAsync(silent: true);
    }

    public async Task SetActiveListSortingAsync(string sorting)
    {
        if (ActiveList is not { } list || string.IsNullOrWhiteSpace(sorting))
            return;
        if (string.Equals(ActiveListSorting, sorting, StringComparison.Ordinal))
            return;

        animateNextListTransition = true;
        if (IsPreview)
        {
            int idx = lists.FindIndex(l => l.Id == list.Id);
            if (idx >= 0)
            {
                lists[idx] = lists[idx] with { Sorting = sorting };
                OnPropertyChanged(nameof(ActiveListSorting));
                OnPropertyChanged(nameof(CanReorderCurrentList));
                RefreshPreviewLibrary();
            }
            return;
        }

        bool saved = await Account.SaveQueuedAsync(session => session.SetReminderListSortingAsync(list.Id, sorting));
        if (saved)
            await RefreshLiveAsync(silent: true);
    }

    public async Task<int> ClearCompletedAsync(DateTimeOffset? completedBefore)
    {
        if (ActiveList is not { } list)
            return 0;

        if (!IsPreview)
            return await ClearCompletedLiveAsync(list.Id, completedBefore);

        long? cutoff = completedBefore?.ToUnixTimeSeconds();
        int removed = reminders.RemoveAll(r => r.ListId == list.Id && r.IsCompleted
            && (!cutoff.HasValue || (r.CompletedUnixSeconds ?? 0) <= cutoff.Value));
        TransientNotice = removed > 0 ? Format("ClearCompletedDone", removed) : Text("ClearCompletedNone");
        RefreshPreviewLibrary();
        return removed;
    }

    public async Task SaveListAsync(PreviewList? list, string name, int colorIndex)
    {
        if (!IsPreview)
        {
            await SaveLiveListAsync(list, name, colorIndex);
            return;
        }

        string hex = ReminderAppearance.Colors12[Math.Clamp(colorIndex, 0, ReminderAppearance.Colors12.Count - 1)].Hex;
        if (list is null)
        {
            var created = new PreviewList(Guid.NewGuid().ToString("N"), name, colorIndex, hex, Sorting: "manual");
            lists.Add(created);
            RefreshPreviewLibrary();
            Select(created.Id);
        }
        else
        {
            lists[lists.IndexOf(list)] = list with { Name = name, ColorIndex = colorIndex, CloudColor = hex };
            RefreshPreviewLibrary();
        }
    }

    public bool CanDeleteList(PreviewList list) => IsReady && Account.CanAct && lists.Count > 1;

    public async Task DeleteListAsync(PreviewList list)
    {
        if (!CanDeleteList(list))
            return;

        if (!IsPreview)
        {
            await DeleteLiveListAsync(list);
            return;
        }

        reminders.RemoveAll(r => r.ListId == list.Id);
        sections.RemoveAll(s => s.ListId == list.Id);
        lists.Remove(list);
        EnsureQuickAddTargetList();
        SelectedId = All;
        RefreshPreviewLibrary();
    }

    public async Task CreateSectionAsync(string listId, string title)
    {
        string clean = title.Trim();
        if (clean.Length == 0)
            return;
        if (!IsPreview)
        {
            await CreateSectionLiveAsync(listId, clean);
            return;
        }

        sections.Add(new ReminderSectionInfo(Guid.NewGuid().ToString("N"), listId, clean));
        OnPropertyChanged(nameof(CurrentSections));
        RefreshRows();
    }

    public async Task RenameSectionAsync(string sectionId, string title)
    {
        string clean = title.Trim();
        if (clean.Length == 0)
            return;

        int idx = sections.FindIndex(s => s.Id == sectionId);
        if (idx >= 0)
        {
            sections[idx] = sections[idx] with { Title = clean };
            OnPropertyChanged(nameof(CurrentSections));
            RefreshRows();
        }

        if (!IsPreview && !await RenameSectionLiveAsync(sectionId, clean))
            await RefreshLiveAsync(silent: true);
    }

    public async Task MoveToSectionAsync(ReminderEntry entry, string? sectionId)
    {
        if (!IsPreview)
        {
            await MoveToSectionLiveAsync(entry, sectionId);
            return;
        }

        int idx = reminders.FindIndex(r => r.Id == entry.Id);
        if (idx >= 0)
        {
            reminders[idx] = reminders[idx] with { SectionId = sectionId };
            RefreshRows();
        }
    }

    public async Task DeleteSectionAsync(string sectionId)
    {
        if (ActiveList is not { } list)
            return;

        reminders.RemoveAll(r => r.ListId == list.Id && r.SectionId == sectionId);
        sections.RemoveAll(s => s.Id == sectionId);
        OnPropertyChanged(nameof(CurrentSections));
        RefreshRows();

        if (!IsPreview && !await DeleteSectionLiveAsync(list.Id, sectionId))
            await RefreshLiveAsync(silent: true);
    }

    public async Task MoveSectionAsync(string sectionId, int delta)
    {
        if (ActiveList is not { } list)
            return;
        var current = CurrentSections.ToList();
        int idx = current.FindIndex(s => s.Id == sectionId);
        int target = idx + delta;
        if (idx < 0 || target < 0 || target >= current.Count)
            return;
        (current[idx], current[target]) = (current[target], current[idx]);
        await ReorderSectionsAsync(current.Select(s => s.Id).ToList());
    }

    public async Task ReorderSectionsAsync(IReadOnlyList<string> orderedSectionIds)
    {
        if (ActiveList is not { } list || orderedSectionIds.Count < 2)
            return;

        var rank = orderedSectionIds
            .Select((id, i) => (id, i))
            .ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        var others = sections.Where(s => s.ListId != list.Id).ToList();
        var reordered = sections
            .Where(s => s.ListId == list.Id)
            .OrderBy(s => rank.TryGetValue(s.Id, out int r) ? r : int.MaxValue)
            .ToList();
        sections.Clear();
        sections.AddRange(others);
        sections.AddRange(reordered);
        OnPropertyChanged(nameof(CurrentSections));
        RefreshRows();

        if (!IsPreview && !await ReorderSectionsLiveAsync(list.Id, orderedSectionIds))
            await RefreshLiveAsync(silent: true);
    }

    public async Task ReorderInManualListAsync(string movedId, string? beforeId)
    {
        if (ActiveList is not { } list)
            return;
        if (!IsPreview)
        {
            await ReorderLiveAsync(list.Id, movedId, beforeId);
            return;
        }
    }

    public void DismissTransientNotice() => TransientNotice = string.Empty;

    public void SetSearchScope(ReminderSearchScope scope)
    {
        if (SearchScope == scope)
            return;
        SearchScope = scope;
    }

    public void SetFilterCompletion(ReminderCompletionFilter filter)
    {
        if (FilterCompletion == filter)
            return;
        FilterCompletion = filter;
        RefreshRows();
    }

    public void SetFilterPriority(ReminderPriorityFilter filter)
    {
        if (FilterPriority == filter)
            return;
        FilterPriority = filter;
        RefreshRows();
    }

    public void SetFilterDate(ReminderDateFilter filter)
    {
        if (FilterDate == filter)
            return;
        FilterDate = filter;
        RefreshRows();
    }

    public void SetFilterFlaggedOnly(bool enabled)
    {
        if (FilterFlaggedOnly == enabled)
            return;
        FilterFlaggedOnly = enabled;
        RefreshRows();
    }

    public void SetFilterRepeatingOnly(bool enabled)
    {
        if (FilterRepeatingOnly == enabled)
            return;
        FilterRepeatingOnly = enabled;
        RefreshRows();
    }

    public void ResetFilters()
    {
        bool changed = SearchScope != ReminderSearchScope.AllLists
            || committedScope != ReminderSearchScope.AllLists
            || FilterCompletion != ReminderCompletionFilter.Default
            || FilterPriority != ReminderPriorityFilter.Any
            || FilterDate != ReminderDateFilter.Any
            || FilterFlaggedOnly
            || FilterRepeatingOnly;
        if (!changed)
            return;

        SearchScope = ReminderSearchScope.AllLists;
        committedScope = ReminderSearchScope.AllLists;
        FilterCompletion = ReminderCompletionFilter.Default;
        FilterPriority = ReminderPriorityFilter.Any;
        FilterDate = ReminderDateFilter.Any;
        FilterFlaggedOnly = false;
        FilterRepeatingOnly = false;
        RefreshRows();
    }

    public async Task CommitSearchAsync()
    {
        if (!IsReady)
            return;

        committedQuery = Query.Trim();
        committedScope = SearchScope;
        NotifySearchPropertiesChanged();

        if (committedScope == ReminderSearchScope.AllLists && SelectedId != All)
            SelectedId = All;

        if (committedQuery.Length == 0)
        {
            Heading = FindDestination(SelectedId)?.Name ?? Text(All);
            if (IsPreview)
                RefreshRows();
            else if (Account.ShowLibrary)
                await LoadLiveViewAsync(SelectedId);
            return;
        }

        Heading = Format("SearchResultsHeading", committedQuery);
        if (IsPreview)
            RefreshRows();
        else if (Account.ShowLibrary)
            await SearchLiveAsync(committedQuery);
    }

    public async Task ClearCommittedSearchAsync()
    {
        if (committedQuery.Length == 0)
            return;

        committedQuery = string.Empty;
        NotifySearchPropertiesChanged();
        Heading = FindDestination(SelectedId)?.Name ?? Text(All);

        if (IsPreview)
            RefreshRows();
        else if (Account.ShowLibrary)
            await LoadLiveViewAsync(SelectedId);
    }

    private void NotifySearchPropertiesChanged()
    {
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(CanQuickAdd));
        OnPropertyChanged(nameof(CanReorderCurrentList));
        OnPropertyChanged(nameof(CanManageList));
        QuickAddCommand.NotifyCanExecuteChanged();
    }

    partial void OnQueryChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value) && committedQuery.Length > 0)
            _ = ClearCommittedSearchAsync();
    }

    private bool CanSubmit() => CanQuickAdd && Account.CanAct && !string.IsNullOrWhiteSpace(DraftTitle);

    private void EnsureQuickAddTargetList()
    {
        if (QuickAddTargetListId is null || !lists.Any(l => l.Id == QuickAddTargetListId))
            QuickAddTargetListId = lists.FirstOrDefault()?.Id;
        OnPropertyChanged(nameof(QuickAddTargetListIndex));
    }

    private ReminderDestination? FindDestination(string id)
    {
        foreach (var dest in Destinations)
        {
            if (dest.Id == id) return dest;
            if (dest.Children is not null)
            {
                foreach (var child in dest.Children)
                {
                    if (child.Id == id) return child;
                }
            }
        }
        return null;
    }

    private void RefreshPreviewLibrary()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        allTags.Clear();
        var tagCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reminders.Where(r => !r.IsCompleted))
        {
            if (tagsByReminder.TryGetValue(r.Id, out var rTags))
            {
                foreach (string t in rTags)
                    tagCounts[t] = tagCounts.GetValueOrDefault(t) + 1;
            }
        }
        allTags.AddRange(tagCounts.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase).Select(kv => (kv.Key, kv.Value)));
        customSmartCounts.Clear();
        foreach (var sl in smartLists)
        {
            int count = reminders.Count(r => !r.IsCompleted && MatchesPreviewSmartList(r, sl));
            customSmartCounts[sl.Id] = (uint)count;
        }

        BuildDestinations(
            todayCount: reminders.Count(item => Matches(item, Today, today)),
            scheduledCount: reminders.Count(item => Matches(item, Scheduled, today)),
            allCount: reminders.Count(item => Matches(item, All, today)),
            flaggedCount: reminders.Count(item => Matches(item, Flagged, today)),
            urgentCount: reminders.Count(item => Matches(item, Urgent, today)),
            completedCount: reminders.Count(item => Matches(item, Completed, today)),
            openByList: lists.ToDictionary(l => l.Id, l => reminders.Count(r => r.ListId == l.Id && !r.IsCompleted), StringComparer.Ordinal));

        if (FindDestination(SelectedId) is null)
            SelectedId = FindDestination(All)?.Id
                ?? Destinations.FirstOrDefault(d => d.Kind != ReminderDestinationKind.ListGroup)?.Id
                ?? All;
        Heading = IsSearching
            ? Format("SearchResultsHeading", committedQuery)
            : FindDestination(SelectedId)?.Name ?? Text(All);
        OnPropertyChanged(nameof(CurrentSections));
        OnPropertyChanged(nameof(AvailableTagNames));
        RefreshRows();
    }

    private bool IsBuiltInSmartPinned(string kind)
    {
        if (IsPreview)
            return true;
        if (builtInSmartPinned.TryGetValue(kind, out bool pinned))
            return pinned;
        // Apple Reminders pins Today and Scheduled by default unless explicitly unpinned in CloudKit.
        if (kind is Today or Scheduled)
            return true;
        return builtInSmartPinned.Count == 0 && kind != Urgent;
    }

    private void BuildDestinations(
        int todayCount, int scheduledCount, int allCount, int flaggedCount, int urgentCount, int completedCount,
        IReadOnlyDictionary<string, int> openByList)
    {
        var result = new List<ReminderDestination>();

        // 1. Top pinned area (no header): pinned built-in views, pinned custom smart lists, pinned ordinary lists.
        (string Id, int Count)[] builtIns =
        [
            (Today, todayCount),
            (Scheduled, scheduledCount),
            (All, allCount),
            (Flagged, flaggedCount),
            (Urgent, urgentCount),
            (Completed, completedCount),
        ];
        foreach (var (id, count) in builtIns)
        {
            if (IsBuiltInSmartPinned(id))
                result.Add(new ReminderDestination(id, Text(id), count, Kind: ReminderDestinationKind.Smart, Pinned: true));
        }

        foreach (var sl in smartLists.Where(s => s.Pinned))
        {
            int count = (int)customSmartCounts.GetValueOrDefault(sl.Id);
            result.Add(new ReminderDestination(
                SmartPrefix + sl.Id, sl.Title, count,
                ReminderAppearance.FindColorIndex(sl.Colour), sl.Colour,
                ReminderDestinationKind.CustomSmartList, sl.Emblem, Pinned: true));
        }

        foreach (var pinned in lists.Where(l => l.Pinned).OrderBy(l => l.PinnedAt ?? long.MaxValue))
        {
            result.Add(new ReminderDestination(
                pinned.Id, pinned.Name, openByList.GetValueOrDefault(pinned.Id),
                pinned.ColorIndex, pinned.CloudColor, ReminderDestinationKind.List,
                pinned.Emblem, pinned.GroupId, true, pinned.PinnedAt, pinned.Sorting));
        }

        // 2. My Lists (single section combining unpinned ordinary lists/groups and unpinned custom smart lists;
        //    pinned items are omitted here so nothing appears twice).
        var knownGroupIds = groups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var grp in groups.OrderBy(g => g.SortOrder))
        {
            var children = lists
                .Where(l => l.GroupId == grp.Id && !l.Pinned)
                .Select(l => new ReminderDestination(
                    l.Id, l.Name, openByList.GetValueOrDefault(l.Id),
                    l.ColorIndex, l.CloudColor, ReminderDestinationKind.List,
                    l.Emblem, l.GroupId, false, l.PinnedAt, l.Sorting))
                .ToArray();
            if (children.Length == 0)
                continue;
            result.Add(new ReminderDestination(
                "group:" + grp.Id, grp.Name, children.Sum(c => c.Count),
                Kind: ReminderDestinationKind.ListGroup, Children: children));
        }

        foreach (var list in lists.Where(l => !l.Pinned && (l.GroupId is null || !knownGroupIds.Contains(l.GroupId))))
        {
            result.Add(new ReminderDestination(
                list.Id, list.Name, openByList.GetValueOrDefault(list.Id),
                list.ColorIndex, list.CloudColor, ReminderDestinationKind.List,
                list.Emblem, list.GroupId, false, list.PinnedAt, list.Sorting));
        }

        foreach (var sl in smartLists.Where(s => !s.Pinned))
        {
            int count = (int)customSmartCounts.GetValueOrDefault(sl.Id);
            result.Add(new ReminderDestination(
                SmartPrefix + sl.Id, sl.Title, count,
                ReminderAppearance.FindColorIndex(sl.Colour), sl.Colour,
                ReminderDestinationKind.CustomSmartList, sl.Emblem, Pinned: false));
        }

        // 3. Tags
        foreach (var (tagName, tagCount) in allTags)
        {
            result.Add(new ReminderDestination(
                TagPrefix + tagName, "#" + tagName, tagCount,
                Kind: ReminderDestinationKind.Tag));
        }

        if (!AreDestinationsEqual(Destinations, result))
            Destinations = result;
    }

    private static bool AreDestinationsEqual(IReadOnlyList<ReminderDestination>? current, IReadOnlyList<ReminderDestination> desired)
    {
        if (current is null || current.Count != desired.Count)
            return false;
        for (int i = 0; i < current.Count; i++)
        {
            var a = current[i];
            var b = desired[i];
            if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal)
                || !string.Equals(a.Name, b.Name, StringComparison.Ordinal)
                || a.Count != b.Count
                || a.ColorIndex != b.ColorIndex
                || !string.Equals(a.CloudColor, b.CloudColor, StringComparison.Ordinal)
                || a.Kind != b.Kind
                || !string.Equals(a.Emblem, b.Emblem, StringComparison.Ordinal)
                || !string.Equals(a.GroupId, b.GroupId, StringComparison.Ordinal)
                || a.Pinned != b.Pinned
                || a.PinnedAt != b.PinnedAt
                || !string.Equals(a.Sorting, b.Sorting, StringComparison.Ordinal))
            {
                return false;
            }
            if ((a.Children is null) != (b.Children is null))
                return false;
            if (a.Children is not null && b.Children is not null && !AreDestinationsEqual(a.Children, b.Children))
                return false;
        }
        return true;
    }

    private void RefreshRows()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        string query = committedQuery;

        IEnumerable<ReminderEntry> source = reminders;
        if (IsPreview)
        {
            if (query.Length > 0)
            {
                source = reminders.Where(item =>
                    item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || item.Notes.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || (tagsByReminder.TryGetValue(item.Id, out var t)
                        && t.Any(tag => tag.Contains(query, StringComparison.CurrentCultureIgnoreCase))));
            }
            else if (SelectedId.StartsWith(SmartPrefix, StringComparison.Ordinal))
            {
                string smartId = SelectedId[SmartPrefix.Length..];
                var sl = smartLists.Find(s => s.Id == smartId);
                source = sl is null ? [] : reminders.Where(r => !r.IsCompleted && MatchesPreviewSmartList(r, sl));
            }
            else if (SelectedId.StartsWith(TagPrefix, StringComparison.Ordinal))
            {
                string tag = SelectedId[TagPrefix.Length..];
                source = reminders.Where(r => !r.IsCompleted
                    && tagsByReminder.TryGetValue(r.Id, out var rTags)
                    && rTags.Contains(tag, StringComparer.OrdinalIgnoreCase));
            }
            else
            {
                string effective = EffectiveListId(SelectedId);
                source = reminders.Where(item => Matches(item, effective, today)
                    && (ActiveList is null || ShowCompletedInList || !item.IsCompleted));
            }
        }

        if (query.Length > 0 && committedScope == ReminderSearchScope.CurrentView)
        {
            string effective = EffectiveListId(SelectedId);
            if (SelectedId.StartsWith(TagPrefix, StringComparison.Ordinal))
            {
                string tag = SelectedId[TagPrefix.Length..];
                source = source.Where(r => tagsByReminder.TryGetValue(r.Id, out var rTags)
                    && rTags.Contains(tag, StringComparer.OrdinalIgnoreCase));
            }
            else if (ActiveList is not null)
            {
                source = source.Where(r => r.ListId == effective);
            }
            else if (!SelectedId.StartsWith(SmartPrefix, StringComparison.Ordinal))
            {
                source = source.Where(r => Matches(r, effective, today));
            }
        }

        if (HasActiveFilters)
            source = source.Where(item => MatchesActiveFilters(item, today));

        var filtered = source.ToList();
        bool useScheduledGroups = !IsSearching && SelectedId == Scheduled;
        bool useAllListGroups = !IsSearching && SelectedId == All;
        var activeSections = !IsSearching && ActiveList is not null ? CurrentSections : [];
        bool useSectionGroups = activeSections.Count > 0;

        if (useScheduledGroups)
        {
            BuildScheduledGroups(filtered, today);
        }
        else if (useAllListGroups)
        {
            BuildAllListGroups(filtered);
        }
        else if (useSectionGroups)
        {
            BuildSectionGroups(filtered, activeSections);
        }
        else
        {
            var flat = BuildHierarchyRows(filtered, hideDateInMetadata: false, hideListName: ActiveList is not null);
            ApplyFlatRows(flat);
        }

        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(IsGroupedView));
        OnPropertyChanged(nameof(IsFlatView));
        OnPropertyChanged(nameof(CanReorderCurrentList));
        if (animateNextListTransition)
        {
            animateNextListTransition = false;
            ListTransitionRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool MatchesActiveFilters(ReminderEntry item, DateOnly today)
    {
        bool completionMatch = FilterCompletion switch
        {
            ReminderCompletionFilter.IncompleteOnly => !item.IsCompleted,
            ReminderCompletionFilter.CompletedOnly => item.IsCompleted,
            _ => true,
        };
        if (!completionMatch)
            return false;

        bool priorityMatch = FilterPriority switch
        {
            ReminderPriorityFilter.High => item.Priority == 3,
            ReminderPriorityFilter.Medium => item.Priority == 2,
            ReminderPriorityFilter.Low => item.Priority == 1,
            _ => true,
        };
        if (!priorityMatch)
            return false;

        bool dateMatch = FilterDate switch
        {
            ReminderDateFilter.Overdue => item.Date is DateOnly d1 && d1 < today && !item.IsCompleted,
            ReminderDateFilter.Today => item.Date == today,
            ReminderDateFilter.Next7Days => item.Date is DateOnly d2 && d2 >= today && d2 <= today.AddDays(7),
            ReminderDateFilter.NoDate => item.Date is null,
            _ => true,
        };
        if (!dateMatch)
            return false;

        if (FilterFlaggedOnly && !item.IsFlagged)
            return false;
        if (FilterRepeatingOnly && !item.Repeats && !item.RecurFrequency.HasValue)
            return false;

        return true;
    }

    private void BuildScheduledGroups(List<ReminderEntry> items, DateOnly today)
    {
        var buckets = new List<(string Key, string Title, List<ReminderEntry> Entries)>();
        var map = new Dictionary<string, List<ReminderEntry>>(StringComparer.Ordinal);

        List<ReminderEntry> GetBucket(string key, string title)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = [];
                map[key] = list;
                buckets.Add((key, title, list));
            }
            return list;
        }

        int daysUntilEndOfWeek = ((int)DayOfWeek.Sunday - (int)today.DayOfWeek + 7) % 7;
        DateOnly endOfThisWeek = today.AddDays(daysUntilEndOfWeek);
        DateOnly endOfNextWeek = endOfThisWeek.AddDays(7);

        foreach (var item in items.OrderBy(r => r.Date ?? DateOnly.MaxValue).ThenBy(r => r.Time))
        {
            if (item.Date is not DateOnly d)
            {
                GetBucket("nodate", Text("BucketNoDate")).Add(item);
            }
            else if (d < today)
            {
                GetBucket("overdue", Text("BucketOverdue")).Add(item);
            }
            else if (d == today)
            {
                GetBucket("today", Text("BucketToday")).Add(item);
            }
            else if (d == today.AddDays(1))
            {
                GetBucket("tomorrow", Text("BucketTomorrow")).Add(item);
            }
            else if (d <= endOfThisWeek)
            {
                GetBucket("thisweek", Text("BucketThisWeek")).Add(item);
            }
            else if (d <= endOfNextWeek)
            {
                GetBucket("nextweek", Text("BucketNextWeek")).Add(item);
            }
            else
            {
                string key = $"m:{d.Year:D4}-{d.Month:D2}";
                string title = d.ToString("Y", CultureInfo.CurrentCulture);
                GetBucket(key, title).Add(item);
            }
        }

        var result = new ObservableCollection<ReminderRowGroup>();
        foreach (var (key, title, list) in buckets)
        {
            var group = new ReminderRowGroup(key, title);
            bool hideDay = key is "today" or "tomorrow";
            foreach (var row in BuildHierarchyRows(list, hideDateInMetadata: hideDay, hideListName: false))
                group.Add(row);
            result.Add(group);
        }
        ApplyGroupedRows(result);
    }

    private void BuildAllListGroups(List<ReminderEntry> items)
    {
        var byList = items.GroupBy(r => r.ListId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var result = new ObservableCollection<ReminderRowGroup>();
        foreach (var list in lists)
        {
            if (!byList.TryGetValue(list.Id, out var listItems) || listItems.Count == 0)
                continue;
            var group = new ReminderRowGroup("list:" + list.Id, list.Name,
                colorHex: list.CloudColor ?? ReminderAppearance.Colors12[Math.Clamp(list.ColorIndex, 0, 11)].Hex);
            foreach (var row in BuildHierarchyRows(listItems, hideDateInMetadata: false, hideListName: true))
                group.Add(row);
            result.Add(group);
        }
        ApplyGroupedRows(result);
    }

    private void BuildSectionGroups(List<ReminderEntry> items, IReadOnlyList<ReminderSectionInfo> listSections)
    {
        var sectionIds = listSections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var result = new ObservableCollection<ReminderRowGroup>();

        foreach (var section in listSections)
        {
            var sectionItems = items.Where(r => r.SectionId == section.Id).ToList();
            var group = new ReminderRowGroup("sec:" + section.Id, section.Title, sectionId: section.Id);
            foreach (var row in BuildHierarchyRows(sectionItems, hideDateInMetadata: false, hideListName: true))
                group.Add(row);
            result.Add(group);
        }

        var ungrouped = items.Where(r => r.SectionId is null || !sectionIds.Contains(r.SectionId)).ToList();
        if (ungrouped.Count > 0)
        {
            var group = new ReminderRowGroup("sec:none", Text("UngroupedSection"));
            foreach (var row in BuildHierarchyRows(ungrouped, hideDateInMetadata: false, hideListName: true))
                group.Add(row);
            result.Add(group);
        }

        ApplyGroupedRows(result);
    }

    private void ApplyFlatRows(List<ReminderRow> flat)
    {
        if (GroupedRows.Count > 0)
            GroupedRows.Clear();
        SyncRowCollectionInPlace(Rows, flat);
    }

    private bool animateNextListTransition;

    public event EventHandler? GroupedRowsApplied;
    public event EventHandler? ListTransitionRequested;

    private void ApplyGroupedRows(ObservableCollection<ReminderRowGroup> desired)
    {
        if (Rows.Count > 0)
            Rows.Clear();

        if (GroupedRows.Count == 0 && desired.Count > 0)
        {
            GroupedRows = desired;
            GroupedRowsApplied?.Invoke(this, EventArgs.Empty);
            return;
        }

        var desiredKeys = desired.Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        for (int i = GroupedRows.Count - 1; i >= 0; i--)
        {
            if (!desiredKeys.Contains(GroupedRows[i].Key))
                GroupedRows.RemoveAt(i);
        }

        for (int g = 0; g < desired.Count; g++)
        {
            ReminderRowGroup target = desired[g];
            int existingIdx = -1;
            for (int i = 0; i < GroupedRows.Count; i++)
            {
                if (string.Equals(GroupedRows[i].Key, target.Key, StringComparison.Ordinal))
                {
                    existingIdx = i;
                    break;
                }
            }

            if (existingIdx < 0)
            {
                GroupedRows.Insert(g, target);
                continue;
            }

            if (existingIdx != g)
                GroupedRows.Move(existingIdx, g);

            ReminderRowGroup existing = GroupedRows[g];
            if (!string.Equals(existing.Title, target.Title, StringComparison.Ordinal))
                existing.Title = target.Title;

            SyncRowCollectionInPlace(existing, target);
        }

        GroupedRowsApplied?.Invoke(this, EventArgs.Empty);
    }

    private static void SyncRowCollectionInPlace(ObservableCollection<ReminderRow> current, IList<ReminderRow> desired)
    {
        if (AreRowListsEqual(current, desired))
            return;

        var desiredIds = desired.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        for (int i = current.Count - 1; i >= 0; i--)
        {
            if (!desiredIds.Contains(current[i].Id))
                current.RemoveAt(i);
        }

        for (int k = 0; k < desired.Count; k++)
        {
            ReminderRow target = desired[k];
            int existingIdx = -1;
            for (int j = 0; j < current.Count; j++)
            {
                if (string.Equals(current[j].Id, target.Id, StringComparison.Ordinal))
                {
                    existingIdx = j;
                    break;
                }
            }

            if (existingIdx < 0)
            {
                current.Insert(k, target);
            }
            else
            {
                if (existingIdx != k)
                    current.Move(existingIdx, k);
                if (!AreRowsEqual(current[k], target))
                    current[k] = target;
            }
        }
    }

    private static bool AreRowListsEqual(IList<ReminderRow> current, IList<ReminderRow> desired)
    {
        if (current.Count != desired.Count)
            return false;
        for (int i = 0; i < current.Count; i++)
        {
            if (!AreRowsEqual(current[i], desired[i]))
                return false;
        }
        return true;
    }

    private static bool AreRowsEqual(ReminderRow a, ReminderRow b) =>
        string.Equals(a.Id, b.Id, StringComparison.Ordinal)
        && string.Equals(a.DisplayTitle, b.DisplayTitle, StringComparison.Ordinal)
        && string.Equals(a.Notes, b.Notes, StringComparison.Ordinal)
        && a.IsCompleted == b.IsCompleted
        && a.IsFlagged == b.IsFlagged
        && string.Equals(a.Metadata, b.Metadata, StringComparison.Ordinal)
        && a.IsOverdue == b.IsOverdue
        && a.Depth == b.Depth
        && a.SubtaskCount == b.SubtaskCount
        && a.IsSubtasksExpanded == b.IsSubtasksExpanded
        && string.Equals(a.RepeatLabel, b.RepeatLabel, StringComparison.Ordinal)
        && a.IsUrgent == b.IsUrgent
        && string.Equals(a.TagsSummary, b.TagsSummary, StringComparison.Ordinal)
        && string.Equals(a.Url, b.Url, StringComparison.Ordinal)
        && string.Equals(a.LocationText, b.LocationText, StringComparison.Ordinal)
        && string.Equals(a.MessagingText, b.MessagingText, StringComparison.Ordinal)
        && a.CanChange == b.CanChange;

    private List<ReminderRow> BuildHierarchyRows(List<ReminderEntry> items, bool hideDateInMetadata, bool hideListName)
    {
        var byId = items.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var childrenByParent = new Dictionary<string, List<ReminderEntry>>(StringComparer.Ordinal);
        var topLevel = new List<ReminderEntry>();

        foreach (var item in items)
        {
            if (item.ParentId is not null && byId.ContainsKey(item.ParentId))
            {
                if (!childrenByParent.TryGetValue(item.ParentId, out var kids))
                {
                    kids = [];
                    childrenByParent[item.ParentId] = kids;
                }
                kids.Add(item);
            }
            else
            {
                topLevel.Add(item);
            }
        }

        IEnumerable<ReminderEntry> orderedTop = IsPreview
            ? topLevel.OrderBy(i => i.IsCompleted).ThenBy(i => i.Date ?? DateOnly.MaxValue).ThenBy(i => i.Time)
            : topLevel;

        var rows = new List<ReminderRow>(items.Count);
        foreach (var parent in orderedTop)
        {
            childrenByParent.TryGetValue(parent.Id, out var kids);
            int subCount = kids?.Count ?? 0;
            bool expanded = !collapsedSubtaskParents.Contains(parent.Id);
            rows.Add(ToRow(parent, depth: 0, subtaskCount: subCount, expanded: expanded, hideDateInMetadata, hideListName));
            if (kids is { Count: > 0 } && expanded)
            {
                foreach (var child in kids)
                    rows.Add(ToRow(child, depth: 1, subtaskCount: 0, expanded: true, hideDateInMetadata, hideListName));
            }
        }
        return rows;
    }

    private List<ReminderRow> GetOrderedFlatRows() =>
        IsGroupedView ? GroupedRows.SelectMany(g => g).ToList() : [.. Rows];

    private ReminderRow ToRow(ReminderEntry item, int depth, int subtaskCount, bool expanded,
        bool hideDateInMetadata, bool hideListName)
    {
        DateTime now = DateTime.Now;
        DateOnly today = DateOnly.FromDateTime(now);
        bool isOverdue = false;
        var details = new List<string>();

        if (item.Date is DateOnly date)
        {
            if (!item.IsCompleted)
            {
                isOverdue = item.Time is TimeOnly t
                    ? date.ToDateTime(t) < now
                    : date < today;
            }

            string? tzSuffix = item.Time is TimeOnly tzClock
                ? FormatForeignTimeZoneSuffix(date, tzClock, item.TimeZone)
                : null;

            if (hideDateInMetadata)
            {
                if (item.Time is TimeOnly clock)
                    details.Add(clock.ToString("t", CultureInfo.CurrentCulture) + (tzSuffix ?? string.Empty));
            }
            else
            {
                string due = date == today
                    ? Text("BucketToday")
                    : date == today.AddDays(1)
                        ? Text("BucketTomorrow")
                        : date.ToString("d", CultureInfo.CurrentCulture);
                if (item.Time is TimeOnly time)
                    due += " " + time.ToString("t", CultureInfo.CurrentCulture) + (tzSuffix ?? string.Empty);
                details.Add(due);
            }
        }

        PreviewList? list = lists.Find(l => l.Id == item.ListId);
        if (!hideListName && list is not null)
            details.Add(list.Name);

        rowMeta.TryGetValue(item.Id, out var meta);
        tagsByReminder.TryGetValue(item.Id, out var rTags);
        string repeatLabel = ReminderRepeatHelper.FormatRepeatShort(
            item.RecurFrequency, item.RecurInterval, meta?.DaysOfWeek, Text);
        string? colorHex = list?.CloudColor
            ?? (list is not null ? ReminderAppearance.Colors12[Math.Clamp(list.ColorIndex, 0, 11)].Hex : null);

        return new ReminderRow(
            Entry: item,
            Metadata: string.Join(" · ", details),
            CompletionLabel: Format(item.IsCompleted ? "ReopenNamed" : "CompleteNamed", item.Title),
            CanChange: true,
            Depth: depth,
            SubtaskCount: subtaskCount,
            IsSubtasksExpanded: expanded,
            IsOverdue: isOverdue,
            RepeatLabel: repeatLabel,
            Tags: rTags,
            Url: meta?.Url,
            IsUrgent: meta?.Urgent == true,
            LocationText: meta?.LocationText,
            MessagingText: !string.IsNullOrWhiteSpace(meta?.MessagingText)
                ? Format("MessagingPrefix", meta.MessagingText)
                : null,
            TimeZoneText: null,
            EndsOnNextTick: endingRepeatingIds.Contains(item.Id),
            ListColorHex: colorHex);
    }

    private static string? FormatForeignTimeZoneSuffix(DateOnly date, TimeOnly time, string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return null;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? targetTz))
            return null;

        DateTimeOffset localInstant = new(date.ToDateTime(time));
        TimeSpan localOffset = TimeZoneInfo.Local.GetUtcOffset(localInstant);
        TimeSpan targetOffset = targetTz.GetUtcOffset(localInstant);
        if (targetOffset == localOffset)
            return null;

        DateTimeOffset targetTime = TimeZoneInfo.ConvertTime(localInstant, targetTz);
        string sign = targetOffset >= TimeSpan.Zero ? "+" : "-";
        TimeSpan abs = targetOffset.Duration();
        string gmt = abs == TimeSpan.Zero
            ? "GMT"
            : abs.Minutes == 0
                ? $"GMT{sign}{(int)abs.TotalHours}"
                : $"GMT{sign}{(int)abs.TotalHours}:{abs.Minutes:D2}";
        string timeStr = targetTime.ToString("t", CultureInfo.CurrentCulture);
        bool isChinese = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        return isChinese ? $"（{timeStr} {gmt}）" : $" ({timeStr} {gmt})";
    }

    private bool MatchesPreviewSmartList(ReminderEntry item, PreviewSmartList sl)
    {
        if (!string.IsNullOrWhiteSpace(sl.TagFilter))
        {
            return tagsByReminder.TryGetValue(item.Id, out var rTags)
                && rTags.Contains(sl.TagFilter, StringComparer.OrdinalIgnoreCase);
        }
        return item.Priority == 3 || item.IsFlagged;
    }

    private string Format(string key, object value) => string.Format(CultureInfo.CurrentCulture, Text(key), value);

    private bool Matches(ReminderEntry item, string id, DateOnly today) => id switch
    {
        Today => !item.IsCompleted && item.Date <= today,
        Scheduled => !item.IsCompleted && item.Date.HasValue,
        All => !item.IsCompleted,
        Flagged => !item.IsCompleted && item.IsFlagged,
        Urgent => !item.IsCompleted && rowMeta.TryGetValue(item.Id, out var meta) && meta.Urgent,
        Completed => item.IsCompleted,
        _ => item.ListId == id,
    };
}
