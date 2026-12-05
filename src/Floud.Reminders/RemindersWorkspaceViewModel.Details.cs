using System.Collections.ObjectModel;
using System.Globalization;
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
    [NotifyPropertyChangedFor(nameof(HasSelectedReminder), nameof(DetailSections))]
    public partial ReminderEntry? SelectedReminder { get; private set; }

    [ObservableProperty]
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

    public bool HasSelectedReminder => SelectedReminder is not null;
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

    public async Task OpenDetailsAsync(ReminderEntry entry, bool openPane = true)
    {
        int request = ++detailRequest;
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
        var loaded = await Account.ReadAsync(async session =>
        {
            var detail = await session.ReminderDetailAsync(entry.Id);
            var more = await session.ReminderMoreAsync(entry.Id, fetchUrgent: true);
            var listSections = await session.ReminderSectionsAsync(entry.ListId);
            return new DetailPayload(detail, more, listSections);
        });
        if (request != detailRequest || SelectedReminder?.Id != entry.Id)
            return;

        IsLoadingDetails = false;
        if (loaded is null)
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

    public void CloseDetails()
    {
        ++detailRequest;
        IsInspectorOpen = false;
        SelectedReminder = null;
        DetailError = string.Empty;
    }

    public async Task<bool> SaveDetailsAsync()
    {
        if (SelectedReminder is not { } current)
            return false;

        string cleanTitle = EditTitle.Trim();
        if (cleanTitle.Length == 0)
            return false;

        IsSavingDetails = true;
        DetailError = string.Empty;
        try
        {
            TimeOnly? selectedTime = EditDate.HasValue && !EditAllDay ? TimeOnly.FromTimeSpan(EditTime) : null;
            var (freq, interval, days, endDate) = ReadRepeatFromEditor();

            var revised = current with
            {
                Title = cleanTitle,
                Notes = EditNotes,
                Date = EditDate,
                Time = selectedTime,
                Priority = EditPriority,
                IsFlagged = EditFlagged,
                ListId = string.IsNullOrWhiteSpace(EditListId) ? current.ListId : EditListId,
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
                    string.IsNullOrWhiteSpace(EditUrl) ? null : EditUrl.Trim(),
                    ReminderRepeatHelper.EarlyAlertPresets[Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)].Count,
                    ReminderRepeatHelper.EarlyAlertPresets[Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)].Unit);
                tagsByReminder[current.Id] = [.. EditTags];
                RefreshPreviewLibrary();
                return true;
            }

            if (!await UpdateLiveAsync(current, revised))
            {
                DetailError = Text("CloudWriteFailed");
                return false;
            }

            // Section change
            if (!string.Equals(originalSectionId, EditSectionId, StringComparison.Ordinal) && revised.ListId == current.ListId)
            {
                await MoveToSectionLiveAsync(revised, EditSectionId);
                originalSectionId = EditSectionId;
            }

            // Repeat rule change
            bool repeatChanged = originalRepeatKey != EditRepeatPresetKey
                || originalCustomFrequency != freq
                || originalCustomInterval != interval
                || !ReminderRepeatHelper.SameDays(originalCustomDays, days)
                || originalRepeatEndDate != endDate;
            if (repeatChanged)
            {
                long? endAtUnix = endDate is DateOnly d
                    ? new DateTimeOffset(d.ToDateTime(new TimeOnly(23, 59, 59))).ToUnixTimeSeconds()
                    : null;
                bool repOk = await Account.WriteAsync(
                    session => session.SetReminderRepeatAsync(current.Id, freq, interval, endAtUnix, days),
                    queued: false, refreshLibrary: false);
                if (!repOk)
                {
                    DetailError = Text("CloudWriteFailed");
                    return false;
                }
                originalRepeatKey = EditRepeatPresetKey;
                originalCustomFrequency = freq;
                originalCustomInterval = interval;
                originalCustomDays = days;
                originalRepeatEndDate = endDate;
            }

            // URL change
            string cleanUrl = EditUrl.Trim();
            if (!string.Equals(originalUrl ?? string.Empty, cleanUrl, StringComparison.Ordinal))
            {
                bool urlOk = await Account.WriteAsync(
                    session => session.SetReminderUrlAsync(current.Id, cleanUrl.Length == 0 ? null : cleanUrl),
                    queued: false, refreshLibrary: false);
                if (!urlOk)
                {
                    DetailError = Text("CloudWriteFailed");
                    return false;
                }
                originalUrl = cleanUrl;
            }

            // Early alert change
            if (originalEarlyAlertIndex != EditEarlyAlertIndex)
            {
                var preset = ReminderRepeatHelper.EarlyAlertPresets[
                    Math.Clamp(EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1)];
                bool alertOk = await Account.WriteAsync(
                    session => session.SetReminderEarlyAlertAsync(current.Id, preset.Count, preset.Unit),
                    queued: false, refreshLibrary: false);
                if (!alertOk)
                {
                    DetailError = Text("CloudWriteFailed");
                    return false;
                }
                originalEarlyAlertIndex = EditEarlyAlertIndex;
            }

            await RefreshLiveAsync(silent: true);
            return true;
        }
        finally
        {
            IsSavingDetails = false;
        }
    }

    public async Task AddTagToSelectedAsync(string rawTag)
    {
        if (SelectedReminder is not { } current)
            return;
        string tag = rawTag.Trim().TrimStart('#');
        if (tag.Length == 0 || EditTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            return;

        NewTagInput = string.Empty;
        if (IsPreview)
        {
            EditTags.Add(tag);
            tagsByReminder[current.Id] = [.. EditTags];
            RefreshPreviewLibrary();
            return;
        }

        bool ok = await Account.WriteAsync(session => session.AddReminderTagAsync(current.Id, tag), queued: false);
        if (ok && !EditTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            EditTags.Add(tag);
    }

    public async Task RemoveTagFromSelectedAsync(string tag)
    {
        if (SelectedReminder is not { } current)
            return;

        if (IsPreview)
        {
            EditTags.Remove(tag);
            tagsByReminder[current.Id] = [.. EditTags];
            RefreshPreviewLibrary();
            return;
        }

        bool ok = await Account.WriteAsync(session => session.RemoveReminderTagAsync(current.Id, tag), queued: false);
        if (ok)
            EditTags.Remove(tag);
    }

    public async Task<byte[]?> LoadReminderAttachmentBytesAsync(string attachmentId)
    {
        if (IsPreview || !Account.ShowLibrary)
            return null;
        byte[]? bytes = await Account.ReadAsync(async session =>
            await session.ReminderAttachmentBytesAsync(attachmentId) ?? Array.Empty<byte>());
        return bytes is { Length: > 0 } ? bytes : null;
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
        originalCustomInterval = interval;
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
