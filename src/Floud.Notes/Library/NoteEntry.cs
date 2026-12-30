using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml.Media;

namespace Floud.Notes.Library;

public sealed class NoteEntry : INotifyPropertyChanged
{
    private string id;
    private string folderId;
    private string title;
    private string body;
    private DateTimeOffset? modified;
    private DateTimeOffset? created;
    private string? sharedBy;
    private bool isPinned;
    private bool isLocked;
    private bool isTrashed;
    private bool isDraft;
    private bool showCreatedDate;
    private string? cloudSnippet;
    private ImageSource? thumbnail;

    public NoteEntry(
        string id,
        string folderId,
        string title,
        string body,
        DateTimeOffset? modified,
        bool isPinned = false,
        bool isLocked = false,
        bool isTrashed = false,
        bool isDraft = false,
        DateTimeOffset? created = null,
        string? sharedBy = null)
    {
        this.id = id;
        this.folderId = folderId;
        this.title = title;
        this.body = body;
        this.modified = modified;
        this.created = created;
        this.sharedBy = sharedBy;
        this.isPinned = isPinned;
        this.isLocked = isLocked;
        this.isTrashed = isTrashed;
        this.isDraft = isDraft;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id => id;
    public string FolderId => folderId;
    public string Title => title;
    public string Body => body;
    public DateTimeOffset? Modified => modified;
    public DateTimeOffset? Created => created;
    public string? SharedBy => sharedBy;
    public bool IsShared => sharedBy is not null;
    public bool IsPinned => isPinned;
    public bool IsLocked => isLocked;
    public bool IsTrashed => isTrashed;
    public bool IsDraft => isDraft;

    public string? CloudSnippet
    {
        get => cloudSnippet;
        init => cloudSnippet = value;
    }

    public string Summary => isLocked ? string.Empty : cloudSnippet ?? ExtractSummary(body, title);
    public string ModifiedDate => modified?.ToLocalTime().ToString("d") ?? string.Empty;
    public string DisplayDate => (showCreatedDate ? (created ?? modified) : modified)?.ToLocalTime().ToString("d") ?? string.Empty;
    public string ToolbarDate => modified?.ToLocalTime().ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? string.Empty;
    public string ModifiedTimeAndWeekday => modified?.ToLocalTime().ToString($"{CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern} ddd") ?? string.Empty;

    public bool ShowCreatedDate
    {
        get => showCreatedDate;
        set
        {
            if (showCreatedDate == value)
                return;
            string oldDisplayDate = DisplayDate;
            showCreatedDate = value;
            if (DisplayDate != oldDisplayDate)
                Notify(nameof(DisplayDate));
        }
    }

    public ImageSource? Thumbnail
    {
        get => thumbnail;
        set
        {
            if (ReferenceEquals(thumbnail, value))
                return;
            thumbnail = value;
            Notify(nameof(Thumbnail));
            Notify(nameof(HasThumbnail));
        }
    }

    public bool HasThumbnail => thumbnail is not null;

    public NoteEntry With(
        string? folderId = null,
        string? title = null,
        string? body = null,
        DateTimeOffset? modified = null,
        bool? isPinned = null,
        bool? isLocked = null,
        bool? isTrashed = null,
        string? cloudSnippet = null) => new(
            id,
            folderId ?? this.folderId,
            title ?? this.title,
            body ?? this.body,
            modified ?? this.modified,
            isPinned ?? this.isPinned,
            isLocked ?? this.isLocked,
            isTrashed ?? this.isTrashed,
            isDraft,
            created,
            sharedBy)
        {
            CloudSnippet = cloudSnippet ?? this.cloudSnippet,
            Thumbnail = thumbnail,
        };

    public void PromoteDraft(string realId, string realFolderId, string newTitle, string newBody, DateTimeOffset? newModified)
    {
        id = realId;
        folderId = realFolderId;
        isDraft = false;
        UpdateContentInPlace(newTitle, newBody, newModified);
    }

    public void UpdateFrom(NoteEntry source)
    {
        string oldSummary = Summary;
        string oldModifiedDate = ModifiedDate;
        string oldDisplayDate = DisplayDate;
        string oldToolbarDate = ToolbarDate;
        string oldTimeAndWeekday = ModifiedTimeAndWeekday;
        bool titleChanged = title != source.title;
        bool lockedChanged = isLocked != source.isLocked;
        bool sharedChanged = sharedBy != source.sharedBy;

        folderId = source.folderId;
        title = source.title;
        body = source.body;
        modified = source.modified;
        created = source.created;
        sharedBy = source.sharedBy;
        isPinned = source.isPinned;
        isLocked = source.isLocked;
        isTrashed = source.isTrashed;
        isDraft = source.isDraft;
        showCreatedDate = source.showCreatedDate;
        cloudSnippet = source.cloudSnippet;

        if (titleChanged)
            Notify(nameof(Title));
        if (lockedChanged)
            Notify(nameof(IsLocked));
        if (sharedChanged)
        {
            Notify(nameof(SharedBy));
            Notify(nameof(IsShared));
        }
        if (Summary != oldSummary)
            Notify(nameof(Summary));
        if (ModifiedDate != oldModifiedDate)
            Notify(nameof(ModifiedDate));
        if (DisplayDate != oldDisplayDate)
            Notify(nameof(DisplayDate));
        if (ToolbarDate != oldToolbarDate)
            Notify(nameof(ToolbarDate));
        if (ModifiedTimeAndWeekday != oldTimeAndWeekday)
            Notify(nameof(ModifiedTimeAndWeekday));
    }

    public void UpdateContentInPlace(string newTitle, string newBody, DateTimeOffset? newModified)
    {
        bool titleChanged = title != newTitle;
        string oldSummary = Summary;
        string oldModifiedDate = ModifiedDate;
        string oldDisplayDate = DisplayDate;
        string oldToolbarDate = ToolbarDate;
        string oldTimeAndWeekday = ModifiedTimeAndWeekday;

        title = newTitle;
        body = newBody;
        cloudSnippet = null;
        modified = newModified;

        if (titleChanged)
            Notify(nameof(Title));
        if (Summary != oldSummary)
            Notify(nameof(Summary));
        if (ModifiedDate != oldModifiedDate)
            Notify(nameof(ModifiedDate));
        if (DisplayDate != oldDisplayDate)
            Notify(nameof(DisplayDate));
        if (ToolbarDate != oldToolbarDate)
            Notify(nameof(ToolbarDate));
        if (ModifiedTimeAndWeekday != oldTimeAndWeekday)
            Notify(nameof(ModifiedTimeAndWeekday));
    }

    private static string ExtractSummary(string fullBody, string noteTitle)
    {
        string[] lines = fullBody.Split('\n');
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (line == noteTitle && lines.Length > 1)
                continue;
            return line;
        }
        return string.Empty;
    }

    private void Notify(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public override string ToString() => Title;
}
