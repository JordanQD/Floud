using CommunityToolkit.Mvvm.ComponentModel;
using Floud.UI;
using Floud.Notes.Library;

namespace Floud.Notes;

public sealed partial class NotesWorkspaceViewModel
{
    private int listRequest;
    private int detailRequest;

    [ObservableProperty]
    public partial string ReaderContent { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDetailLoading { get; private set; }

    private void Account_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(CloudAccountViewModel.ShowLibrary))
            return;

        if (!Account.ShowLibrary)
        {
            IsReady = false;
            ++listRequest;
            SelectedNote = null;
            SelectedFolder = AllFolder;
            Groups = [];
            Folders.Clear();
            Query = string.Empty;
        }
    }

    private async void Account_LibraryRefreshed(object? sender, EventArgs args) => await RefreshLiveAsync();

    private async Task RefreshLiveAsync()
    {
        if (IsPreview || !Account.ShowLibrary)
            return;

        var source = await Account.ReadAsync(session => session.NoteFoldersAsync());
        if (!Account.ShowLibrary)
            return;

        if (source is not null)
        {
            string selectedId = SelectedFolder.Id;
            Folders.Clear();
            Folders.Add(AllFolder);
            foreach (var folder in source)
                Folders.Add(new NotesFolder(folder.Id, folder.Title, folder.Trash ? FolderKind.Trash : FolderKind.Folder));
            SelectedFolder = Folders.FirstOrDefault(folder => folder.Id == selectedId) ?? AllFolder;
        }

        IsReady = true;
        await SearchLiveAsync();
    }

    public async Task SearchLiveAsync()
    {
        if (IsPreview || !Account.ShowLibrary)
            return;

        int request = ++listRequest;
        NotesFolder folder = SelectedFolder;
        string query = Query.Trim();
        var result = await Account.ReadAsync(session => session.NotesAsync(
            folder.Kind == FolderKind.All ? null : folder.Id, query));
        if (request != listRequest || !Account.ShowLibrary)
            return;

        if (result is null)
        {
            ApplyGroups([], null);
            return;
        }

        var trashIds = Folders.Where(item => item.Kind == FolderKind.Trash).Select(item => item.Id).ToHashSet();
        var items = result.Select(note => new NoteEntry(note.Id, note.FolderId ?? string.Empty, note.Title,
                string.Empty, note.ModifiedUnixSeconds is long seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null,
                note.Pinned, note.Locked, trashIds.Contains(note.FolderId ?? string.Empty))
            { CloudSnippet = note.Snippet })
            .Where(MatchesFolder)
            .ToArray();
        ApplyGroups(items, SelectedNote?.Id);
    }

    partial void OnSelectedNoteChanged(NoteEntry? value)
    {
        int request = ++detailRequest;
        IsDetailLoading = false;
        ReaderContent = value?.Body ?? string.Empty;
        if (!IsPreview && value is { IsLocked: false })
            _ = LoadDetailAsync(value, request);
    }

    private async Task LoadDetailAsync(NoteEntry note, int request)
    {
        IsDetailLoading = true;
        var detail = await Account.ReadAsync(session => session.NoteAsync(note.Id));
        if (request != detailRequest || !Account.ShowLibrary)
            return;

        IsDetailLoading = false;
        ReaderContent = detail is null ? Account.Text("CloudReadFailed")
            : detail.Locked ? Text("LockedNoteText") : detail.Text;
    }
}
