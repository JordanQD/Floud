using Skykeep.Sdk;
using System.Text;
using Windows.UI.Text;
using WinUIRichEditor.Documents;

namespace Floud.Notes.Library;

internal sealed record FormattedNoteText(string Text, NoteSpan[] Spans);

internal static class NoteFormattedDraft
{
    public static bool CanEdit(NoteDocument? note)
    {
        if (note is not { Locked: false, SdkEditable: true }
            || note.Text.Contains('\r') || note.Text.Contains('\uFFFC'))
            return false;

        uint offset = 0;
        foreach (NoteSpan span in note.Spans)
        {
            if (span is not { Style: null or 0 or 1 or 2 or 100 or 101 or 102 or 103, Indent: <= 8,
                AttachmentId: null, Emphasis: null or (>= 1 and <= 5), ListStart: null }
                || (span.Style != 103 && span.Checked is not null)
                || span.StartUtf16 != offset || span.LengthUtf16 == 0
                || (ulong)offset + span.LengthUtf16 > (ulong)note.Text.Length
                || span.Link is not null && !NoteReaderDocument.IsSupportedLink(span.Link))
                return false;
            offset += span.LengthUtf16;
            if (offset < note.Text.Length && char.IsLowSurrogate(note.Text[(int)offset]))
                return false;
        }
        return note.Spans.Count == 0 || offset == note.Text.Length;
    }

    public static bool CanEditParagraph(NoteDocument note, ReaderParagraph paragraph)
    {
        if (paragraph.SourceLength < 0 || paragraph.Monospaced)
            return false;

        int start = paragraph.SourceStart;
        int end = start + paragraph.SourceLength;
        if (end < note.Text.Length && note.Text[end] == '\n')
            end++;
        return CanEdit(note with
        {
            Text = note.Text[start..end],
            Spans = SliceSpans(note.Spans, start, end, 0).ToArray()
        });
    }

    public static FormattedNoteText? ToggleChecklistState(NoteDocument note, uint offset, bool value)
    {
        if (!IsSafeSource(note) || offset >= note.Text.Length)
            return null;

        int start = (int)offset;
        int newline = note.Text.IndexOf('\n', start);
        int end = newline >= 0 ? newline + 1 : note.Text.Length;
        if (start >= end)
            return null;

        NoteSpan[] spans = SliceSpans(note.Spans, 0, start, 0)
            .Concat(SliceSpans(note.Spans, start, end, start)
                .Select(span => span.Style == 103 ? span with { Checked = value } : span))
            .Concat(SliceSpans(note.Spans, end, note.Text.Length, end))
            .ToArray();
        return new FormattedNoteText(note.Text, spans);
    }

    public static FormattedNoteText? ReplaceParagraph(NoteDocument note, ReaderParagraph paragraph,
        FormattedNoteText replacement)
    {
        if (!IsSafeSource(note) || paragraph.SourceStart < 0
            || paragraph.SourceLength < 0 || paragraph.SourceLength > note.Text.Length - paragraph.SourceStart)
            return null;

        int start = paragraph.SourceStart;
        int end = start + paragraph.SourceLength;
        string text = string.Concat(note.Text.AsSpan(0, start), replacement.Text,
            note.Text.AsSpan(end));
        NoteSpan[] spans = SliceSpans(note.Spans, 0, start, 0)
            .Concat(replacement.Spans.Select(span => span with { StartUtf16 = span.StartUtf16 + (uint)start }))
            .Concat(SliceSpans(note.Spans, end, note.Text.Length, start + replacement.Text.Length))
            .ToArray();
        return new FormattedNoteText(text, spans);
    }

    // Mixed notes are patched only when the original spans form a complete UTF-16 partition.
    public static bool IsSafeSource(NoteDocument note)
    {
        if (note.Locked || !note.SdkEditable || note.Text.Contains('\r') || note.Spans.Count == 0)
            return false;

        uint offset = 0;
        foreach (NoteSpan span in note.Spans)
        {
            if (span.StartUtf16 != offset || span.LengthUtf16 == 0
                || (ulong)offset + span.LengthUtf16 > (ulong)note.Text.Length)
                return false;
            offset += span.LengthUtf16;
            if (offset < note.Text.Length && char.IsLowSurrogate(note.Text[(int)offset]))
                return false;
        }
        return offset == note.Text.Length;
    }

    private static IEnumerable<NoteSpan> SliceSpans(IReadOnlyList<NoteSpan> spans, int start, int end, int destination)
    {
        int low = 0;
        int high = spans.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            var span = spans[middle];
            if (span.StartUtf16 + span.LengthUtf16 <= start)
                low = middle + 1;
            else
                high = middle;
        }
        for (int i = low; i < spans.Count && spans[i].StartUtf16 < end; i++)
        {
            var span = spans[i];
            int left = Math.Max(start, (int)span.StartUtf16);
            int right = Math.Min(end, (int)(span.StartUtf16 + span.LengthUtf16));
            if (left < right)
                yield return span with { StartUtf16 = (uint)(destination + left - start), LengthUtf16 = (uint)(right - left) };
        }
    }

    public static FormattedNoteText? Encode(FlowDocument document)
    {
        var text = new StringBuilder();
        var spans = new List<NoteSpan>();
        for (int i = 0; i < document.Blocks.Count; i++)
        {
            if (document.Blocks[i] is not Paragraph
                { HeadingLevel: >= 0 and <= 3, Background: null,
                    TextAlignment: Microsoft.UI.Xaml.TextAlignment.Left } paragraph)
                return null;

            var settings = ParagraphSettings(paragraph);
            if (settings is not { } format)
                return null;

            foreach (Inline inline in paragraph.Inlines)
            {
                if (inline is not Run { Background: null } run
                    || !NoteEmphasisPalette.TryToEmphasis(run.Foreground, out uint? emphasis)
                    || run.FontWeight.Weight is not (400 or 700)
                    || run.FontStyle is not (FontStyle.Normal or FontStyle.Italic)
                    || run.NavigateUri is not null && !NoteReaderDocument.IsSupportedLink(run.NavigateUri))
                    return null;

                if (run.Text is { Length: > 0 } value)
                {
                    if (value.Contains('\r') || value.Contains('\uFFFC'))
                        return null;
                    Append(value, run, emphasis, format);
                }
            }
            // Notes stores the paragraph attributes on the newline and on its text runs.
            if (i < document.Blocks.Count - 1)
                Append("\n", null, null, format);
        }
        return new FormattedNoteText(text.ToString(), spans.ToArray());

        void Append(string value, Run? run, uint? emphasis, (uint? Style, uint Indent, bool Quote, bool? Checked) format)
        {
            bool bold = format.Style is 0 or 1 or 2 ? false : run?.FontWeight.Weight == 700;
            spans.Add(new NoteSpan((uint)text.Length, (uint)value.Length, format.Style, format.Indent, format.Checked,
                bold, run?.FontStyle == FontStyle.Italic,
                run?.TextDecorations.HasFlag(TextDecorationFlags.Underline) == true,
                run?.TextDecorations.HasFlag(TextDecorationFlags.Strikethrough) == true,
                run?.NavigateUri, null, format.Quote, emphasis));
            text.Append(value);
        }
    }

    private static (uint? Style, uint Indent, bool Quote, bool? Checked)? ParagraphSettings(Paragraph paragraph)
    {
        if (paragraph.Indent < 0 || double.IsNaN(paragraph.Indent) || double.IsInfinity(paragraph.Indent))
            return null;

        int indentSteps = (int)Math.Round(paragraph.Indent / NoteReaderDocument.IndentStepDips);
        if (paragraph.IsListItem)
        {
            if (paragraph.HeadingLevel != 0 || paragraph.ListLevel < 0)
                return null;
            int depth = Math.Clamp(paragraph.ListLevel + indentSteps, 0, 8);
            uint? style = (paragraph.ListType, paragraph.ListMarker) switch
            {
                (ListKind.Bullet, ListMarkerStyle.Default or ListMarkerStyle.Disc) => 100u,
                (ListKind.Bullet, ListMarkerStyle.Dash) => 101u,
                (ListKind.Ordered, ListMarkerStyle.Default or ListMarkerStyle.Decimal) => 102u,
                (ListKind.Checklist, _) => 103u,
                _ => null,
            };
            bool? isChecked = paragraph.ListType == ListKind.Checklist ? paragraph.IsChecked : null;
            return style is null ? null : (style, (uint)depth, paragraph.IsQuote, isChecked);
        }

        if (indentSteps > 8)
            indentSteps = 8;

        uint? heading = paragraph.HeadingLevel == 0 ? null : (uint)(paragraph.HeadingLevel - 1);
        return (heading, (uint)indentSteps, paragraph.IsQuote, null);
    }
}
