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
        bool isZh = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        var body = new StringBuilder();
        var spans = new List<NoteSpan>();

        void Add(string text, uint? style = null, bool? checklistDone = null,
            bool bold = false, bool italic = false, bool underline = false,
            string? link = null, bool highlight = false, uint? color = null)
        {
            spans.Add(new NoteSpan((uint)body.Length, (uint)text.Length, style, 0, checklistDone,
                bold, italic, underline, false, link, null, highlight, color));
            body.Append(text);
        }

        Add(note.Title + "\n", style: 0);
        Add(isZh ? "Floud 为 Windows 11 带来原生的 " : "Floud brings native ", bold: false);
        Add("Fluent Design", bold: true);
        Add(isZh ? " 写作体验，支持实时双向同步至 Apple iCloud。\n\n" : " writing to Windows 11 with seamless iCloud sync.\n\n");

        Add(isZh ? "发版前核对清单\n" : "Release Checklist\n", style: 1);
        Add(isZh ? "三栏 Mica 材质与深浅色主题自适应\n" : "Three-pane Mica layout with adaptive light & dark themes\n", style: 103, checklistDone: true);
        Add(isZh ? "原生交互式复选框清单与富文本格式栏\n" : "Native interactive checklists & rich formatting toolbar\n", style: 103, checklistDone: true);
        Add(isZh ? "整理公开预览版界面截图与更新日志\n" : "Capture public preview screenshots & release notes\n", style: 103, checklistDone: false);
        Add(isZh ? "在 GitHub Actions 接入 ARM64 自动打包\n" : "Enable automated ARM64 packaging on GitHub Actions\n", style: 103, checklistDone: false);
        Add("\n");

        Add(isZh ? "设计原则\n" : "Design Notes\n", style: 1);
        Add(isZh ? "克制的排版层级" : "Restrained typography", bold: true);
        Add(isZh ? " 与 " : " paired with ");
        Add(isZh ? "轻盈流畅的过渡动效" : "fluid motion", italic: true, color: 1);
        Add(isZh ? "，让注意力始终停留在内容本身。" : " keeps the focus firmly on your ideas.");
        Add(isZh ? " 支持高亮标记" : " Highlight key phrases", highlight: true, color: 5);
        Add("\n\n");
        const string linkText = "https://github.com/JordanQD/Floud";
        Add(linkText + "\n", underline: true, link: linkText);
        Add(isZh ? "#设计 #效率" : "#design #workflow");

        return new NoteDocument(note.Id, note.FolderId, note.Title, body.ToString(), spans, note.IsPinned, false, true, null);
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
