using Floud.Notes.Library;
using Skykeep.Sdk;

namespace Floud.Notes;

public sealed partial class NotesWorkspaceViewModel
{
    public bool CanToggleChecklist => CanBrowse
        && SelectedNote is { IsTrashed: false, IsLocked: false }
        && liveDocument is { Locked: false, SdkEditable: true };

    public bool CanAttachFile => CanBrowse && !IsPreview && !IsComposing
        && SelectedNote is { IsTrashed: false, IsLocked: false }
        && liveDocument is { Locked: false, SdkEditable: true };

    public bool CanRemoveAttachment => CanAttachFile;

    public bool CanExportMarkdown => SelectedNote is not null && !IsComposing
        && (!SelectionIsLocked || IsSelectedNoteUnlocked);

    internal async Task<bool> ToggleChecklistAsync(uint offset, bool value)
    {
        if (!CanToggleChecklist || liveDocument is not { } note)
            return false;

        if (IsPreview || note.Id == DraftNoteId)
        {
            if (NoteFormattedDraft.ToggleChecklistState(note, offset, value) is not { } toggled)
                return false;
            var updatePreview = note with { Text = toggled.Text, Spans = toggled.Spans };
            if (note.Id != DraftNoteId)
                previewDocuments[updatePreview.Id] = updatePreview;
            if (ReferenceEquals(liveDocument, note))
            {
                liveDocument = updatePreview;
                RefreshReaderDocument(updatePreview);
            }
            return true;
        }

        NoteDocument? update = null;
        bool saved = await Account.WriteAsync(async session =>
        {
            update = await session.CheckNoteItemAsync(note, offset, value);
            if (NoteReaderDocument.ChecklistState(update, offset) != value)
                throw new InvalidOperationException("iCloud did not confirm the requested checklist state.");
        }, queued: false, refreshLibrary: false);
        if (update is not null && ReferenceEquals(liveDocument, note))
        {
            liveDocument = update;
            RefreshReaderDocument(update);
        }
        return saved;
    }

    internal async Task<bool> AttachFileAsync(string filePath)
    {
        if (!await SaveBodyAsync() || !CanAttachFile || liveDocument is not { } note)
            return false;

        bool added = await Account.WriteAsync(async session =>
        {
            await session.AddNoteAttachmentAsync(note, filePath, (uint)note.Text.Length);
        }, queued: false, refreshLibrary: false);
        if (added)
            await ReloadSelectedNoteAsync();
        return added;
    }

    internal async Task<bool> RemoveAttachmentAsync(string attachmentId)
    {
        if (!await SaveBodyAsync() || !CanRemoveAttachment || liveDocument is not { } note)
            return false;

        bool removed = await Account.WriteAsync(async session =>
        {
            await session.RemoveNoteAttachmentAsync(note, attachmentId);
        }, queued: true, refreshLibrary: false);
        if (removed)
            await ReloadSelectedNoteAsync();
        return removed;
    }

    internal async Task<string?> ExportMarkdownAsync(NoteEntry? target = null)
    {
        NoteEntry? note = target ?? SelectedNote;
        if (note is null)
            return null;

        if (!IsPreview && !note.IsLocked)
            return await Account.ReadAsync(session => session.ExportNoteMarkdownAsync(note.Id));

        if (SelectedNote?.Id == note.Id && liveDocument is { } document)
            return NoteReaderDocument.ToMarkdown(document);

        if (IsPreview && previewDocuments.TryGetValue(note.Id, out var previewDoc))
            return NoteReaderDocument.ToMarkdown(previewDoc);

        return note.IsLocked ? null : note.Body;
    }

    internal Task<byte[]?> ReadAttachmentFileAsync(ReaderAttachment attachment) =>
        !IsPreview && attachment.Info is { } info
            ? Account.ReadAsync(session => session.NoteAttachmentBytesAsync(info.Id, NoteAttachmentPart.File))
            : Task.FromResult<byte[]?>(null);

    private string AttachmentLabel(NoteAttachment? info)
    {
        if (info is null)
            return Text("ReaderAttachmentUnavailable");
        if (info.Kind == "table")
            return Text("ReaderTableUnavailable");
        if (!string.IsNullOrWhiteSpace(info.Title))
            return info.Title;
        if (info.Kind == "link" && !string.IsNullOrWhiteSpace(info.Url))
            return Uri.TryCreate(info.Url, UriKind.Absolute, out Uri? uri) ? uri.Host : info.Url;
        if (!info.Name.StartsWith("attachment-", StringComparison.OrdinalIgnoreCase))
            return info.Name;

        return Text(info.Kind switch
        {
            "drawing" => "ReaderDrawing",
            "image" => "ReaderPhoto",
            "audio" => "ReaderRecording",
            "video" => "ReaderVideo",
            "link" => "ReaderLink",
            _ => "ReaderFile"
        });
    }
}
