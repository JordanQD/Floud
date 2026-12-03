using Floud.Notes.Library;
using Skykeep.Sdk;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Text;
using Editor = WinUIRichEditor.Documents;

namespace Floud.Notes;

public sealed partial class NotesWorkspacePage
{
    private readonly nint windowHandle;

    private void RebuildNativeReader()
    {
        mixedEditor = null;
        tableEdits.Clear();
        NativeReaderBlocks.Children.Clear();
        if (ViewModel.NativeReaderDocument is not { } document)
            return;

        var numberByLevel = new Dictionary<int, ulong>();
        var editable = new List<ReaderParagraph>();
        foreach (Editor.Block block in document.Blocks)
        {
            if (block is ReaderParagraph paragraphCandidate && ViewModel.CanEditParagraph(paragraphCandidate))
            {
                editable.Add(paragraphCandidate);
                continue;
            }

            AddEditableSection();
            if (block is ReaderFileBlock file)
            {
                NativeReaderBlocks.Children.Add(BuildAttachment(file.Attachment));
                continue;
            }

            if (block is ReaderTableBlock table)
            {
                NativeReaderBlocks.Children.Add(BuildReaderTable(table.Table));
                continue;
            }

            if (block is not ReaderParagraph paragraph)
                continue;

            string? marker = null;
            if (paragraph.ListType == Editor.ListKind.Ordered)
            {
                int level = paragraph.ListLevel;
                foreach (int oldLevel in numberByLevel.Keys.Where(depth => depth > level).ToArray())
                    numberByLevel.Remove(oldLevel);
                ulong number = paragraph.ListStart is uint start ? start : numberByLevel.GetValueOrDefault(level) + 1;
                numberByLevel[level] = number;
                marker = $"{number}.  ";
            }
            else
            {
                numberByLevel.Clear();
                if (paragraph.ListType == Editor.ListKind.Bullet)
                    marker = paragraph.ListMarker == Editor.ListMarkerStyle.Dash ? "–  " : "•  ";
            }

            RichTextBlock text = BuildReaderText(new[] { paragraph }, marker);
            double indent = paragraph.IsListItem ? paragraph.ListLevel * 16 : paragraph.Indent;
            FrameworkElement element = text;
            if (paragraph.IsChecklist)
            {
                var checkbox = new CheckBox { IsChecked = paragraph.Checked, MinWidth = 0,
                    MinHeight = 26, VerticalAlignment = VerticalAlignment.Top };
                checkbox.SetBinding(IsEnabledProperty, new Binding
                {
                    Source = ViewModel, Path = new PropertyPath(nameof(NotesWorkspaceViewModel.CanToggleChecklist))
                });
                AutomationProperties.SetAutomationId(checkbox, "ReaderChecklistItem");
                string label = string.Concat(paragraph.Inlines.OfType<Editor.Run>().Select(run => run.Text));
                AutomationProperties.SetName(checkbox,
                    string.IsNullOrWhiteSpace(label) ? ViewModel.Text("ReaderChecklistItem") : label);
                checkbox.Click += async (_, _) =>
                {
                    if (!await FlushEditorAsync() || paragraph.ChecklistOffset is not uint currentOffset
                        || !await ViewModel.ToggleChecklistAsync(currentOffset, checkbox.IsChecked == true))
                        checkbox.IsChecked = checkbox.IsChecked != true;
                };
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                text.Margin = new Thickness(0, 4, 0, 0);
                Grid.SetColumn(text, 1);
                row.Children.Add(checkbox);
                row.Children.Add(text);
                element = row;
            }
            else if (paragraph.Monospaced || paragraph.IsQuote)
            {
                var panel = new Border { Child = text, Padding = new Thickness(8, 4, 8, 4) };
                if (paragraph.Monospaced)
                {
                    text.FontFamily = new FontFamily("Consolas, MS Gothic");
                    panel.Style = (Style)Resources["ReaderMonospacedPanelStyle"];
                    AutomationProperties.SetAutomationId(text, "ReaderMonospaced");
                }
                else
                {
                    panel.BorderThickness = new Thickness(2, 0, 0, 0);
                    panel.Style = (Style)Resources["ReaderStrokeStyle"];
                }
                element = panel;
            }

            element.Margin = new Thickness(indent, 0, 0, 0);
            NativeReaderBlocks.Children.Add(element);
        }
        AddEditableSection();

        void AddEditableSection()
        {
            if (editable.Count == 0)
                return;

            NativeReaderBlocks.Children.Add(BuildEditableSection(editable));
            editable.Clear();
        }
    }

    private static RichTextBlock BuildReaderText(IEnumerable<Editor.Paragraph> paragraphs, string? prefix = null)
    {
        var control = new RichTextBlock { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap, FontSize = 14 };
        foreach (var content in paragraphs)
        {
            var block = new Paragraph();
            if (prefix is not null)
                block.Inlines.Add(new Run { Text = prefix });
            foreach (var item in content.Inlines.OfType<Editor.Run>())
            {
                var run = new Run
                {
                    Text = item.Text ?? string.Empty,
                    FontSize = item.FontSize * 4 / 3,
                    FontWeight = content.HeadingLevel > 0 ? new FontWeight { Weight = 700 } : item.FontWeight,
                    FontStyle = item.FontStyle,
                    TextDecorations = (item.TextDecorations.HasFlag(Editor.TextDecorationFlags.Underline)
                            ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None)
                        | (item.TextDecorations.HasFlag(Editor.TextDecorationFlags.Strikethrough)
                            ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None),
                };
                if (item.Foreground is { } fg)
                    run.Foreground = new SolidColorBrush(fg);
                if (Uri.TryCreate(item.NavigateUri, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" or "mailto")
                {
                    var link = new Hyperlink
                    {
                        NavigateUri = uri,
                        Foreground = new SolidColorBrush(NoteEmphasisPalette.LinkColor),
                    };
                    link.Inlines.Add(run);
                    block.Inlines.Add(link);
                }
                else
                {
                    block.Inlines.Add(run);
                }
            }
            if (block.Inlines.Count == 0)
                block.Inlines.Add(new Run { Text = " " });
            control.Blocks.Add(block);
        }
        return control;
    }

    private FrameworkElement BuildReaderTable(NoteTable table)
    {
        int columns = table.Rows.Count == 0 ? 0 : table.Rows.Max(row => row.Count);
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        for (int column = 0; column < columns; column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(480d / columns, 100, 240)) });

        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = true,
            Message = ViewModel.Text("TableCellSaveFailed") };
        bool canEdit = ViewModel.CanEditTables;
        for (int row = 0; row < table.Rows.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int column = 0; column < columns; column++)
            {
                bool hasCell = column < table.Rows[row].Count;
                string value = hasCell ? table.Rows[row][column] : string.Empty;
                FrameworkElement content = canEdit && hasCell
                    ? BuildTableCell(table.AttachmentId, row, column, value, error)
                    : new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 6, 8, 6) };
                var border = new Border
                {
                    Style = (Style)Resources["ReaderStrokeStyle"],
                    BorderThickness = new Thickness(column == 0 ? 1 : 0, row == 0 ? 1 : 0, 1, 1),
                    Child = content,
                };
                Grid.SetRow(border, row);
                Grid.SetColumn(border, column);
                grid.Children.Add(border);
            }
        }

        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled, Content = grid };
        AutomationProperties.SetAutomationId(scroll, "ReaderNativeTable");
        return new StackPanel { Children = { scroll, error } };
    }

    private TextBox BuildTableCell(string tableId, int row, int column, string value, InfoBar error)
    {
        var cell = new TextBox
        {
            Style = (Style)Resources["ReaderTableCellStyle"],
            Text = value, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
        };
        AutomationProperties.SetAutomationId(cell, $"ReaderTableCell-{row + 1}-{column + 1}");
        AutomationProperties.SetName(cell, string.Format(ViewModel.Text("ReaderTableCellName"), row + 1, column + 1));

        cell.TextChanged += (_, _) =>
        {
            var current = ViewModel.GetReaderTable(tableId);
            if (current is not null && cell.Text == current.Rows[row][column])
                tableEdits.Remove(cell);
            else
                tableEdits[cell] = SaveAsync;
        };
        cell.LostFocus += async (_, _) =>
        {
            if (tableEdits.ContainsKey(cell))
                await FlushEditorAsync();
        };
        cell.PreviewKeyDown += async (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter
                && !Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            {
                args.Handled = true;
                await FlushEditorAsync();
            }
            else if (args.Key == Windows.System.VirtualKey.Escape && tableEdits.Remove(cell)
                && ViewModel.GetReaderTable(tableId) is { } current)
            {
                args.Handled = true;
                cell.Text = current.Rows[row][column];
                error.IsOpen = false;
            }
        };
        return cell;

        async Task<bool> SaveAsync()
        {
            string pending = cell.Text.ReplaceLineEndings("\n");
            bool saved = await ViewModel.SaveTableCellAsync(tableId, row, column, pending);
            error.IsOpen = !saved;
            if (saved && cell.Text.ReplaceLineEndings("\n") == pending)
                tableEdits.Remove(cell);
            return saved;
        }
    }

    private FrameworkElement BuildAttachment(ReaderAttachment attachment)
    {
        var info = attachment.Info!;
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 3, 0, 5) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        bool supportsPreview = attachment.Preview is { Length: > 0 }
            || info.Kind is "drawing" or "image"
            || (info.HasPreview && info.Kind is not "table" and not "inline");
        if (supportsPreview)
        {
            byte[]? loadedPreview = attachment.Preview;
            var image = new Image
            {
                Stretch = Stretch.Uniform,
                MaxWidth = 620,
                MaxHeight = 450,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(image, attachment.Label);
            var previewButton = new Button
            {
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Content = image,
                Visibility = loadedPreview is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed,
            };
            AutomationProperties.SetName(previewButton, string.Format(ViewModel.Text("ReaderViewPreviewName"), attachment.Label));
            ToolTipService.SetToolTip(previewButton, ViewModel.Text("ReaderViewPreviewHint"));
            previewButton.Click += async (_, _) =>
            {
                if (loadedPreview is { Length: > 0 })
                    await ShowPreviewLightboxAsync(attachment, loadedPreview);
            };
            panel.Loaded += async (_, _) =>
            {
                try
                {
                    loadedPreview ??= await ViewModel.LoadAttachmentPreviewAsync(attachment);
                    if (!panel.IsLoaded || loadedPreview is not { Length: > 0 })
                    {
                        previewButton.Visibility = Visibility.Collapsed;
                        return;
                    }
                    using var stream = new MemoryStream(loadedPreview).AsRandomAccessStream();
                    var source = new BitmapImage { DecodePixelWidth = 1200 };
                    await source.SetSourceAsync(stream);
                    if (!panel.IsLoaded || source.PixelWidth == 0)
                    {
                        previewButton.Visibility = Visibility.Collapsed;
                        return;
                    }
                    image.Source = source;
                    previewButton.Visibility = Visibility.Visible;
                    AutomationProperties.SetAutomationId(image,
                        info.Kind == "drawing" ? "ReaderDrawingPreview" : "ReaderPhotoPreview");
                }
                catch (Exception error) when (error is IOException or ArgumentException or System.Runtime.InteropServices.COMException)
                {
                    previewButton.Visibility = Visibility.Collapsed;
                }
            };
            panel.Children.Add(previewButton);
        }

        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var action = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new SymbolIcon(info.Kind == "audio" ? Symbol.Play : Symbol.Attach),
                    new TextBlock { Text = attachment.Label, TextWrapping = TextWrapping.Wrap }
                }
            }
        };
        AutomationProperties.SetAutomationId(action, info.Kind == "audio" ? "ReaderPlayRecording" : "ReaderSaveAttachment");
        AutomationProperties.SetName(action, string.Format(ViewModel.Text(
            info.Kind == "audio" ? "ReaderPlayRecordingName" : "ReaderSaveAttachmentName"), attachment.Label));
        actionsRow.Children.Add(action);

        action.Click += async (_, _) =>
        {
            action.IsEnabled = false;
            status.Visibility = Visibility.Collapsed;
            try
            {
                if (info.Kind == "audio")
                    await LoadRecordingAsync(attachment, panel, actionsRow);
                else
                    await SaveAttachmentAsync(attachment);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                status.Text = ViewModel.Text("ReaderAttachmentUnavailable");
                status.Visibility = Visibility.Visible;
            }
            finally
            {
                action.IsEnabled = true;
            }
        };

        if (info.Kind != "audio")
        {
            var openButton = new Button { Content = ViewModel.Text("ReaderOpenAttachment") };
            AutomationProperties.SetAutomationId(openButton, "ReaderOpenAttachment");
            AutomationProperties.SetName(openButton, string.Format(ViewModel.Text("ReaderOpenAttachmentName"), attachment.Label));
            openButton.Click += async (_, _) =>
            {
                openButton.IsEnabled = false;
                status.Visibility = Visibility.Collapsed;
                try
                {
                    await OpenAttachmentInDefaultAppAsync(attachment);
                }
                catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                    or ArgumentException or System.Runtime.InteropServices.COMException)
                {
                    status.Text = ViewModel.Text("ReaderAttachmentUnavailable");
                    status.Visibility = Visibility.Visible;
                }
                finally
                {
                    openButton.IsEnabled = true;
                }
            };
            actionsRow.Children.Add(openButton);
        }

        if (ViewModel.CanRemoveAttachment)
        {
            var removeButton = new Button { Content = ViewModel.Text("RemoveAttachmentText") };
            AutomationProperties.SetAutomationId(removeButton, "ReaderRemoveAttachment");
            AutomationProperties.SetName(removeButton, string.Format(ViewModel.Text("RemoveAttachmentName"), attachment.Label));
            removeButton.Click += async (_, _) =>
            {
                var confirm = CreateDialog("RemoveAttachmentText", "DeleteText",
                    string.Format(ViewModel.Text("RemoveAttachmentMessage"), attachment.Label));
                if (await confirm.ShowAsync() == ContentDialogResult.Primary)
                    await ViewModel.RemoveAttachmentAsync(info.Id);
            };
            actionsRow.Children.Add(removeButton);
        }

        panel.Children.Add(actionsRow);
        panel.Children.Add(status);
        return panel;
    }

    private async Task ShowPreviewLightboxAsync(ReaderAttachment attachment, byte[] previewBytes)
    {
        var image = new Image
        {
            Stretch = Stretch.Uniform,
            MaxWidth = 860,
            MaxHeight = 600,
        };
        try
        {
            using var stream = new MemoryStream(previewBytes).AsRandomAccessStream();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            image.Source = bitmap;
        }
        catch (Exception error) when (error is IOException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = attachment.Label,
            Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = image,
            },
            PrimaryButtonText = ViewModel.Text("ReaderOpenAttachment"),
            SecondaryButtonText = ViewModel.Text("ReaderSaveCopy"),
            CloseButtonText = ViewModel.Text("CloudClose"),
            DefaultButton = ContentDialogButton.Close,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
        {
            try
            {
                await OpenAttachmentInDefaultAppAsync(attachment);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                ShowActionStatus(ViewModel.Text("ReaderAttachmentUnavailable"), InfoBarSeverity.Error);
            }
        }
        else if (result == ContentDialogResult.Secondary)
        {
            try
            {
                await SaveAttachmentAsync(attachment);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                ShowActionStatus(ViewModel.Text("ReaderAttachmentUnavailable"), InfoBarSeverity.Error);
            }
        }
    }

    private async Task LoadRecordingAsync(ReaderAttachment attachment, StackPanel panel, UIElement actionsRow)
    {
        var bytes = await ViewModel.ReadAttachmentFileAsync(attachment);
        if (bytes is not { Length: > 0 })
            throw new IOException();
        if (!panel.IsLoaded)
            return;

        var stream = new MemoryStream(bytes).AsRandomAccessStream();
        string mime = attachment.Info?.Uti switch
        {
            "public.mp3" => "audio/mpeg",
            "com.microsoft.waveform-audio" => "audio/wav",
            _ => "audio/mp4"
        };
        var media = MediaSource.CreateFromStream(stream, mime);
        var player = new MediaPlayerElement { Source = media, AreTransportControlsEnabled = true,
            AutoPlay = true, Height = 80, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(player, "ReaderRecordingPlayer");
        player.Unloaded += (_, _) =>
        {
            player.Source = null;
            media.Dispose();
            stream.Dispose();
        };
        panel.Children.Add(player);
        actionsRow.Visibility = Visibility.Collapsed;
    }

    private async Task OpenAttachmentInDefaultAppAsync(ReaderAttachment attachment)
    {
        var bytes = await ViewModel.ReadAttachmentFileAsync(attachment) ?? throw new IOException();
        string extension = ResolveAttachmentExtension(attachment);
        string stem = string.Concat(Path.GetFileNameWithoutExtension(attachment.Label).Split(Path.GetInvalidFileNameChars())).Trim();
        string fileName = (stem.Length > 0 ? stem : "attachment") + extension;
        string folderPath = Path.Combine(Path.GetTempPath(), "Floud", "Attachments", attachment.Info?.Id ?? Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folderPath);
        string fullPath = Path.Combine(folderPath, fileName);
        await File.WriteAllBytesAsync(fullPath, bytes);
        StorageFile storageFile = await StorageFile.GetFileFromPathAsync(fullPath);
        await Launcher.LaunchFileAsync(storageFile);
    }

    private async Task SaveAttachmentAsync(ReaderAttachment attachment)
    {
        var bytes = await ViewModel.ReadAttachmentFileAsync(attachment) ?? throw new IOException();
        var picker = new FileSavePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
        string extension = ResolveAttachmentExtension(attachment);
        string stem = Path.GetFileNameWithoutExtension(attachment.Label);
        picker.SuggestedFileName = string.Concat(stem.Split(Path.GetInvalidFileNameChars()));
        picker.FileTypeChoices.Add(ViewModel.Text("ReaderFile"), new List<string> { extension });
        StorageFile? destination = await picker.PickSaveFileAsync();
        if (destination is null)
            return;

        await FileIO.WriteBytesAsync(destination, bytes);
    }

    private static string ResolveAttachmentExtension(ReaderAttachment attachment)
    {
        string name = attachment.Info?.Name ?? attachment.Label;
        string extension = Path.GetExtension(name);
        if (extension.Length >= 2 && extension[1..].All(char.IsAsciiLetterOrDigit))
            return extension;

        return attachment.Info?.Uti switch
        {
            "com.adobe.pdf" => ".pdf",
            "public.png" => ".png",
            "public.jpeg" => ".jpg",
            "public.heic" => ".heic",
            "com.apple.quicktime-movie" => ".mov",
            "public.mpeg-4" => ".mp4",
            _ => ".bin",
        };
    }
}
