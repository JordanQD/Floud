using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Floud.Reminders.Library;

public enum ReminderDestinationKind
{
    Smart,
    PinnedList,
    CustomSmartList,
    ListGroup,
    List,
    Tag,
}

public sealed record ReminderEntry(
    string Id,
    string ListId,
    string Title,
    string Notes,
    DateOnly? Date = null,
    TimeOnly? Time = null,
    int Priority = 0,
    bool IsFlagged = false,
    bool IsCompleted = false,
    long? CompletedUnixSeconds = null,
    string? ParentId = null,
    string? SectionId = null,
    long? RecurFrequency = null,
    long? RecurInterval = null,
    string? TimeZone = null,
    bool Repeats = false)
{
    public bool IsRepeating => Repeats || RecurFrequency.HasValue;
    public override string ToString() => Title;
}

public sealed record ReminderSectionInfo(string Id, string ListId, string Title, long? CreatedAt = null);

public sealed record ReminderRow(
    ReminderEntry Entry,
    string Metadata,
    string CompletionLabel,
    bool CanChange,
    int Depth = 0,
    int SubtaskCount = 0,
    bool IsSubtasksExpanded = true,
    bool IsOverdue = false,
    string RepeatLabel = "",
    IReadOnlyList<string>? Tags = null,
    string? Url = null,
    bool IsUrgent = false,
    string? LocationText = null,
    string? MessagingText = null,
    string? TimeZoneText = null,
    bool EndsOnNextTick = false,
    string? ListColorHex = null)
{
    public string Id => Entry.Id;
    public string Title => Entry.Title;
    public string Notes => Entry.Notes;
    public bool IsCompleted => Entry.IsCompleted;
    public bool IsFlagged => Entry.IsFlagged;
    public bool HasSubtasks => SubtaskCount > 0;
    public Thickness RowPadding => new(Depth * 28, 8, 0, 8);
    public string SubtaskChevronGlyph => IsSubtasksExpanded ? "\uE70D" : "\uE76C";
    public string SubtaskCountLabel => SubtaskCount.ToString();
    public string PriorityPrefix => Entry.Priority switch { 3 => "!!! ", 2 => "!! ", 1 => "! ", _ => string.Empty };
    public string DisplayTitle => PriorityPrefix + Title;
    public bool HasRepeat => RepeatLabel.Length > 0;
    public bool HasTags => Tags is { Count: > 0 };
    public string TagsSummary => Tags is { Count: > 0 } ? string.Join("  ", Tags.Select(t => "#" + t)) : string.Empty;
    public bool HasUrl => !string.IsNullOrWhiteSpace(Url);
    public string UrlDisplay => FormatUrlHost(Url);
    public bool HasLocation => !string.IsNullOrWhiteSpace(LocationText);
    public bool HasMessaging => !string.IsNullOrWhiteSpace(MessagingText);
    public bool HasTimeZone => !string.IsNullOrWhiteSpace(TimeZoneText);
    public bool HasMetaLine => HasMetadata || HasRepeat || HasTags || HasUrl || IsUrgent;
    public bool HasMetadata => Metadata.Length > 0;
    public bool HasNormalMetadata => HasMetadata && !IsOverdue;
    public bool HasOverdueMetadata => HasMetadata && IsOverdue;
    public override string ToString() => Title;

    private static string FormatUrlHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return string.Empty;
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.Host
            : url;
    }
}

public sealed class ReminderRowGroup : ObservableCollection<ReminderRow>
{
    private string title;

    public ReminderRowGroup(string key, string title, string? sectionId = null, string? colorHex = null)
    {
        Key = key;
        this.title = title;
        SectionId = sectionId;
        ColorHex = colorHex;
    }

    public string Key { get; }
    public string Title
    {
        get => title;
        set
        {
            if (string.Equals(title, value, StringComparison.Ordinal))
                return;
            title = value;
            OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Title)));
        }
    }
    public string? SectionId { get; }
    public string? ColorHex { get; }
    public bool CanRenameSection => !string.IsNullOrWhiteSpace(SectionId);
    public bool HasColorDot => !string.IsNullOrWhiteSpace(ColorHex);
    public Brush ColorBrush => ReminderAppearance.CreateBrush(ColorHex, null);
    public override string ToString() => Title;
}

public sealed record ReminderDestination(
    string Id,
    string Name,
    int Count,
    int? ColorIndex = null,
    string? CloudColor = null,
    ReminderDestinationKind Kind = ReminderDestinationKind.Smart,
    string? Emblem = null,
    string? GroupId = null,
    bool Pinned = false,
    long? PinnedAt = null,
    string? Sorting = null,
    IReadOnlyList<ReminderDestination>? Children = null);

public sealed record RefusedReminderChange(long Id, string Service, string Kind, string What, string Reason);
