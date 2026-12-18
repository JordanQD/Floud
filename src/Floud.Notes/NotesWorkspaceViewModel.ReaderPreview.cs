using Floud.Notes.Library;
using Skykeep.Sdk;
using System.Text;

namespace Floud.Notes;

public sealed partial class NotesWorkspaceViewModel
{
    private const string RichPreviewId = "rich-table-preview";
    private const string RichFormatPreviewId = "rich-format-preview";
    private readonly Dictionary<string, NoteDocument> previewDocuments = new(StringComparer.Ordinal);
    private NoteTable? previewEditedTable;

    private void ShowEditablePreview(NoteEntry note)
    {
        if (!previewDocuments.TryGetValue(note.Id, out liveDocument))
            liveDocument = note.Id == RichFormatPreviewId ? CreateFormattedPreview(note)
                : new NoteDocument(note.Id, note.FolderId, note.Title, note.Body, [], note.IsPinned, false, true, null);

        if (!note.IsTrashed && NoteFormattedDraft.CanEdit(liveDocument))
            ShowEditableBody(liveDocument);
        else if (liveDocument.Spans.Count > 0)
            RefreshReaderDocument(liveDocument);
    }

    private NoteDocument CreateFormattedPreview(NoteEntry note)
    {
        string heading = note.Title + "\n";
        string bold = Text("ReaderPreviewBold");
        string italic = Text("ReaderPreviewItalic") + " 🙂";
        string accent = Text("ReaderPreviewAccent");
        const string linkText = "https://www.icloud.com/notes";
        var spans = new[]
        {
            new NoteSpan(0, (uint)heading.Length, 0, 0, null, false, false, false, false, null, null, false, null),
            new NoteSpan((uint)heading.Length, (uint)bold.Length, null, 0, null, true, false, false, false, null, null, false, null),
            new NoteSpan((uint)(heading.Length + bold.Length), 1, null, 0, null, false, false, false, false, null, null, false, null),
            new NoteSpan((uint)(heading.Length + bold.Length + 1), (uint)italic.Length, null, 0, null, false, true, false, false, null, null, false, 1),
            new NoteSpan((uint)(heading.Length + bold.Length + 1 + italic.Length), 1, null, 0, null, false, false, false, false, null, null, false, null),
            new NoteSpan((uint)(heading.Length + bold.Length + 1 + italic.Length + 1), (uint)accent.Length, null, 0, null, false, false, false, false, null, null, true, 5),
            new NoteSpan((uint)(heading.Length + bold.Length + 1 + italic.Length + 1 + accent.Length), 1, null, 0, null, false, false, false, false, null, null, false, null),
            new NoteSpan((uint)(heading.Length + bold.Length + 1 + italic.Length + 1 + accent.Length + 1), (uint)linkText.Length, null, 0, null, false, false, true, false, linkText, null, false, null)
        };
        return new NoteDocument(note.Id, note.FolderId, note.Title,
            heading + bold + "\n" + italic + "\n" + accent + "\n" + linkText, spans, note.IsPinned, false, true, null);
    }

    private void ShowRichPreview(NoteEntry note)
    {
        const string attachmentId = "preview-table";
        var body = new StringBuilder();
        var spans = new List<NoteSpan>();

        void Add(string text, uint? style = null, bool bold = false, bool italic = false, string? attachment = null)
        {
            spans.Add(new NoteSpan((uint)body.Length, (uint)text.Length, style, 0, null,
                bold, italic, false, false, null, attachment, false, null));
            body.Append(text);
        }

        Add(note.Title + "\n", style: 0);
        Add(Text("ReaderPreviewHeading") + "\n", style: 1);
        Add(Text("ReaderPreviewBold"), bold: true);
        Add(" ");
        Add(Text("ReaderPreviewItalic") + " 🙂\n", italic: true);
        Add("\uFFFC", attachment: attachmentId);
        Add("\n");
        Add(Text("ReaderPreviewFooter") + "\n", style: 100);

        liveDocument = previewDocuments.GetValueOrDefault(note.Id)
            ?? new NoteDocument(note.Id, note.FolderId, note.Title, body.ToString(), spans,
                note.IsPinned, false, true, null);
        string[][] rows =
        [
            [Text("ReaderPreviewColItem"), Text("ReaderPreviewColStatus")],
            [Text("ReaderPreviewRowFirst"), Text("ReaderPreviewRowFirstStatus")],
            [Text("ReaderPreviewRowSecond"), Text("ReaderPreviewRowSecondStatus")]
        ];
        NoteTable table = previewEditedTable ?? new(attachmentId, rows);
        readerAttachments = new Dictionary<string, ReaderAttachment>
        {
            [attachmentId] = new ReaderAttachment(Text("ReaderTableUnavailable"), table)
        };
        RefreshReaderDocument(liveDocument);
    }
}
