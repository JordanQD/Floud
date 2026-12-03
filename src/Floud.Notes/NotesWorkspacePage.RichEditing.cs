using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Floud.Notes.Controls;
using Skykeep.Sdk;
using Floud.Notes.Library;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Core;
using WinUIRichEditor.Controls;
using Editor = WinUIRichEditor.Documents;

namespace Floud.Notes;

public sealed partial class NotesWorkspacePage
{
    private DispatcherQueueTimer bodySaveTimer = null!;
    private RichEditor? mixedEditor;
    private readonly Dictionary<TextBox, Func<Task<bool>>> tableEdits = [];
    private readonly SemaphoreSlim tableFlush = new(1);
    private bool isFormatDialogOpen;
    private bool syncingHeadingRuns;
    private RichEditor FormattingEditor => mixedEditor ?? BodyEditor;

    private void ConfigureBodyEditor()
    {
        FormattingToolbar.SetLabels(ViewModel.Text);
        FormattingToolbar.FormatRequested += ApplyFormat;
        FormattingToolbar.ActionRequested += HandleToolbarAction;
        bodySaveTimer = DispatcherQueue.CreateTimer();
        bodySaveTimer.Interval = TimeSpan.FromMilliseconds(900);
        bodySaveTimer.IsRepeating = false;
        bodySaveTimer.Tick += async (_, _) => await ViewModel.SaveBodyAsync();
        BodyEditor.TextChanged += (_, _) =>
        {
            ScheduleHeadingSync(BodyEditor);
            UpdateFormatButtons();
            ScheduleBodySave();
        };
        BodyEditor.SelectionChanged += (_, _) =>
        {
            SyncHeadingCaretSize(BodyEditor);
            UpdateFormatButtons();
        };
        BodyEditor.GotFocus += (_, _) => mixedEditor = null;
        // UI Automation's editable Value pattern can replace the document instance.
        BodyEditor.DocumentChanged += (_, _) =>
        {
            UpdateFormatButtons();
            if (BodyEditor.IsReadOnly || ReferenceEquals(BodyEditor.Document, ViewModel.ReaderDocument))
                return;
            ViewModel.ReplaceEditableBody(BodyEditor.Document);
            ScheduleBodySave();
        };
    }

    private void UpdateFormatButtons() =>
        FormattingToolbar.UpdateFormat(FormattingEditor.GetCaretFormat());

    private void ScheduleBodySave()
    {
        if (FormattingEditor.Document is not { } document || FormattingEditor.IsReadOnly)
            return;

        ViewModel.BodyChanged(document);
        ViewModel.Account.DeferAutoSync();
        bodySaveTimer.Stop();
        bodySaveTimer.Start();
    }

    private async void BodyEditor_LostFocus(object sender, RoutedEventArgs args)
    {
        await Task.Yield();
        if (XamlRoot is not { } root || isFormatDialogOpen)
            return;
        var focused = FocusManager.GetFocusedElement(root);
        if (!FormattingToolbar.OwnsFocus(focused))
            await ViewModel.SaveBodyAsync();
    }

    internal async Task<bool> SaveBeforeCloseAsync()
    {
        if (await FlushEditorAsync(deleteIfEmpty: true))
            return true;

        var dialog = CreateDialog("UnsavedBodyCloseTitle", "DiscardAndClose",
            ViewModel.HasRichDraftError ? ViewModel.RichDraftError : ViewModel.Text("TableCellSaveFailed"));
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void BodyEditor_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.K && IsCtrlDown() && ViewModel.CanFormatBody)
        {
            args.Handled = true;
            await EditHyperlinkDialogAsync(FormattingEditor);
            return;
        }

        if (args.Key == Windows.System.VirtualKey.Escape && ViewModel.IsComposing
            && await ViewModel.FinishBodyEditAsync())
        {
            showCompactDetail = false;
            UpdateLayoutForWidth();
            NotesList.Focus(FocusState.Programmatic);
        }
    }

    private static bool IsCtrlDown() =>
        InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);

    private async void RetryBodySave_Click(object sender, RoutedEventArgs args) =>
        await ViewModel.SaveBodyAsync(forceRefreshBase: true);

    private async void HandleToolbarAction(NoteToolbarAction action)
    {
        if (action == NoteToolbarAction.AttachFile)
            await AttachFileAsync();
        else if (action == NoteToolbarAction.ExportMarkdown)
            await ExportMarkdownAsync();
    }

    private async void ApplyFormat(NoteFormat format)
    {
        var editor = FormattingEditor;
        if (editor.IsReadOnly)
            return;

        if (format == NoteFormat.EditLink)
        {
            await EditHyperlinkDialogAsync(editor);
            return;
        }

        bool isDark = ActualTheme == ElementTheme.Dark;
        var caret = editor.GetCaretFormat();
        bool wasHeading = caret.Heading is >= 1 and <= 3;
        switch (format)
        {
            case NoteFormat.Bold:
                editor.ToggleBold();
                break;
            case NoteFormat.Italic:
                editor.ToggleItalic();
                break;
            case NoteFormat.Underline:
                editor.ToggleUnderline();
                break;
            case NoteFormat.Strike:
                editor.ToggleStrikethrough();
                break;
            case NoteFormat.Quote:
                editor.ToggleQuote();
                break;
            case NoteFormat.StyleTitle:
                editor.RemoveList();
                editor.SetHeading(1);
                editor.SetFontSize(20);
                break;
            case NoteFormat.StyleHeading:
                editor.RemoveList();
                editor.SetHeading(2);
                editor.SetFontSize(16);
                break;
            case NoteFormat.StyleSubheading:
                editor.RemoveList();
                editor.SetHeading(3);
                editor.SetFontSize(14);
                break;
            case NoteFormat.StyleBody:
                editor.RemoveList();
                editor.SetHeading(0);
                editor.SetFontSize(11);
                if (wasHeading && editor.GetCaretFormat().Bold)
                    editor.ToggleBold();
                break;
            case NoteFormat.StyleBulletList:
                if (caret.List == Editor.ListKind.Bullet && caret.ListMarker != Editor.ListMarkerStyle.Dash)
                {
                    editor.RemoveList();
                }
                else
                {
                    editor.SetHeading(0);
                    editor.SetFontSize(11);
                    if (wasHeading && editor.GetCaretFormat().Bold)
                        editor.ToggleBold();
                    editor.RemoveList();
                    editor.ToggleBullet();
                }
                break;
            case NoteFormat.StyleDashList:
                if (caret.List == Editor.ListKind.Bullet && caret.ListMarker == Editor.ListMarkerStyle.Dash)
                {
                    editor.RemoveList();
                }
                else
                {
                    editor.SetHeading(0);
                    editor.SetFontSize(11);
                    if (wasHeading && editor.GetCaretFormat().Bold)
                        editor.ToggleBold();
                    editor.SetListStyle(Editor.ListMarkerStyle.Dash);
                }
                break;
            case NoteFormat.StyleNumberedList:
                if (caret.List == Editor.ListKind.Ordered)
                {
                    editor.RemoveList();
                }
                else
                {
                    editor.SetHeading(0);
                    editor.SetFontSize(11);
                    if (wasHeading && editor.GetCaretFormat().Bold)
                        editor.ToggleBold();
                    editor.RemoveList();
                    editor.ToggleNumbering();
                }
                break;
            case NoteFormat.ColorDefault:
                editor.SetForeground(null);
                break;
            case NoteFormat.ColorPurple:
                editor.SetForeground(NoteEmphasisPalette.ToColor(1, isDark));
                break;
            case NoteFormat.ColorPink:
                editor.SetForeground(NoteEmphasisPalette.ToColor(2, isDark));
                break;
            case NoteFormat.ColorOrange:
                editor.SetForeground(NoteEmphasisPalette.ToColor(3, isDark));
                break;
            case NoteFormat.ColorMint:
                editor.SetForeground(NoteEmphasisPalette.ToColor(4, isDark));
                break;
            case NoteFormat.ColorBlue:
                editor.SetForeground(NoteEmphasisPalette.ToColor(5, isDark));
                break;
            case NoteFormat.IndentIncrease:
                editor.Indent(16);
                break;
            case NoteFormat.IndentDecrease:
                editor.Indent(-16);
                break;
            case NoteFormat.ClearFormatting:
                editor.ClearFormatting();
                break;
        }
        SyncHeadingRunSizes(editor);
        UpdateFormatButtons();
        editor.Focus(FocusState.Programmatic);
    }

    private void ScheduleHeadingSync(RichEditor editor)
    {
        if (syncingHeadingRuns || editor.IsReadOnly)
            return;

        DispatcherQueue.TryEnqueue(() =>
        {
            SyncHeadingRunSizes(editor);
            SyncHeadingCaretSize(editor);
            UpdateFormatButtons();
        });
    }

    private void SyncHeadingCaretSize(RichEditor editor)
    {
        if (syncingHeadingRuns || editor.IsReadOnly)
            return;

        var caret = editor.GetCaretFormat();
        if (caret.Heading is not (>= 1 and <= 3))
            return;

        double expectedSize = HeadingFontSize(caret.Heading);
        bool needSize = Math.Abs(caret.FontSize - expectedSize) > 0.1;
        bool needBold = !caret.Bold;
        if (!needSize && !needBold)
            return;

        syncingHeadingRuns = true;
        try
        {
            if (needSize)
                editor.SetFontSize(expectedSize);
            if (needBold)
                editor.ToggleBold();
        }
        finally
        {
            syncingHeadingRuns = false;
        }
    }

    private void SyncHeadingRunSizes(RichEditor editor)
    {
        if (syncingHeadingRuns || editor.IsReadOnly || editor.Document is not { } document)
            return;

        bool changed = false;
        foreach (Editor.Paragraph paragraph in document.Blocks.OfType<Editor.Paragraph>())
        {
            double expectedSize = HeadingFontSize(paragraph.HeadingLevel);
            bool isHeading = paragraph.HeadingLevel is >= 1 and <= 3;
            double expectedSpacing = isHeading ? 1.2 : 0;
            if (Math.Abs(paragraph.LineSpacing - expectedSpacing) > 0.01)
            {
                paragraph.LineSpacing = expectedSpacing;
                changed = true;
            }
            foreach (Editor.Run run in paragraph.Inlines.OfType<Editor.Run>())
            {
                if (Math.Abs(run.FontSize - expectedSize) > 0.1)
                {
                    run.FontSize = expectedSize;
                    changed = true;
                }
                if (isHeading && run.FontWeight.Weight != 700)
                {
                    run.FontWeight = new Windows.UI.Text.FontWeight { Weight = 700 };
                    changed = true;
                }
            }
        }

        if (!changed)
            return;

        syncingHeadingRuns = true;
        try
        {
            editor.NotifyDocumentChanged();
        }
        finally
        {
            syncingHeadingRuns = false;
        }
    }

    private static double HeadingFontSize(int headingLevel) => headingLevel switch
    {
        1 => 20,
        2 => 16,
        3 => 14,
        _ => 11,
    };

    private async Task EditHyperlinkDialogAsync(RichEditor editor)
    {
        string? existing = editor.CurrentLinkUri();
        string initial = existing ?? await TryGetClipboardUrlAsync() ?? string.Empty;

        var input = new TextBox
        {
            Header = ViewModel.Text("LinkUrlLabel"),
            PlaceholderText = "https://example.com",
            Text = initial,
        };
        AutomationProperties.SetAutomationId(input, "LinkUrlInput");
        var hint = new TextBlock
        {
            Text = ViewModel.Text("LinkUrlInvalid"),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Visibility = Visibility.Collapsed,
        };
        var content = new StackPanel { Spacing = 8, Children = { input, hint } };

        var dialog = CreateDialog("FormatLinkText", "SaveText", content);
        if (!string.IsNullOrEmpty(existing))
            dialog.SecondaryButtonText = ViewModel.Text("RemoveLinkText");

        void Validate()
        {
            string? normalized = NormalizeLink(input.Text);
            bool valid = normalized is not null;
            dialog.IsPrimaryButtonEnabled = valid;
            hint.Visibility = Show(input.Text.Trim().Length > 0 && !valid);
        }

        input.TextChanged += (_, _) => Validate();
        Validate();
        dialog.Opened += (_, _) =>
        {
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };

        isFormatDialogOpen = true;
        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            isFormatDialogOpen = false;
        }

        if (result == ContentDialogResult.Primary && NormalizeLink(input.Text) is { } url)
        {
            editor.SetHyperlink(url);
            if (editor.GetCaretFormat().Foreground is null)
                editor.SetForeground(NoteEmphasisPalette.LinkColor);
        }
        else if (result == ContentDialogResult.Secondary)
        {
            editor.SetHyperlink(string.Empty);
            if (editor.GetCaretFormat().Foreground == NoteEmphasisPalette.LinkColor)
                editor.SetForeground(null);
        }

        UpdateFormatButtons();
        editor.Focus(FocusState.Programmatic);
    }

    private static string? NormalizeLink(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.Length == 0)
            return null;
        if (NoteReaderDocument.IsSupportedLink(trimmed))
            return trimmed;
        if (!trimmed.Contains("://", StringComparison.Ordinal) && !trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            string prefixed = "https://" + trimmed;
            if (NoteReaderDocument.IsSupportedLink(prefixed))
                return prefixed;
        }
        return null;
    }

    private static async Task<string?> TryGetClipboardUrlAsync()
    {
        try
        {
            var package = Clipboard.GetContent();
            if (package.Contains(StandardDataFormats.Text))
            {
                string text = (await package.GetTextAsync()).Trim();
                if (NoteReaderDocument.IsSupportedLink(text))
                    return text;
            }
        }
        catch
        {
        }
        return null;
    }

    private FrameworkElement BuildEditableSection(IReadOnlyList<ReaderParagraph> paragraphs)
    {
        var document = new Editor.FlowDocument();
        foreach (var paragraph in paragraphs)
            document.Blocks.Add((Editor.Paragraph)paragraph.Clone());
        var first = paragraphs[0];
        var last = paragraphs[^1];
        var anchor = new ReaderParagraph
        {
            SourceStart = first.SourceStart,
            SourceLength = last.SourceStart + last.SourceLength - first.SourceStart,
        };
        var section = ViewModel.AddMixedBody(anchor, document);
        var editor = (RichEditor)((DataTemplate)Resources["MixedBodyEditorTemplate"]).LoadContent();
        editor.Document = document;
        editor.Height = 42;
        // WinUIRichEditor 1.3 draws text 10 DIPs inside its surface.
        editor.Margin = new Thickness(-10, 0, 0, 0);
        AutomationProperties.SetAutomationId(editor, "MixedBodyEditor");
        AutomationProperties.SetName(editor, ViewModel.Text("MixedBodyEditorName"));
        if (editor.Content is ScrollViewer scroll && scroll.Content is FrameworkElement canvas)
        {
            scroll.VerticalScrollMode = ScrollMode.Disabled;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            canvas.SizeChanged += (_, args) =>
            {
                // WinUIRichEditor 1.3 appends 40 DIPs to a stand-alone document. Here the outer note owns spacing.
                const double documentEndPadding = 40;
                double height = Math.Max(24, Math.Ceiling(args.NewSize.Height - documentEndPadding
                    + canvas.Margin.Top + canvas.Margin.Bottom));
                if (Math.Abs(editor.Height - height) >= 1)
                    editor.Height = height;
            };
        }

        editor.GotFocus += (_, _) =>
        {
            mixedEditor = editor;
            ViewModel.ActivateMixedFormatting();
            UpdateFormatButtons();
        };
        editor.KeyDown += BodyEditor_KeyDown;
        editor.TextChanged += (_, _) => SectionChanged();
        editor.SelectionChanged += (_, _) =>
        {
            if (ReferenceEquals(mixedEditor, editor))
            {
                SyncHeadingCaretSize(editor);
                UpdateFormatButtons();
            }
        };
        editor.DocumentChanged += (_, _) =>
        {
            if (editor.Document is not { } current || ReferenceEquals(current, section.Document))
                return;
            section.Document = current;
            SectionChanged();
        };
        editor.LostFocus += BodyEditor_LostFocus;
        return editor;

        void SectionChanged()
        {
            ScheduleHeadingSync(editor);
            section.IsDirty = true;
            ViewModel.Account.DeferAutoSync();
            if (ReferenceEquals(mixedEditor, editor))
                UpdateFormatButtons();
            bodySaveTimer.Stop();
            bodySaveTimer.Start();
        }
    }

    private async Task<bool> FlushEditorAsync(bool deleteIfEmpty = false)
    {
        if (!await ViewModel.SaveBodyAsync(deleteIfEmpty: deleteIfEmpty))
            return false;

        await tableFlush.WaitAsync();
        try
        {
            foreach (var entry in tableEdits.ToArray())
                if (tableEdits.ContainsKey(entry.Key) && !await entry.Value())
                    return false;
            return true;
        }
        finally
        {
            tableFlush.Release();
        }
    }
}
