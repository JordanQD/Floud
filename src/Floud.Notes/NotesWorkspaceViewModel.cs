using System.Globalization;
using Floud.Core;
using Floud.UI;
using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Floud.Notes.Library;
using Microsoft.Windows.ApplicationModel.Resources;
using WinUIRichEditor.Documents;

namespace Floud.Notes;

public enum NoteSortOrder
{
    ModifiedDescending,
    TitleAscending,
}

public sealed partial class NotesWorkspaceViewModel : ObservableObject
{
    private const string DraftNoteId = "__floud_draft__";
    private readonly ResourceLoader strings = new();
    private readonly List<NoteEntry> notes = [];
    private NoteEntry? activeDraft;

    public NotesWorkspaceViewModel(bool isPreview)
    {
        IsPreview = isPreview;
        AllFolder = new("all", Text("AllNotes"), FolderKind.All);
        TrashFolder = new("trash", Text("RecentlyDeleted"), FolderKind.Trash);
        SelectedFolder = AllFolder;
        Groups.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShowEmptyList));
        if (!IsPreview)
        {
            Account.CanAutoSync = () => !HasPendingBody && !IsComposing && !IsDetailLoading;
            Account.SelectedNoteIdProvider = () => SelectedNote?.IsDraft == true ? null : SelectedNote?.Id;
            Account.PropertyChanged += Account_PropertyChanged;
            Account.LibraryRefreshed += Account_LibraryRefreshed;
            Account.BackgroundSyncCompleted += Account_BackgroundSyncCompleted;
            Account.RemoteChangesArrived += Account_RemoteChangesArrived;
        }
    }

    public bool IsPreview { get; }
    public CloudAccountViewModel Account { get; } = new(CloudLibrary.Notes);
    public ObservableCollection<NotesFolder> Folders { get; } = [];
    private NotesFolder AllFolder { get; }
    private NotesFolder TrashFolder { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBrowse), nameof(CanCreate), nameof(CanCreateFolder), nameof(CanToggleChecklist))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyList))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyList))]
    public partial bool HasLoadError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    public partial NotesFolder SelectedFolder { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReader), nameof(SelectionIsLocked), nameof(SelectionIsTrashed),
        nameof(IsSelectedNoteUnlocked), nameof(ShowLockedPrompt), nameof(CanToggleChecklist),
        nameof(CanAttachFile), nameof(CanRemoveAttachment), nameof(CanExportMarkdown))]
    public partial NoteEntry? SelectedNote { get; private set; }

    public ObservableCollection<NoteGroup> Groups { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyListText))]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSortedByModified), nameof(IsSortedByTitle))]
    public partial NoteSortOrder SortOrder { get; private set; } = NoteSortOrder.ModifiedDescending;

    [ObservableProperty]
    public partial bool GroupByDate { get; private set; } = true;

    public bool IsDarkTheme { get; set; }
    public bool IsSortedByModified => SortOrder == NoteSortOrder.ModifiedDescending;
    public bool IsSortedByTitle => SortOrder == NoteSortOrder.TitleAscending;
    public bool HasReader => SelectedNote is not null || IsComposing;
    public bool SelectionIsLocked => SelectedNote?.IsLocked == true;
    public bool SelectionIsTrashed => SelectedNote?.IsTrashed == true;
    public bool CanBrowse => IsReady && Account.CanAct;
    public bool CanCreate => CanBrowse && SelectedFolder.Kind != FolderKind.Trash;
    public bool CanCreateFolder => CanBrowse;

    public bool ShowEmptyList => !IsLoading && !HasLoadError && Groups.Count == 0;
    public string EmptyListText => Text(string.IsNullOrWhiteSpace(Query) ? "EmptyFolder" : "NoResults");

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

        HasLoadError = false;
        IsLoading = true;
        try
        {
            NotesPreviewData preview = await NotesPreviewData.LoadAsync();
            Folders.Add(AllFolder);
            foreach (PreviewFolder folder in preview.Folders)
                Folders.Add(new NotesFolder(folder.Id, folder.Name, FolderKind.Folder));
            Folders.Add(TrashFolder);
            notes.AddRange(preview.Notes.Select(note => note.IsLocked ? note : note.With(
                body: note.Body.Length == 0 ? note.Title : note.Title + "\n" + note.Body,
                cloudSnippet: note.Summary)));
            if (preview.Folders.FirstOrDefault() is { } previewFolder)
                notes.Add(new NoteEntry(RichPreviewId, previewFolder.Id, Text("ReaderPreviewTitle"),
                    Text("ReaderPreviewHeading"), DateTimeOffset.Now, isPinned: true));
            if (preview.Folders.FirstOrDefault() is { } formatFolder)
                notes.Add(new NoteEntry(RichFormatPreviewId, formatFolder.Id, Text("RichFormatPreviewTitle"),
                    Text("ReaderPreviewBold"), DateTimeOffset.Now.AddMinutes(-1), isPinned: true));
            RefreshNotes();
            IsReady = true;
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

    public async Task SelectFolderAsync(NotesFolder folder)
    {
        if (!CanBrowse || SelectedFolder == folder || !await FinishBodyEditAsync())
            return;

        SelectedFolder = folder;
        if (!IsPreview)
        {
            SelectedNote = null;
            Groups.Clear();
            _ = SearchLiveAsync();
            return;
        }
        RefreshNotes();
    }

    public async Task<bool> SelectNoteAsync(NoteEntry note)
    {
        if (updatingSavedSummary)
            return true;
        if (!CanBrowse)
            return false;
        if (SelectedNote?.Id == note.Id)
            return true;
        if (!await FinishBodyEditAsync())
            return false;

        SelectedNote = note;
        return true;
    }

    public async Task<bool> BeginNewNoteAsync()
    {
        if (!CanCreate || !await FinishBodyEditAsync())
            return false;

        string folderId = SelectedFolder.Kind == FolderKind.Folder ? SelectedFolder.Id : string.Empty;
        var draft = new NoteEntry(DraftNoteId, folderId, Text("NewNotePlaceholderTitle"), string.Empty,
            DateTimeOffset.Now, isDraft: true)
        {
            CloudSnippet = Text("NewNotePlaceholderSummary"),
        };
        activeDraft = draft;
        InsertDraftRow(draft);

        updatingSavedSummary = true;
        try
        {
            SelectedNote = draft;
        }
        finally
        {
            updatingSavedSummary = false;
        }

        liveDocument = null;
        readerAttachments.Clear();
        NativeReaderDocument = null;
        IsComposing = true;
        ReaderDocument = new FlowDocument
        {
            Blocks =
            {
                new Paragraph
                {
                    HeadingLevel = 1,
                    MarginBottom = 5,
                    Inlines =
                    {
                        new Run
                        {
                            Text = string.Empty,
                            FontSize = 20,
                            FontWeight = new Windows.UI.Text.FontWeight { Weight = 700 },
                        },
                    },
                },
            },
        };
        CanEditBody = true;
        return true;
    }

    private void InsertDraftRow(NoteEntry draft)
    {
        string bucketName = GroupByDate && SortOrder == NoteSortOrder.ModifiedDescending
            ? Text("DateGroupToday")
            : Text("NotesGroup");

        NoteGroup? target = Groups.FirstOrDefault(group => group.Name == bucketName);
        if (target is not null)
        {
            target.Insert(0, draft);
            return;
        }

        int insertAt = Groups.Count > 0 && Groups[0].Name == Text("PinnedNotes") ? 1 : 0;
        Groups.Insert(insertAt, new NoteGroup(bucketName, new[] { draft }));
    }

    private void RemoveDraftRow()
    {
        if (activeDraft is not { } draft)
            return;

        activeDraft = null;
        RemoveEntryFromGroups(draft.Id);
    }

    private void RemoveEntryFromGroups(string noteId)
    {
        for (int i = 0; i < Groups.Count; i++)
        {
            NoteGroup group = Groups[i];
            if (group.FirstOrDefault(item => item.Id == noteId) is { } match)
            {
                group.Remove(match);
                if (group.Count == 0)
                    Groups.RemoveAt(i);
                return;
            }
        }
    }

    public async Task TogglePinAsync(NoteEntry note)
    {
        if (!CanBrowse || note.IsTrashed || !await FinishBodyEditAsync())
            return;
        if (IsPreview)
            ReplaceNote(note.With(isPinned: !note.IsPinned));
        else
            await Account.WriteAsync(session => session.PinNoteAsync(note.Id, !note.IsPinned));
    }

    public async Task ToggleTrashAsync(NoteEntry note)
    {
        if (!CanBrowse || !await FinishBodyEditAsync())
            return;
        if (IsPreview)
            ReplaceNote(note.With(isTrashed: !note.IsTrashed));
        else if (!note.IsTrashed)
            await Account.WriteAsync(session => session.TrashNoteAsync(note.Id));
        else
            await Account.WriteAsync(session => session.RestoreNoteFromTrashAsync(note.Id));
    }

    public async Task RestoreNoteAsync(NoteEntry note)
    {
        if (!CanBrowse || !note.IsTrashed || !await FinishBodyEditAsync())
            return;
        if (IsPreview)
            ReplaceNote(note.With(isTrashed: false));
        else
            await Account.WriteAsync(session => session.RestoreNoteFromTrashAsync(note.Id));
    }

    public async Task DeletePermanentlyAsync(NoteEntry note)
    {
        if (!CanBrowse || !note.IsTrashed || !await FinishBodyEditAsync())
            return;
        if (IsPreview)
        {
            notes.RemoveAll(item => item.Id == note.Id);
            previewDocuments.Remove(note.Id);
            unlockedNotes.Remove(note.Id);
            RefreshNotes();
        }
        else
        {
            unlockedNotes.Remove(note.Id);
            await Account.WriteAsync(session => session.DeleteNotePermanentlyAsync(note.Id));
        }
    }

    public void SetSortOrder(NoteSortOrder order)
    {
        if (SortOrder == order)
            return;
        SortOrder = order;
        ReapplyCurrentGroups();
    }

    public void SetGroupByDate(bool enabled)
    {
        if (GroupByDate == enabled)
            return;
        GroupByDate = enabled;
        ReapplyCurrentGroups();
    }

    private void ReapplyCurrentGroups()
    {
        if (IsPreview)
        {
            RefreshNotes(SelectedNote?.Id);
            return;
        }

        var current = Groups.SelectMany(group => group).ToArray();
        ApplyGroups(current, SelectedNote?.Id);
    }

    public async Task MoveNoteAsync(NoteEntry note, NotesFolder destination)
    {
        if (!CanBrowse || note.IsTrashed || !IsRegularFolder(destination) || !await FinishBodyEditAsync())
            return;
        if (IsPreview)
            ReplaceNote(note.With(folderId: destination.Id));
        else
            await Account.WriteAsync(session => session.MoveNoteAsync(note.Id, destination.Id));
    }

    public IReadOnlyList<NotesFolder> GetMoveDestinations(NoteEntry note) =>
        Folders.Where(folder => IsRegularFolder(folder) && folder.Id != note.FolderId).ToArray();

    public async Task AddFolderAsync(string name)
    {
        if (!CanCreateFolder || string.IsNullOrWhiteSpace(name))
            return;

        if (!IsPreview)
        {
            await Account.WriteAsync(session => session.CreateNoteFolderAsync(name.Trim()), queued: false);
            return;
        }

        var folder = new NotesFolder(Guid.NewGuid().ToString("N"), name.Trim(), FolderKind.Folder);
        Folders.Insert(Folders.IndexOf(TrashFolder), folder);
        await SelectFolderAsync(folder);
    }

    public async Task RenameFolderAsync(NotesFolder folder, string name)
    {
        if (!CanBrowse || !IsRegularFolder(folder) || string.IsNullOrWhiteSpace(name))
            return;
        if (IsPreview)
            folder.Name = name.Trim();
        else
            await Account.WriteAsync(session => session.RenameNoteFolderAsync(folder.Id, name.Trim()), queued: false);
    }

    public bool CanRemoveFolder(NotesFolder folder) =>
        CanBrowse && IsRegularFolder(folder)
        && (IsPreview ? notes.All(note => note.FolderId != folder.Id) : removableFolders.Contains(folder.Id));

    public async Task RemoveFolderAsync(NotesFolder folder)
    {
        if (!CanRemoveFolder(folder))
            return;

        if (!IsPreview)
        {
            await Account.WriteAsync(session => session.DeleteEmptyNoteFolderAsync(folder.Id), queued: false);
            return;
        }

        if (SelectedFolder == folder)
            await SelectFolderAsync(AllFolder);
        Folders.Remove(folder);
    }

    partial void OnQueryChanged(string value)
    {
        if (IsPreview)
            _ = FilterPreviewAsync();
    }

    private async Task FilterPreviewAsync()
    {
        if (await FinishBodyEditAsync())
            RefreshNotes();
    }

    private void ReplaceNote(NoteEntry revised)
    {
        int index = notes.FindIndex(note => note.Id == revised.Id);
        if (index < 0)
            return;

        notes[index] = revised;
        RefreshNotes();
    }

    private void RefreshNotes(string? preferredId = null)
    {
        UpdatePreviewFolderCounts();
        string? selectedId = preferredId ?? SelectedNote?.Id;
        string query = Query.Trim();
        NoteEntry[] filtered = notes.Where(note => MatchesFolder(note)
                && (query.Length == 0 || note.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || (!note.IsLocked && note.Body.Contains(query, StringComparison.CurrentCultureIgnoreCase))))
            .ToArray();

        ApplyGroups(filtered, selectedId);
    }

    private void UpdatePreviewFolderCounts()
    {
        if (!IsPreview)
            return;

        AllFolder.Count = notes.Count(note => !note.IsTrashed);
        TrashFolder.Count = notes.Count(note => note.IsTrashed);
        foreach (NotesFolder folder in Folders)
        {
            if (folder.Kind == FolderKind.Folder)
                folder.Count = notes.Count(note => !note.IsTrashed && note.FolderId == folder.Id);
        }
    }

    private void ApplyGroups(NoteEntry[] filtered, string? selectedId)
    {
        NoteEntry[] sorted = SortOrder switch
        {
            NoteSortOrder.TitleAscending => filtered
                .OrderBy(note => note.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenByDescending(note => note.Modified)
                .ToArray(),
            _ => filtered
                .OrderByDescending(note => note.Modified)
                .ToArray(),
        };

        List<(string Name, List<NoteEntry> Items)> desiredGroups = [];
        if (SelectedFolder.Kind != FolderKind.Trash)
        {
            List<NoteEntry> pinned = sorted.Where(note => note.IsPinned).ToList();
            if (pinned.Count > 0)
                desiredGroups.Add((Text("PinnedNotes"), pinned));
        }

        NoteEntry[] unpinned = sorted
            .Where(note => SelectedFolder.Kind == FolderKind.Trash || !note.IsPinned)
            .ToArray();

        if (GroupByDate && SortOrder == NoteSortOrder.ModifiedDescending)
        {
            DateTime today = DateTime.Now.Date;
            foreach (var bucket in unpinned.GroupBy(note => GetDateBucket(note.Modified, today)))
                desiredGroups.Add((bucket.Key, bucket.ToList()));
        }
        else if (unpinned.Length > 0)
        {
            desiredGroups.Add((
                Text(SelectedFolder.Kind == FolderKind.Trash ? "RecentlyDeleted" : "NotesGroup"),
                unpinned.ToList()));
        }

        SyncGroupsInPlace(desiredGroups);
        NoteEntry? nextSelected = Groups.SelectMany(group => group).FirstOrDefault(note => note.Id == selectedId)
            ?? Groups.FirstOrDefault()?.FirstOrDefault();
        SelectedNote = nextSelected;
    }

    private void SyncGroupsInPlace(List<(string Name, List<NoteEntry> Items)> desiredGroups)
    {
        var desiredNames = desiredGroups.Select(g => g.Name).ToHashSet(StringComparer.Ordinal);
        for (int i = Groups.Count - 1; i >= 0; i--)
        {
            if (!desiredNames.Contains(Groups[i].Name))
                Groups.RemoveAt(i);
        }

        for (int g = 0; g < desiredGroups.Count; g++)
        {
            var (name, items) = desiredGroups[g];
            int existingGroupIndex = -1;
            for (int i = 0; i < Groups.Count; i++)
            {
                if (Groups[i].Name == name)
                {
                    existingGroupIndex = i;
                    break;
                }
            }

            if (existingGroupIndex < 0)
            {
                Groups.Insert(g, new NoteGroup(name, items));
                continue;
            }

            if (existingGroupIndex != g)
                Groups.Move(existingGroupIndex, g);

            NoteGroup group = Groups[g];
            var desiredIds = items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            for (int j = group.Count - 1; j >= 0; j--)
            {
                if (!desiredIds.Contains(group[j].Id))
                    group.RemoveAt(j);
            }

            for (int k = 0; k < items.Count; k++)
            {
                NoteEntry desired = items[k];
                int existingItemIndex = -1;
                for (int j = 0; j < group.Count; j++)
                {
                    if (group[j].Id == desired.Id)
                    {
                        existingItemIndex = j;
                        break;
                    }
                }

                if (existingItemIndex < 0)
                {
                    group.Insert(k, desired);
                }
                else
                {
                    NoteEntry existing = group[existingItemIndex];
                    if (!ReferenceEquals(existing, desired))
                        existing.UpdateFrom(desired);
                    if (existingItemIndex != k)
                        group.Move(existingItemIndex, k);
                }
            }
        }
    }

    private string GetDateBucket(DateTimeOffset? modified, DateTime today)
    {
        if (modified is not { } timestamp)
            return Text(SelectedFolder.Kind == FolderKind.Trash ? "RecentlyDeleted" : "NotesGroup");

        DateTime localDate = timestamp.ToLocalTime().Date;
        if (localDate >= today)
            return Text("DateGroupToday");
        if (localDate == today.AddDays(-1))
            return Text("DateGroupYesterday");
        if (localDate >= today.AddDays(-7))
            return Text("DateGroupPrevious7Days");
        if (localDate >= today.AddDays(-30))
            return Text("DateGroupPrevious30Days");
        if (localDate.Year == today.Year)
            return localDate.ToString("MMMM", CultureInfo.CurrentUICulture);
        return localDate.Year.ToString(CultureInfo.InvariantCulture);
    }

    private bool MatchesFolder(NoteEntry note) => SelectedFolder.Kind switch
    {
        FolderKind.Trash => note.IsTrashed,
        FolderKind.Folder => !note.IsTrashed && note.FolderId == SelectedFolder.Id,
        _ => !note.IsTrashed,
    };

    private static bool IsRegularFolder(NotesFolder folder) => folder.Kind == FolderKind.Folder;
}
