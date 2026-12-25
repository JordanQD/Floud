using Floud.Notes.Library;
using Floud.UI;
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
using Windows.Media.Playback;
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
                var checkbox = new CheckBox
                {
                    IsChecked = paragraph.Checked,
                    MinWidth = 0,
                    Height = 24,
                    MinHeight = 24,
                    Padding = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Top,
                };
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
                text.Margin = new Thickness(0, 2, 0, 0);
                if (paragraph.Checked)
                    text.Opacity = 0.65;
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
        if (info.Kind == "link" && Uri.TryCreate(info.Url, UriKind.Absolute, out Uri? linkUri)
            && linkUri.Scheme is "http" or "https")
        {
            return BuildLinkCard(attachment, linkUri);
        }

        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 3, 0, 5) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        bool supportsPreview = attachment.Preview is { Length: > 0 }
            || info.Kind is "drawing" or "image"
            || (info.HasPreview && info.Kind is not "table" and not "inline" and not "audio");
        if (supportsPreview)
        {
            byte[]? loadedPreview = attachment.Preview;
            bool fallbackAdded = false;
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
                ContextFlyout = BuildAttachmentContextFlyout(attachment, status),
                Visibility = loadedPreview is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed,
            };
            AutomationProperties.SetName(previewButton, string.Format(ViewModel.Text("ReaderViewPreviewName"), attachment.Label));
            ToolTipService.SetToolTip(previewButton, ViewModel.Text("ReaderViewPreviewHint"));
            previewButton.Click += async (_, _) =>
            {
                if (loadedPreview is { Length: > 0 })
                    await ShowPreviewLightboxAsync(attachment, loadedPreview);
            };
            void ShowFallbackCard()
            {
                previewButton.Visibility = Visibility.Collapsed;
                if (!fallbackAdded)
                {
                    fallbackAdded = true;
                    panel.Children.Insert(0, BuildFileCard(attachment, panel, status));
                }
            }
            panel.Loaded += async (_, _) =>
            {
                try
                {
                    loadedPreview ??= await ViewModel.LoadAttachmentPreviewAsync(attachment);
                    if (!panel.IsLoaded)
                        return;
                    if (loadedPreview is not { Length: > 0 })
                    {
                        ShowFallbackCard();
                        return;
                    }
                    using var stream = new MemoryStream(loadedPreview).AsRandomAccessStream();
                    var source = new BitmapImage { DecodePixelWidth = 1200 };
                    await source.SetSourceAsync(stream);
                    if (!panel.IsLoaded)
                        return;
                    if (source.PixelWidth == 0)
                    {
                        ShowFallbackCard();
                        return;
                    }
                    image.Source = source;
                    previewButton.Visibility = Visibility.Visible;
                    AutomationProperties.SetAutomationId(image,
                        info.Kind == "drawing" ? "ReaderDrawingPreview" : "ReaderPhotoPreview");
                }
                catch (Exception error) when (error is IOException or ArgumentException or System.Runtime.InteropServices.COMException)
                {
                    if (panel.IsLoaded)
                        ShowFallbackCard();
                }
            };
            panel.Children.Add(previewButton);
            panel.Children.Add(status);
            return panel;
        }

        panel.Children.Add(BuildFileCard(attachment, panel, status));
        panel.Children.Add(status);
        return panel;
    }

    private FrameworkElement BuildFileCard(ReaderAttachment attachment, StackPanel hostPanel, TextBlock status)
    {
        var info = attachment.Info!;
        string extension = ResolveAttachmentExtension(attachment);
        bool isAudio = info.Kind == "audio";

        var cardGrid = new Grid { ColumnSpacing = 12 };
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconBadge = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Resources["ReaderCardBadgeStyle"],
            Child = new FontIcon
            {
                Glyph = ResolveFileIconGlyph(info, extension),
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(iconBadge, 0);
        cardGrid.Children.Add(iconBadge);

        var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = attachment.Label,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
        });
        string subtitle = BuildFileCardSubtitle(info, extension);
        if (subtitle.Length > 0)
        {
            textStack.Children.Add(new TextBlock
            {
                Text = subtitle,
                Style = (Style)Resources["ReaderCardSubtitleStyle"],
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
            });
        }
        Grid.SetColumn(textStack, 1);
        cardGrid.Children.Add(textStack);

        var trailingIcon = new FontIcon
        {
            Glyph = isAudio ? "\uE768" : "\uE8A7",
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Resources["ReaderCardTrailingIconStyle"],
        };
        Grid.SetColumn(trailingIcon, 2);
        cardGrid.Children.Add(trailingIcon);

        var cardButton = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 480,
            MinWidth = 240,
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            Content = cardGrid,
            ContextFlyout = BuildAttachmentContextFlyout(attachment, status),
        };
        AutomationProperties.SetAutomationId(cardButton, isAudio ? "ReaderPlayRecording" : "ReaderOpenAttachment");
        AutomationProperties.SetName(cardButton, string.Format(ViewModel.Text(
            isAudio ? "ReaderPlayRecordingName" : "ReaderOpenAttachmentName"), attachment.Label));

        cardButton.Click += async (_, _) =>
        {
            cardButton.IsEnabled = false;
            status.Visibility = Visibility.Collapsed;
            try
            {
                if (isAudio)
                    await LoadRecordingAsync(attachment, hostPanel, cardButton, status);
                else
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
                cardButton.IsEnabled = true;
            }
        };

        return cardButton;
    }

    private MenuFlyout BuildAttachmentContextFlyout(ReaderAttachment attachment, TextBlock? status)
    {
        var info = attachment.Info!;
        var menu = new MenuFlyout();

        var downloadItem = new MenuFlyoutItem
        {
            Text = ViewModel.Text("ReaderDownloadAttachment"),
            Icon = new FontIcon { Glyph = "\uE896" },
        };
        downloadItem.Click += async (_, _) =>
        {
            if (status is not null)
                status.Visibility = Visibility.Collapsed;
            try
            {
                await SaveAttachmentAsync(attachment);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                ReportAttachmentError(status);
            }
        };
        menu.Items.Add(downloadItem);

        var openItem = new MenuFlyoutItem
        {
            Text = ViewModel.Text("ReaderOpenAttachment"),
            Icon = new FontIcon { Glyph = "\uE8A7" },
        };
        openItem.Click += async (_, _) =>
        {
            if (status is not null)
                status.Visibility = Visibility.Collapsed;
            try
            {
                await OpenAttachmentInDefaultAppAsync(attachment);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
                or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                ReportAttachmentError(status);
            }
        };
        menu.Items.Add(openItem);

        if (ViewModel.CanRemoveAttachment)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var removeItem = new MenuFlyoutItem
            {
                Text = ViewModel.Text("RemoveAttachmentText"),
                Icon = new FontIcon { Glyph = "\uE74D" },
            };
            removeItem.Click += async (_, _) =>
            {
                var confirm = CreateDialog("RemoveAttachmentText", "DeleteText",
                    string.Format(ViewModel.Text("RemoveAttachmentMessage"), attachment.Label));
                if (await confirm.ShowAsync() == ContentDialogResult.Primary)
                    await ViewModel.RemoveAttachmentAsync(info.Id);
            };
            menu.Items.Add(removeItem);
        }

        return menu;
    }

    private void ReportAttachmentError(TextBlock? status)
    {
        if (status is not null)
        {
            status.Text = ViewModel.Text("ReaderAttachmentUnavailable");
            status.Visibility = Visibility.Visible;
        }
        else
        {
            ShowActionStatus(ViewModel.Text("ReaderAttachmentUnavailable"), InfoBarSeverity.Error);
        }
    }

    private static string ResolveFileIconGlyph(NoteAttachment info, string extension)
    {
        if (info.Kind == "audio")
            return "\uE8D6";
        if (info.Kind == "video")
            return "\uE714";
        if (info.Kind is "image" or "drawing")
            return "\uEB9F";

        string ext = extension.ToLowerInvariant();
        if (ext == ".pdf" || string.Equals(info.Uti, "com.adobe.pdf", StringComparison.OrdinalIgnoreCase))
            return "\uEA90";
        return ext switch
        {
            ".mp3" or ".m4a" or ".wav" or ".aac" or ".flac" or ".ogg" => "\uE8D6",
            ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" => "\uE714",
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => "\uF012",
            ".xls" or ".xlsx" or ".csv" or ".tsv" or ".numbers" => "\uE9F9",
            ".ppt" or ".pptx" or ".key" => "\uE786",
            ".doc" or ".docx" or ".rtf" or ".pages" or ".txt" or ".md" => "\uE8A5",
            ".json" or ".xml" or ".html" or ".htm" or ".css" or ".js" or ".ts" or ".cs" or ".py" or ".rs" or ".cpp" or ".h" or ".yaml" or ".yml" => "\uE943",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".heic" or ".svg" => "\uEB9F",
            _ => "\uE7C3",
        };
    }

    private string BuildFileCardSubtitle(NoteAttachment info, string extension)
    {
        var parts = new List<string>(2);
        string extLabel = extension.TrimStart('.').ToUpperInvariant();
        if (extLabel.Length > 0 && extLabel != "BIN")
        {
            parts.Add(extLabel);
        }
        else
        {
            string kindLabel = info.Kind switch
            {
                "audio" => ViewModel.Text("ReaderRecording"),
                "video" => ViewModel.Text("ReaderVideo"),
                "image" => ViewModel.Text("ReaderPhoto"),
                "drawing" => ViewModel.Text("ReaderDrawing"),
                _ => ViewModel.Text("ReaderFile"),
            };
            if (kindLabel.Length > 0)
                parts.Add(kindLabel);
        }

        if (info.Size is > 0 and long bytes)
            parts.Add(FormatByteSize(bytes));

        return string.Join(" · ", parts);
    }

    private static string FormatByteSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        double kb = bytes / 1024d;
        if (kb < 1024)
            return $"{kb:0.#} KB";
        double mb = kb / 1024d;
        if (mb < 1024)
            return $"{mb:0.#} MB";
        return $"{mb / 1024d:0.##} GB";
    }

    private FrameworkElement BuildLinkCard(ReaderAttachment attachment, Uri linkUri)
    {
        var info = attachment.Info!;
        var cardGrid = new Grid { ColumnSpacing = 12 };
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var thumbImage = new Image { Stretch = Stretch.UniformToFill };
        var thumbBorder = new Border
        {
            Width = 52,
            Height = 52,
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Child = thumbImage,
        };
        Grid.SetColumn(thumbBorder, 0);
        cardGrid.Children.Add(thumbBorder);

        var textStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = attachment.Label,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
        });
        textStack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(linkUri.Host) ? linkUri.AbsoluteUri : linkUri.Host,
            Style = (Style)Resources["ReaderCardSubtitleStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        });
        Grid.SetColumn(textStack, 1);
        cardGrid.Children.Add(textStack);

        var openIcon = new FontIcon
        {
            Glyph = "\uE8A7",
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Resources["ReaderCardTrailingIconStyle"],
        };
        Grid.SetColumn(openIcon, 2);
        cardGrid.Children.Add(openIcon);

        var cardButton = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 480,
            MinWidth = 220,
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            Content = cardGrid,
        };
        AutomationProperties.SetAutomationId(cardButton, "ReaderLinkCard");
        AutomationProperties.SetName(cardButton, attachment.Label);
        ToolTipService.SetToolTip(cardButton, linkUri.AbsoluteUri);
        cardButton.Click += async (_, _) =>
        {
            try
            {
                await Launcher.LaunchUriAsync(linkUri);
            }
            catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
            }
        };

        if (info.HasPreview)
        {
            cardButton.Loaded += async (_, _) =>
            {
                try
                {
                    byte[]? preview = await ViewModel.LoadAttachmentPreviewAsync(attachment);
                    if (!cardButton.IsLoaded || preview is not { Length: > 0 })
                        return;
                    using var stream = new MemoryStream(preview).AsRandomAccessStream();
                    var bitmap = new BitmapImage { DecodePixelWidth = 104 };
                    await bitmap.SetSourceAsync(stream);
                    if (cardButton.IsLoaded && bitmap.PixelWidth > 0)
                    {
                        thumbImage.Source = bitmap;
                        thumbBorder.Visibility = Visibility.Visible;
                    }
                }
                catch (Exception error) when (error is IOException or ArgumentException or System.Runtime.InteropServices.COMException)
                {
                }
            };
        }

        var linkMenu = new MenuFlyout();
        var openLinkItem = new MenuFlyoutItem
        {
            Text = ViewModel.Text("ReaderOpenAttachment"),
            Icon = new FontIcon { Glyph = "\uE8A7" },
        };
        openLinkItem.Click += async (_, _) =>
        {
            try
            {
                await Launcher.LaunchUriAsync(linkUri);
            }
            catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
            }
        };
        linkMenu.Items.Add(openLinkItem);

        if (ViewModel.CanRemoveAttachment)
        {
            linkMenu.Items.Add(new MenuFlyoutSeparator());
            var removeLinkItem = new MenuFlyoutItem
            {
                Text = ViewModel.Text("RemoveAttachmentText"),
                Icon = new FontIcon { Glyph = "\uE74D" },
            };
            removeLinkItem.Click += async (_, _) =>
            {
                var confirm = CreateDialog("RemoveAttachmentText", "DeleteText",
                    string.Format(ViewModel.Text("RemoveAttachmentMessage"), attachment.Label));
                if (await confirm.ShowAsync() == ContentDialogResult.Primary)
                    await ViewModel.RemoveAttachmentAsync(info.Id);
            };
            linkMenu.Items.Add(removeLinkItem);
        }
        cardButton.ContextFlyout = linkMenu;
        cardButton.Margin = new Thickness(0, 3, 0, 5);
        return cardButton;
    }

    private async Task ShowPreviewLightboxAsync(ReaderAttachment attachment, byte[] previewBytes)
    {
        var bitmap = new BitmapImage();
        try
        {
            using var stream = new MemoryStream(previewBytes).AsRandomAccessStream();
            await bitmap.SetSourceAsync(stream);
        }
        catch (Exception error) when (error is IOException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return;
        }

        if (bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0)
            return;

        double scale = XamlRoot is { RasterizationScale: > 0 } ? XamlRoot.RasterizationScale : 1.0;
        double naturalWidth = Math.Max(1, bitmap.PixelWidth / scale);
        double naturalHeight = Math.Max(1, bitmap.PixelHeight / scale);

        double viewportWidth = XamlRoot?.Size.Width is > 0 ? XamlRoot.Size.Width : 1200;
        double viewportHeight = XamlRoot?.Size.Height is > 0 ? XamlRoot.Size.Height : 800;
        double maxDialogWidth = Math.Max(420, viewportWidth * 0.90);
        double maxDialogHeight = Math.Max(340, viewportHeight * 0.90);
        double maxImageWidth = Math.Max(320, maxDialogWidth - 56);
        double maxImageHeight = Math.Max(220, maxDialogHeight - 160);

        double fit = Math.Min(1.0, Math.Min(maxImageWidth / naturalWidth, maxImageHeight / naturalHeight));
        var image = new Image
        {
            Source = bitmap,
            Stretch = Stretch.Uniform,
            Width = Math.Round(naturalWidth * fit),
            Height = Math.Round(naturalHeight * fit),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var container = new Grid
        {
            MinWidth = 320,
            MinHeight = 180,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { image },
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = attachment.Label,
            Content = container,
            PrimaryButtonText = ViewModel.Text("ReaderOpenAttachment"),
            SecondaryButtonText = ViewModel.Text("ReaderSaveCopy"),
            CloseButtonText = ViewModel.Text("CloudClose"),
            DefaultButton = ContentDialogButton.Close,
        }.EnableEscapeClose();
        dialog.Resources["ContentDialogMinWidth"] = 368.0;
        dialog.Resources["ContentDialogMaxWidth"] = maxDialogWidth;
        dialog.Resources["ContentDialogMaxHeight"] = maxDialogHeight;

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

    private async Task LoadRecordingAsync(ReaderAttachment attachment, StackPanel panel, UIElement cardElement, TextBlock status)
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
        var mediaSource = MediaSource.CreateFromStream(stream, mime);
        var mediaPlayer = new MediaPlayer { Source = mediaSource, AutoPlay = true };

        var playIcon = new FontIcon { Glyph = "\uE769", FontSize = 14 };
        var playButton = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = playIcon,
        };

        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 1,
            Value = 0,
            StepFrequency = 0.1,
            IsThumbToolTipEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 140,
        };

        var timeText = new TextBlock
        {
            Text = "0:00 / 0:00",
            Style = (Style)Resources["ReaderCardSubtitleStyle"],
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
        };

        var muteIcon = new FontIcon { Glyph = "\uE767", FontSize = 14 };
        var muteButton = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = muteIcon,
        };

        var barGrid = new Grid { ColumnSpacing = 8 };
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(playButton, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(timeText, 2);
        Grid.SetColumn(muteButton, 3);
        barGrid.Children.Add(playButton);
        barGrid.Children.Add(slider);
        barGrid.Children.Add(timeText);
        barGrid.Children.Add(muteButton);

        var titleText = new TextBlock
        {
            Text = attachment.Label,
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
        };

        var container = new Border
        {
            Style = (Style)Resources["ReaderAudioPlayerCardStyle"],
            MinWidth = 300,
            MaxWidth = 480,
            HorizontalAlignment = HorizontalAlignment.Left,
            ContextFlyout = BuildAttachmentContextFlyout(attachment, status),
            Child = new StackPanel
            {
                Spacing = 4,
                Children = { titleText, barGrid },
            },
        };
        AutomationProperties.SetAutomationId(container, "ReaderRecordingPlayer");

        bool updatingSlider = false;
        bool disposed = false;

        static string FormatTime(TimeSpan span)
        {
            if (span < TimeSpan.Zero)
                span = TimeSpan.Zero;
            return span.TotalHours >= 1
                ? $"{(int)span.TotalHours}:{span.Minutes:D2}:{span.Seconds:D2}"
                : $"{(int)span.TotalMinutes}:{span.Seconds:D2}";
        }

        void SyncUi()
        {
            if (disposed)
                return;
            var session = mediaPlayer.PlaybackSession;
            bool isPlaying = session.PlaybackState == MediaPlaybackState.Playing;
            playIcon.Glyph = isPlaying ? "\uE769" : "\uE768";
            TimeSpan duration = session.NaturalDuration;
            TimeSpan position = session.Position;
            if (duration.TotalSeconds > 0)
            {
                updatingSlider = true;
                try
                {
                    slider.Maximum = duration.TotalSeconds;
                    slider.Value = Math.Clamp(position.TotalSeconds, 0, duration.TotalSeconds);
                }
                finally
                {
                    updatingSlider = false;
                }
                timeText.Text = $"{FormatTime(position)} / {FormatTime(duration)}";
            }
        }

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(200);
        timer.Tick += (_, _) => SyncUi();
        timer.Start();

        playButton.Click += (_, _) =>
        {
            if (disposed)
                return;
            var session = mediaPlayer.PlaybackSession;
            if (session.PlaybackState == MediaPlaybackState.Playing)
            {
                mediaPlayer.Pause();
            }
            else
            {
                if (session.NaturalDuration > TimeSpan.Zero && session.Position >= session.NaturalDuration - TimeSpan.FromMilliseconds(150))
                    session.Position = TimeSpan.Zero;
                mediaPlayer.Play();
            }
            SyncUi();
        };

        muteButton.Click += (_, _) =>
        {
            if (disposed)
                return;
            mediaPlayer.IsMuted = !mediaPlayer.IsMuted;
            muteIcon.Glyph = mediaPlayer.IsMuted ? "\uE74F" : "\uE767";
        };

        slider.ValueChanged += (_, args) =>
        {
            if (updatingSlider || disposed)
                return;
            var session = mediaPlayer.PlaybackSession;
            if (session.CanSeek && session.NaturalDuration.TotalSeconds > 0)
            {
                session.Position = TimeSpan.FromSeconds(args.NewValue);
                timeText.Text = $"{FormatTime(session.Position)} / {FormatTime(session.NaturalDuration)}";
            }
        };

        mediaPlayer.MediaOpened += (_, _) => DispatcherQueue.TryEnqueue(SyncUi);
        mediaPlayer.MediaEnded += (_, _) => DispatcherQueue.TryEnqueue(SyncUi);
        mediaPlayer.PlaybackSession.PlaybackStateChanged += (_, _) => DispatcherQueue.TryEnqueue(SyncUi);

        container.Unloaded += (_, _) =>
        {
            if (disposed)
                return;
            disposed = true;
            timer.Stop();
            mediaPlayer.Pause();
            mediaPlayer.Source = null;
            mediaPlayer.Dispose();
            mediaSource.Dispose();
            stream.Dispose();
        };

        panel.Children.Insert(0, container);
        cardElement.Visibility = Visibility.Collapsed;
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
