using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Floud.Reminders.Library;
using Skykeep.Sdk;

namespace Floud.Reminders;

public sealed partial class RemindersWorkspaceViewModel
{
    private sealed record DetailPayload(
        ReminderDetail Detail,
        ReminderMore More,
        IReadOnlyList<ReminderSection> Sections);

    private int detailRequest;
    private string? originalUrl;
    private int originalEarlyAlertIndex;
    private string originalRepeatKey = "never";
    private long? originalCustomFrequency;
    private long? originalCustomInterval;
    private long[] originalCustomDays = [];
    private DateOnly? originalRepeatEndDate;
    private string? originalSectionId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedReminder), nameof(CanDeleteSelected), nameof(DetailHeaderTitle), nameof(DetailSections))]
    public partial ReminderEntry? SelectedReminder { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedReminder), nameof(CanDeleteSelected), nameof(DetailHeaderTitle), nameof(DetailSections), nameof(IsDetailsToggleChecked))]
    public partial bool IsCreatingDraft { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsToggleChecked))]
    public partial bool IsInspectorOpen { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingDetails { get; private set; }

    [ObservableProperty]
    public partial bool IsSavingDetails { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailError))]
    public partial string DetailError { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string EditTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditNotes { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditAllDay), nameof(CanEditTime))]
    public partial DateOnly? EditDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditTime))]
    public partial bool EditAllDay { get; set; } = true;

    [ObservableProperty]
    public partial TimeSpan EditTime { get; set; } = TimeSpan.FromHours(9);

    [ObservableProperty]
    public partial int EditPriority { get; set; }

    [ObservableProperty]
    public partial bool EditFlagged { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditListIndex), nameof(DetailSections))]
    public partial string EditListId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? EditSectionId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomRepeat), nameof(HasRepeatRule))]
    public partial string EditRepeatPresetKey { get; set; } = "never";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeeklyCustomRepeat))]
    public partial long EditCustomFrequency { get; set; } = 1;

    [ObservableProperty]
    public partial int EditCustomInterval { get; set; } = 1;

    [ObservableProperty]
    public partial DateOnly? EditRepeatEndDate { get; set; }

    [ObservableProperty]
    public partial bool DaySun { get; set; }
    [ObservableProperty]
    public partial bool DayMon { get; set; }
    [ObservableProperty]
    public partial bool DayTue { get; set; }
    [ObservableProperty]
    public partial bool DayWed { get; set; }
    [ObservableProperty]
    public partial bool DayThu { get; set; }
    [ObservableProperty]
    public partial bool DayFri { get; set; }
    [ObservableProperty]
    public partial bool DaySat { get; set; }

    [ObservableProperty]
    public partial string EditUrl { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int EditEarlyAlertIndex { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<string> EditTags { get; private set; } = [];

    [ObservableProperty]
    public partial string NewTagInput { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadOnlyMoreInfo))]
    public partial string DetailTimeZoneText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadOnlyMoreInfo))]
    public partial bool DetailUrgent { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadOnlyMoreInfo))]
    public partial string DetailLocationText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReadOnlyMoreInfo))]
    public partial string DetailMessagingText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailImages))]
    public partial IReadOnlyList<string> DetailImageAttachmentIds { get; private set; } = [];

    public bool HasSelectedReminder => SelectedReminder is not null || IsCreatingDraft;
    public bool IsDetailsToggleChecked => IsInspectorOpen && !IsCreatingDraft;
    public bool CanDeleteSelected => SelectedReminder is not null && !IsCreatingDraft;
    public string DetailHeaderTitle => Text(IsCreatingDraft ? "NewReminderDetails" : "Details");
    public bool HasDetailError => DetailError.Length > 0;
    public bool CanEditAllDay => EditDate.HasValue;
    public bool CanEditTime => EditDate.HasValue && !EditAllDay;
    public bool IsCustomRepeat => EditRepeatPresetKey == "custom";
    public bool HasRepeatRule => EditRepeatPresetKey != "never";
    public bool IsWeeklyCustomRepeat => IsCustomRepeat && EditCustomFrequency == 1;
    public bool HasDetailImages => DetailImageAttachmentIds.Count > 0;
    public bool HasReadOnlyMoreInfo => DetailUrgent || DetailTimeZoneText.Length > 0
        || DetailLocationText.Length > 0 || DetailMessagingText.Length > 0;

    public IReadOnlyList<ReminderSectionInfo> DetailSections =>
        sections.Where(s => s.ListId == EditListId).ToArray();

    public int EditListIndex
    {
        get => lists.FindIndex(l => l.Id == EditListId);
        set
        {
            if (value >= 0 && value < lists.Count)
            {
                EditListId = lists[value].Id;
                if (EditSectionId is not null && !DetailSections.Any(s => s.Id == EditSectionId))
                    EditSectionId = null;
            }
        }
    }

    public void OpenNewDraft(string? initialText = null, bool openPane = true)
    {
        ++detailRequest;
        IsLoadingDetails = false;
        DetailError = string.Empty;
        NewTagInput = string.Empty;

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        string raw = (initialText ?? string.Empty).Trim();
        QuickReminderParseResult parsed = raw.Length > 0 && !QuickAddVerbatim
            ? ReminderQuickParser.Parse(raw)
            : new(raw, null, null, 0, null, null, null);

        DateOnly? defaultDate = parsed.Date ?? SelectedId switch
        {
            Today => today,
            Scheduled => today.AddDays(1),
            _ => null,
        };
        TimeOnly? defaultTime = parsed.Date.HasValue ? parsed.Time : null;

        EditTitle = parsed.Title;
        EditNotes = string.Empty;
        EditDate = defaultDate;
        EditAllDay = defaultTime is null;
        EditTime = defaultTime?.ToTimeSpan() ?? TimeSpan.FromHours(9);
        EditPriority = parsed.Priority;
        EditFlagged = SelectedId == Flagged;
        EditListId = QuickAddList?.Id ?? lists.FirstOrDefault()?.Id ?? string.Empty;
        EditSectionId = null;
        originalSectionId = null;

        var initialTags = SelectedId.StartsWith(TagPrefix, StringComparison.Ordinal)
            ? new[] { SelectedId[TagPrefix.Length..] }
            : Array.Empty<string>();
        EditTags = new ObservableCollection<string>(initialTags);
        EditUrl = string.Empty;
        originalUrl = string.Empty;
        EditEarlyAlertIndex = 0;
        originalEarlyAlertIndex = 0;

        ApplyRepeatToEditor(parsed.RepeatFrequency, parsed.RepeatInterval, null, parsed.DaysOfWeek, null);
        // Mark originals as empty so SaveDetailsAsync knows to write any parsed repeat rule on creation.
        originalRepeatKey = "never";
        originalCustomFrequency = null;
        originalCustomInterval = null;
        originalCustomDays = [];
        originalRepeatEndDate = null;

        DetailTimeZoneText = string.Empty;
        DetailUrgent = false;
        DetailLocationText = string.Empty;
        DetailMessagingText = string.Empty;
        DetailImageAttachmentIds = [];

        SelectedReminder = null;
        IsCreatingDraft = true;
        if (openPane)
            IsInspectorOpen = true;
        OnPropertyChanged(nameof(SelectedReminder));
    }

    public async Task OpenDetailsAsync(ReminderEntry entry, bool openPane = true)
    {
        int request = ++detailRequest;
        IsCreatingDraft = false;
        SelectedReminder = entry;
        if (openPane)
            IsInspectorOpen = true;
        DetailError = string.Empty;
        NewTagInput = string.Empty;

        EditTitle = entry.Title;
        EditNotes = entry.Notes;
        EditDate = entry.Date;
        EditAllDay = entry.Time is null;
        EditTime = entry.Time?.ToTimeSpan() ?? TimeSpan.FromHours(9);
        EditPriority = entry.Priority;
        EditFlagged = entry.IsFlagged;
        EditListId = entry.ListId;
        EditSectionId = entry.SectionId;
        originalSectionId = entry.SectionId;

        EditTags = new ObservableCollection<string>(
            tagsByReminder.TryGetValue(entry.Id, out var cachedTags) ? cachedTags : []);
        rowMeta.TryGetValue(entry.Id, out var meta);

        EditUrl = meta?.Url ?? string.Empty;
        originalUrl = EditUrl;
        EditEarlyAlertIndex = ReminderRepeatHelper.FindEarlyAlertIndex(meta?.EarlyAlertCount, meta?.EarlyAlertUnit);
        originalEarlyAlertIndex = EditEarlyAlertIndex;

        ApplyRepeatToEditor(entry.RecurFrequency, entry.RecurInterval, null, meta?.DaysOfWeek, null);
        DetailTimeZoneText = !string.IsNullOrWhiteSpace(entry.TimeZone) ? Format("TimeZonePrefix", entry.TimeZone) : string.Empty;
        DetailUrgent = meta?.Urgent == true;
        DetailLocationText = meta?.LocationText ?? string.Empty;
        DetailMessagingText = !string.IsNullOrWhiteSpace(meta?.MessagingText) ? Format("MessagingPrefix", meta.MessagingText) : string.Empty;
        DetailImageAttachmentIds = [];

        if (IsPreview || !Account.ShowLibrary)
            return;

        IsLoadingDetails = true;
        try
        {
            var loaded = await Account.ReadAsync(async session =>
            {
                var detail = await session.ReminderDetailAsync(entry.Id);
                var more = await session.ReminderMoreAsync(entry.Id, fetchUrgent: true);
                var listSections = await session.ReminderSectionsAsync(entry.ListId);
                return new DetailPayload(detail, more, listSections);
            });
            if (request != detailRequest || SelectedReminder?.Id != entry.Id || loaded is null)
                return;

            var (detail, more, listSections) = loaded;
            sections.RemoveAll(s => s.ListId == entry.ListId);
            sections.AddRange(listSections.Select(s => new ReminderSectionInfo(s.Id, s.ListId, s.Title, s.CreatedAtUnixSeconds)));
            OnPropertyChanged(nameof(DetailSections));

            EditTags = new ObservableCollection<string>(detail.Tags);
            EditUrl = detail.Url ?? string.Empty;
            originalUrl = EditUrl;
            var firstAlert = detail.EarlyAlerts.FirstOrDefault();
            EditEarlyAlertIndex = ReminderRepeatHelper.FindEarlyAlertIndex(firstAlert?.Count, firstAlert?.Unit);
            originalEarlyAlertIndex = EditEarlyAlertIndex;
            DetailImageAttachmentIds = detail.Images;

            DateOnly? endDate = more.Repeat?.EndAtUnixSeconds is long endSec
                ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(endSec).LocalDateTime)
                : null;
            ApplyRepeatToEditor(
                more.Repeat?.Frequency ?? entry.RecurFrequency,
                more.Repeat?.Interval ?? entry.RecurInterval,
                endDate,
                more.Repeat?.DaysOfWeek,
                more.Repeat?.OtherFields);

            DetailTimeZoneText = !string.IsNullOrWhiteSpace(more.TimeZone)
                ? Format("TimeZonePrefix", more.TimeZone)
                : string.Empty;
            DetailUrgent = more.Urgent == true;
            DetailLocationText = FormatPlaceAlarm(more.Location) ?? string.Empty;
            string? person = more.Messaging?.Name ?? more.Messaging?.Handles.FirstOrDefault();
            DetailMessagingText = !string.IsNullOrWhiteSpace(person) ? Format("MessagingPrefix", person) : string.Empty;
        }
        finally
        {
            if (request == detailRequest)
                IsLoadingDetails = false;
        }
    }

    public void CloseDetails()
    {
        ++detailRequest;
        IsCreatingDraft = false;
        IsInspectorOpen = false;
        SelectedReminder = null;
        DetailError = string.Empty;
        Account.NotifyEditingSettled();
    }

    public async Task<bool> SaveDetailsAsync()
    {
        if (!HasSelectedReminder)
            return false;

        string cleanTitle = EditTitle.Trim();
        if (cleanTitle.Length == 0)
            return false;

        // When date is cleared, early alert and repeat cannot exist on Apple Reminders; clear them cleanly.
        if (!EditDate.HasValue)
        {
            EditEarlyAlertIndex = 0;
            EditRepeatPresetKey = "never";
            EditRepeatEndDate = null;
        }

        string cleanUrl = NormalizeUrl(EditUrl);
        EditUrl = cleanUrl;

        IsSavingDetails = true;
        DetailError = string.Empty;
        try
        {
            TimeOnly? selectedTime = EditDate.HasValue && !EditAllDay ? TimeOnly.FromTimeSpan(EditTime) : null;
            var (freq, interval, days, endDate) = ReadRepeatFromEditor();
            string targetListId = string.IsNullOrWhiteSpace(EditListId)
                ? (SelectedReminder?.ListId ?? QuickAddList?.Id ?? lists.FirstOrDefault()?.Id ?? string.Empty)
                : EditListId;
            if (targetListId.Length == 0)
                return false;

            if (IsCreatingDraft)
            {
                return await SaveNewDraftAsync(targetListId, cleanTitle, selectedTime, freq, interval, days, endDate, cleanUrl);
            }

            if (SelectedReminder is not { } current)
                return false;

            var revised = current with
            {
                Title = cleanTitle,
                Notes = EditNotes,
                Date = EditDate,
                Time = selectedTime,
                Priority = EditPriority,
                IsFlagged = EditFlagged,
                ListId = targetListId,
                SectionId = EditSectionId,
                RecurFrequency = freq,
                RecurInterval = interval,
                Repeats = freq.HasValue,
            };

            if (IsPreview)
            {
                await UpdateAsync(revised);
                rowMeta[current.Id] = new RowExtraMeta(
                    days, DetailUrgent,
                    DetailLocationText.Length > 0 ? DetailLocationText : null,
                    DetailMessagingText.Length > 0 ? DetailMessagingText : null,
                    cleanUrl.Length > 0 ? cleanUrl : null,
                    ReminderRepeatHelper.EarlyAlertPresets[Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)].Count,
                    ReminderRepeatHelper.EarlyAlertPresets[Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)].Unit);
                tagsByReminder[current.Id] = [.. EditTags];
                RefreshPreviewLibrary();
                return true;
            }

            // 1. Save basic queued fields without mid-flight UI reload.
            if (!await UpdateLiveAsync(current, revised, refreshAfter: false))
            {
                DetailError = Text("CloudWriteFailed");
                return false;
            }
            SelectedReminder = current with
            {
                Title = revised.Title,
                Notes = revised.Notes,
                Date = revised.Date,
                Time = revised.Time,
                Priority = revised.Priority,
                IsFlagged = revised.IsFlagged,
                ListId = revised.ListId,
            };

            bool sectionChanged = !string.Equals(originalSectionId, EditSectionId, StringComparison.Ordinal)
                && revised.ListId == current.ListId;
            bool repeatChanged = originalRepeatKey != EditRepeatPresetKey
                || originalCustomFrequency != freq
                || originalCustomInterval != interval
                || !ReminderRepeatHelper.SameDays(originalCustomDays, days)
                || originalRepeatEndDate != endDate;
            bool urlChanged = !string.Equals(originalUrl ?? string.Empty, cleanUrl, StringComparison.Ordinal);
            bool alertChanged = originalEarlyAlertIndex != EditEarlyAlertIndex;

            // 2. If any direct CloudKit write is needed, flush pending outbox FIRST so newly created
            //    reminders and newly added due dates already exist on Apple's servers.
            if (sectionChanged || repeatChanged || urlChanged || alertChanged)
            {
                var (flushed, flushErr) = await Account.FlushPendingForDirectWriteAsync();
                if (!flushed)
                {
                    DetailError = TranslateCloudDetailError(flushErr);
                    return false;
                }
            }

            if (sectionChanged)
            {
                var (ok, err) = await Account.WriteDirectAsync(session =>
                    session.MoveReminderToSectionAsync(revised.ListId, current.Id, EditSectionId));
                if (!ok)
                {
                    DetailError = TranslateCloudDetailError(err);
                    return false;
                }
                originalSectionId = EditSectionId;
            }

            if (repeatChanged)
            {
                long? endAtUnix = endDate is DateOnly d
                    ? new DateTimeOffset(d.ToDateTime(new TimeOnly(23, 59, 59))).ToUnixTimeSeconds()
                    : null;
                var (ok, err) = await Account.WriteDirectAsync(session =>
                    session.SetReminderRepeatAsync(current.Id, freq, interval, endAtUnix, days));
                if (!ok)
                {
                    DetailError = TranslateCloudDetailError(err);
                    return false;
                }
                originalRepeatKey = EditRepeatPresetKey;
                originalCustomFrequency = freq;
                originalCustomInterval = interval;
                originalCustomDays = days;
                originalRepeatEndDate = endDate;
            }

            if (urlChanged)
            {
                var (ok, err) = await Account.WriteDirectAsync(session =>
                    session.SetReminderUrlAsync(current.Id, cleanUrl.Length == 0 ? null : cleanUrl));
                if (!ok)
                {
                    DetailError = TranslateCloudDetailError(err);
                    return false;
                }
                originalUrl = cleanUrl;
            }

            if (alertChanged)
            {
                var preset = ReminderRepeatHelper.EarlyAlertPresets[
                    Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)];
                var (ok, err) = await Account.WriteDirectAsync(session =>
                    session.SetReminderEarlyAlertAsync(current.Id, preset.Count, preset.Unit));
                if (!ok)
                {
                    DetailError = TranslateCloudDetailError(err);
                    return false;
                }
                originalEarlyAlertIndex = EditEarlyAlertIndex;
            }

            SelectedReminder = revised;
            await RefreshLiveAsync(silent: true);
            return true;
        }
        finally
        {
            IsSavingDetails = false;
            Account.NotifyEditingSettled();
        }
    }

    private async Task<bool> SaveNewDraftAsync(
        string listId, string title, TimeOnly? selectedTime,
        long? freq, long? interval, long[] days, DateOnly? endDate, string cleanUrl)
    {
        if (IsPreview)
        {
            string id = Guid.NewGuid().ToString("N");
            var created = new ReminderEntry(
                id, listId, title, EditNotes, EditDate, selectedTime, EditPriority, EditFlagged,
                false, null, null, EditSectionId, freq, interval, null, freq.HasValue);
            reminders.Insert(0, created);
            if (EditTags.Count > 0)
                tagsByReminder[id] = [.. EditTags];
            var alertPreset = ReminderRepeatHelper.EarlyAlertPresets[
                Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)];
            if (days.Length > 0 || cleanUrl.Length > 0 || alertPreset.Count.HasValue)
                rowMeta[id] = new(days, false, null, null, cleanUrl.Length > 0 ? cleanUrl : null, alertPreset.Count, alertPreset.Unit);
            IsCreatingDraft = false;
            SelectedReminder = created;
            DraftTitle = string.Empty;
            QuickAddVerbatim = false;
            RefreshPreviewLibrary();
            return true;
        }

        string? createdId = null;
        long? dueSeconds = ToDueSeconds(EditDate, selectedTime);
        bool allDay = EditDate.HasValue && selectedTime is null;
        long? applePriority = EditPriority switch { 3 => 1, 2 => 5, 1 => 9, _ => null };

        bool queued = await Account.SaveQueuedAsync(async session =>
        {
            createdId = await session.CreateReminderAsync(new ReminderCreateOptions(
                ListId: listId,
                Title: title,
                DueUnixSeconds: dueSeconds,
                AllDay: allDay,
                Flagged: EditFlagged,
                Priority: applePriority,
                Notes: string.IsNullOrWhiteSpace(EditNotes) ? null : EditNotes));
        });
        if (!queued || createdId is null)
        {
            DetailError = Text("CloudWriteFailed");
            return false;
        }

        // Transition out of draft mode immediately so a retry of any direct CloudKit field won't create a duplicate.
        var createdEntry = new ReminderEntry(
            createdId, listId, title, EditNotes, EditDate, selectedTime, EditPriority, EditFlagged,
            false, null, null, null, null, null, null, false);
        IsCreatingDraft = false;
        SelectedReminder = createdEntry;
        DraftTitle = string.Empty;
        QuickAddVerbatim = false;

        bool hasDirectFields = !string.IsNullOrWhiteSpace(EditSectionId)
            || freq.HasValue
            || cleanUrl.Length > 0
            || EditEarlyAlertIndex > 0
            || EditTags.Count > 0;

        if (hasDirectFields)
        {
            var (flushed, flushErr) = await Account.FlushPendingForDirectWriteAsync();
            if (!flushed)
            {
                DetailError = TranslateCloudDetailError(flushErr);
                await RefreshLiveAsync(silent: true);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(EditSectionId))
            {
                var (ok, err) = await Account.WriteDirectAsync(s => s.MoveReminderToSectionAsync(listId, createdId, EditSectionId));
                if (!ok) { DetailError = TranslateCloudDetailError(err); return false; }
                originalSectionId = EditSectionId;
            }

            if (freq.HasValue)
            {
                long? endAtUnix = endDate is DateOnly d
                    ? new DateTimeOffset(d.ToDateTime(new TimeOnly(23, 59, 59))).ToUnixTimeSeconds()
                    : null;
                var (ok, err) = await Account.WriteDirectAsync(s => s.SetReminderRepeatAsync(createdId, freq, interval, endAtUnix, days));
                if (!ok) { DetailError = TranslateCloudDetailError(err); return false; }
                originalRepeatKey = EditRepeatPresetKey;
                originalCustomFrequency = freq;
                originalCustomInterval = interval;
                originalCustomDays = days;
                originalRepeatEndDate = endDate;
            }

            if (cleanUrl.Length > 0)
            {
                var (ok, err) = await Account.WriteDirectAsync(s => s.SetReminderUrlAsync(createdId, cleanUrl));
                if (!ok) { DetailError = TranslateCloudDetailError(err); return false; }
                originalUrl = cleanUrl;
            }

            if (EditEarlyAlertIndex > 0)
            {
                var preset = ReminderRepeatHelper.EarlyAlertPresets[
                    Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)];
                var (ok, err) = await Account.WriteDirectAsync(s => s.SetReminderEarlyAlertAsync(createdId, preset.Count, preset.Unit));
                if (!ok) { DetailError = TranslateCloudDetailError(err); return false; }
                originalEarlyAlertIndex = EditEarlyAlertIndex;
            }

            foreach (string tag in EditTags.ToArray())
            {
                var (ok, err) = await Account.WriteDirectAsync(s => s.AddReminderTagAsync(createdId, tag));
                if (!ok) { DetailError = TranslateCloudDetailError(err); return false; }
            }
        }

        await RefreshLiveAsync(silent: true);
        return true;
    }

    public async Task AddTagToSelectedAsync(string rawTag)
    {
        string tag = rawTag.Trim().TrimStart('#');
        if (tag.Length == 0 || EditTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            return;

        NewTagInput = string.Empty;
        if (IsCreatingDraft || IsPreview)
        {
            EditTags.Add(tag);
            if (!IsCreatingDraft && SelectedReminder is { } prev)
            {
                tagsByReminder[prev.Id] = [.. EditTags];
                RefreshPreviewLibrary();
            }
            return;
        }

        if (SelectedReminder is not { } current)
            return;

        DetailError = string.Empty;
        var (flushed, flushErr) = await Account.FlushPendingForDirectWriteAsync();
        if (!flushed)
        {
            DetailError = TranslateCloudDetailError(flushErr);
            return;
        }
        var (ok, err) = await Account.WriteDirectAsync(session => session.AddReminderTagAsync(current.Id, tag));
        if (ok)
        {
            if (!EditTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                EditTags.Add(tag);
            await RefreshLiveAsync(silent: true);
        }
        else
        {
            DetailError = TranslateCloudDetailError(err);
        }
    }

    public async Task RemoveTagFromSelectedAsync(string tag)
    {
        if (IsCreatingDraft || IsPreview)
        {
            EditTags.Remove(tag);
            if (!IsCreatingDraft && SelectedReminder is { } prev)
            {
                tagsByReminder[prev.Id] = [.. EditTags];
                RefreshPreviewLibrary();
            }
            return;
        }

        if (SelectedReminder is not { } current)
            return;

        DetailError = string.Empty;
        var (ok, err) = await Account.WriteDirectAsync(session => session.RemoveReminderTagAsync(current.Id, tag));
        if (ok)
        {
            EditTags.Remove(tag);
            await RefreshLiveAsync(silent: true);
        }
        else
        {
            DetailError = TranslateCloudDetailError(err);
        }
    }

    public async Task<byte[]?> LoadReminderAttachmentBytesAsync(string attachmentId)
    {
        if (IsPreview || !Account.ShowLibrary)
            return null;
        byte[]? bytes = await Account.ReadAsync(async session =>
            await session.ReminderAttachmentBytesAsync(attachmentId) ?? Array.Empty<byte>());
        return bytes is { Length: > 0 } ? bytes : null;
    }

    internal static string NormalizeUrl(string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length == 0)
            return string.Empty;
        if (!trimmed.Contains("://", StringComparison.Ordinal)
            && !trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Any(char.IsWhiteSpace)
            && trimmed.Contains('.'))
        {
            return "https://" + trimmed;
        }
        return trimmed;
    }

    private string TranslateCloudDetailError(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Text("CloudWriteFailed");
        if (raw.Contains("Set one early reminder on an Apple device first", StringComparison.OrdinalIgnoreCase))
            return Text("ErrorEarlyAlertNeedsAppleDevice");
        if (raw.Contains("reminded early", StringComparison.OrdinalIgnoreCase))
            return Text("ErrorEarlyAlertNeedsDate");
        if (raw.Contains("before asking it to repeat", StringComparison.OrdinalIgnoreCase))
            return Text("ErrorRepeatNeedsDate");
        if (raw.Contains("link Reminders can open", StringComparison.OrdinalIgnoreCase))
            return Text("ErrorInvalidUrl");
        if (raw.Contains("end date on or after", StringComparison.OrdinalIgnoreCase))
            return Text("ErrorRepeatEndBeforeDue");
        if (raw.Contains("Apple no longer has that reminder", StringComparison.OrdinalIgnoreCase))
            return Text("ErrorReminderNotOnCloud");
        return raw;
    }

    private void ApplyRepeatToEditor(long? frequency, long? interval, DateOnly? endDate,
        IReadOnlyList<long>? daysOfWeek, IReadOnlyList<string>? otherFields)
    {
        string presetKey = ReminderRepeatHelper.MatchPresetKey(frequency, interval, daysOfWeek, otherFields);
        EditRepeatPresetKey = presetKey;
        EditCustomFrequency = frequency ?? 1;
        EditCustomInterval = (int)Math.Clamp(interval ?? 1, 1, 1000);
        EditRepeatEndDate = endDate;

        var daySet = daysOfWeek is not null ? daysOfWeek.ToHashSet() : [];
        DaySun = daySet.Contains(1);
        DayMon = daySet.Contains(2);
        DayTue = daySet.Contains(3);
        DayWed = daySet.Contains(4);
        DayThu = daySet.Contains(5);
        DayFri = daySet.Contains(6);
        DaySat = daySet.Contains(7);

        originalRepeatKey = presetKey;
        originalCustomFrequency = frequency;
        originalCustomInterval = frequency.HasValue ? Math.Clamp(interval ?? 1, 1, 1000) : null;
        originalCustomDays = daySet.OrderBy(d => d).ToArray();
        originalRepeatEndDate = endDate;
    }

    private (long? Frequency, long? Interval, long[] DaysOfWeek, DateOnly? EndDate) ReadRepeatFromEditor()
    {
        if (EditRepeatPresetKey == "never")
            return (null, null, [], null);

        if (EditRepeatPresetKey != "custom")
        {
            var preset = ReminderRepeatHelper.Presets.FirstOrDefault(p => p.Key == EditRepeatPresetKey);
            if (preset is not null && preset.Frequency.HasValue)
                return (preset.Frequency, preset.Interval ?? 1, preset.DaysOfWeek ?? [], EditRepeatEndDate);
            return (null, null, [], null);
        }

        var days = new List<long>();
        if (EditCustomFrequency == 1)
        {
            if (DaySun) days.Add(1);
            if (DayMon) days.Add(2);
            if (DayTue) days.Add(3);
            if (DayWed) days.Add(4);
            if (DayThu) days.Add(5);
            if (DayFri) days.Add(6);
            if (DaySat) days.Add(7);
        }
        return (EditCustomFrequency, Math.Clamp(EditCustomInterval, 1, 1000), [.. days], EditRepeatEndDate);
    }
}
