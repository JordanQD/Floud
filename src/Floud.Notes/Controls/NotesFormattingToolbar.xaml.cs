// Copyright (c) Files Community. Licensed under the MIT License.
using Floud.Notes.Library;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;

namespace Floud.Notes.Controls;

internal enum NoteFormat
{
    Bold,
    Italic,
    Underline,
    Strike,
    Quote,
    StyleTitle,
    StyleHeading,
    StyleSubheading,
    StyleBody,
    StyleBulletList,
    StyleDashList,
    StyleNumberedList,
    ColorDefault,
    ColorPurple,
    ColorPink,
    ColorOrange,
    ColorMint,
    ColorBlue,
    IndentIncrease,
    IndentDecrease,
    ClearFormatting,
    EditLink,
}

internal enum NoteToolbarAction
{
    InsertChecklist,
    AttachFile,
    ExportMarkdown,
}

public sealed partial class NotesFormattingToolbar : UserControl
{
    private bool isFlyoutOpen;

    public NotesFormattingToolbar()
    {
        InitializeComponent();
        UpdateColorSwatches();
        ActualThemeChanged += (_, _) => UpdateColorSwatches();
    }

    internal event Action<NoteFormat>? FormatRequested;
    internal event Action<NoteToolbarAction>? ActionRequested;

    internal void SetLabels(Func<string, string> text)
    {
        SetButtonLabel(FormatStyleButton, text("FormatStyleText"));
        SetToggleLabel(FormatChecklistButton, text("FormatChecklistText"));
        StyleTitle.Text = text("FormatStyleTitleText");
        StyleHeading.Text = text("FormatStyleHeadingText");
        StyleSubheading.Text = text("FormatStyleSubheadingText");
        StyleBody.Text = text("FormatStyleBodyText");
        StyleBulletList.Text = "•  " + text("FormatStyleBulletListText");
        StyleDashList.Text = "–  " + text("FormatStyleDashListText");
        StyleNumberedList.Text = "1.  " + text("FormatStyleNumberedListText");

        SetToggleLabel(FormatBold, text("FormatBoldText"));
        SetToggleLabel(FormatItalic, text("FormatItalicText"));
        SetToggleLabel(FormatUnderline, text("FormatUnderlineText"));
        SetToggleLabel(FormatStrike, text("FormatStrikeText"));

        SetButtonLabel(FormatColorButton, text("FormatColorText"));
        ColorDefault.Text = text("FormatColorDefaultText");
        ColorPurple.Text = text("FormatColorPurpleText");
        ColorPink.Text = text("FormatColorPinkText");
        ColorOrange.Text = text("FormatColorOrangeText");
        ColorMint.Text = text("FormatColorMintText");
        ColorBlue.Text = text("FormatColorBlueText");

        SetButtonLabel(FormatLinkButton, text("FormatLinkText"));
        SetToggleLabel(FormatQuote, text("FormatQuoteText"));
        SetButtonLabel(FormatIndentIncrease, text("FormatIndentIncreaseText"));
        SetButtonLabel(FormatIndentDecrease, text("FormatIndentDecreaseText"));
        SetButtonLabel(FormatClear, text("FormatClearText"));
        SetButtonLabel(NoteAttachFile, text("NoteAttachFileText"));
        SetButtonLabel(NoteExportMarkdown, text("NoteExportMarkdownText"));
    }

    internal void UpdateFormat(RichEditor.CaretFormat format, bool isChecklist = false)
    {
        FormatBold.IsChecked = format.Bold;
        FormatItalic.IsChecked = format.Italic;
        FormatUnderline.IsChecked = format.Underline;
        FormatStrike.IsChecked = format.Strike;
        FormatQuote.IsChecked = format.Quote;
        FormatChecklistButton.IsChecked = isChecklist;

        bool isBullet = format.List == ListKind.Bullet && format.ListMarker != ListMarkerStyle.Dash;
        bool isDash = format.List == ListKind.Bullet && format.ListMarker == ListMarkerStyle.Dash;
        bool isOrdered = format.List == ListKind.Ordered;
        bool isList = isBullet || isDash || isOrdered;

        StyleTitle.IsChecked = !isList && format.Heading == 1;
        StyleHeading.IsChecked = !isList && format.Heading == 2;
        StyleSubheading.IsChecked = !isList && format.Heading == 3;
        StyleBody.IsChecked = !isList && format.Heading == 0;
        StyleBulletList.IsChecked = isBullet;
        StyleDashList.IsChecked = isDash;
        StyleNumberedList.IsChecked = isOrdered;

        uint? emphasis = NoteEmphasisPalette.TryToEmphasis(format.Foreground, out uint? mapped) ? mapped : null;
        ColorDefault.IsChecked = emphasis is null;
        ColorPurple.IsChecked = emphasis == 1;
        ColorPink.IsChecked = emphasis == 2;
        ColorOrange.IsChecked = emphasis == 3;
        ColorMint.IsChecked = emphasis == 4;
        ColorBlue.IsChecked = emphasis == 5;

        bool isDark = ActualTheme == ElementTheme.Dark;
        if (NoteEmphasisPalette.ToColor(emphasis, isDark) is { } color)
            FormatColorIcon.Foreground = new SolidColorBrush(color);
        else
            FormatColorIcon.ClearValue(IconElement.ForegroundProperty);
    }

    internal bool OwnsFocus(object? focused)
    {
        if (isFlyoutOpen || ContextCommandBar.IsOpen)
            return true;

        for (var element = focused as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
            if (ReferenceEquals(element, this))
                return true;

        return false;
    }

    private void UpdateColorSwatches()
    {
        bool isDark = ActualTheme == ElementTheme.Dark;
        ColorPurpleIcon.Foreground = new SolidColorBrush(NoteEmphasisPalette.ToColor(1, isDark)!.Value);
        ColorPinkIcon.Foreground = new SolidColorBrush(NoteEmphasisPalette.ToColor(2, isDark)!.Value);
        ColorOrangeIcon.Foreground = new SolidColorBrush(NoteEmphasisPalette.ToColor(3, isDark)!.Value);
        ColorMintIcon.Foreground = new SolidColorBrush(NoteEmphasisPalette.ToColor(4, isDark)!.Value);
        ColorBlueIcon.Foreground = new SolidColorBrush(NoteEmphasisPalette.ToColor(5, isDark)!.Value);
    }

    private static void SetToggleLabel(AppBarToggleButton button, string label)
    {
        button.Label = label;
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    private static void SetButtonLabel(AppBarButton button, string label)
    {
        button.Label = label;
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    private void Flyout_Opening(object? sender, object args) => isFlyoutOpen = true;
    private void Flyout_Closed(object? sender, object args) => isFlyoutOpen = false;

    private void FormatButton_Click(object sender, RoutedEventArgs args)
    {
        var button = (AppBarToggleButton)sender;
        if (button == FormatBold)
            FormatRequested?.Invoke(NoteFormat.Bold);
        else if (button == FormatItalic)
            FormatRequested?.Invoke(NoteFormat.Italic);
        else if (button == FormatUnderline)
            FormatRequested?.Invoke(NoteFormat.Underline);
        else if (button == FormatStrike)
            FormatRequested?.Invoke(NoteFormat.Strike);
        else if (button == FormatQuote)
            FormatRequested?.Invoke(NoteFormat.Quote);
    }

    private void StyleItem_Click(object sender, RoutedEventArgs args)
    {
        var item = (ToggleMenuFlyoutItem)sender;
        if (item == StyleTitle)
            FormatRequested?.Invoke(NoteFormat.StyleTitle);
        else if (item == StyleHeading)
            FormatRequested?.Invoke(NoteFormat.StyleHeading);
        else if (item == StyleSubheading)
            FormatRequested?.Invoke(NoteFormat.StyleSubheading);
        else if (item == StyleBody)
            FormatRequested?.Invoke(NoteFormat.StyleBody);
        else if (item == StyleBulletList)
            FormatRequested?.Invoke(NoteFormat.StyleBulletList);
        else if (item == StyleDashList)
            FormatRequested?.Invoke(NoteFormat.StyleDashList);
        else if (item == StyleNumberedList)
            FormatRequested?.Invoke(NoteFormat.StyleNumberedList);
    }

    private void ColorItem_Click(object sender, RoutedEventArgs args)
    {
        var item = (ToggleMenuFlyoutItem)sender;
        if (item == ColorDefault)
            FormatRequested?.Invoke(NoteFormat.ColorDefault);
        else if (item == ColorPurple)
            FormatRequested?.Invoke(NoteFormat.ColorPurple);
        else if (item == ColorPink)
            FormatRequested?.Invoke(NoteFormat.ColorPink);
        else if (item == ColorOrange)
            FormatRequested?.Invoke(NoteFormat.ColorOrange);
        else if (item == ColorMint)
            FormatRequested?.Invoke(NoteFormat.ColorMint);
        else if (item == ColorBlue)
            FormatRequested?.Invoke(NoteFormat.ColorBlue);
    }

    private void ChecklistButton_Click(object sender, RoutedEventArgs args) =>
        ActionRequested?.Invoke(NoteToolbarAction.InsertChecklist);

    private void ActionButton_Click(object sender, RoutedEventArgs args)
    {
        var button = (AppBarButton)sender;
        if (button == FormatLinkButton)
            FormatRequested?.Invoke(NoteFormat.EditLink);
        else if (button == FormatIndentIncrease)
            FormatRequested?.Invoke(NoteFormat.IndentIncrease);
        else if (button == FormatIndentDecrease)
            FormatRequested?.Invoke(NoteFormat.IndentDecrease);
        else if (button == FormatClear)
            FormatRequested?.Invoke(NoteFormat.ClearFormatting);
        else if (button == NoteAttachFile)
            ActionRequested?.Invoke(NoteToolbarAction.AttachFile);
        else if (button == NoteExportMarkdown)
            ActionRequested?.Invoke(NoteToolbarAction.ExportMarkdown);
    }
}
