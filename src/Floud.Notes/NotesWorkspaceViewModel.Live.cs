using CommunityToolkit.Mvvm.ComponentModel;
using Floud.Core.Host;
using Floud.UI;
using Floud.Notes.Library;
using Microsoft.UI.Xaml.Media.Imaging;
using Skykeep.Sdk;
using WinUIRichEditor.Documents;

namespace Floud.Notes;

public sealed partial class NotesWorkspaceViewModel
{
    private int listRequest;
    private int detailRequest;
    private int thumbnailRequest;
    private NoteDocument? liveDocument;
    private HashSet<string> removableFolders = [];
    private readonly Dictionary<string, OpenedNote> unlockedNotes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long? Modified, byte[]? Bytes)> thumbnailCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> attachmentPreviewCache = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Id, bool Dark), byte[]> drawingInkCache = new();

    [ObservableProperty]
    public partial string ReaderContent { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRichReader), nameof(ShowPlainReader))]
    public partial FlowDocument? ReaderDocument { get; private set; }

    public bool HasRichReader => ReaderDocument is not null;
    public bool IsSelectedNoteUnlocked => SelectedNote is { IsLocked: true } note && unlockedNotes.ContainsKey(note.Id);
    public bool ShowLockedPrompt => SelectionIsLocked && !IsSelectedNoteUnlocked;
    public bool ShowPlainReader => !IsDetailLoading && !HasRichReader && NativeReaderDocument is null && !ShowLockedPrompt && !IsComposing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNativeReader), nameof(ShowPlainReader))]
    public partial FlowDocument? NativeReaderDocument { get; private set; }

    public bool HasNativeReader => NativeReaderDocument is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlainReader))]
    public partial bool IsDetailLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPasswordHint))]
    public partial string LockedPasswordHint { get; private set; } = string.Empty;

    public bool HasPasswordHint => LockedPasswordHint.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnlockError))]
    public partial string UnlockError { get; private set; } = string.Empty;

    public bool HasUnlockError => UnlockError.Length > 0;

    [ObservableProperty]
    public partial bool IsUnlocking { get; private set; }

    private void Account_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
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
        {
            OnPropertyChanged(nameof(CanBrowse));
            OnPropertyChanged(nameof(CanCreate));
            OnPropertyChanged(nameof(CanCreateFolder));
            OnPropertyChanged(nameof(CanToggleChecklist));
            OnPropertyChanged(nameof(CanEditChecklists));
            OnPropertyChanged(nameof(CanAttachFile));
            OnPropertyChanged(nameof(CanRemoveAttachment));
        }
        if (args.PropertyName != nameof(CloudAccountViewModel.ShowLibrary))
            return;

        if (!Account.ShowLibrary)
        {
            IsReady = false;
            IsLoading = false;
            HasLoadError = false;
            ++listRequest;
            ++thumbnailRequest;
            unlockedNotes.Clear();
            thumbnailCache.Clear();
            attachmentPreviewCache.Clear();
            drawingInkCache.Clear();
            SelectedNote = null;
            SelectedFolder = AllFolder;
            Groups.Clear();
            Folders.Clear();
            TagFolders.Clear();
            tagNoteIds.Clear();
            removableFolders.Clear();
            ResetBodyEdit();
            committedQuery = string.Empty;
            committedScope = NoteSearchScope.CurrentFolder;
            Query = string.Empty;
        }
    }

    private async void Account_LibraryRefreshed(object? sender, EventArgs args) => await RefreshLiveAsync(silent: IsReady);

    private async void Account_RemoteChangesArrived(object? sender, EventArgs args)
    {
        if (IsPreview || !Account.ShowLibrary || HasPendingBody || IsComposing)
            return;

        string? currentId = SelectedNote?.Id;
        await RefreshLiveAsync(currentId, silent: true);

        if (currentId is not null && SelectedNote?.Id == currentId && !HasPendingBody && !IsComposing && !IsDetailLoading
            && liveDocument is { Locked: false } current && current.Id == currentId)
        {
            NoteDocument? latest = await Account.ReadAsync(session => session.NoteAsync(currentId));
            if (latest is not null && !HasPendingBody && !IsComposing && ReferenceEquals(liveDocument, current)
                && (latest.Text != current.Text || !latest.Spans.SequenceEqual(current.Spans)))
            {
                await ReloadSelectedNoteAsync();
            }
            else if (latest is not null && ReferenceEquals(liveDocument, current))
            {
                liveDocument = latest;
            }
        }
    }

    private async void Account_BackgroundSyncCompleted(object? sender, EventArgs args)
    {
        if (IsPreview || !Account.ShowLibrary || IsComposing)
            return;

        if (HasPendingBody)
        {
            // Self-heal if an earlier auto-save failed transiently while background sync was committing.
            if (HasRichDraftError)
                await SaveBodyAsync();
            return;
        }

        // Silently sync liveDocument metadata (e.g. updated ModifiedUnixSeconds or server-normalized spans)
        // so the next save won't hit a stale-base conflict.
        if (liveDocument is { Locked: false } current && SelectedNote?.Id == current.Id)
        {
            NoteDocument? latest = await Account.ReadAsync(session => session.NoteAsync(current.Id));
            if (latest is not null && !HasPendingBody && !IsComposing && ReferenceEquals(liveDocument, current)
                && latest.Text == current.Text)
            {
                liveDocument = latest;
            }
        }
    }

    private async Task RefreshLiveAsync(string? preferredId = null, bool silent = false)
    {
        if (IsPreview || !Account.ShowLibrary || HasPendingBody || IsComposing)
            return;

        int request = ++listRequest;
        if (!silent)
        {
            IsLoading = true;
            HasLoadError = false;
        }
        var source = await Account.ReadAsync(session => session.NoteFoldersAsync());
        if (request != listRequest || !Account.ShowLibrary)
            return;

        if (source is null)
        {
            if (!silent)
            {
                HasLoadError = true;
                IsLoading = false;
            }
            return;
        }

        string selectedId = SelectedFolder.Id;
        var parents = source.Select(folder => folder.ParentId).ToHashSet();
        removableFolders = source.Where(folder => !IsTrashFolder(folder) && !IsDefaultFolder(folder) && folder.SharedBy is null && folder.Count == 0 && !parents.Contains(folder.Id))
            .Select(folder => folder.Id).ToHashSet();
        AllFolder.Count = source.Where(folder => !IsTrashFolder(folder)).Sum(folder => (int)folder.Count);
        var desiredFolders = new List<NotesFolder> { AllFolder };
        foreach (var folder in source.Where(folder => !IsTrashFolder(folder) && IsDefaultFolder(folder)))
            desiredFolders.Add(new NotesFolder(folder.Id, LocalizeFolderTitle(folder),
                FolderKind.Folder, (int)folder.Count, folder.SharedBy, isDefault: true));
        foreach (var folder in ApplySavedFolderOrder(source.Where(folder => !IsTrashFolder(folder) && !IsDefaultFolder(folder))))
            desiredFolders.Add(new NotesFolder(folder.Id, LocalizeFolderTitle(folder),
                FolderKind.Folder, (int)folder.Count, folder.SharedBy));
        foreach (var folder in source.Where(IsTrashFolder))
            desiredFolders.Add(new NotesFolder(folder.Id, LocalizeFolderTitle(folder),
                FolderKind.Trash, (int)folder.Count, folder.SharedBy));

        var tags = await Account.ReadAsync(session => session.NoteTagsAsync());
        if (request != listRequest || !Account.ShowLibrary)
            return;

        tagNoteIds.Clear();
        var desiredTags = new List<NotesFolder>();
        if (tags is not null)
        {
            foreach (var group in tags)
            {
                string tagId = "tag:" + group.Tag.ToLowerInvariant();
                tagNoteIds[tagId] = group.NoteIds.ToHashSet(StringComparer.Ordinal);
                desiredTags.Add(new NotesFolder(tagId, "#" + group.Tag, FolderKind.Tag, group.NoteIds.Count));
            }
        }

        bool foldersChanged = !AreFolderListsEqual(Folders, desiredFolders);
        if (foldersChanged)
        {
            Folders.Clear();
            foreach (var f in desiredFolders)
                Folders.Add(f);
        }

        bool tagsChanged = !AreFolderListsEqual(TagFolders, desiredTags);
        if (tagsChanged)
        {
            TagFolders.Clear();
            foreach (var t in desiredTags)
                TagFolders.Add(t);
        }

        NotesFolder nextSelected = Folders.FirstOrDefault(folder => folder.Id == selectedId)
            ?? TagFolders.FirstOrDefault(folder => folder.Id == selectedId)
            ?? AllFolder;
        if (!ReferenceEquals(SelectedFolder, nextSelected))
            SelectedFolder = nextSelected;

        await SearchLiveAsync(preferredId, silent);
    }

    private static bool AreFolderListsEqual(IList<NotesFolder> current, IList<NotesFolder> desired)
    {
        if (current.Count != desired.Count)
            return false;
        for (int i = 0; i < current.Count; i++)
        {
            var a = current[i];
            var b = desired[i];
            if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal)
                || !string.Equals(a.Name, b.Name, StringComparison.Ordinal)
                || a.Kind != b.Kind
                || a.Count != b.Count
                || !string.Equals(a.SharedBy, b.SharedBy, StringComparison.Ordinal)
                || a.IsDefault != b.IsDefault)
            {
                return false;
            }
        }
        return true;
    }

    private static IEnumerable<NoteFolder> ApplySavedFolderOrder(IEnumerable<NoteFolder> folders)
    {
        string[]? savedOrder = HostSettingsStore.Load().NotesFolderOrder;
        if (savedOrder is not { Length: > 0 })
            return folders;

        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < savedOrder.Length; i++)
            rank.TryAdd(savedOrder[i], i);

        return folders
            .Select((folder, index) => (folder, rank: rank.TryGetValue(folder.Id, out int r) ? r : int.MaxValue, index))
            .OrderBy(item => item.rank)
            .ThenBy(item => item.index)
            .Select(item => item.folder);
    }

    private static bool IsDefaultFolder(NoteFolder folder) =>
        string.Equals(folder.Id, "DefaultFolder-CloudKit", StringComparison.OrdinalIgnoreCase);

    private static bool IsTrashFolder(NoteFolder folder) =>
        folder.Trash
        || string.Equals(folder.Id, "TrashFolder-CloudKit", StringComparison.OrdinalIgnoreCase)
        || string.Equals(folder.Title, "Recently Deleted", StringComparison.OrdinalIgnoreCase);

    private string LocalizeFolderTitle(NoteFolder folder)
    {
        if (IsTrashFolder(folder))
            return Text("RecentlyDeleted");

        if (IsDefaultFolder(folder)
            && string.Equals(folder.Title, "Notes", StringComparison.OrdinalIgnoreCase))
        {
            return Text("DefaultNotesFolder");
        }

        return folder.Title;
    }

    public async Task SearchLiveAsync(string? preferredId = null, bool silent = false)
    {
        if (IsPreview || !Account.ShowLibrary || !await SaveBodyAsync())
            return;

        int request = ++listRequest;
        if (!silent)
        {
            IsLoading = true;
            HasLoadError = false;
        }
        NotesFolder folder = SelectedFolder;
        string query = committedQuery;
        string? folderFilter = committedScope == NoteSearchScope.CurrentFolder
            && folder.Kind is not FolderKind.All and not FolderKind.Tag
            ? folder.Id
            : null;
        var result = await Account.ReadAsync(session => session.NotesAsync(folderFilter, query));
        if (request != listRequest || !Account.ShowLibrary)
            return;

        if (result is null)
        {
            if (!silent)
            {
                HasLoadError = true;
                IsLoading = false;
            }
            return;
        }

        var trashIds = Folders.Where(item => item.Kind == FolderKind.Trash).Select(item => item.Id).ToHashSet();
        var items = result.Select(note => new NoteEntry(note.Id, note.FolderId ?? string.Empty, note.Title,
                string.Empty, note.ModifiedUnixSeconds is long seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null,
                note.Pinned, note.Locked, trashIds.Contains(note.FolderId ?? string.Empty),
                created: note.CreatedUnixSeconds is long createdSeconds ? DateTimeOffset.FromUnixTimeSeconds(createdSeconds) : null,
                sharedBy: note.SharedBy)
            { CloudSnippet = note.Snippet })
            .Where(MatchesScopeAndFilters)
            .ToArray();
        if (!HasPendingBody && !IsComposing)
        {
            ApplyGroups(items, preferredId ?? SelectedNote?.Id);
            _ = LoadListThumbnailsAsync(Groups.SelectMany(group => group).ToArray(), ++thumbnailRequest);
        }
        IsReady = true;
        IsLoading = false;
    }

    private async Task LoadListThumbnailsAsync(NoteEntry[] entries, int request)
    {
        if (IsPreview || !Account.ShowLibrary)
            return;

        IReadOnlyDictionary<string, string>? firstPictures = await Account.ReadAsync(session => session.NoteFirstPicturesAsync());
        if (request != thumbnailRequest || !Account.ShowLibrary || firstPictures is null || firstPictures.Count == 0)
            return;

        foreach (NoteEntry entry in entries.Take(40))
        {
            if (request != thumbnailRequest || !Account.ShowLibrary)
                return;
            if (entry.IsLocked || !firstPictures.TryGetValue(entry.Id, out string? attachmentId))
                continue;

            long? modifiedKey = entry.Modified?.ToUnixTimeSeconds();
            byte[]? bytes;
            if (thumbnailCache.TryGetValue(entry.Id, out var cached) && cached.Modified == modifiedKey)
            {
                if (entry.Thumbnail is not null)
                    continue;
                bytes = cached.Bytes;
            }
            else if (attachmentPreviewCache.TryGetValue(attachmentId, out byte[]? cachedAttachment))
            {
                bytes = cachedAttachment;
                thumbnailCache[entry.Id] = (modifiedKey, bytes);
            }
            else
            {
                while (IsDetailLoading || HasPendingBody || Account.IsBusy || Account.IsSyncing)
                {
                    await Task.Delay(300);
                    if (request != thumbnailRequest || !Account.ShowLibrary)
                        return;
                }

                bytes = await Account.ReadAsync(session => session.NoteAttachmentBytesAsync(attachmentId, NoteAttachmentPart.Picture));
                if (bytes is not { Length: > 0 })
                    bytes = await Account.ReadAsync(session => session.NoteAttachmentBytesAsync(attachmentId, NoteAttachmentPart.File));
                if (request != thumbnailRequest || !Account.ShowLibrary)
                    return;
                if (bytes is { Length: > 0 })
                    attachmentPreviewCache[attachmentId] = bytes;
                thumbnailCache[entry.Id] = (modifiedKey, bytes);
            }

            if (bytes is { Length: > 0 })
                await ApplyThumbnailAsync(entry, bytes);
        }
    }

    private static async Task ApplyThumbnailAsync(NoteEntry entry, byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            var bitmap = new BitmapImage { DecodePixelWidth = 96 };
            await bitmap.SetSourceAsync(stream);
            if (bitmap.PixelWidth > 0)
                entry.Thumbnail = bitmap;
        }
        catch (Exception error) when (error is IOException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
        }
    }

    partial void OnSelectedNoteChanged(NoteEntry? value)
    {
        if (updatingSavedSummary || value?.IsDraft == true)
            return;

        ResetBodyEdit();
        int request = ++detailRequest;
        liveDocument = null;
        readerAttachments.Clear();
        ReaderDocument = null;
        NativeReaderDocument = null;
        LockedPasswordHint = string.Empty;
        UnlockError = string.Empty;
        IsUnlocking = false;
        NotifyLockStateChanged();
        IsDetailLoading = false;
        ReaderContent = value?.Body ?? string.Empty;
        if (value is { IsLocked: true })
        {
            if (unlockedNotes.TryGetValue(value.Id, out OpenedNote? opened))
                ShowUnlockedNote(value, opened);
            else if (!IsPreview)
                _ = TryAutoUnlockSelectedNoteAsync(value, request);
            return;
        }
        if (IsPreview && value?.Id == TablePreviewNoteId)
            ShowRichPreview(value);
        else if (IsPreview && value is not null)
            ShowEditablePreview(value);
        else if (!IsPreview && value is not null)
            _ = LoadDetailAsync(value, request);
    }

    public void RefreshThemeRendering()
    {
        if (liveDocument is null || IsComposing || HasPendingBody)
            return;

        if (readerAttachments.Count > 0)
        {
            foreach (var key in readerAttachments.Keys.ToArray())
            {
                var current = readerAttachments[key];
                if (current.Info?.Kind == "drawing")
                {
                    drawingInkCache.TryGetValue((current.Info.Id, IsDarkTheme), out byte[]? themed);
                    readerAttachments[key] = current with { Preview = themed };
                }
            }
        }

        if (CanEditBody)
            ReaderDocument = NoteReaderDocument.Create(liveDocument, readerAttachments,
                Text("ReaderAttachmentUnavailable"), useNativeBlocks: false, isDarkTheme: IsDarkTheme);
        else if (HasNativeReader || HasRichReader)
            RefreshReaderDocument(liveDocument);
    }

    public async Task LoadPasswordHintAsync()
    {
        if (SelectedNote is not { IsLocked: true } note || IsSelectedNoteUnlocked)
            return;

        if (IsPreview)
        {
            LockedPasswordHint = Text("PreviewPasswordHint");
            return;
        }

        try
        {
            string? hint = await Account.Session.NotePasswordHintAsync(note.Id);
            if (SelectedNote?.Id != note.Id)
                return;
            LockedPasswordHint = string.IsNullOrWhiteSpace(hint) ? Text("LockedNoHint") : hint;
        }
        catch (Exception error) when (error is SkykeepException or InvalidOperationException or IOException)
        {
            if (SelectedNote?.Id != note.Id)
                return;
            UnlockError = TranslateUnlockError(error, out bool noteGone);
            if (noteGone)
                _ = RefreshLiveAsync(silent: true);
        }
    }

    private async Task TryAutoUnlockSelectedNoteAsync(NoteEntry note, int request)
    {
        try
        {
            NoteUnlockResult result = await Account.Session.UnlockNoteAsync(note.Id, password: null);
            if (detailRequest != request || SelectedNote?.Id != note.Id)
                return;
            if (result.Unlocked && result.Document is { } doc)
            {
                var opened = new OpenedNote(doc.Text, doc.Spans);
                unlockedNotes[note.Id] = opened;
                ShowUnlockedNote(note, opened);
            }
        }
        catch (Exception error) when (error is SkykeepException or InvalidOperationException or IOException)
        {
        }
    }

    public async Task<bool> UnlockSelectedNoteAsync(string password)
    {
        if (SelectedNote is not { IsLocked: true } note || IsUnlocking)
            return false;
        if (string.IsNullOrEmpty(password))
        {
            UnlockError = Text("LockedEnterPassword");
            return false;
        }

        UnlockError = string.Empty;
        IsUnlocking = true;
        try
        {
            OpenedNote opened;
            if (IsPreview)
            {
                string body = note.Title + "\n" + Text("PreviewUnlockedBody");
                opened = new OpenedNote(body, new NoteSpan[]
                {
                    new(0, (uint)note.Title.Length + 1, 0, 0, null, false, false, false, false, null, null, false, null),
                    new((uint)note.Title.Length + 1, (uint)Text("PreviewUnlockedBody").Length, null, 0, null, false, false, false, false, null, null, false, null),
                });
            }
            else
            {
                NoteUnlockResult result = await Account.Session.UnlockNoteAsync(note.Id, password);
                if (SelectedNote?.Id != note.Id)
                    return false;
                if (!result.Unlocked || result.Document is null)
                {
                    UnlockError = Text("LockedPasswordIncorrect");
                    if (!string.IsNullOrWhiteSpace(result.PasswordHint))
                        LockedPasswordHint = result.PasswordHint;
                    return false;
                }
                opened = new OpenedNote(result.Document.Text, result.Document.Spans);
            }

            if (SelectedNote?.Id != note.Id)
                return false;

            unlockedNotes[note.Id] = opened;
            ShowUnlockedNote(note, opened);
            return true;
        }
        catch (Exception error) when (error is SkykeepException or InvalidOperationException or IOException)
        {
            UnlockError = TranslateUnlockError(error, out bool noteGone);
            if (noteGone)
                _ = RefreshLiveAsync(silent: true);
            return false;
        }
        finally
        {
            IsUnlocking = false;
        }
    }

    private string TranslateUnlockError(Exception error, out bool noteGone)
    {
        noteGone = false;
        string raw = error.Message?.Trim() ?? string.Empty;
        if (raw.Length == 0)
            return Text("LockedWrongPassword");

        if (raw.Contains("Apple no longer has that note", StringComparison.OrdinalIgnoreCase))
        {
            noteGone = true;
            return Text("LockedNoteDeleted");
        }

        if (raw.Contains("password didn’t open", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("password didn't open", StringComparison.OrdinalIgnoreCase))
        {
            return Text("LockedPasswordIncorrect");
        }

        if (raw.Contains("locked in a way", StringComparison.OrdinalIgnoreCase))
        {
            if (raw.Contains("CryptoIterationCount", StringComparison.OrdinalIgnoreCase)
                && raw.Contains("value=number(0)", StringComparison.OrdinalIgnoreCase))
            {
                return Text("LockedDevicePasscodeUnsupported");
            }

            int detailStart = raw.IndexOf('(');
            string baseMessage = Text("LockedUnsupportedScheme");
            return detailStart >= 0
                ? $"{baseMessage}\n{raw[detailStart..]}"
                : baseMessage;
        }

        if (raw.Contains("too long", StringComparison.OrdinalIgnoreCase))
            return Text("LockedNoteTooLong");

        return string.Format(Text("LockedUnlockFailedDetail"), raw);
    }

    public async Task LockAllNotesAsync()
    {
        if (!IsPreview)
        {
            try
            {
                await Account.Session.LockAllNotesAsync();
            }
            catch (Exception error) when (error is SkykeepException or InvalidOperationException or IOException)
            {
            }
        }

        unlockedNotes.Clear();
        if (SelectedNote is not { IsLocked: true })
            return;

        liveDocument = null;
        readerAttachments.Clear();
        ReaderDocument = null;
        NativeReaderDocument = null;
        ReaderContent = string.Empty;
        UnlockError = string.Empty;
        NotifyLockStateChanged();
    }

    private void ShowUnlockedNote(NoteEntry note, OpenedNote opened)
    {
        var doc = new NoteDocument(note.Id, note.FolderId, note.Title, opened.Text, opened.Spans,
            note.IsPinned, Locked: false, SdkEditable: false,
            note.Modified?.ToUnixTimeSeconds());
        liveDocument = doc;
        ReaderContent = doc.Text.Replace("\uFFFC", Text("ReaderAttachmentUnavailable"));
        CanEditBody = false;
        CanEditMixedBody = false;
        if (doc.Spans.Any(HasFormatting))
            RefreshReaderDocument(doc);
        NotifyLockStateChanged();
    }

    private void NotifyLockStateChanged()
    {
        OnPropertyChanged(nameof(IsSelectedNoteUnlocked));
        OnPropertyChanged(nameof(ShowLockedPrompt));
        OnPropertyChanged(nameof(ShowPlainReader));
        OnPropertyChanged(nameof(CanExportMarkdown));
        OnPropertyChanged(nameof(CanAttachFile));
        OnPropertyChanged(nameof(CanRemoveAttachment));
    }

    internal Task ReloadSelectedNoteAsync()
    {
        if (IsPreview || SelectedNote is not { IsLocked: false } note)
            return Task.CompletedTask;

        ResetBodyEdit();
        int request = ++detailRequest;
        return LoadDetailAsync(note, request);
    }

    private async Task LoadDetailAsync(NoteEntry note, int request)
    {
        IsDetailLoading = true;
        var detail = await Account.ReadAsync(session => session.NoteAsync(note.Id));
        if (request != detailRequest || !Account.ShowLibrary)
            return;

        liveDocument = detail;
        OnPropertyChanged(nameof(CanToggleChecklist));
        OnPropertyChanged(nameof(CanEditChecklists));
        OnPropertyChanged(nameof(CanAttachFile));
        OnPropertyChanged(nameof(CanRemoveAttachment));
        OnPropertyChanged(nameof(CanExportMarkdown));
        ReaderContent = detail is null ? Account.Text("CloudReadFailed")
            : detail.Locked ? Text("LockedNoteText") : detail.Text.Replace("\uFFFC", Text("ReaderAttachmentUnavailable"));
        if (SelectedNote is { IsTrashed: false } && NoteFormattedDraft.CanEdit(detail))
        {
            ShowEditableBody(detail!);
        }
        else if (detail is { Locked: false } && detail.Spans.Any(HasFormatting))
        {
            var attachments = new Dictionary<string, ReaderAttachment>(StringComparer.Ordinal);
            foreach (string id in detail.Spans.Select(span => span.AttachmentId).OfType<string>().Distinct())
            {
                var attachment = await Account.ReadAsync(session => session.NoteAttachmentAsync(id));
                if (request != detailRequest || !Account.ShowLibrary)
                    return;

                NoteTable? table = attachment?.Kind == "table"
                    ? await Account.ReadAsync(session => session.NoteTableAsync(id))
                    : null;
                if (request != detailRequest || !Account.ShowLibrary)
                    return;

                byte[]? cachedPreview = null;
                if (attachment?.Kind == "drawing")
                    drawingInkCache.TryGetValue((id, IsDarkTheme), out cachedPreview);
                else
                    attachmentPreviewCache.TryGetValue(id, out cachedPreview);
                string label = AttachmentLabel(attachment);
                attachments[id] = new ReaderAttachment(label, table, attachment, cachedPreview);
            }

            readerAttachments = attachments;
            RefreshReaderDocument(detail);
        }
        IsDetailLoading = false;
    }

    internal async Task<byte[]?> LoadAttachmentPreviewAsync(ReaderAttachment attachment)
    {
        if (IsPreview || attachment.Info is not { } info)
            return attachment.Preview is { Length: > 0 } ? attachment.Preview : null;

        if (info.Kind == "drawing")
        {
            bool dark = IsDarkTheme;
            if (drawingInkCache.TryGetValue((info.Id, dark), out byte[]? themed))
                return themed;

            if (!attachmentPreviewCache.TryGetValue(info.Id, out byte[]? rawDrawing))
            {
                rawDrawing = await Account.ReadAsync(session => session.NoteAttachmentBytesAsync(info.Id, NoteAttachmentPart.Picture));
                if (rawDrawing is not { Length: > 0 })
                    return null;
                attachmentPreviewCache[info.Id] = rawDrawing;
            }

            byte[]? rendered = await RenderDrawingInkBytesAsync(rawDrawing, dark);
            if (rendered is { Length: > 0 })
            {
                drawingInkCache[(info.Id, dark)] = rendered;
                return rendered;
            }
            return rawDrawing;
        }

        if (attachment.Preview is { Length: > 0 })
            return attachment.Preview;
        if (info.Kind != "image" && !(info.HasPreview && info.Kind is not "table" and not "inline"))
            return null;
        if (attachmentPreviewCache.TryGetValue(info.Id, out byte[]? cached))
            return cached;

        NoteAttachmentPart part = info.HasPreview || info.Kind != "image"
            ? NoteAttachmentPart.Picture
            : NoteAttachmentPart.File;
        byte[]? bytes = await Account.ReadAsync(session => session.NoteAttachmentBytesAsync(info.Id, part));
        if (bytes is { Length: > 0 })
            attachmentPreviewCache[info.Id] = bytes;
        return bytes;
    }

    private async Task<byte[]?> RenderDrawingInkBytesAsync(byte[] rawPng, bool darkMode)
    {
        DirectoryInfo tempDir = Directory.CreateTempSubdirectory("Floud-drawing-ink-");
        try
        {
            string sourcePath = Path.Combine(tempDir.FullName, "source.png");
            string destPath = Path.Combine(tempDir.FullName, darkMode ? "dark.png" : "light.png");
            await File.WriteAllBytesAsync(sourcePath, rawPng);
            await Account.Session.RenderDrawingInkAsync(sourcePath, destPath, darkMode);
            return File.Exists(destPath) ? await File.ReadAllBytesAsync(destPath) : null;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or SkykeepException)
        {
            return null;
        }
        finally
        {
            try { tempDir.Delete(recursive: true); } catch { }
        }
    }

    private static bool HasFormatting(NoteSpan span) => span is not
        { Style: null, Indent: 0, Checked: null, Bold: false, Italic: false, Underline: false, Strike: false,
            Link: null, AttachmentId: null, Quote: false, Emphasis: null, ListStart: null };
}
