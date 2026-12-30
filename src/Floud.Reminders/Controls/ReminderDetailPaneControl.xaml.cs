using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Floud.Reminders.Library;
using Floud.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;

namespace Floud.Reminders.Controls;

public sealed partial class ReminderDetailPaneControl : UserControl
{
    private static readonly long[] FrequencyValues = [4, 0, 1, 2, 3];
    private readonly ToggleButton[] weekdayButtons = new ToggleButton[7];
    private RemindersWorkspaceViewModel? viewModel;
    private bool syncingFromVm;
    private bool pushingToVm;
    private int imageRequest;
    private string? lastDisplayedKey;
    private bool hasInitializedDisplayState;

    public event EventHandler? CloseRequested;
    public event EventHandler<ReminderEntry>? DeleteRequested;
    public event EventHandler? Saved;

    public ReminderDetailPaneControl()
    {
        InitializeComponent();
        BuildWeekdayButtons();
        ActualThemeChanged += (_, _) => RefreshDisabledControlThemes();
    }

    private void RefreshDisabledControlThemes()
    {
        // Work around WinUI 3 caching stale Disabled VisualState brushes on disabled controls across theme switches.
        if (!UrgentToggle.IsEnabled)
        {
            UrgentToggle.IsEnabled = true;
            UrgentToggle.IsEnabled = false;
        }
        if (!TimeZoneCombo.IsEnabled)
        {
            TimeZoneCombo.IsEnabled = true;
            TimeZoneCombo.IsEnabled = false;
        }
    }

    public bool ShowChrome
    {
        get => HeaderBorder.Visibility == Visibility.Visible;
        set
        {
            HeaderBorder.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            FooterBorder.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            OuterCard.BorderThickness = value ? new Thickness(1) : new Thickness(0);
            OuterCard.CornerRadius = value ? new CornerRadius(8) : new CornerRadius(0);
            OuterCard.Background = value
                ? (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"]
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            EditorContentPanel.Padding = value
                ? new Thickness(16, 4, 16, 12)
                : new Thickness(24, 4, 24, 16);
        }
    }

    public double DialogScrollMaxHeight
    {
        get => EditorScroll.MaxHeight;
        set => EditorScroll.MaxHeight = value;
    }

    public void Bind(RemindersWorkspaceViewModel vm)
    {
        if (viewModel is not null)
            viewModel.PropertyChanged -= ViewModel_PropertyChanged;

        viewModel = vm;
        viewModel.PropertyChanged += ViewModel_PropertyChanged;
        ApplyStaticLabels();
        SyncFromViewModel();
    }

    public void FocusTitle() => TitleInput.Focus(FocusState.Programmatic);

    public void SyncDraftTitle(string text)
    {
        if (viewModel is not { IsCreatingDraft: true })
            return;
        string value = text ?? string.Empty;
        if (string.Equals(TitleInput.Text, value, StringComparison.Ordinal))
            return;
        syncingFromVm = true;
        try
        {
            TitleInput.Text = value;
            SaveButton.IsEnabled = !viewModel.IsSavingDetails && !string.IsNullOrWhiteSpace(value);
        }
        finally { syncingFromVm = false; }
    }

    public bool HasUnsavedChanges()
    {
        if (viewModel is null || !viewModel.HasSelectedReminder)
            return false;

        if (viewModel.IsCreatingDraft)
        {
            return !string.IsNullOrWhiteSpace(TitleInput.Text)
                || !string.IsNullOrWhiteSpace(NotesInput.Text)
                || !string.IsNullOrWhiteSpace(UrlInput.Text)
                || DatePicker.Date.HasValue
                || FlagToggle.IsOn
                || PriorityCombo.SelectedIndex > 0
                || viewModel.EditTags.Count > 0;
        }

        if (viewModel.SelectedReminder is not { } item)
            return false;

        DateOnly? uiDate = DatePicker.Date is DateTimeOffset dt ? DateOnly.FromDateTime(dt.LocalDateTime) : null;
        return !string.Equals(TitleInput.Text.Trim(), item.Title, StringComparison.Ordinal)
            || !string.Equals(NotesInput.Text.Trim(), item.Notes, StringComparison.Ordinal)
            || FlagToggle.IsOn != item.IsFlagged
            || Math.Max(0, PriorityCombo.SelectedIndex) != item.Priority
            || uiDate != item.Date;
    }

    public async Task<bool> CommitAsync()
    {
        if (viewModel is null)
            return false;

        PushToViewModel();
        bool ok = await viewModel.SaveDetailsAsync();
        if (ok)
        {
            SyncFromViewModel();
            Saved?.Invoke(this, EventArgs.Empty);
        }
        return ok;
    }

    private void BuildWeekdayButtons()
    {
        WeekdaysGrid.ColumnDefinitions.Clear();
        WeekdaysGrid.Children.Clear();
        string[] names = CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames;
        for (int i = 0; i < 7; i++)
        {
            WeekdaysGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var btn = new ToggleButton
            {
                Content = names[i],
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinWidth = 0,
                Padding = new Thickness(0, 4, 0, 4),
                FontSize = 11,
                Tag = i + 1,
            };
            Grid.SetColumn(btn, i);
            WeekdaysGrid.Children.Add(btn);
            weekdayButtons[i] = btn;
        }
    }

    private void ApplyStaticLabels()
    {
        if (viewModel is null)
            return;

        HeaderTitleText.Text = viewModel.Text("Details");
        EmptyHintText.Text = viewModel.Text("InspectorEmptyHint");
        TitleInput.Header = viewModel.Text("Title");
        NotesInput.Header = viewModel.Text("Notes");
        DatePicker.Header = viewModel.Text("DueDate");
        ToolTipService.SetToolTip(ClearDateButton, viewModel.Text("ClearDate"));
        AllDayCheck.Content = viewModel.Text("AllDay");
        DueTimePicker.Header = viewModel.Text("DueTime");
        TimeZoneCombo.Header = viewModel.Text("TimeZoneLabel");
        ToolTipService.SetToolTip(TimeZoneCombo, viewModel.Text("SdkReadOnlyHint"));
        EarlyAlertCombo.Header = viewModel.Text("EarlyAlert");
        EarlyAlertCombo.ItemsSource = ReminderRepeatHelper.EarlyAlertPresets
            .Select(p => viewModel.Text(p.ResourceKey)).ToArray();

        RepeatPresetCombo.Header = viewModel.Text("Repeat");
        RepeatPresetCombo.ItemsSource = ReminderRepeatHelper.Presets
            .Select(p => viewModel.Text(p.ResourceKey)).ToArray();

        CustomFrequencyCombo.Header = viewModel.Text("RepeatFrequency");
        CustomFrequencyCombo.ItemsSource = new[]
        {
            viewModel.Text("RepeatHourly"),
            viewModel.Text("RepeatDaily"),
            viewModel.Text("RepeatWeekly"),
            viewModel.Text("RepeatMonthly"),
            viewModel.Text("RepeatYearly"),
        };
        CustomIntervalBox.Header = viewModel.Text("RepeatInterval");
        WeekdaysLabel.Text = viewModel.Text("RepeatWeekdaysPick");
        EndRepeatDatePicker.Header = viewModel.Text("RepeatEndDate");
        ToolTipService.SetToolTip(ClearEndRepeatButton, viewModel.Text("ClearDate"));

        ListCombo.Header = viewModel.Text("MoveToList");
        SectionCombo.Header = viewModel.Text("MoveToSection");
        PriorityCombo.Header = viewModel.Text("Priority");
        PriorityCombo.ItemsSource = new[]
        {
            viewModel.Text("Priority0"),
            viewModel.Text("Priority1"),
            viewModel.Text("Priority2"),
            viewModel.Text("Priority3"),
        };
        FlagToggle.Header = viewModel.Text("FlagLabel");
        FlagToggle.OnContent = viewModel.Text("CloudToggleOn");
        FlagToggle.OffContent = viewModel.Text("CloudToggleOff");
        UrgentToggle.Header = viewModel.Text("UrgentLabel");
        UrgentToggle.OnContent = viewModel.Text("CloudToggleOn");
        UrgentToggle.OffContent = viewModel.Text("CloudToggleOff");
        ToolTipService.SetToolTip(UrgentToggle, viewModel.Text("SdkReadOnlyHint"));
        TagsLabel.Text = viewModel.Text("Tags");
        NewTagBox.PlaceholderText = viewModel.Text("AddTagPlaceholder");
        AddTagButton.Content = viewModel.Text("AddTagButton");
        UrlInput.Header = viewModel.Text("UrlLabel");
        UrlInput.PlaceholderText = viewModel.Text("UrlPlaceholder");
        ToolTipService.SetToolTip(OpenUrlButton, viewModel.Text("OpenUrl"));
        AttachmentsLabel.Text = viewModel.Text("AttachmentsLabel");
        MoreInfoLabel.Text = viewModel.Text("MoreInfoLabel");
        DeleteButtonText.Text = viewModel.Text("Delete");
        SaveButton.Content = viewModel.Text("Save");
        ToolTipService.SetToolTip(DeleteButton, viewModel.Text("DeleteReminder"));
        ToolTipService.SetToolTip(ClosePaneButton, viewModel.Text("Close"));
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (viewModel is null)
            return;

        switch (e.PropertyName)
        {
            case nameof(RemindersWorkspaceViewModel.SelectedReminder):
            case nameof(RemindersWorkspaceViewModel.IsCreatingDraft):
                if (!pushingToVm && !viewModel.IsSavingDetails)
                    SyncFromViewModel();
                break;
            case nameof(RemindersWorkspaceViewModel.DetailHeaderTitle):
                HeaderTitleText.Text = viewModel.DetailHeaderTitle;
                break;
            case nameof(RemindersWorkspaceViewModel.EditTags):
                if (!pushingToVm)
                    RebuildTagChips();
                break;
            case nameof(RemindersWorkspaceViewModel.DetailSections):
                if (!pushingToVm)
                    RefreshSectionCombo();
                break;
            case nameof(RemindersWorkspaceViewModel.IsLoadingDetails):
                UpdateBusyState();
                if (!viewModel.IsLoadingDetails && !pushingToVm && !viewModel.IsSavingDetails)
                    SyncFromViewModel();
                break;
            case nameof(RemindersWorkspaceViewModel.IsSavingDetails):
                UpdateBusyState();
                break;
            case nameof(RemindersWorkspaceViewModel.DetailError):
                ErrorInfoBar.Message = viewModel.DetailError;
                ErrorInfoBar.IsOpen = viewModel.HasDetailError;
                break;
        }
    }

    private void SyncFromViewModel()
    {
        if (viewModel is null)
            return;

        syncingFromVm = true;
        try
        {
            bool hasItem = viewModel.HasSelectedReminder;
            string? currentKey = viewModel.IsCreatingDraft ? "__draft__" : viewModel.SelectedReminder?.Id;
            bool stateChanged = hasInitializedDisplayState && !string.Equals(lastDisplayedKey, currentKey, StringComparison.Ordinal);
            lastDisplayedKey = currentKey;
            hasInitializedDisplayState = true;

            HeaderTitleText.Text = viewModel.DetailHeaderTitle;
            EmptySelectionPanel.Visibility = hasItem ? Visibility.Collapsed : Visibility.Visible;
            EditorScroll.Visibility = hasItem ? Visibility.Visible : Visibility.Collapsed;
            if (stateChanged && ShowChrome)
            {
                if (hasItem)
                    MotionHelper.PlayEntrance(EditorScroll, offsetY: 10f, durationMs: 180);
                else
                    MotionHelper.PlayEntrance(EmptySelectionPanel, offsetY: 8f, durationMs: 160);
            }
            SaveButton.IsEnabled = hasItem && !string.IsNullOrWhiteSpace(viewModel.EditTitle);
            DeleteButton.Visibility = viewModel.CanDeleteSelected ? Visibility.Visible : Visibility.Collapsed;
            DeleteButton.IsEnabled = viewModel.CanDeleteSelected;
            UpdateBusyState();

            ErrorInfoBar.Message = viewModel.DetailError;
            ErrorInfoBar.IsOpen = viewModel.HasDetailError;

            if (!hasItem)
                return;

            TitleInput.Text = viewModel.EditTitle;
            NotesInput.Text = viewModel.EditNotes;
            DatePicker.Date = viewModel.EditDate is DateOnly d
                ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue))
                : null;
            AllDayCheck.IsChecked = viewModel.EditAllDay;
            DueTimePicker.Time = viewModel.EditTime;
            UpdateDateTimeEnabled();

            EarlyAlertCombo.SelectedIndex = Math.Clamp(viewModel.EditEarlyAlertIndex, 0, ReminderRepeatHelper.EarlyAlertPresets.Count - 1);

            int repeatIdx = 0;
            for (int i = 0; i < ReminderRepeatHelper.Presets.Count; i++)
            {
                if (ReminderRepeatHelper.Presets[i].Key == viewModel.EditRepeatPresetKey)
                {
                    repeatIdx = i;
                    break;
                }
            }
            RepeatPresetCombo.SelectedIndex = repeatIdx;

            int freqIdx = Array.IndexOf(FrequencyValues, viewModel.EditCustomFrequency);
            CustomFrequencyCombo.SelectedIndex = freqIdx >= 0 ? freqIdx : 2;
            CustomIntervalBox.Value = viewModel.EditCustomInterval;
            weekdayButtons[0].IsChecked = viewModel.DaySun;
            weekdayButtons[1].IsChecked = viewModel.DayMon;
            weekdayButtons[2].IsChecked = viewModel.DayTue;
            weekdayButtons[3].IsChecked = viewModel.DayWed;
            weekdayButtons[4].IsChecked = viewModel.DayThu;
            weekdayButtons[5].IsChecked = viewModel.DayFri;
            weekdayButtons[6].IsChecked = viewModel.DaySat;
            EndRepeatDatePicker.Date = viewModel.EditRepeatEndDate is DateOnly end
                ? new DateTimeOffset(end.ToDateTime(TimeOnly.MinValue))
                : null;
            UpdateRepeatVisibility();

            ListCombo.ItemsSource = viewModel.Lists.Select(l => l.Name).ToArray();
            ListCombo.SelectedIndex = viewModel.EditListIndex;
            RefreshSectionCombo();

            PriorityCombo.SelectedIndex = Math.Clamp(viewModel.EditPriority, 0, 3);
            FlagToggle.IsOn = viewModel.EditFlagged;
            UrgentToggle.IsOn = viewModel.DetailUrgent;
            SyncTimeZoneCombo();
            UrlInput.Text = viewModel.EditUrl;
            UpdateOpenUrlButtonState();

            RebuildTagChips();
            RebuildMoreInfoChips();
            _ = LoadImageThumbnailsAsync(viewModel.DetailImageAttachmentIds);
        }
        finally
        {
            syncingFromVm = false;
        }
    }

    private void PushToViewModel()
    {
        if (viewModel is null)
            return;

        pushingToVm = true;
        try
        {
            viewModel.EditTitle = TitleInput.Text.Trim();
            viewModel.EditNotes = NotesInput.Text;
            DateOnly? dueDate = DatePicker.Date is DateTimeOffset dt ? DateOnly.FromDateTime(dt.LocalDateTime) : null;
            viewModel.EditDate = dueDate;
            viewModel.EditAllDay = AllDayCheck.IsChecked != false;
            viewModel.EditTime = DueTimePicker.Time;
            viewModel.EditEarlyAlertIndex = dueDate.HasValue ? Math.Max(0, EarlyAlertCombo.SelectedIndex) : 0;

            int repIdx = Math.Clamp(RepeatPresetCombo.SelectedIndex, 0, ReminderRepeatHelper.Presets.Count - 1);
            viewModel.EditRepeatPresetKey = dueDate.HasValue ? ReminderRepeatHelper.Presets[repIdx].Key : "never";
            int freqIdx = Math.Clamp(CustomFrequencyCombo.SelectedIndex, 0, FrequencyValues.Length - 1);
            viewModel.EditCustomFrequency = FrequencyValues[freqIdx];
            viewModel.EditCustomInterval = double.IsNaN(CustomIntervalBox.Value) ? 1 : (int)Math.Clamp(CustomIntervalBox.Value, 1, 1000);
            viewModel.DaySun = weekdayButtons[0].IsChecked == true;
            viewModel.DayMon = weekdayButtons[1].IsChecked == true;
            viewModel.DayTue = weekdayButtons[2].IsChecked == true;
            viewModel.DayWed = weekdayButtons[3].IsChecked == true;
            viewModel.DayThu = weekdayButtons[4].IsChecked == true;
            viewModel.DayFri = weekdayButtons[5].IsChecked == true;
            viewModel.DaySat = weekdayButtons[6].IsChecked == true;
            viewModel.EditRepeatEndDate = dueDate.HasValue && EndRepeatDatePicker.Date is DateTimeOffset endDt
                ? DateOnly.FromDateTime(endDt.LocalDateTime)
                : null;

            if (ListCombo.SelectedIndex >= 0 && ListCombo.SelectedIndex < viewModel.Lists.Count)
                viewModel.EditListId = viewModel.Lists[ListCombo.SelectedIndex].Id;

            var secs = viewModel.DetailSections;
            viewModel.EditSectionId = SectionCombo.Visibility == Visibility.Visible && SectionCombo.SelectedIndex > 0
                && SectionCombo.SelectedIndex - 1 < secs.Count
                ? secs[SectionCombo.SelectedIndex - 1].Id
                : null;

            viewModel.EditPriority = Math.Clamp(PriorityCombo.SelectedIndex, 0, 3);
            viewModel.EditFlagged = FlagToggle.IsOn;
            viewModel.EditUrl = RemindersWorkspaceViewModel.NormalizeUrl(UrlInput.Text);
        }
        finally
        {
            pushingToVm = false;
        }
    }

    private void RefreshSectionCombo()
    {
        if (viewModel is null)
            return;

        var secs = viewModel.DetailSections;
        if (secs.Count == 0)
        {
            SectionCombo.Visibility = Visibility.Collapsed;
            return;
        }

        SectionCombo.Visibility = Visibility.Visible;
        var items = new List<string> { viewModel.Text("SectionNone") };
        items.AddRange(secs.Select(s => s.Title));
        SectionCombo.ItemsSource = items;
        int secIdx = viewModel.EditSectionId is null ? -1
            : secs.ToList().FindIndex(s => s.Id == viewModel.EditSectionId);
        SectionCombo.SelectedIndex = secIdx >= 0 ? secIdx + 1 : 0;
    }

    private void RebuildTagChips()
    {
        TagChipsPanel.Children.Clear();
        if (viewModel is null)
            return;

        foreach (string tag in viewModel.EditTags)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            panel.Children.Add(new TextBlock
            {
                Text = "#" + tag,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var removeBtn = new Button
            {
                Padding = new Thickness(2),
                MinWidth = 18,
                MinHeight = 18,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Content = new FontIcon { FontSize = 9, Glyph = "\uE711" },
                Tag = tag,
            };
            removeBtn.Click += async (s, _) =>
            {
                if (s is Button { Tag: string t } && viewModel is not null)
                {
                    await viewModel.RemoveTagFromSelectedAsync(t);
                    RebuildTagChips();
                }
            };
            panel.Children.Add(removeBtn);

            var chip = new Border
            {
                Padding = new Thickness(8, 2, 4, 2),
                CornerRadius = new CornerRadius(12),
                Style = (Style)Resources["DetailTagChipBorderStyle"],
                BorderThickness = new Thickness(1),
                Child = panel,
            };
            TagChipsPanel.Children.Add(chip);
        }
    }

    private void RebuildMoreInfoChips()
    {
        MoreInfoChipsPanel.Children.Clear();
        if (viewModel is null || !viewModel.HasReadOnlyMoreInfo)
        {
            MoreInfoSection.Visibility = Visibility.Collapsed;
            return;
        }

        MoreInfoSection.Visibility = Visibility.Visible;
        if (viewModel.DetailLocationText.Length > 0)
            AddReadOnlyRow("\uE707", viewModel.DetailLocationText);
        if (viewModel.DetailMessagingText.Length > 0)
            AddReadOnlyRow("\uE8BD", viewModel.DetailMessagingText);
    }

    private void SyncTimeZoneCombo()
    {
        if (viewModel is null)
            return;

        string rawTz = viewModel.SelectedReminder?.TimeZone ?? string.Empty;
        string display;
        if (!string.IsNullOrWhiteSpace(rawTz) && TimeZoneInfo.TryFindSystemTimeZoneById(rawTz, out TimeZoneInfo? tz))
            display = FormatTimeZoneDisplay(rawTz, tz);
        else
            display = FormatTimeZoneDisplay(
                TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out string? iana) ? iana : TimeZoneInfo.Local.Id,
                TimeZoneInfo.Local);

        TimeZoneCombo.ItemsSource = new[] { display };
        TimeZoneCombo.SelectedIndex = 0;
    }

    private static string FormatTimeZoneDisplay(string label, TimeZoneInfo tz)
    {
        TimeSpan offset = tz.GetUtcOffset(DateTimeOffset.Now);
        string sign = offset >= TimeSpan.Zero ? "+" : "-";
        TimeSpan abs = offset.Duration();
        string gmt = abs == TimeSpan.Zero
            ? "GMT"
            : abs.Minutes == 0
                ? $"GMT{sign}{(int)abs.TotalHours}"
                : $"GMT{sign}{(int)abs.TotalHours}:{abs.Minutes:D2}";
        return $"{label} ({gmt})";
    }

    private void AddReadOnlyRow(string glyph, string text)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var icon = new FontIcon
        {
            Glyph = glyph,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0),
            Style = (Style)Resources["DetailInfoCardIconStyle"],
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var label = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Resources["DetailInfoCardTextStyle"],
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);

        var card = new Border
        {
            Style = (Style)Resources["DetailInfoCardBorderStyle"],
            Child = grid,
        };
        if (viewModel is not null)
            ToolTipService.SetToolTip(card, viewModel.Text("SdkReadOnlyHint"));
        MoreInfoChipsPanel.Children.Add(card);
    }

    private async Task LoadImageThumbnailsAsync(IReadOnlyList<string> ids)
    {
        int req = ++imageRequest;
        AttachmentsPanel.Children.Clear();
        if (viewModel is null || ids.Count == 0)
        {
            AttachmentsSection.Visibility = Visibility.Collapsed;
            return;
        }

        AttachmentsSection.Visibility = Visibility.Visible;
        foreach (string id in ids.Take(6))
        {
            byte[]? bytes = await viewModel.LoadReminderAttachmentBytesAsync(id);
            if (req != imageRequest || bytes is null || bytes.Length == 0)
                continue;

            var bmp = await DecodeBitmapAsync(bytes);
            if (req != imageRequest || bmp is null)
                continue;

            var img = new Image
            {
                Source = bmp,
                Width = 84,
                Height = 84,
                Stretch = Stretch.UniformToFill,
            };
            var menu = new MenuFlyout();
            var downloadItem = new MenuFlyoutItem
            {
                Text = viewModel.Text("AttachmentDownload"),
                Icon = new FontIcon { Glyph = "\uE896" },
            };
            downloadItem.Click += async (_, _) => await SaveImageAttachmentAsync(id, bytes);
            menu.Items.Add(downloadItem);

            var openItem = new MenuFlyoutItem
            {
                Text = viewModel.Text("AttachmentOpen"),
                Icon = new FontIcon { Glyph = "\uE8A7" },
            };
            openItem.Click += async (_, _) => await OpenImageAttachmentAsync(id, bytes);
            menu.Items.Add(openItem);

            var btn = new Button
            {
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Content = img,
                ContextFlyout = menu,
                Tag = (id, bytes),
            };
            btn.Click += async (s, _) =>
            {
                if (s is Button { Tag: ValueTuple<string, byte[]> payload })
                    await ShowImageLightboxAsync(payload.Item1, payload.Item2);
            };
            AttachmentsPanel.Children.Add(btn);
        }

        if (AttachmentsPanel.Children.Count == 0)
            AttachmentsSection.Visibility = Visibility.Collapsed;
    }

    private async Task ShowImageLightboxAsync(string attachmentId, byte[] bytes)
    {
        var bmp = await DecodeBitmapAsync(bytes);
        if (bmp is null || XamlRoot is null || viewModel is null || bmp.PixelWidth <= 0 || bmp.PixelHeight <= 0)
            return;

        double scale = XamlRoot.RasterizationScale > 0 ? XamlRoot.RasterizationScale : 1.0;
        double naturalWidth = Math.Max(1, bmp.PixelWidth / scale);
        double naturalHeight = Math.Max(1, bmp.PixelHeight / scale);

        double viewportWidth = XamlRoot.Size.Width > 0 ? XamlRoot.Size.Width : 1200;
        double viewportHeight = XamlRoot.Size.Height > 0 ? XamlRoot.Size.Height : 800;
        double maxDialogWidth = Math.Max(420, viewportWidth * 0.90);
        double maxDialogHeight = Math.Max(340, viewportHeight * 0.90);
        double maxImageWidth = Math.Max(320, maxDialogWidth - 56);
        double maxImageHeight = Math.Max(220, maxDialogHeight - 160);

        double fit = Math.Min(1.0, Math.Min(maxImageWidth / naturalWidth, maxImageHeight / naturalHeight));
        var image = new Image
        {
            Source = bmp,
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
            Title = viewModel.Text("AttachmentsLabel"),
            Content = container,
            PrimaryButtonText = viewModel.Text("AttachmentOpen"),
            SecondaryButtonText = viewModel.Text("AttachmentSaveCopy"),
            CloseButtonText = viewModel.Text("Close"),
            DefaultButton = ContentDialogButton.Close,
        }.EnableEscapeClose();
        dialog.Resources["ContentDialogMinWidth"] = 368.0;
        dialog.Resources["ContentDialogMaxWidth"] = maxDialogWidth;
        dialog.Resources["ContentDialogMaxHeight"] = maxDialogHeight;

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            await OpenImageAttachmentAsync(attachmentId, bytes);
        else if (result == ContentDialogResult.Secondary)
            await SaveImageAttachmentAsync(attachmentId, bytes);
    }

    private async Task OpenImageAttachmentAsync(string attachmentId, byte[] bytes)
    {
        try
        {
            string ext = DetectImageExtension(bytes);
            string folderPath = Path.Combine(Path.GetTempPath(), "Floud", "ReminderAttachments", attachmentId);
            Directory.CreateDirectory(folderPath);
            string fullPath = Path.Combine(folderPath, "attachment" + ext);
            await File.WriteAllBytesAsync(fullPath, bytes);
            StorageFile storageFile = await StorageFile.GetFileFromPathAsync(fullPath);
            await Launcher.LaunchFileAsync(storageFile);
        }
        catch
        {
        }
    }

    private async Task SaveImageAttachmentAsync(string attachmentId, byte[] bytes)
    {
        if (XamlRoot is null)
            return;

        try
        {
            string ext = DetectImageExtension(bytes);
            var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
            {
                SuggestedFileName = "reminder-image",
            };
            picker.FileTypeChoices.Add(ext.TrimStart('.').ToUpperInvariant(), [ext]);
            PickFileResult? destination = await picker.PickSaveFileAsync();
            if (destination is not null && !string.IsNullOrWhiteSpace(destination.Path))
                await File.WriteAllBytesAsync(destination.Path, bytes);
        }
        catch
        {
        }
    }

    private static string DetectImageExtension(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return ".png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ".jpg";
        if (bytes.Length >= 4 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
            return ".gif";
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46)
            return ".webp";
        return ".jpg";
    }

    private static async Task<BitmapImage?> DecodeBitmapAsync(byte[] bytes)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(stream);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void UpdateBusyState()
    {
        if (viewModel is null)
            return;
        bool busy = viewModel.IsLoadingDetails || viewModel.IsSavingDetails;
        BusyRing.IsActive = busy;
        BusyRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = !busy && viewModel.HasSelectedReminder && !string.IsNullOrWhiteSpace(TitleInput.Text);
    }

    private void UpdateDateTimeEnabled()
    {
        bool hasDate = DatePicker.Date.HasValue;
        bool hasTime = hasDate && AllDayCheck.IsChecked == false;
        AllDayCheck.IsEnabled = hasDate;
        DueTimePicker.IsEnabled = hasTime;
        TimeZoneCombo.Visibility = hasTime ? Visibility.Visible : Visibility.Collapsed;
        ClearDateButton.IsEnabled = hasDate;
        EarlyAlertCombo.IsEnabled = hasDate;
        if (!hasDate)
        {
            if (EarlyAlertCombo.SelectedIndex > 0)
                EarlyAlertCombo.SelectedIndex = 0;
            if (RepeatPresetCombo.SelectedIndex > 0)
                RepeatPresetCombo.SelectedIndex = 0;
            EndRepeatDatePicker.Date = null;
        }
    }

    private void UpdateRepeatVisibility()
    {
        int idx = Math.Clamp(RepeatPresetCombo.SelectedIndex, 0, ReminderRepeatHelper.Presets.Count - 1);
        string key = ReminderRepeatHelper.Presets[idx].Key;
        bool isNever = key == "never";
        bool isCustom = key == "custom";
        CustomRepeatPanel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        EndRepeatRow.Visibility = isNever ? Visibility.Collapsed : Visibility.Visible;
        ClearEndRepeatButton.IsEnabled = EndRepeatDatePicker.Date.HasValue;

        int freqIdx = Math.Clamp(CustomFrequencyCombo.SelectedIndex, 0, FrequencyValues.Length - 1);
        WeekdaysPanel.Visibility = isCustom && FrequencyValues[freqIdx] == 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TitleInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!syncingFromVm && viewModel is not null)
        {
            SaveButton.IsEnabled = !viewModel.IsSavingDetails && !string.IsNullOrWhiteSpace(TitleInput.Text);
            if (viewModel.IsCreatingDraft && ShowChrome && !string.Equals(viewModel.DraftTitle, TitleInput.Text, StringComparison.Ordinal))
                viewModel.DraftTitle = TitleInput.Text;
        }
    }

    private void DatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (!syncingFromVm)
        {
            UpdateDateTimeEnabled();
            UpdateRepeatVisibility();
        }
    }

    private void ClearDateButton_Click(object sender, RoutedEventArgs e)
    {
        DatePicker.Date = null;
        EarlyAlertCombo.SelectedIndex = 0;
        RepeatPresetCombo.SelectedIndex = 0;
        EndRepeatDatePicker.Date = null;
        UpdateDateTimeEnabled();
        UpdateRepeatVisibility();
    }

    private void AllDayCheck_Click(object sender, RoutedEventArgs e)
    {
        if (!syncingFromVm)
            UpdateDateTimeEnabled();
    }

    private void RepeatPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingFromVm)
            return;

        // Apple Reminders requires a due date for repeating reminders; default to today when picking a repeat rule.
        if (RepeatPresetCombo.SelectedIndex > 0 && !DatePicker.Date.HasValue)
        {
            syncingFromVm = true;
            try
            {
                DatePicker.Date = new DateTimeOffset(DateTime.Today);
                UpdateDateTimeEnabled();
            }
            finally
            {
                syncingFromVm = false;
            }
        }
        UpdateRepeatVisibility();
    }

    private void CustomFrequencyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!syncingFromVm)
            UpdateRepeatVisibility();
    }

    private void EndRepeatDatePicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (!syncingFromVm)
            ClearEndRepeatButton.IsEnabled = EndRepeatDatePicker.Date.HasValue;
    }

    private void ClearEndRepeatButton_Click(object sender, RoutedEventArgs e)
    {
        EndRepeatDatePicker.Date = null;
        ClearEndRepeatButton.IsEnabled = false;
    }

    private void ListCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingFromVm || viewModel is null)
            return;
        if (ListCombo.SelectedIndex >= 0 && ListCombo.SelectedIndex < viewModel.Lists.Count)
        {
            viewModel.EditListId = viewModel.Lists[ListCombo.SelectedIndex].Id;
            RefreshSectionCombo();
        }
    }

    private void NewTagBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (viewModel is null || args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            return;
        string q = sender.Text.Trim().TrimStart('#');
        sender.ItemsSource = viewModel.AvailableTagNames
            .Where(t => !viewModel.EditTags.Contains(t, StringComparer.OrdinalIgnoreCase)
                && (q.Length == 0 || t.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            .Take(8)
            .ToArray();
    }

    private async void NewTagBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        string value = (args.ChosenSuggestion as string) ?? args.QueryText;
        await AddTagAsync(value);
    }

    private async void AddTagButton_Click(object sender, RoutedEventArgs e) => await AddTagAsync(NewTagBox.Text);

    private async Task AddTagAsync(string text)
    {
        if (viewModel is null || string.IsNullOrWhiteSpace(text))
            return;
        await viewModel.AddTagToSelectedAsync(text);
        NewTagBox.Text = string.Empty;
        RebuildTagChips();
    }

    private void UrlInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!syncingFromVm)
            UpdateOpenUrlButtonState();
    }

    private void UpdateOpenUrlButtonState()
    {
        string normalized = RemindersWorkspaceViewModel.NormalizeUrl(UrlInput.Text);
        OpenUrlButton.IsEnabled = Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri)
            && uri.Scheme is "http" or "https" or "mailto";
    }

    private async void OpenUrlButton_Click(object sender, RoutedEventArgs e)
    {
        string normalized = RemindersWorkspaceViewModel.NormalizeUrl(UrlInput.Text);
        if (Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri)
            && uri.Scheme is "http" or "https" or "mailto")
        {
            await Launcher.LaunchUriAsync(uri);
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e) => await CommitAsync();

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (viewModel?.SelectedReminder is { } entry)
            DeleteRequested?.Invoke(this, entry);
    }

    private void ClosePaneButton_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
