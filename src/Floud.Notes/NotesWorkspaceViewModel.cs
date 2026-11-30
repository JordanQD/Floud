using Floud.Core;
using Floud.UI;
using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Floud.Notes.Library;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Floud.Notes;

public sealed partial class NotesWorkspaceViewModel : ObservableObject
{
    private readonly ResourceLoader strings = new();
    private readonly List<NoteEntry> notes = [];
    private NoteEntry? editingNote;

    public NotesWorkspaceViewModel(bool isPreview)
    {
        IsPreview = isPreview;
        AllFolder = new("all", Text("AllNotes"), FolderKind.All);
        TrashFolder = new("trash", Text("RecentlyDeleted"), FolderKind.Trash);
        SelectedFolder = AllFolder;
        if (!IsPreview)
        {
            Account.PropertyChanged += Account_PropertyChanged;
            Account.LibraryRefreshed += Account_LibraryRefreshed;
        }
    }

    public bool IsPreview { get; }
    public CloudAccountViewModel Account { get; } = new(CloudLibrary.Notes);
    public ObservableCollection<NotesFolder> Folders { get; } = [];
    private NotesFolder AllFolder { get; }
    private NotesFolder TrashFolder { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBrowse), nameof(CanCreate), nameof(CanCreateFolder), nameof(CanEdit))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool HasLoadError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    public partial NotesFolder SelectedFolder { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanEdit), nameof(SelectionIsLocked))]
    public partial NoteEntry? SelectedNote { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyList))]
    public partial IReadOnlyList<NoteGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyListText))]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBrowse), nameof(CanEdit), nameof(CanCreate),
        nameof(CanCreateFolder))]
    public partial bool IsEditing { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveDraftCommand))]
    public partial string DraftTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DraftBody { get; set; } = string.Empty;

    public bool HasSelection => SelectedNote is not null;
    public bool SelectionIsLocked => SelectedNote?.IsLocked == true;
    public bool CanBrowse => IsReady && !IsEditing;
    public bool CanCreate => IsPreview && CanBrowse && SelectedFolder.Kind != FolderKind.Trash;
    public bool CanCreateFolder => IsPreview && CanBrowse;
    public bool CanEdit => IsPreview && CanBrowse && SelectedNote is { IsLocked: false, IsTrashed: false };
    public bool ShowEmptyList => Groups.Count == 0;
    public string EmptyListText => Text(string.IsNullOrWhiteSpace(Query) ? "EmptyFolder" : "NoResults");

    public string Text(string key) => strings.GetString(key);

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (!IsPreview || IsReady || IsLoading)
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
            notes.AddRange(preview.Notes);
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

    public void SelectFolder(NotesFolder folder)
    {
        if (!CanBrowse || SelectedFolder == folder)
            return;

        SelectedFolder = folder;
        if (!IsPreview)
        {
            SelectedNote = null;
            Groups = [];
            _ = SearchLiveAsync();
            return;
        }
        RefreshNotes();
    }

    public void SelectNote(NoteEntry note)
    {
        if (CanBrowse)
            SelectedNote = note;
    }

    public void BeginNewNote()
    {
        if (CanCreate)
            BeginDraft(null);
    }

    public void BeginEdit()
    {
        if (CanEdit)
            BeginDraft(SelectedNote);
    }

    [RelayCommand]
    private void CancelDraft() => EndDraft();

    [RelayCommand(CanExecute = nameof(CanSaveDraft))]
    private void SaveDraft()
    {
        if (editingNote is null)
        {
            string folderId = SelectedFolder.Kind == FolderKind.Folder
                ? SelectedFolder.Id
                : Folders.First(IsRegularFolder).Id;
            var created = new NoteEntry(Guid.NewGuid().ToString("N"), folderId,
                DraftTitle.Trim(), DraftBody, DateTimeOffset.Now);
            notes.Add(created);
            EndDraft();
            if (!string.IsNullOrEmpty(Query))
                Query = string.Empty;
            RefreshNotes(created.Id);
            return;
        }

        NoteEntry revised = editingNote with
        {
            Title = DraftTitle.Trim(),
            Body = DraftBody,
            Modified = DateTimeOffset.Now,
        };
        EndDraft();
        ReplaceNote(revised);
    }

    public void TogglePin(NoteEntry note)
    {
        if (CanBrowse && !note.IsTrashed)
            ReplaceNote(note with { IsPinned = !note.IsPinned });
    }

    public void ToggleTrash(NoteEntry note)
    {
        if (CanBrowse)
            ReplaceNote(note with { IsTrashed = !note.IsTrashed });
    }

    public void MoveNote(NoteEntry note, NotesFolder destination)
    {
        if (CanBrowse && !note.IsTrashed && IsRegularFolder(destination))
            ReplaceNote(note with { FolderId = destination.Id });
    }

    public IReadOnlyList<NotesFolder> GetMoveDestinations(NoteEntry note) =>
        Folders.Where(folder => IsRegularFolder(folder) && folder.Id != note.FolderId).ToArray();

    public void AddFolder(string name)
    {
        if (!CanCreateFolder || string.IsNullOrWhiteSpace(name))
            return;

        var folder = new NotesFolder(Guid.NewGuid().ToString("N"), name.Trim(), FolderKind.Folder);
        Folders.Insert(Folders.IndexOf(TrashFolder), folder);
        SelectFolder(folder);
    }

    public void RenameFolder(NotesFolder folder, string name)
    {
        if (CanBrowse && IsRegularFolder(folder) && !string.IsNullOrWhiteSpace(name))
            folder.Name = name.Trim();
    }

    public bool CanRemoveFolder(NotesFolder folder) =>
        CanBrowse && IsRegularFolder(folder)
        && notes.All(note => note.FolderId != folder.Id);

    public void RemoveFolder(NotesFolder folder)
    {
        if (!CanRemoveFolder(folder))
            return;

        if (SelectedFolder == folder)
            SelectFolder(AllFolder);
        Folders.Remove(folder);
    }

    partial void OnQueryChanged(string value)
    {
        if (IsPreview)
            RefreshNotes();
    }

    private bool CanSaveDraft() => !string.IsNullOrWhiteSpace(DraftTitle);

    private void BeginDraft(NoteEntry? note)
    {
        editingNote = note;
        DraftTitle = note?.Title ?? string.Empty;
        DraftBody = note?.Body ?? string.Empty;
        IsEditing = true;
    }

    private void EndDraft()
    {
        editingNote = null;
        IsEditing = false;
        DraftTitle = string.Empty;
        DraftBody = string.Empty;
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
        string? selectedId = preferredId ?? SelectedNote?.Id;
        string query = Query.Trim();
        NoteEntry[] filtered = notes.Where(note => MatchesFolder(note)
                && (query.Length == 0 || note.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || (!note.IsLocked && note.Body.Contains(query, StringComparison.CurrentCultureIgnoreCase))))
            .OrderByDescending(note => note.Modified)
            .ToArray();

        ApplyGroups(filtered, selectedId);
    }

    private void ApplyGroups(NoteEntry[] filtered, string? selectedId)
    {
        List<NoteGroup> groups = [];
        if (SelectedFolder.Kind != FolderKind.Trash)
        {
            var pinned = new NoteGroup(Text("PinnedNotes"), filtered.Where(note => note.IsPinned));
            if (pinned.Count > 0)
                groups.Add(pinned);
        }

        var remaining = new NoteGroup(Text(SelectedFolder.Kind == FolderKind.Trash ? "RecentlyDeleted" : "NotesGroup"),
            filtered.Where(note => SelectedFolder.Kind == FolderKind.Trash || !note.IsPinned));
        if (remaining.Count > 0)
            groups.Add(remaining);

        SelectedNote = null;
        Groups = groups;
        SelectedNote = filtered.FirstOrDefault(note => note.Id == selectedId) ?? groups.FirstOrDefault()?.FirstOrDefault();
    }

    private bool MatchesFolder(NoteEntry note) => SelectedFolder.Kind switch
    {
        FolderKind.Trash => note.IsTrashed,
        FolderKind.Folder => !note.IsTrashed && note.FolderId == SelectedFolder.Id,
        _ => !note.IsTrashed,
    };

    private static bool IsRegularFolder(NotesFolder folder) => folder.Kind == FolderKind.Folder;
}
