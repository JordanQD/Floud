using System.ComponentModel;
using System.Globalization;
using Floud.Reminders.Library;
using Floud.UI;
using Skykeep.Sdk;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspaceViewModel
{
    private sealed record LiveLibrary(
        IReadOnlyList<ReminderList> Lists,
        IReadOnlyList<ReminderGroup> Groups,
        ReminderCounts Counts,
        IReadOnlyList<ReminderSmartList> SmartLists,
        IReadOnlyList<ReminderTagCount> Tags,
        ReminderExtras Extras,
        IReadOnlyList<RefusedChange> Refused,
        int UrgentCount);

    private sealed record LiveViewPayload(
        IReadOnlyList<ReminderItem> Items,
        IReadOnlyList<ReminderSection> Sections,
        IReadOnlyList<string> UnknownFilters);

    private sealed record RowMetaPayload(
        IReadOnlyList<ReminderMarks> Marks,
        IReadOnlyList<string> Ending);

    private int liveRequest;
    private int metaRequest;
    private bool accountAttached;
    private (string ReminderId, string? ListId)? pendingAlertFocus;

    public void AttachAccount()
    {
        if (IsPreview || accountAttached)
            return;

        accountAttached = true;
        Account.CanAutoSync = () => !IsSavingDetails && !IsCreatingDraft;
        Account.LibraryRefreshed += Account_LibraryRefreshed;
        Account.BackgroundSyncCompleted += Account_BackgroundSyncCompleted;
        Account.RemoteChangesArrived += Account_RemoteChangesArrived;
        Account.PropertyChanged += Account_PropertyChanged;
    }

    private void Account_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(CloudAccountViewModel.IsSyncing)
            or nameof(CloudAccountViewModel.PendingCount)
            or nameof(CloudAccountViewModel.HasRefusedChanges)
            or nameof(CloudAccountViewModel.ChannelStatusLabel)
            or nameof(CloudAccountViewModel.Activity)
            or nameof(CloudAccountViewModel.Error)
            or nameof(CloudAccountViewModel.StatusLine))
        {
            OnPropertyChanged(nameof(HasSyncAttention));
            OnPropertyChanged(nameof(SyncTooltip));
        }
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
            ++metaRequest;
            reminders.Clear();
            lists.Clear();
            groups.Clear();
            sections.Clear();
            smartLists.Clear();
            builtInSmartPinned.Clear();
            tagsByReminder.Clear();
            customSmartCounts.Clear();
            rowMeta.Clear();
            allTags.Clear();
            Rows = [];
            GroupedRows = [];
            Destinations = [];
            RefusedChanges = [];
            SmartFilterNotice = string.Empty;
            CloseDetails();
            SelectedId = All;
            committedQuery = string.Empty;
            committedScope = ReminderSearchScope.AllLists;
            Query = string.Empty;
            DraftTitle = string.Empty;
        }
    }

    private async void Account_LibraryRefreshed(object? sender, EventArgs args) => await RefreshLiveAsync(silent: IsReady);

    private async void Account_BackgroundSyncCompleted(object? sender, EventArgs args) => await RefreshLiveAsync(silent: true);

    private async void Account_RemoteChangesArrived(object? sender, EventArgs args) => await RefreshLiveAsync(silent: true);

    private async Task RefreshLiveAsync(bool silent = false)
    {
        if (!Account.ShowLibrary)
            return;

        int request = ++liveRequest;
        if (!silent)
        {
            IsLoading = true;
            HasLoadError = false;
        }

        var data = await Account.ReadAsync(async session =>
        {
            var localLists = await session.ReminderListsAsync();
            var localGroups = await session.ReminderGroupsAsync();
            var counts = await session.ReminderCountsAsync();
            var localSmartLists = await session.ReminderSmartListsAsync();
            var localTags = await session.ReminderTagsAsync();
            var extras = await session.ReminderExtrasAsync();
            var refused = await session.RefusedChangesAsync();
            var allOpen = await session.RemindersAsync(ReminderView.All);
            int urgentCount = 0;
            if (allOpen.Count > 0)
            {
                var openMarks = await session.ReminderMarksAsync(allOpen.Select(r => r.Id).ToArray());
                urgentCount = openMarks.Count(m => m.Urgent);
            }
            return new LiveLibrary(localLists, localGroups, counts, localSmartLists, localTags, extras, refused, urgentCount);
        });
        if (request != liveRequest || !Account.ShowLibrary)
            return;

        if (data is null)
        {
            if (!silent)
            {
                HasLoadError = true;
                IsLoading = false;
            }
            return;
        }

        groups.Clear();
        groups.AddRange(data.Groups.Select(g => new PreviewGroup(g.Id, g.Title, g.SortOrder)));

        lists.Clear();
        lists.AddRange(data.Lists.Select(list => new PreviewList(
            list.Id, list.Title, ReminderAppearance.FindColorIndex(list.Colour),
            list.Colour, list.Emblem, list.GroupId, list.Pinned, list.PinnedAtUnixMilliseconds, list.Sorting)));

        builtInSmartPinned.Clear();
        foreach (var s in data.SmartLists)
        {
            if (!string.Equals(s.Kind, "custom", StringComparison.OrdinalIgnoreCase))
                builtInSmartPinned[s.Kind] = s.Pinned;
        }

        smartLists.Clear();
        smartLists.AddRange(data.SmartLists
            .Where(s => string.Equals(s.Kind, "custom", StringComparison.OrdinalIgnoreCase))
            .Select(s => new PreviewSmartList(
                s.Id,
                string.IsNullOrWhiteSpace(s.Title) ? s.Kind : s.Title,
                s.Colour,
                s.Emblem,
                Pinned: s.Pinned)));

        allTags.Clear();
        allTags.AddRange(data.Tags.Select(t => (t.Name, (int)t.Open)));

        tagsByReminder.Clear();
        foreach (var kv in data.Extras.TagsByReminder)
            tagsByReminder[kv.Key] = [.. kv.Value];

        customSmartCounts.Clear();
        foreach (var kv in data.Extras.CustomSmartListCounts)
            customSmartCounts[kv.Key] = kv.Value;

        RefusedChanges = data.Refused
            .Where(r => string.Equals(r.Service, "reminders", StringComparison.OrdinalIgnoreCase))
            .Select(r => new RefusedReminderChange(r.Id, r.Service, r.Kind, r.What, r.Reason))
            .ToArray();

        EnsureQuickAddTargetList();

        var openByList = data.Lists.ToDictionary(l => l.Id, l => (int)l.Open, StringComparer.Ordinal);
        BuildDestinations(
            (int)data.Counts.Today,
            (int)data.Counts.Scheduled,
            (int)data.Counts.All,
            (int)data.Counts.Flagged,
            data.UrgentCount,
            (int)data.Counts.Completed,
            openByList);

        string targetId = FindDestination(SelectedId) is not null
            ? SelectedId
            : FindDestination(All)?.Id
                ?? Destinations.FirstOrDefault(d => d.Kind != ReminderDestinationKind.ListGroup)?.Id
                ?? All;
        IsReady = true;
        OnPropertyChanged(nameof(AvailableTagNames));
        OnPropertyChanged(nameof(CanQuickAdd));
        OnPropertyChanged(nameof(ShowTargetListPicker));
        OnPropertyChanged(nameof(CanManageList));
        QuickAddCommand.NotifyCanExecuteChanged();

        SelectedId = targetId;
        Heading = IsSearching
            ? Format("SearchResultsHeading", committedQuery)
            : FindDestination(targetId)?.Name ?? Text(All);

        if (IsSearching)
            await SearchLiveAsync(committedQuery, silent);
        else
            await LoadLiveViewAsync(targetId, silent);

        if (pendingAlertFocus is not null)
            await ApplyPendingAlertFocusAsync();
    }

    private async Task LoadLiveViewAsync(string id, bool silent = false)
    {
        if (!Account.ShowLibrary)
            return;

        int request = ++liveRequest;
        if (!silent)
        {
            IsLoading = true;
            HasLoadError = false;
        }
        SmartFilterNotice = string.Empty;

        var payload = await Account.ReadAsync(async session =>
        {
            if (id.StartsWith(SmartPrefix, StringComparison.Ordinal))
            {
                string smartId = id[SmartPrefix.Length..];
                var contents = await session.SmartListRemindersAsync(smartId);
                return new LiveViewPayload(contents.Reminders, [], contents.UnknownFilters);
            }

            if (id.StartsWith(TagPrefix, StringComparison.Ordinal))
            {
                string tag = id[TagPrefix.Length..];
                var tagged = await session.RemindersByTagAsync(tag);
                return new LiveViewPayload(tagged, [], []);
            }

            if (id == Urgent)
            {
                var allOpen = await session.RemindersAsync(ReminderView.All);
                if (allOpen.Count == 0)
                    return new LiveViewPayload([], [], []);
                var openMarks = await session.ReminderMarksAsync(allOpen.Select(r => r.Id).ToArray());
                var urgentIds = openMarks.Where(m => m.Urgent).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
                return new LiveViewPayload(allOpen.Where(r => urgentIds.Contains(r.Id)).ToArray(), [], []);
            }

            ReminderView? view = id switch
            {
                Today => ReminderView.Today,
                Scheduled => ReminderView.Scheduled,
                All => ReminderView.All,
                Flagged => ReminderView.Flagged,
                Completed => ReminderView.Completed,
                _ => null,
            };
            if (view is ReminderView smart)
            {
                var items = await session.RemindersAsync(smart);
                return new LiveViewPayload(items, [], []);
            }

            string listId = EffectiveListId(id);
            var listItems = await session.ListRemindersAsync(listId, includeCompleted: ShowCompletedInList);
            var listSections = await session.ReminderSectionsAsync(listId);
            return new LiveViewPayload(listItems, listSections, []);
        });

        if (request != liveRequest || !Account.ShowLibrary)
            return;

        if (payload is not null)
        {
            string listId = EffectiveListId(id);
            sections.RemoveAll(s => s.ListId == listId);
            sections.AddRange(payload.Sections.Select(s => new ReminderSectionInfo(s.Id, s.ListId, s.Title, s.CreatedAtUnixSeconds)));
            OnPropertyChanged(nameof(CurrentSections));

            reminders.Clear();
            reminders.AddRange(payload.Items.Select(ToEntry));

            SmartFilterNotice = payload.UnknownFilters.Count > 0
                ? Format("UnknownSmartFilterNotice", string.Join(", ", payload.UnknownFilters))
                : string.Empty;

            if (SelectedReminder is { } open && Find(open.Id) is { } updatedOpen)
                SelectedReminder = updatedOpen;

            RefreshRows();
            _ = LoadRowMetadataAsync(reminders.Select(r => r.Id).ToArray());
        }
        else if (!silent)
        {
            HasLoadError = true;
        }
        IsLoading = false;
    }

    private async Task SearchLiveAsync(string query, bool silent = false)
    {
        if (!Account.ShowLibrary)
            return;

        int request = ++liveRequest;
        if (!silent)
        {
            IsLoading = true;
            HasLoadError = false;
        }
        SmartFilterNotice = string.Empty;

        var items = await Account.ReadAsync(session => session.SearchRemindersAsync(query));
        if (request != liveRequest || !Account.ShowLibrary)
            return;

        if (items is not null)
        {
            reminders.Clear();
            reminders.AddRange(items.Select(ToEntry));
            RefreshRows();
            _ = LoadRowMetadataAsync(reminders.Select(r => r.Id).ToArray());
        }
        else if (!silent)
        {
            HasLoadError = true;
        }
        IsLoading = false;
    }

    private async Task LoadRowMetadataAsync(string[] ids)
    {
        if (ids.Length == 0 || !Account.ShowLibrary)
            return;

        int request = ++metaRequest;
        var result = await Account.ReadAsync(async session =>
        {
            var marks = await session.ReminderMarksAsync(ids);
            var ending = await session.EndingRepeatingReminderIdsAsync();
            return new RowMetaPayload(marks, ending);
        });
        if (request != metaRequest || !Account.ShowLibrary || result is null)
            return;

        var (marks, ending) = result;
        endingRepeatingIds.Clear();
        foreach (string id in ending)
            endingRepeatingIds.Add(id);

        foreach (string id in ids)
            rowMeta.Remove(id);

        foreach (var mark in marks)
        {
            string? location = FormatPlaceAlarm(mark.Location);
            rowMeta[mark.Id] = new RowExtraMeta(
                mark.DaysOfWeek,
                mark.Urgent,
                location,
                mark.Messaging,
                mark.Url);
        }

        RefreshRows();
    }

    private async Task<bool> QuickAddLiveAsync(
        string listId, string title, DateOnly? date, TimeOnly? time, int priority, bool flagged,
        long? repeatFrequency, long? repeatInterval, long[]? daysOfWeek, string? tagToAdd)
    {
        string? createdId = null;
        long? dueSeconds = ToDueSeconds(date, time);
        bool allDay = date.HasValue && time is null;
        long? applePriority = priority switch { 3 => 1, 2 => 5, 1 => 9, _ => null };

        bool saved = await Account.SaveQueuedAsync(async session =>
        {
            createdId = await session.CreateReminderAsync(new ReminderCreateOptions(
                ListId: listId,
                Title: title,
                DueUnixSeconds: dueSeconds,
                AllDay: allDay,
                Flagged: flagged,
                Priority: applePriority));
        });
        if (!saved)
            return false;

        if (createdId is not null && (repeatFrequency.HasValue || !string.IsNullOrWhiteSpace(tagToAdd)))
        {
            var (flushed, _) = await Account.FlushPendingForDirectWriteAsync();
            if (flushed)
            {
                if (repeatFrequency.HasValue)
                {
                    await Account.WriteDirectAsync(session =>
                        session.SetReminderRepeatAsync(createdId, repeatFrequency, repeatInterval, null, daysOfWeek));
                }
                if (!string.IsNullOrWhiteSpace(tagToAdd))
                {
                    await Account.WriteDirectAsync(session =>
                        session.AddReminderTagAsync(createdId, tagToAdd));
                }
            }
        }

        await RefreshLiveAsync(silent: true);
        return true;
    }

    private async Task<bool> CreateSubtaskLiveAsync(ReminderEntry parent, string title)
    {
        bool saved = await Account.SaveQueuedAsync(session => session.CreateReminderAsync(new ReminderCreateOptions(
            ListId: parent.ListId,
            Title: title,
            ParentId: parent.Id)));
        if (saved)
            await RefreshLiveAsync(silent: true);
        return saved;
    }

    private async Task<bool> UpdateLiveAsync(ReminderEntry original, ReminderEntry revised, bool refreshAfter = true)
    {
        if (original.IsCompleted != revised.IsCompleted)
        {
            bool ticked = await Account.SaveQueuedAsync(session =>
                session.CompleteReminderAsync(original.Id, revised.IsCompleted));
            if (ticked && refreshAfter)
                await RefreshLiveAsync(silent: true);
            return ticked;
        }

        bool titleChanged = original.Title != revised.Title;
        bool notesChanged = original.Notes != revised.Notes;
        bool dueChanged = original.Date != revised.Date || original.Time != revised.Time;
        bool flagChanged = original.IsFlagged != revised.IsFlagged;
        bool priorityChanged = original.Priority != revised.Priority;
        bool listChanged = original.ListId != revised.ListId;
        bool parentChanged = !string.Equals(original.ParentId, revised.ParentId, StringComparison.Ordinal);

        if (!titleChanged && !notesChanged && !dueChanged && !flagChanged && !priorityChanged && !listChanged && !parentChanged)
            return true;

        bool saved = await Account.SaveQueuedAsync(session => session.UpdateReminderAsync(original.Id, new ReminderUpdate(
            Title: titleChanged ? revised.Title : null,
            Notes: notesChanged && revised.Notes.Length != 0 ? revised.Notes : null,
            ClearNotes: notesChanged && original.Notes.Length != 0 && revised.Notes.Length == 0,
            DueUnixSeconds: dueChanged ? ToDueSeconds(revised.Date, revised.Time) : null,
            AllDay: dueChanged && revised.Date.HasValue ? revised.Time is null : null,
            ClearDue: dueChanged && !revised.Date.HasValue,
            Flagged: flagChanged ? revised.IsFlagged : null,
            Priority: priorityChanged ? revised.Priority switch { 3 => 1, 2 => 5, 1 => 9, _ => 0 } : null,
            ListId: listChanged ? revised.ListId : null,
            ParentId: parentChanged && revised.ParentId is not null ? revised.ParentId : null,
            ClearParent: parentChanged && revised.ParentId is null)));

        if (saved && refreshAfter)
            await RefreshLiveAsync(silent: true);
        return saved;
    }

    private async Task DeleteLiveAsync(ReminderEntry entry)
    {
        string? undoToken = null;
        bool saved = await Account.SaveQueuedAsync(async session =>
        {
            undoToken = await session.DeleteReminderWithUndoAsync(entry.Id);
        });
        if (saved)
        {
            if (!string.IsNullOrEmpty(undoToken))
            {
                lastDeleteUndoToken = undoToken;
                UndoDeleteMessage = Format("DeletedReminderNotice", entry.Title);
            }
            await RefreshLiveAsync(silent: true);
        }
    }

    private async Task<int> ClearCompletedLiveAsync(string listId, DateTimeOffset? completedBefore)
    {
        int cleared = 0;
        bool saved = await Account.SaveQueuedAsync(async session =>
        {
            cleared = await session.ClearCompletedRemindersAsync(listId, completedBefore);
        });
        if (saved)
        {
            TransientNotice = cleared > 0 ? Format("ClearCompletedDone", cleared) : Text("ClearCompletedNone");
            await RefreshLiveAsync(silent: true);
        }
        return cleared;
    }

    private async Task SaveLiveListAsync(PreviewList? list, string name, int colorIndex)
    {
        string? colourName = colorIndex >= 0 && colorIndex < ReminderAppearance.Colors12.Count
            ? ReminderAppearance.Colors12[colorIndex].Name
            : null;

        if (list is null)
        {
            string? createdId = null;
            await Account.WriteAsync(async session =>
            {
                var created = await session.CreateReminderListAsync(name, colourName);
                createdId = created?.Id;
            }, queued: false);
            if (createdId is not null)
                Select(createdId);
            return;
        }

        if (name == list.Name && (colourName is null || colorIndex == list.ColorIndex))
            return;

        await Account.WriteAsync(async session =>
        {
            if (name != list.Name)
                await session.RenameReminderListAsync(list.Id, name);
            if (colourName is not null && colorIndex != list.ColorIndex)
                await session.ColourReminderListAsync(list.Id, colourName);
        }, queued: false);
    }

    private async Task DeleteLiveListAsync(PreviewList list)
    {
        bool ok = await Account.WriteAsync(session => session.DeleteReminderListAsync(list.Id), queued: true);
        if (ok)
        {
            SelectedId = All;
            await RefreshLiveAsync(silent: true);
        }
    }

    private async Task CreateSectionLiveAsync(string listId, string title)
    {
        await Account.WriteAsync(session => session.CreateReminderSectionAsync(listId, title), queued: false);
    }

    private Task<bool> RenameSectionLiveAsync(string sectionId, string title) =>
        Account.WriteAsync(session => session.RenameReminderSectionAsync(sectionId, title), queued: false);

    private async Task MoveToSectionLiveAsync(ReminderEntry entry, string? sectionId)
    {
        await Account.WriteAsync(session => session.MoveReminderToSectionAsync(entry.ListId, entry.Id, sectionId), queued: false);
    }

    private Task<bool> DeleteSectionLiveAsync(string listId, string sectionId) =>
        Account.WriteAsync(session => session.DeleteReminderSectionAsync(listId, sectionId), queued: false);

    private Task<bool> ReorderSectionsLiveAsync(string listId, IReadOnlyList<string> orderedSectionIds) =>
        Account.WriteAsync(session => session.ReorderReminderSectionsAsync(listId, orderedSectionIds), queued: false);

    private async Task ReorderLiveAsync(string listId, string movedId, string? beforeId)
    {
        await Account.WriteAsync(session => session.ReorderReminderAsync(listId, movedId, beforeId), queued: false);
    }

    public async Task ResendRefusedChangeAsync(long changeId)
    {
        bool ok = await Account.WriteAsync(session => session.ResendRefusedChangeAsync(changeId), queued: true);
        if (ok)
            await Account.SyncAsync();
    }

    public async Task DiscardRefusedChangeAsync(long changeId)
    {
        await Account.WriteAsync(session => session.DiscardRefusedChangeAsync(changeId), queued: false);
    }

    public void QueueAlertFocus(string reminderId, string? listId)
    {
        if (string.IsNullOrWhiteSpace(reminderId))
            return;

        pendingAlertFocus = (reminderId, listId);
        if (IsReady && Account.ShowLibrary)
            _ = ApplyPendingAlertFocusAsync();
    }

    public async Task CompleteFromAlertAsync(string reminderId)
    {
        if (IsPreview || string.IsNullOrWhiteSpace(reminderId) || !Account.ShowLibrary)
            return;

        await Account.WriteAsync(session => session.CompleteReminderAsync(reminderId, true), queued: true);
        await RefreshLiveAsync(silent: true);
    }

    public async Task SnoozeFromAlertAsync(string reminderId, int minutes)
    {
        if (IsPreview || string.IsNullOrWhiteSpace(reminderId) || !Account.ShowLibrary)
            return;

        long until = DateTimeOffset.UtcNow.AddMinutes(Math.Clamp(minutes, 1, 24 * 60)).ToUnixTimeSeconds();
        await Account.WriteAsync(session => session.SnoozeReminderAsync(reminderId, until), queued: false, refreshLibrary: false);
    }

    private async Task ApplyPendingAlertFocusAsync()
    {
        if (pendingAlertFocus is not { } target || !IsReady || !Account.ShowLibrary)
            return;

        pendingAlertFocus = null;
        string destinationId = !string.IsNullOrWhiteSpace(target.ListId) && lists.Any(list => list.Id == target.ListId)
            ? target.ListId
            : All;

        if (!string.Equals(SelectedId, destinationId, StringComparison.Ordinal))
        {
            Select(destinationId);
            await RefreshLiveAsync(silent: true);
        }

        ReminderEntry? match = reminders.FirstOrDefault(item => item.Id == target.ReminderId);
        if (match is not null)
            await OpenDetailsAsync(match);
    }

    private static ReminderEntry ToEntry(ReminderItem item)
    {
        var due = item.DueUnixSeconds is long seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : (DateTimeOffset?)null;
        DateOnly? date = due is DateTimeOffset value
            ? DateOnly.FromDateTime(item.AllDay ? value.UtcDateTime : value.LocalDateTime) : null;
        TimeOnly? time = due is DateTimeOffset timed && !item.AllDay ? TimeOnly.FromDateTime(timed.LocalDateTime) : null;
        int priority = item.Priority switch { 1 => 3, 5 => 2, 9 => 1, _ => 0 };
        return new ReminderEntry(
            item.Id, item.ListId, item.Title, item.Notes ?? string.Empty, date, time, priority,
            item.Flagged, item.CompletedUnixSeconds.HasValue, item.CompletedUnixSeconds,
            item.ParentId, item.SectionId, item.RecurFrequency, item.RecurInterval,
            item.TimeZone, item.Repeats);
    }

    private static long? ToDueSeconds(DateOnly? date, TimeOnly? time) => date is not DateOnly day ? null
        : time is TimeOnly clock ? new DateTimeOffset(day.ToDateTime(clock)).ToUnixTimeSeconds()
        : new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();

    private string? FormatPlaceAlarm(ReminderPlaceAlarm? place)
    {
        if (place is null)
            return null;
        string name = string.IsNullOrWhiteSpace(place.Title) ? place.Kind : place.Title;
        if (string.Equals(place.Proximity, "arriving", StringComparison.OrdinalIgnoreCase))
            return Format("LocationArriving", name);
        if (string.Equals(place.Proximity, "leaving", StringComparison.OrdinalIgnoreCase))
            return Format("LocationLeaving", name);
        return name;
    }
}
