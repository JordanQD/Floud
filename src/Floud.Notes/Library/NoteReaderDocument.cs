using Skykeep.Sdk;
using Windows.UI.Text;
using WinUIRichEditor.Documents;

namespace Floud.Notes.Library;

internal sealed record ReaderAttachment(string Label, NoteTable? Table,
    NoteAttachment? Info = null, byte[]? Preview = null);

internal sealed class ReaderParagraph : Paragraph
{
    public int SourceStart { get; set; } = -1;
    public int SourceLength { get; set; } = -1;
    public uint? ChecklistOffset => IsChecklist ? (uint)SourceStart : null;
    public bool IsChecklist { get; init; }
    public bool Checked { get; init; }
    public uint ChecklistIndent { get; init; }
    public bool Monospaced { get; init; }
    public uint? ListStart { get; init; }
}

internal sealed class ReaderTableBlock(NoteTable table) : Block
{
    public NoteTable Table { get; } = table;
    public override TextElement Clone() => new ReaderTableBlock(Table);
}

internal sealed class ReaderFileBlock(ReaderAttachment attachment) : Block
{
    public ReaderAttachment Attachment { get; } = attachment;
    public override TextElement Clone() => new ReaderFileBlock(Attachment);
}

internal static class NoteReaderDocument
{
    internal const int IndentStepDips = 20;

    public static FlowDocument Create(NoteDocument note, IReadOnlyDictionary<string, ReaderAttachment> attachments,
        string unavailableAttachment, bool useNativeBlocks = false, bool isDarkTheme = false)
    {
        string text = note.Text;
        var spans = note.Spans.Where(span => span.LengthUtf16 > 0
                && (ulong)span.StartUtf16 + span.LengthUtf16 <= (ulong)text.Length
                && IsBoundary(text, (int)span.StartUtf16)
                && IsBoundary(text, (int)(span.StartUtf16 + span.LengthUtf16)))
            .OrderBy(span => span.StartUtf16).ToArray();
        var document = new FlowDocument();
        int spanIndex = 0;
        for (int lineStart = 0; lineStart <= text.Length;)
        {
            int newline = text.IndexOf('\n', lineStart);
            int lineEnd = newline < 0 ? text.Length : newline;
            int contentEnd = lineEnd > lineStart && text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
            int styleOffset = newline >= 0 ? newline : Math.Max(lineStart, contentEnd - 1);
            var lineStyle = FindAt(spans, styleOffset, spanIndex);
            var paragraph = NewParagraph(lineStyle, lineStart, useNativeBlocks);
            bool hasBlock = false;
            for (int offset = lineStart; offset < contentEnd;)
            {
                while (spanIndex < spans.Length && End(spans[spanIndex]) <= offset)
                    spanIndex++;

                NoteSpan? candidate = spanIndex < spans.Length ? spans[spanIndex] : null;
                NoteSpan? format = candidate is not null && candidate.StartUtf16 <= offset ? candidate : null;
                int next = Math.Min(contentEnd, format is not null ? End(format)
                    : candidate is not null ? (int)candidate.StartUtf16 : contentEnd);
                string value = text[offset..next];
                if (format?.AttachmentId is { } id && value == "\uFFFC")
                {
                    attachments.TryGetValue(id, out var attachment);
                    Block? block = attachment?.Table is { } table
                        ? useNativeBlocks ? new ReaderTableBlock(table) : ToTable(table)
                        : useNativeBlocks && attachment?.Info is { Kind: not "table" and not "inline" }
                            ? new ReaderFileBlock(attachment) : null;
                    if (block is not null)
                    {
                        if (paragraph.Inlines.Count > 0)
                            document.Blocks.Add(paragraph);
                        document.Blocks.Add(block);
                        paragraph = NewParagraph(lineStyle, lineStart, useNativeBlocks);
                        hasBlock = true;
                    }
                    else
                    {
                        var run = ToRun(attachment?.Label ?? unavailableAttachment, null, lineStyle, isDarkTheme);
                        if (attachment?.Info is { Kind: "inline" })
                            run.Foreground = NoteEmphasisPalette.ToColor(5, isDarkTheme);
                        paragraph.Inlines.Add(run);
                    }
                }
                else
                {
                    paragraph.Inlines.Add(ToRun(value.Replace("\uFFFC", unavailableAttachment), format, lineStyle, isDarkTheme));
                }
                offset = next;
            }

            if (paragraph.Inlines.Count > 0 || !hasBlock)
            {
                if (paragraph.Inlines.Count == 0 && !hasBlock && lineStyle?.Style is 0 or 1 or 2)
                    paragraph.Inlines.Add(ToRun(string.Empty, null, lineStyle, isDarkTheme));
                if (paragraph is ReaderParagraph row && !hasBlock
                    && !text.AsSpan(lineStart, contentEnd - lineStart).Contains('\uFFFC'))
                    row.SourceLength = contentEnd - lineStart;
                document.Blocks.Add(paragraph);
            }
            lineStart = lineEnd + 1;
        }
        return document;
    }

    public static string ToMarkdown(NoteDocument note)
    {
        string text = note.Text;
        var spans = note.Spans.Where(span => span.LengthUtf16 > 0
                && (ulong)span.StartUtf16 + span.LengthUtf16 <= (ulong)text.Length
                && IsBoundary(text, (int)span.StartUtf16)
                && IsBoundary(text, (int)(span.StartUtf16 + span.LengthUtf16)))
            .OrderBy(span => span.StartUtf16).ToArray();
        var output = new System.Text.StringBuilder();
        int spanIndex = 0;
        int numbered = 0;
        for (int lineStart = 0; lineStart <= text.Length;)
        {
            int newline = text.IndexOf('\n', lineStart);
            int lineEnd = newline < 0 ? text.Length : newline;
            int contentEnd = lineEnd > lineStart && text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
            int styleOffset = newline >= 0 ? newline : Math.Max(lineStart, contentEnd - 1);
            var lineStyle = FindAt(spans, styleOffset, spanIndex);
            string indent = new(' ', (int)Math.Min(8u, lineStyle?.Indent ?? 0) * 2);
            if (lineStyle?.Quote == true)
                output.Append("> ");
            if (lineStyle?.Style == 102)
            {
                numbered = lineStyle.ListStart is uint start ? (int)start : numbered + 1;
                output.Append(indent).Append(numbered).Append(". ");
            }
            else
            {
                numbered = 0;
                output.Append(lineStyle?.Style switch
                {
                    0 => "# ",
                    1 => "## ",
                    2 => "### ",
                    100 or 101 => indent + "- ",
                    103 => indent + (lineStyle.Checked == true ? "- [x] " : "- [ ] "),
                    _ => indent
                });
            }

            if (lineStyle?.Style == 4)
                output.Append('`');

            for (int offset = lineStart; offset < contentEnd;)
            {
                while (spanIndex < spans.Length && End(spans[spanIndex]) <= offset)
                    spanIndex++;
                NoteSpan? candidate = spanIndex < spans.Length ? spans[spanIndex] : null;
                NoteSpan? format = candidate is not null && candidate.StartUtf16 <= offset ? candidate : null;
                int next = Math.Min(contentEnd, format is not null ? End(format)
                    : candidate is not null ? (int)candidate.StartUtf16 : contentEnd);
                string value = text[offset..next].Replace("\uFFFC", string.Empty);
                if (value.Length > 0)
                {
                    if (format?.Bold == true) output.Append("**");
                    if (format?.Italic == true) output.Append('*');
                    if (format?.Strike == true) output.Append("~~");
                    if (IsSupportedLink(format?.Link))
                        output.Append('[').Append(value).Append("](").Append(format!.Link).Append(')');
                    else
                        output.Append(value);
                    if (format?.Strike == true) output.Append("~~");
                    if (format?.Italic == true) output.Append('*');
                    if (format?.Bold == true) output.Append("**");
                }
                offset = next;
            }

            if (lineStyle?.Style == 4)
                output.Append('`');
            if (newline >= 0)
                output.AppendLine();
            lineStart = lineEnd + 1;
        }
        return output.ToString();
    }

    internal static bool? ChecklistState(NoteDocument note, uint lineStart)
    {
        if (lineStart >= note.Text.Length)
            return null;

        int newline = note.Text.IndexOf('\n', (int)lineStart);
        int offset = newline >= 0 ? newline : note.Text.Length - 1;
        var span = note.Spans.FirstOrDefault(item => item.StartUtf16 <= offset
            && (ulong)item.StartUtf16 + item.LengthUtf16 > (ulong)offset);
        return span?.Style == 103 ? span.Checked == true : null;
    }

    private static bool IsBoundary(string text, int offset) => offset == text.Length || !char.IsLowSurrogate(text[offset]);
    private static int End(NoteSpan span) => (int)(span.StartUtf16 + span.LengthUtf16);

    private static NoteSpan? FindAt(NoteSpan[] spans, int offset, int index)
    {
        for (int i = index; i < spans.Length && spans[i].StartUtf16 <= offset; i++)
            if (offset < End(spans[i]))
                return spans[i];
        return null;
    }

    private static Paragraph NewParagraph(NoteSpan? format, int lineStart, bool useNativeBlocks)
    {
        Paragraph paragraph = useNativeBlocks ? new ReaderParagraph
        {
            SourceStart = lineStart,
            IsChecklist = format?.Style == 103,
            Checked = format?.Checked == true,
            ChecklistIndent = Math.Min(8u, format?.Indent ?? 0),
            Monospaced = format?.Style == 4,
            ListStart = format?.ListStart
        } : new Paragraph();
        paragraph.MarginBottom = 5;
        paragraph.HeadingLevel = format?.Style switch { 0 => 1, 1 => 2, 2 => 3, _ => 0 };
        paragraph.IsQuote = format?.Quote == true;
        paragraph.ListType = format?.Style switch
        {
            100 or 101 => ListKind.Bullet,
            102 => ListKind.Ordered,
            103 => ListKind.Checklist,
            _ => ListKind.None
        };
        paragraph.ListMarker = format?.Style == 101 ? ListMarkerStyle.Dash : ListMarkerStyle.Default;
        paragraph.IsChecked = format?.Style == 103 && format.Checked == true;
        int depth = (int)Math.Min(8u, format?.Indent ?? 0);
        if (paragraph.IsListItem)
            paragraph.ListLevel = depth;
        else
            paragraph.Indent = depth * IndentStepDips;
        return paragraph;
    }

    private static Run ToRun(string value, NoteSpan? format, NoteSpan? paragraph, bool isDarkTheme)
    {
        string? link = format?.Link;
        bool isLink = IsSupportedLink(link);
        return new Run
        {
            Text = value,
            FontWeight = new FontWeight { Weight = (format?.Bold == true || paragraph?.Style is 0 or 1 or 2) ? (ushort)700 : (ushort)400 },
            FontStyle = format?.Italic == true ? FontStyle.Italic : FontStyle.Normal,
            FontFamily = paragraph?.Style == 4 ? "Consolas" : null,
            FontSize = paragraph?.Style switch { 0 => 20, 1 => 16, 2 => 14, _ => 11 },
            Foreground = NoteEmphasisPalette.ToColor(format?.Emphasis, isDarkTheme)
                ?? (isLink ? NoteEmphasisPalette.LinkColor : null),
            TextDecorations = (format?.Underline == true ? TextDecorationFlags.Underline : TextDecorationFlags.None)
                | (format?.Strike == true ? TextDecorationFlags.Strikethrough : TextDecorationFlags.None),
            NavigateUri = isLink ? link : null
        };
    }

    internal static bool IsSupportedLink(string? link) => Uri.TryCreate(link, UriKind.Absolute, out Uri? uri)
        && uri.Scheme is "http" or "https" or "mailto";

    private static TableBlock? ToTable(NoteTable table)
    {
        int columns = table.Rows.Count == 0 ? 0 : table.Rows.Max(row => row.Count);
        if (columns == 0)
            return null;

        var block = new TableBlock(table.Rows.Count, columns);
        for (int column = 0; column < columns; column++)
            block.ColumnWidths[column] = Math.Clamp(480d / columns, 100, 240);
        for (int row = 0; row < table.Rows.Count; row++)
        {
            for (int column = 0; column < table.Rows[row].Count; column++)
            {
                var cell = block.Cells[row][column];
                cell.Blocks.Clear();
                foreach (string line in table.Rows[row][column].ReplaceLineEndings("\n").Split('\n'))
                    cell.Blocks.Add(new Paragraph { MarginBottom = 0, Inlines = [new Run { Text = line, FontSize = 11 }] });
            }
        }
        return block;
    }
}
