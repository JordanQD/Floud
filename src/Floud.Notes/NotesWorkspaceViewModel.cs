using System.Globalization;
using Floud.Core;
using Floud.Core.Host;
using Floud.UI;
using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Floud.Notes.Library;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.Storage;
using WinUIRichEditor.Documents;

namespace Floud.Notes;

public enum NoteSortOrder
{
    ModifiedDescending,
    CreatedDescending,
    TitleAscending,
}

public enum NoteSearchScope
{
    CurrentFolder,
    AllFolders,
    IncludeTrash,
}

public enum NoteDateFilter
{
    Any,
    Today,
    Last7Days,
    Last30Days,
}

public sealed partial class NotesWorkspaceViewModel : ObservableObject
{
    private const string DraftNoteId = "__floud_draft__";
    private const string SortOrderSettingKey = "NotesSortOrder";
    private const string GroupByDateSettingKey = "NotesGroupByDate";
    private readonly ResourceLoader strings = new(ResourceLoader.GetDefaultResourceFilePath(), "Floud.Notes/Resources");
    private readonly List<NoteEntry> notes = [];
    private NoteEntry? activeDraft;
    private string committedQuery = string.Empty;
    private NoteSearchScope committedScope = NoteSearchScope.CurrentFolder;

    public NotesWorkspaceViewModel(bool isPreview)
    {
        IsPreview = isPreview;
        RestoreListPreferences();
        AllFolder = new("all", Text("AllNotes"), FolderKind.All);
        TrashFolder = new("trash", Text("RecentlyDeleted"), FolderKind.Trash);
        SelectedFolder = AllFolder;
        Groups.CollectionChanged += Groups_CollectionChanged;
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
    public ObservableCollection<NotesFolder> TagFolders { get; } = [];
    private readonly Dictionary<string, HashSet<string>> tagNoteIds = new(StringComparer.OrdinalIgnoreCase);
    private NotesFolder AllFolder { get; }
    private NotesFolder TrashFolder { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanBrowse), nameof(CanCreate), nameof(CanCreateFolder), nameof(CanToggleChecklist), nameof(CanEditChecklists), nameof(ShowInitialLoading))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyList), nameof(ShowInitialLoading))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyList))]
    public partial bool HasLoadError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate), nameof(TitleBarSubtitle), nameof(ListHeaderTitle))]
    public partial NotesFolder SelectedFolder { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReader), nameof(SelectionIsLocked), nameof(SelectionIsTrashed),
        nameof(SelectionIsShared), nameof(SharedBannerMessage),
        nameof(IsSelectedNoteUnlocked), nameof(ShowLockedPrompt), nameof(CanToggleChecklist), nameof(CanEditChecklists),
        nameof(CanAttachFile), nameof(CanRemoveAttachment), nameof(CanExportMarkdown))]
    public partial NoteEntry? SelectedNote { get; private set; }

    private bool animateNextListTransition;

    public event EventHandler? ListTransitionRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyList), nameof(ListHeaderCountLabel))]
    public partial ObservableCollection<NoteGroup> Groups { get; private set; } = [];

    partial void OnGroupsChanged(ObservableCollection<NoteGroup> oldValue, ObservableCollection<NoteGroup> newValue)
    {
        if (oldValue is not null)
            oldValue.CollectionChanged -= Groups_CollectionChanged;
        newValue.CollectionChanged += Groups_CollectionChanged;
    }

    private void Groups_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(ShowEmptyList));
        OnPropertyChanged(nameof(ListHeaderCountLabel));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyListText))]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchScopeLabel), nameof(SearchScopeIndex), nameof(IsScopeCurrentFolder), nameof(IsScopeAllFolders), nameof(IsScopeIncludeTrash))]
    public partial NoteSearchScope SearchScope { get; private set; } = NoteSearchScope.CurrentFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DateFilterIndex), nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyListText))]
    public partial NoteDateFilter DateFilter { get; private set; } = NoteDateFilter.Any;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyListText))]
    public partial bool FilterPinnedOnly { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveFilterCount), nameof(HasActiveFilters), nameof(EmptyListText))]
    public partial bool FilterLockedOnly { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSortedByModified), nameof(IsSortedByCreated), nameof(IsSortedByTitle), nameof(SortOrderIndex))]
    public partial NoteSortOrder SortOrder { get; private set; } = NoteSortOrder.ModifiedDescending;

    [ObservableProperty]
    public partial bool GroupByDate { get; private set; } = true;

    public bool IsDarkTheme { get; set; }
    public bool IsSortedByModified => SortOrder == NoteSortOrder.ModifiedDescending;
    public bool IsSortedByCreated => SortOrder == NoteSortOrder.CreatedDescending;
    public bool IsSortedByTitle => SortOrder == NoteSortOrder.TitleAscending;
    public int SortOrderIndex => (int)SortOrder;
    public int SearchScopeIndex => (int)SearchScope;
    public int DateFilterIndex => (int)DateFilter;
    public bool IsScopeCurrentFolder => SearchScope == NoteSearchScope.CurrentFolder;
    public bool IsScopeAllFolders => SearchScope == NoteSearchScope.AllFolders;
    public bool IsScopeIncludeTrash => SearchScope == NoteSearchScope.IncludeTrash;
    public string SearchScopeLabel => SearchScope switch
    {
        NoteSearchScope.AllFolders => Text("SearchScopeAllFolders"),
        NoteSearchScope.IncludeTrash => Text("SearchScopeIncludeTrash"),
        _ => Text("SearchScopeCurrentFolder"),
    };
    public int ActiveFilterCount =>
        (DateFilter != NoteDateFilter.Any ? 1 : 0)
        + (FilterPinnedOnly ? 1 : 0)
        + (FilterLockedOnly ? 1 : 0);
    public bool HasActiveFilters => ActiveFilterCount > 0;
    public string TitleBarSubtitle => IsPreview
        ? $"{Text("PreviewLabel")} · {SelectedFolder.Name}"
        : SelectedFolder.Name;
    public string ListHeaderTitle => SelectedFolder.Name;
    public string ListHeaderCountLabel => Groups.Sum(group => group.Count).ToString(CultureInfo.CurrentCulture);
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
    public bool ShowInitialLoading => !IsReady && IsLoading;
    public bool HasReader => SelectedNote is not null || IsComposing;
    public bool SelectionIsLocked => SelectedNote?.IsLocked == true;
    public bool SelectionIsTrashed => SelectedNote?.IsTrashed == true;
    public bool SelectionIsShared => SelectedNote?.IsShared == true;
    public string SharedBannerMessage => SelectedNote?.SharedBy is { Length: > 0 } owner
        ? string.Format(Text("SharedNoteByBanner"), owner)
        : Text("SharedNoteBanner");
    public bool CanBrowse => IsReady && Account.CanAct;
    public bool CanCreate => CanBrowse && SelectedFolder.Kind is not FolderKind.Trash and not FolderKind.Tag;
    public bool CanCreateFolder => CanBrowse;

    public bool ShowEmptyList => !IsLoading && !HasLoadError && Groups.Count == 0;
    public string EmptyListText => Text(string.IsNullOrWhiteSpace(committedQuery) && !HasActiveFilters ? "EmptyFolder" : "NoResults");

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
            for (int i = 0; i < preview.Folders.Length; i++)
            {
                PreviewFolder folder = preview.Folders[i];
                Folders.Add(new NotesFolder(folder.Id, folder.Name, FolderKind.Folder, isDefault: i == 0));
            }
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
            PopulatePreviewTags();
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
        committedScope = NoteSearchScope.CurrentFolder;
        animateNextListTransition = true;
        if (!IsPreview)
        {
            SelectedNote = null;
            Groups = [];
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
        bool useDateBuckets = GroupByDate && SortOrder is NoteSortOrder.ModifiedDescending or NoteSortOrder.CreatedDescending;
        string pinnedHeader = Text("PinnedNotes");
        if (useDateBuckets)
        {
            string todayBucket = Text("DateGroupToday");
            NoteGroup? todayGroup = Groups.FirstOrDefault(group => group.Name == todayBucket);
            if (todayGroup is not null)
            {
                todayGroup.Insert(0, draft);
                return;
            }

            int insertAt = Groups.Count > 0 && Groups[0].Name == pinnedHeader ? 1 : 0;
            Groups.Insert(insertAt, new NoteGroup(todayBucket, new[] { draft }));
            return;
        }

        // When date grouping is off, reuse the existing unpinned group (whose header is "" when no notes are pinned)
        // instead of creating a duplicate "Notes" group with a stray divider above it.
        NoteGroup? unpinnedGroup = Groups.FirstOrDefault(group => group.Name != pinnedHeader);
        if (unpinnedGroup is not null)
        {
            unpinnedGroup.Insert(0, draft);
            return;
        }

        bool hasPinned = Groups.Count > 0 && Groups[0].Name == pinnedHeader;
        string header = hasPinned ? Text("NotesGroup") : string.Empty;
        Groups.Insert(hasPinned ? 1 : 0, new NoteGroup(header, new[] { draft }));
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
        SaveListPreferences();
        animateNextListTransition = true;
        ReapplyCurrentGroups();
    }

    public void SetGroupByDate(bool enabled)
    {
        if (GroupByDate == enabled)
            return;
        GroupByDate = enabled;
        SaveListPreferences();
        animateNextListTransition = true;
        ReapplyCurrentGroups();
    }

    private void RestoreListPreferences()
    {
        try
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            if (values.TryGetValue(SortOrderSettingKey, out object? sortObj)
                && sortObj is int sortValue && Enum.IsDefined((NoteSortOrder)sortValue))
            {
                SortOrder = (NoteSortOrder)sortValue;
            }
            if (values.TryGetValue(GroupByDateSettingKey, out object? groupObj) && groupObj is bool groupValue)
            {
                GroupByDate = groupValue;
            }
        }
        catch
        {
        }
    }

    private void SaveListPreferences()
    {
        try
        {
            var values = ApplicationData.Current.LocalSettings.Values;
            values[SortOrderSettingKey] = (int)SortOrder;
            values[GroupByDateSettingKey] = GroupByDate;
        }
        catch
        {
        }
    }

    public void SetSearchScope(NoteSearchScope scope)
    {
        if (SearchScope == scope)
            return;
        SearchScope = scope;
    }

    public void SetDateFilter(NoteDateFilter filter)
    {
        if (DateFilter == filter)
            return;
        DateFilter = filter;
        TriggerFilterRefresh();
    }

    public void SetFilterPinnedOnly(bool enabled)
    {
        if (FilterPinnedOnly == enabled)
            return;
        FilterPinnedOnly = enabled;
        TriggerFilterRefresh();
    }

    public void SetFilterLockedOnly(bool enabled)
    {
        if (FilterLockedOnly == enabled)
            return;
        FilterLockedOnly = enabled;
        TriggerFilterRefresh();
    }

    public void ResetFilters()
    {
        bool changed = SearchScope != NoteSearchScope.CurrentFolder
            || committedScope != NoteSearchScope.CurrentFolder
            || DateFilter != NoteDateFilter.Any
            || FilterPinnedOnly
            || FilterLockedOnly
            || SortOrder != NoteSortOrder.ModifiedDescending
            || !GroupByDate;
        if (!changed)
            return;

        SearchScope = NoteSearchScope.CurrentFolder;
        committedScope = NoteSearchScope.CurrentFolder;
        DateFilter = NoteDateFilter.Any;
        FilterPinnedOnly = false;
        FilterLockedOnly = false;
        SortOrder = NoteSortOrder.ModifiedDescending;
        GroupByDate = true;
        SaveListPreferences();
        TriggerFilterRefresh();
    }

    public async Task CommitSearchAsync()
    {
        if (!CanBrowse)
            return;

        committedQuery = Query.Trim();
        committedScope = SearchScope;
        OnPropertyChanged(nameof(EmptyListText));

        if (committedScope != NoteSearchScope.CurrentFolder && SelectedFolder.Kind != FolderKind.All)
            SelectedFolder = AllFolder;

        if (IsPreview)
        {
            if (await FinishBodyEditAsync())
                RefreshNotes();
            return;
        }

        if (await FinishBodyEditAsync())
            await SearchLiveAsync();
    }

    public async Task ClearCommittedSearchAsync()
    {
        if (committedQuery.Length == 0 && committedScope == NoteSearchScope.CurrentFolder)
            return;

        committedQuery = string.Empty;
        committedScope = NoteSearchScope.CurrentFolder;
        OnPropertyChanged(nameof(EmptyListText));

        if (IsPreview)
        {
            if (await FinishBodyEditAsync())
                RefreshNotes();
            return;
        }

        if (await FinishBodyEditAsync())
            await SearchLiveAsync();
    }

    private void TriggerFilterRefresh()
    {
        if (IsPreview)
            _ = FilterPreviewAsync();
        else if (IsReady && Account.ShowLibrary)
            _ = SearchLiveAsync();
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

    public bool CanReorderFolder(NotesFolder folder) =>
        CanBrowse && IsRegularFolder(folder) && !folder.IsDefault;

    public void ReorderFolder(string sourceId, string targetId, bool insertAfter)
    {
        if (!CanBrowse || string.Equals(sourceId, targetId, StringComparison.Ordinal))
            return;

        int sourceIndex = -1;
        int targetIndex = -1;
        for (int i = 0; i < Folders.Count; i++)
        {
            if (Folders[i].Id == sourceId)
                sourceIndex = i;
            if (Folders[i].Id == targetId)
                targetIndex = i;
        }

        if (sourceIndex < 0 || targetIndex < 0
            || !CanReorderFolder(Folders[sourceIndex])
            || !CanReorderFolder(Folders[targetIndex]))
            return;

        int destinationIndex = insertAfter ? targetIndex + 1 : targetIndex;
        if (sourceIndex < destinationIndex)
            destinationIndex--;
        if (destinationIndex == sourceIndex || destinationIndex < 0 || destinationIndex >= Folders.Count)
            return;

        Folders.Move(sourceIndex, destinationIndex);

        if (!IsPreview)
        {
            string[] order = Folders
                .Where(folder => IsRegularFolder(folder) && !folder.IsDefault)
                .Select(folder => folder.Id)
                .ToArray();
            HostSettings current = HostSettingsStore.Load();
            HostSettingsStore.Save(current with { NotesFolderOrder = order });
        }
    }

    public bool CanRenameFolder(NotesFolder folder) =>
        CanBrowse && IsRegularFolder(folder) && !folder.IsDefault && !folder.IsShared;

    public async Task RenameFolderAsync(NotesFolder folder, string name)
    {
        if (!CanRenameFolder(folder) || string.IsNullOrWhiteSpace(name))
            return;
        if (IsPreview)
            folder.Name = name.Trim();
        else
            await Account.WriteAsync(session => session.RenameNoteFolderAsync(folder.Id, name.Trim()), queued: false);
    }

    public bool CanRemoveFolder(NotesFolder folder) =>
        CanBrowse && IsRegularFolder(folder) && !folder.IsDefault && !folder.IsShared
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
        // Search only executes when the user presses Enter (CommitSearchAsync);
        // clearing the box back to empty resets an active committed search.
        if (string.IsNullOrWhiteSpace(value) && committedQuery.Length > 0)
            _ = ClearCommittedSearchAsync();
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
        string query = committedQuery;
        NoteEntry[] filtered = notes.Where(note => MatchesScopeAndFilters(note)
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
            NoteSortOrder.CreatedDescending => filtered
                .OrderByDescending(note => note.Created ?? note.Modified)
                .ThenByDescending(note => note.Modified)
                .ToArray(),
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

        if (GroupByDate && SortOrder is NoteSortOrder.ModifiedDescending or NoteSortOrder.CreatedDescending)
        {
            DateTime today = DateTime.Now.Date;
            foreach (var bucket in unpinned.GroupBy(note => GetDateBucket(
                SortOrder == NoteSortOrder.CreatedDescending ? (note.Created ?? note.Modified) : note.Modified,
                today)))
                desiredGroups.Add((bucket.Key, bucket.ToList()));
        }
        else if (unpinned.Length > 0)
        {
            string groupHeader = desiredGroups.Count > 0
                ? Text(SelectedFolder.Kind == FolderKind.Trash ? "RecentlyDeleted" : "NotesGroup")
                : string.Empty;
            desiredGroups.Add((groupHeader, unpinned.ToList()));
        }

        bool playTransition = animateNextListTransition;
        if (playTransition)
        {
            animateNextListTransition = false;
            Groups = new ObservableCollection<NoteGroup>(desiredGroups.Select(g => new NoteGroup(g.Name, g.Items)));
        }
        else
        {
            SyncGroupsInPlace(desiredGroups);
        }
        OnPropertyChanged(nameof(ListHeaderCountLabel));
        NoteEntry? nextSelected = Groups.SelectMany(group => group).FirstOrDefault(note => note.Id == selectedId)
            ?? Groups.FirstOrDefault()?.FirstOrDefault();
        SelectedNote = nextSelected;
        if (playTransition)
            ListTransitionRequested?.Invoke(this, EventArgs.Empty);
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

    private bool MatchesScopeAndFilters(NoteEntry note)
    {
        bool scopeMatch = committedScope switch
        {
            NoteSearchScope.AllFolders => !note.IsTrashed,
            NoteSearchScope.IncludeTrash => true,
            _ => MatchesFolder(note),
        };
        if (!scopeMatch)
            return false;
        if (FilterPinnedOnly && !note.IsPinned)
            return false;
        if (FilterLockedOnly && !note.IsLocked)
            return false;
        if (DateFilter != NoteDateFilter.Any)
        {
            if (note.Modified is not { } modified)
                return false;
            DateTime localDate = modified.ToLocalTime().Date;
            DateTime today = DateTime.Now.Date;
            bool dateMatch = DateFilter switch
            {
                NoteDateFilter.Today => localDate >= today,
                NoteDateFilter.Last7Days => localDate >= today.AddDays(-7),
                NoteDateFilter.Last30Days => localDate >= today.AddDays(-30),
                _ => true,
            };
            if (!dateMatch)
                return false;
        }
        return true;
    }

    private void PopulatePreviewTags()
    {
        tagNoteIds.Clear();
        TagFolders.Clear();
        NoteEntry[] openNotes = notes.Where(note => !note.IsTrashed && !note.IsLocked).ToArray();
        if (openNotes.Length == 0)
            return;

        var firstIds = openNotes.Take(2).Select(note => note.Id).ToHashSet(StringComparer.Ordinal);
        tagNoteIds["tag:work"] = firstIds;
        TagFolders.Add(new NotesFolder("tag:work", "#work", FolderKind.Tag, firstIds.Count));

        if (openNotes.Length > 1)
        {
            var secondIds = openNotes.Skip(1).Take(2).Select(note => note.Id).ToHashSet(StringComparer.Ordinal);
            tagNoteIds["tag:ideas"] = secondIds;
            TagFolders.Add(new NotesFolder("tag:ideas", "#ideas", FolderKind.Tag, secondIds.Count));
        }
    }

    private bool MatchesFolder(NoteEntry note) => SelectedFolder.Kind switch
    {
        FolderKind.Trash => note.IsTrashed,
        FolderKind.Folder => !note.IsTrashed && note.FolderId == SelectedFolder.Id,
        FolderKind.Tag => !note.IsTrashed
            && tagNoteIds.TryGetValue(SelectedFolder.Id, out HashSet<string>? ids)
            && ids.Contains(note.Id),
        _ => !note.IsTrashed,
    };

    private static bool IsRegularFolder(NotesFolder folder) => folder.Kind == FolderKind.Folder;
}
