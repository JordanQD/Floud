using CommunityToolkit.Mvvm.ComponentModel;
using Floud.Notes.Library;
using Skykeep.Sdk;
using WinUIRichEditor.Documents;

namespace Floud.Notes;

public sealed partial class NotesWorkspaceViewModel
{
    private Dictionary<string, ReaderAttachment> readerAttachments = new(StringComparer.Ordinal);

    private readonly SemaphoreSlim bodySave = new(1);
    private bool bodyDirty;
    private bool updatingSavedSummary;
    private readonly List<MixedBodySection> mixedBodies = [];
    private bool HasPendingBody => bodyDirty || mixedBodies.Any(section => section.IsDirty);

    internal sealed class MixedBodySection(ReaderParagraph anchor, FlowDocument document)
    {
        public ReaderParagraph Anchor { get; } = anchor;
        public FlowDocument Document { get; set; } = document;
        public bool IsDirty { get; set; }
    }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditChecklists))]
    public partial bool CanEditMixedBody { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFormatBody), nameof(CanFormatParagraphStyle))]
    public partial bool IsMixedEditing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFormatParagraphStyle))]
    public partial bool IsChecklistEditing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReader), nameof(ShowPlainReader), nameof(CanAttachFile), nameof(CanExportMarkdown), nameof(CanEditChecklists))]
    public partial bool IsComposing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBodyReadOnly), nameof(CanFormatBody), nameof(CanFormatParagraphStyle), nameof(CanEditChecklists))]
    public partial bool CanEditBody { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRichDraftError))]
    public partial string RichDraftError { get; private set; } = string.Empty;

    public bool IsBodyReadOnly => !CanEditBody;
    public bool CanFormatBody => CanEditBody || IsMixedEditing;
    public bool CanFormatParagraphStyle => CanFormatBody && !IsChecklistEditing;
    public bool HasRichDraftError => RichDraftError.Length > 0;
    public bool CanEditChecklists => CanBrowse
        && (IsComposing
            || (SelectedNote is { IsTrashed: false, IsLocked: false }
                && liveDocument is { Locked: false, SdkEditable: true }));

    internal int? PendingChecklistFocusOffset { get; set; }

    internal bool CanEditTables => SelectedNote is { IsLocked: false, IsTrashed: false }
        && liveDocument is { Locked: false };

    internal NoteTable? GetReaderTable(string id) => readerAttachments.GetValueOrDefault(id)?.Table;

    private void ShowEditableBody(NoteDocument note)
    {
        ReaderDocument = NoteReaderDocument.Create(note, readerAttachments,
            Text("ReaderAttachmentUnavailable"), useNativeBlocks: false, isDarkTheme: IsDarkTheme);
        CanEditBody = true;
    }

    internal void ReplaceEditableBody(FlowDocument? document)
    {
        if (CanEditBody && document is not null)
            ReaderDocument = document;
    }

    internal bool CanEditParagraph(ReaderParagraph paragraph) =>
        CanEditMixedBody && liveDocument is { } note && NoteFormattedDraft.CanEditParagraph(note, paragraph);

    internal MixedBodySection AddMixedBody(ReaderParagraph anchor, FlowDocument document)
    {
        var section = new MixedBodySection(anchor, document);
        mixedBodies.Add(section);
        return section;
    }

    internal void ActivateMixedFormatting() => IsMixedEditing = true;

    internal void SetChecklistEditing(bool value) => IsChecklistEditing = value;

    private void ClearMixedBodies()
    {
        mixedBodies.Clear();
        IsMixedEditing = false;
        IsChecklistEditing = false;
    }

    internal void BodyChanged(FlowDocument document)
    {
        if (CanEditBody && ReferenceEquals(ReaderDocument, document))
            bodyDirty = true;
    }

    internal async Task<bool> FinishBodyEditAsync()
    {
        if (!await SaveBodyAsync(deleteIfEmpty: true))
            return false;
        if (IsComposing || activeDraft is not null)
        {
            updatingSavedSummary = true;
            try
            {
                RemoveDraftRow();
                if (SelectedNote?.IsDraft == true)
                    SelectedNote = null;
            }
            finally
            {
                updatingSavedSummary = false;
            }
            ResetBodyEdit();
        }
        Account.NotifyEditingSettled();
        return true;
    }

    private void ResetBodyEdit()
    {
        bodyDirty = false;
        ClearMixedBodies();
        CanEditMixedBody = false;
        CanEditBody = false;
        RemoveDraftRow();
        if (IsComposing)
        {
            IsComposing = false;
            ReaderDocument = null;
        }
        RichDraftError = string.Empty;
    }

    internal bool IsSuppressingListSelection => updatingSavedSummary;

    internal async Task<bool> SaveBodyAsync(bool forceRefreshBase = false, bool deleteIfEmpty = false)
    {
        await bodySave.WaitAsync();
        try
        {
            while (HasPendingBody)
            {
                var section = mixedBodies.FirstOrDefault(section => section.IsDirty);
                var document = section?.Document ?? ReaderDocument;
                if (document is null)
                    return false;
                var original = liveDocument;
                bool isDraftDoc = original?.Id == DraftNoteId;
                NoteDocument? persistedOriginal = isDraftDoc ? null : original;
                var paragraph = section?.Anchor;
                var edited = NoteFormattedDraft.Encode(document);
                var value = paragraph is null ? edited
                    : original is not null && edited is not null
                        ? NoteFormattedDraft.ReplaceParagraph(original, paragraph, edited) : null;
                if (value is null)
                {
                    RichDraftError = Text("RichDraftUnsupported");
                    return false;
                }

                RichDraftError = string.Empty;

                if (string.IsNullOrWhiteSpace(value.Text))
                {
                    if (!deleteIfEmpty)
                    {
                        // Keep empty state silently while user is still on this note; delete only if they leave it empty.
                        return true;
                    }

                    if (section is null)
                        bodyDirty = false;
                    else
                        section.IsDirty = false;

                    if (persistedOriginal is not null && paragraph is null)
                        await DiscardEmptyNoteAsync(persistedOriginal);
                    return true;
                }

                if (section is null)
                    bodyDirty = false;
                else
                    section.IsDirty = false;

                if (persistedOriginal is not null && value.Text == persistedOriginal.Text && value.Spans.SequenceEqual(persistedOriginal.Spans))
                    continue;

                string? folder = SelectedFolder.Kind == FolderKind.Folder ? SelectedFolder.Id : null;
                NoteDocument? saved = null;
                if (IsPreview)
                {
                    folder ??= Folders.First(IsRegularFolder).Id;
                    saved = new NoteDocument(persistedOriginal?.Id ?? Guid.NewGuid().ToString("N"),
                        persistedOriginal?.FolderId ?? folder, value.Text.Split('\n', 2)[0].Trim(), value.Text, value.Spans,
                        persistedOriginal?.Pinned ?? false, false, true, DateTimeOffset.Now.ToUnixTimeSeconds());
                    previewDocuments[saved.Id] = saved;
                }
                else
                {
                    bool written = await Account.SaveQueuedAsync(async session =>
                    {
                        saved = await session.StoreFormattedNoteAsync(persistedOriginal, value.Text, value.Spans, folder);
                    }, reportError: persistedOriginal is null);

                    // Recover automatically if a background sync refreshed the note's metadata, timestamp, or spans in SQLite.
                    for (int attempt = 0; !written && persistedOriginal is not null && attempt < 3; attempt++)
                    {
                        if (attempt > 0 || Account.IsSyncing)
                            await Task.Delay(150);

                        NoteDocument? latest = await Account.ReadAsync(session => session.NoteAsync(persistedOriginal.Id));
                        if (latest is not { Locked: false, SdkEditable: true })
                            break;

                        FormattedNoteText? rebasedValue = value;
                        bool canRebase;
                        if (paragraph is null)
                        {
                            canRebase = latest.Text == persistedOriginal.Text
                                || (!latest.Text.Contains('\uFFFC')
                                    && (forceRefreshBase
                                        || string.Equals(latest.Text.TrimEnd('\n'), persistedOriginal.Text.TrimEnd('\n'), StringComparison.Ordinal)));
                        }
                        else
                        {
                            bool sameText = latest.Text == persistedOriginal.Text;
                            if (sameText)
                            {
                                rebasedValue = NoteFormattedDraft.ReplaceParagraph(latest, paragraph, edited!);
                                canRebase = rebasedValue is not null;
                            }
                            else
                            {
                                canRebase = false;
                            }
                        }

                        if (!canRebase || rebasedValue is null)
                            break;

                        liveDocument = latest;
                        original = latest;
                        persistedOriginal = latest;
                        value = rebasedValue;
                        bool isLastAttempt = attempt == 2;
                        written = await Account.SaveQueuedAsync(async session =>
                        {
                            saved = await session.StoreFormattedNoteAsync(latest, value.Text, value.Spans, folder);
                        }, reportError: isLastAttempt);
                    }

                    if (!written)
                    {
                        if (section is null)
                            bodyDirty = true;
                        else
                            section.IsDirty = true;
                        RichDraftError = Text("BodyAutoSaveFailed");
                        return false;
                    }
                }

                if (saved is not null)
                {
                    if (paragraph is not null)
                    {
                        int delta = edited!.Text.Length - paragraph.SourceLength;
                        paragraph.SourceLength = edited.Text.Length;
                        if (delta != 0 && NativeReaderDocument is { } native)
                        {
                            foreach (var row in native.Blocks.OfType<ReaderParagraph>()
                                .Concat(mixedBodies.Select(body => body.Anchor))
                                .Distinct())
                                if (row.SourceStart > paragraph.SourceStart)
                                    row.SourceStart += delta;
                        }
                    }
                    ApplySavedBody(saved);
                }
            }
            return true;
        }
        finally
        {
            bodySave.Release();
        }
    }

    private async Task DiscardEmptyNoteAsync(NoteDocument emptyNote)
    {
        if (IsPreview)
        {
            notes.RemoveAll(note => note.Id == emptyNote.Id);
            previewDocuments.Remove(emptyNote.Id);
            unlockedNotes.Remove(emptyNote.Id);
            UpdatePreviewFolderCounts();
        }
        else
        {
            unlockedNotes.Remove(emptyNote.Id);
            await Account.SaveQueuedAsync(session => session.TrashNoteAsync(emptyNote.Id));
        }

        liveDocument = null;
        updatingSavedSummary = true;
        try
        {
            RemoveEntryFromGroups(emptyNote.Id);
            if (SelectedNote?.Id == emptyNote.Id)
                SelectedNote = null;
            IsComposing = false;
        }
        finally
        {
            updatingSavedSummary = false;
        }
    }

    private void ApplySavedBody(NoteDocument saved)
    {
        DateTimeOffset modified = saved.ModifiedUnixSeconds is long second
            ? DateTimeOffset.FromUnixTimeSeconds(second)
            : DateTimeOffset.Now;

        if (activeDraft is { } draft)
        {
            activeDraft = null;
            draft.PromoteDraft(saved.Id, saved.FolderId ?? string.Empty, saved.Title, saved.Text, modified);
            if (IsPreview)
            {
                notes.Add(draft);
                UpdatePreviewFolderCounts();
            }

            liveDocument = saved;
            IsComposing = false;
            OnPropertyChanged(nameof(CanAttachFile));
            OnPropertyChanged(nameof(CanRemoveAttachment));
            OnPropertyChanged(nameof(CanExportMarkdown));
            return;
        }

        NoteGroup? existingGroup = null;
        NoteEntry? existing = null;
        foreach (NoteGroup group in Groups)
        {
            if (group.FirstOrDefault(note => note.Id == saved.Id) is { } match)
            {
                existingGroup = group;
                existing = match;
                break;
            }
        }

        if (existing is not null && existingGroup is not null)
        {
            existing.UpdateContentInPlace(saved.Title, saved.Text, modified);
            if (IsPreview)
            {
                int index = notes.FindIndex(note => note.Id == saved.Id);
                if (index >= 0)
                    notes[index] = existing;
            }

            liveDocument = saved;

            string expectedBucket = saved.Pinned && SelectedFolder.Kind != FolderKind.Trash
                ? Text("PinnedNotes")
                : GroupByDate && SortOrder is NoteSortOrder.ModifiedDescending or NoteSortOrder.CreatedDescending
                    ? GetDateBucket(
                        SortOrder == NoteSortOrder.CreatedDescending ? (existing.Created ?? modified) : modified,
                        DateTime.Now.Date)
                    : Text(SelectedFolder.Kind == FolderKind.Trash ? "RecentlyDeleted" : "NotesGroup");

            if (existingGroup.Name == expectedBucket)
            {
                if (SortOrder == NoteSortOrder.ModifiedDescending)
                {
                    int currentIndex = existingGroup.IndexOf(existing);
                    if (currentIndex > 0)
                        existingGroup.Move(currentIndex, 0);
                }
                IsComposing = false;
                OnPropertyChanged(nameof(CanAttachFile));
                OnPropertyChanged(nameof(CanRemoveAttachment));
                OnPropertyChanged(nameof(CanExportMarkdown));
                return;
            }
        }

        var entry = existing ?? new NoteEntry(saved.Id, saved.FolderId ?? string.Empty, saved.Title, saved.Text,
            modified, isPinned: saved.Pinned);
        if (IsPreview)
        {
            int index = notes.FindIndex(note => note.Id == saved.Id);
            if (index < 0)
                notes.Add(entry);
            else
                notes[index] = entry;
            UpdatePreviewFolderCounts();
        }

        updatingSavedSummary = true;
        try
        {
            liveDocument = saved;
            var rows = Groups.SelectMany(group => group).Where(note => note.Id != saved.Id).ToList();
            rows.Insert(0, entry);
            ApplyGroups(rows.ToArray(), saved.Id);
            IsComposing = false;
            OnPropertyChanged(nameof(CanAttachFile));
            OnPropertyChanged(nameof(CanRemoveAttachment));
            OnPropertyChanged(nameof(CanExportMarkdown));
        }
        finally
        {
            updatingSavedSummary = false;
        }
    }

    internal async Task<bool> SaveTableCellAsync(string tableId, int row, int column, string value)
    {
        if (!await SaveBodyAsync() || !CanEditTables || !readerAttachments.TryGetValue(tableId, out var attachment)
            || attachment.Table is not { } table || liveDocument is not { } note
            || (uint)row >= (uint)table.Rows.Count || (uint)column >= (uint)table.Rows[row].Count)
            return false;

        if (table.Rows[row][column] == value)
            return true;

        NoteTable? updated = null;
        if (IsPreview)
        {
            string[][] rows = table.Rows.Select(cells => cells.ToArray()).ToArray();
            rows[row][column] = value;
            updated = table with { Rows = rows };
            previewEditedTable = updated;
        }
        else
        {
            bool saved = await Account.WriteAsync(async session =>
            {
                updated = await session.SetNoteTableCellAsync(table.AttachmentId, (uint)row, (uint)column, value);
            }, queued: false, refreshLibrary: false);
            if (!saved)
                return false;
        }

        if (ReferenceEquals(liveDocument, note))
        {
            readerAttachments[tableId] = attachment with { Table = updated };
        }
        return true;
    }

    private void RefreshReaderDocument(NoteDocument note)
    {
        ClearMixedBodies();
        CanEditMixedBody = SelectedNote is { IsTrashed: false, IsLocked: false } && NoteFormattedDraft.IsSafeSource(note);
        bool useNativeBlocks = CanEditMixedBody || note.Spans.Any(span => span.Style == 4)
            || readerAttachments.Values.Any(attachment => attachment.Table is not null
                || attachment.Info is { Kind: not "table" and not "inline" });
        var document = NoteReaderDocument.Create(note, readerAttachments,
            Text("ReaderAttachmentUnavailable"), useNativeBlocks, isDarkTheme: IsDarkTheme);
        NativeReaderDocument = useNativeBlocks ? document : null;
        ReaderDocument = useNativeBlocks ? null : document;
        OnPropertyChanged(nameof(CanToggleChecklist));
        OnPropertyChanged(nameof(CanEditChecklists));
    }
}
