using Floud.UI;
using System.ComponentModel;
using Floud.Notes.Library;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Floud.Notes;

public sealed partial class NotesWorkspacePage : Page
{
    private const double SideBySideWidth = 720;
    private const double ShellTitleSyncButtonInset = 50;
    private const double ShellTitleNoSyncInset = 10;
    private bool showCompactDetail;
    private bool isSettingsOpen;
    private bool syncingListSelection;
    private bool syncingFilterControls;
    private float? shellTitleOpacity;

    public NotesWorkspacePage(NotesWorkspaceViewModel viewModel, nint windowHandle)
    {
        ViewModel = viewModel;
        this.windowHandle = windowHandle;
        InitializeComponent();
        ConfigureBodyEditor();
        SortByModifiedItem.Text = ViewModel.Text("SortByModifiedText");
        SortByCreatedItem.Text = ViewModel.Text("SortByCreatedText");
        SortByTitleItem.Text = ViewModel.Text("SortByTitleText");
        GroupByDateItem.Text = ViewModel.Text("GroupByDateText");
        ManageRefusedButton.Content = ViewModel.Account.Text("CloudManageButton");
        ShellTitleText.Text = ViewModel.Text("AppTitle");
        TitleBarSyncButton.Description = ViewModel.Text("CloudSyncRunning");
        SettingsView.Configure(this, ViewModel.Account, ViewModel.Text("AppTitle"), ViewModel.IsPreview);
        UpdateTitleHostSyncInset();
        SetShellTitleFaded(ViewModel.Account.IsSyncing);
        ConfigureSearchChrome();
        ViewModel.IsDarkTheme = ActualTheme == ElementTheme.Dark;
        ActualThemeChanged += (_, _) =>
        {
            ViewModel.IsDarkTheme = ActualTheme == ElementTheme.Dark;
            ViewModel.RefreshThemeRendering();
            UpdateFormatButtons();
        };
        ViewModel.Folders.CollectionChanged += (_, _) =>
        {
            if (ViewModel.IsReady)
                RefreshFolderNavigation();
        };
        ViewModel.Groups.CollectionChanged += (_, _) => SyncNotesListSelection();
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Account.PropertyChanged += Account_PropertyChanged;
        Loaded += Workspace_Loaded;
    }

    private void Account_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CloudAccountViewModel.IsSyncing))
            SetShellTitleFaded(ViewModel.Account.IsSyncing);
        else if (args.PropertyName == nameof(CloudAccountViewModel.ShowLibrary))
            UpdateTitleHostSyncInset();
    }

    private void UpdateTitleHostSyncInset()
    {
        var margin = new Thickness(ViewModel.Account.ShowLibrary ? ShellTitleSyncButtonInset : ShellTitleNoSyncInset, 0, 0, 0);
        if (ShellTitleHost.Margin == margin)
            return;
        ShellTitleHost.Margin = margin;
        WorkspaceTitleBar.RecomputeDragRegions();
    }

    // Fades title and subtitle via Composition Opacity while the overhanging sync pill expands,
    // keeping layout columns fixed so the centered search box never shifts (Wino ShellWindow pattern).
    private void SetShellTitleFaded(bool isFaded)
    {
        float targetOpacity = isFaded ? 0f : 1f;
        if (shellTitleOpacity is not null && Math.Abs(shellTitleOpacity.Value - targetOpacity) < 0.001f)
            return;

        shellTitleOpacity = targetOpacity;
        var visual = ElementCompositionPreview.GetElementVisual(ShellTitleHost);
        var compositor = visual.Compositor;

        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(1f, targetOpacity);
        animation.Duration = TimeSpan.FromMilliseconds(isFaded ? 140 : 220);
        if (!isFaded)
            animation.DelayTime = TimeSpan.FromMilliseconds(90);

        visual.StartAnimation("Opacity", animation);
    }

    public NotesWorkspaceViewModel ViewModel { get; }

    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hide(bool value) => Show(!value);
    public static Visibility ShowText(string? value) => Show(!string.IsNullOrWhiteSpace(value));
    public static bool Invert(bool value) => !value;

    private async void ManageSyncQueue_Click(object sender, RoutedEventArgs args)
    {
        if (!ViewModel.IsPreview && ViewModel.Account.ShowLibrary)
            await SyncChangesDialog.ShowAsync(this, ViewModel.Account);
    }

    private static Symbol GetFolderIcon(FolderKind kind) => kind switch
    {
        FolderKind.All => Symbol.Page,
        FolderKind.Trash => Symbol.Delete,
        _ => Symbol.Folder,
    };

    public TitleBar AppTitleBar => WorkspaceTitleBar;

    private async void Workspace_Loaded(object sender, RoutedEventArgs args)
    {
        Loaded -= Workspace_Loaded;
        ViewModel.IsDarkTheme = ActualTheme == ElementTheme.Dark;
        UpdateLayoutForWidth();
        if (ViewModel.IsPreview)
            await ViewModel.LoadAsync();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(NotesWorkspaceViewModel.IsReady):
                RefreshFolderNavigation();
                break;
            case nameof(NotesWorkspaceViewModel.SelectedFolder):
                SelectCurrentFolderItem();
                break;
            case nameof(NotesWorkspaceViewModel.CanBrowse):
                foreach (var item in FolderNavigation.MenuItems.OfType<NavigationViewItem>())
                    item.IsEnabled = ViewModel.CanBrowse;
                break;
            case nameof(NotesWorkspaceViewModel.IsComposing):
                UpdateLayoutForWidth();
                break;
            case nameof(NotesWorkspaceViewModel.NativeReaderDocument):
                RebuildNativeReader();
                break;
            case nameof(NotesWorkspaceViewModel.Groups):
                SyncNotesListSelection();
                break;
            case nameof(NotesWorkspaceViewModel.SelectedNote):
                SyncNotesListSelection();
                if (!ViewModel.IsSuppressingListSelection)
                {
                    LockedPasswordInput.Password = string.Empty;
                    ActionStatusBar.IsOpen = false;
                    ReaderScroll.ChangeView(null, 0, null, true);
                    NativeReaderScroll.ChangeView(null, 0, null, true);
                }
                break;
        }
    }

    private void SyncNotesListSelection()
    {
        syncingListSelection = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                if (!ReferenceEquals(NotesList.SelectedItem, ViewModel.SelectedNote))
                    NotesList.SelectedItem = ViewModel.SelectedNote;
            }
            finally
            {
                syncingListSelection = false;
            }
        });
    }

    private void RefreshFolderNavigation()
    {
        FolderNavigation.MenuItems.Clear();
        foreach (NotesFolder folder in ViewModel.Folders)
        {
            var item = new NavigationViewItem
            {
                Content = BuildFolderItemContent(folder),
                Icon = new SymbolIcon(GetFolderIcon(folder.Kind)),
                IsEnabled = ViewModel.CanBrowse,
                Tag = folder.Id,
            };
            AutomationProperties.SetName(item, folder.Name);
            item.ContextRequested += FolderItem_ContextRequested;
            FolderNavigation.MenuItems.Add(item);
        }
        SelectCurrentFolderItem();
    }

    private Grid BuildFolderItemContent(NotesFolder folder)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nameText = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        nameText.SetBinding(TextBlock.TextProperty, new Binding { Source = folder, Path = new PropertyPath(nameof(NotesFolder.Name)) });

        if (folder.IsShared)
        {
            var sharedIcon = new FontIcon
            {
                Glyph = "\uE716",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)Resources["ReaderCardTrailingIconStyle"],
            };
            if (!string.IsNullOrWhiteSpace(folder.SharedBy))
                ToolTipService.SetToolTip(sharedIcon, folder.SharedBy);
            Grid.SetColumn(sharedIcon, 1);
            grid.Children.Add(sharedIcon);
        }

        var countText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)Resources["ReaderCardSubtitleStyle"],
            Text = folder.Count > 0 ? folder.Count.ToString() : string.Empty,
        };
        folder.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(NotesFolder.Count))
                countText.Text = folder.Count > 0 ? folder.Count.ToString() : string.Empty;
        };

        Grid.SetColumn(nameText, 0);
        Grid.SetColumn(countText, 2);
        grid.Children.Add(nameText);
        grid.Children.Add(countText);
        return grid;
    }

    private NavigationViewItem? FindFolderItem(string id) =>
        FolderNavigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => Equals(item.Tag, id));

    private void SelectCurrentFolderItem()
    {
        if (isSettingsOpen)
            return;

        NavigationViewItem? match = FindFolderItem(ViewModel.SelectedFolder.Id);
        if (match is not null && !ReferenceEquals(FolderNavigation.SelectedItem, match))
            FolderNavigation.SelectedItem = match;
    }

    private NotesFolder? FolderForItem(NavigationViewItemBase? item) =>
        item?.Tag is string id ? ViewModel.Folders.FirstOrDefault(folder => folder.Id == id) : null;

    private void OnSizeChanged(object sender, SizeChangedEventArgs args) => UpdateLayoutForWidth();

    private void UpdateLayoutForWidth()
    {
        bool sideBySide = ActualWidth >= SideBySideWidth;
        bool showDetail = sideBySide || showCompactDetail || ViewModel.IsComposing;
        bool showList = sideBySide || !showDetail;
        ListPane.Visibility = Show(showList);
        DetailPane.Visibility = Show(showDetail);
        ListColumn.Width = sideBySide
            ? new GridLength(Math.Clamp(ActualWidth * 0.28, 265, 340))
            : showList ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DetailColumn.Width = showDetail ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ListPane.BorderThickness = new Thickness(0, 0, sideBySide ? 1 : 0, 0);
        WorkspaceTitleBar.IsBackButtonVisible = !isSettingsOpen && !sideBySide && showDetail && !ViewModel.IsComposing;
        ShellSubtitleText.Visibility = Show(ActualWidth <= 0 || ActualWidth >= 640);
        ShellTitleHost.Visibility = Show(ActualWidth <= 0 || ActualWidth >= 480);
    }

    private async void TitleBar_BackRequested(TitleBar sender, object args)
    {
        if (!await FlushEditorAsync() || !await ViewModel.FinishBodyEditAsync())
            return;

        showCompactDetail = false;
        UpdateLayoutForWidth();
        NotesList.Focus(FocusState.Programmatic);
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) =>
        FolderNavigation.IsPaneOpen = !FolderNavigation.IsPaneOpen;

    private void SetSettingsOpen(bool open)
    {
        if (isSettingsOpen == open)
            return;

        isSettingsOpen = open;
        WorkspaceContentGrid.Visibility = Show(!open);
        SettingsView.Visibility = Show(open);
        UpdateLayoutForWidth();
    }

    private async Task OpenSettingsAsync()
    {
        if (!await FlushEditorAsync())
        {
            SelectCurrentFolderItem();
            return;
        }

        SetSettingsOpen(true);
        await SettingsView.RefreshAsync();
    }

    private async void FolderNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            await OpenSettingsAsync();
            return;
        }

        if (!ViewModel.CanBrowse || FolderForItem(args.SelectedItemContainer) is not { } folder)
            return;

        SetSettingsOpen(false);
        if (await FlushEditorAsync())
            await ViewModel.SelectFolderAsync(folder);
        if (ViewModel.SelectedFolder != folder)
        {
            SelectCurrentFolderItem();
            return;
        }
        showCompactDetail = false;
        UpdateLayoutForWidth();
    }

    private async void FolderNavigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is { Tag: "cloud-sync" })
        {
            if (await FlushEditorAsync())
                await ViewModel.Account.SyncAsync(ViewModel.SelectedNote?.Id);
            return;
        }

        if (args.IsSettingsInvoked)
        {
            if (!isSettingsOpen)
                await OpenSettingsAsync();
            return;
        }

        if (ViewModel.CanCreateFolder && args.InvokedItemContainer is { Tag: "new-folder" })
        {
            await AddFolderAsync();
        }
        else if (ViewModel.CanBrowse && FolderForItem(args.InvokedItemContainer) is not null)
        {
            SetSettingsOpen(false);
            if (showCompactDetail)
            {
                showCompactDetail = false;
                UpdateLayoutForWidth();
            }
        }
    }

    private async void TitleBarSync_Click(object sender, RoutedEventArgs args)
    {
        if (await FlushEditorAsync())
            await ViewModel.Account.SyncAsync(ViewModel.SelectedNote?.Id);
    }

    private void ConfigureSearchChrome()
    {
        syncingFilterControls = true;
        try
        {
            SearchBox.PlaceholderText = ViewModel.Text("SearchPlaceholder");
            SearchBox.ScopeTooltip = ViewModel.Text("SearchScopeTooltip");
            SearchBox.FilterTooltip = ViewModel.Text("SearchFilterTooltip");
            SearchBox.ClearTooltip = ViewModel.Text("SearchClearTooltip");

            ScopeCurrentFolderItem.Text = ViewModel.Text("SearchScopeCurrentFolder");
            ScopeAllFoldersItem.Text = ViewModel.Text("SearchScopeAllFolders");
            ScopeIncludeTrashItem.Text = ViewModel.Text("SearchScopeIncludeTrash");

            FilterFlyoutTitle.Text = ViewModel.Text("FilterFlyoutTitle");
            FilterScopeLabel.Text = ViewModel.Text("FilterScopeLabel");
            FilterSortLabel.Text = ViewModel.Text("FilterSortLabel");
            FilterDateLabel.Text = ViewModel.Text("FilterDateLabel");
            FilterOnlyShowLabel.Text = ViewModel.Text("FilterOnlyShowLabel");
            FilterPinnedCheckBox.Content = ViewModel.Text("FilterPinnedOnly");
            FilterLockedCheckBox.Content = ViewModel.Text("FilterLockedOnly");
            FilterGroupByDateToggle.Header = ViewModel.Text("GroupByDateText");
            ResetFiltersButton.Content = ViewModel.Text("FilterReset");
            CloseFiltersButton.Content = ViewModel.Text("FilterDone");

            FilterScopeCombo.ItemsSource = new[]
            {
                ViewModel.Text("SearchScopeCurrentFolder"),
                ViewModel.Text("SearchScopeAllFolders"),
                ViewModel.Text("SearchScopeIncludeTrash"),
            };
            FilterScopeCombo.SelectedIndex = ViewModel.SearchScopeIndex;

            FilterSortCombo.ItemsSource = new[]
            {
                ViewModel.Text("SortByModifiedText"),
                ViewModel.Text("SortByCreatedText"),
                ViewModel.Text("SortByTitleText"),
            };
            FilterSortCombo.SelectedIndex = ViewModel.SortOrderIndex;

            FilterDateCombo.ItemsSource = new[]
            {
                ViewModel.Text("FilterDateAny"),
                ViewModel.Text("FilterDateToday"),
                ViewModel.Text("FilterDateLast7Days"),
                ViewModel.Text("FilterDateLast30Days"),
            };
            FilterDateCombo.SelectedIndex = ViewModel.DateFilterIndex;
        }
        finally
        {
            syncingFilterControls = false;
        }
    }

    private void ScopeCurrentFolder_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSearchScope(NoteSearchScope.CurrentFolder);

    private void ScopeAllFolders_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSearchScope(NoteSearchScope.AllFolders);

    private void ScopeIncludeTrash_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSearchScope(NoteSearchScope.IncludeTrash);

    private void FilterScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!syncingFilterControls && FilterScopeCombo.SelectedIndex is >= 0 and <= 2)
            ViewModel.SetSearchScope((NoteSearchScope)FilterScopeCombo.SelectedIndex);
    }

    private void FilterSortCombo_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!syncingFilterControls && FilterSortCombo.SelectedIndex is >= 0 and <= 2)
            ViewModel.SetSortOrder((NoteSortOrder)FilterSortCombo.SelectedIndex);
    }

    private void FilterDateCombo_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!syncingFilterControls && FilterDateCombo.SelectedIndex is >= 0 and <= 3)
            ViewModel.SetDateFilter((NoteDateFilter)FilterDateCombo.SelectedIndex);
    }

    private void FilterPinnedCheckBox_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetFilterPinnedOnly(FilterPinnedCheckBox.IsChecked == true);

    private void FilterLockedCheckBox_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetFilterLockedOnly(FilterLockedCheckBox.IsChecked == true);

    private void FilterGroupByDateToggle_Toggled(object sender, RoutedEventArgs args)
    {
        if (!syncingFilterControls)
            ViewModel.SetGroupByDate(FilterGroupByDateToggle.IsOn);
    }

    private void ResetFiltersButton_Click(object sender, RoutedEventArgs args) =>
        ViewModel.ResetFilters();

    private async void CloseFiltersButton_Click(object sender, RoutedEventArgs args)
    {
        SearchFilterFlyout.Hide();
        if (await FlushEditorAsync())
            await ViewModel.CommitSearchAsync();
    }

    private async void SearchBox_QuerySubmitted(object? sender, string query)
    {
        if (isSettingsOpen)
        {
            SetSettingsOpen(false);
            SelectCurrentFolderItem();
        }
        if (await FlushEditorAsync())
            await ViewModel.CommitSearchAsync();
    }

    private async void SearchBox_QueryCleared(object? sender, EventArgs args)
    {
        if (await FlushEditorAsync())
            await ViewModel.ClearCommittedSearchAsync();
    }

    private void SortByModified_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSortOrder(NoteSortOrder.ModifiedDescending);

    private void SortByCreated_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSortOrder(NoteSortOrder.CreatedDescending);

    private void SortByTitle_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetSortOrder(NoteSortOrder.TitleAscending);

    private void GroupByDate_Click(object sender, RoutedEventArgs args) =>
        ViewModel.SetGroupByDate(!ViewModel.GroupByDate);

    private void NewNoteAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!ViewModel.CanCreate)
            return;
        args.Handled = true;
        NewNote_Click(this, new RoutedEventArgs());
    }

    private void SearchAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!ViewModel.CanBrowse)
            return;
        args.Handled = true;
        showCompactDetail = false;
        UpdateLayoutForWidth();
        SearchBox.FocusInput();
    }

    private async void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (syncingListSelection || ViewModel.IsSuppressingListSelection)
        {
            if (!ReferenceEquals(NotesList.SelectedItem, ViewModel.SelectedNote))
                SyncNotesListSelection();
            return;
        }

        if (args.AddedItems.FirstOrDefault() is NoteEntry note
            && (!await FlushEditorAsync() || !await ViewModel.SelectNoteAsync(note)))
            SyncNotesListSelection();
    }

    private async void NotesList_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is not NoteEntry note || !await FlushEditorAsync() || !await ViewModel.SelectNoteAsync(note))
            return;

        showCompactDetail = true;
        UpdateLayoutForWidth();
    }

    private async void NewNote_Click(object sender, RoutedEventArgs args)
    {
        if (!await FlushEditorAsync() || !await ViewModel.BeginNewNoteAsync())
            return;

        showCompactDetail = true;
        if (FolderNavigation.DisplayMode != NavigationViewDisplayMode.Expanded)
            FolderNavigation.IsPaneOpen = false;
        UpdateLayoutForWidth();
        BodyEditor.Focus(FocusState.Programmatic);
        UpdateFormatButtons();
    }

    private async void RestoreSelectedNote_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.SelectedNote is { IsTrashed: true } note)
            await ViewModel.RestoreNoteAsync(note);
    }

    private async void DeleteSelectedPermanently_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.SelectedNote is { IsTrashed: true } note)
            await DeleteNotePermanentlyAsync(note);
    }

    private async void UnlockNote_Click(object sender, RoutedEventArgs args) =>
        await UnlockNoteAsync();

    private async void LockedPasswordInput_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == Windows.System.VirtualKey.Enter)
        {
            args.Handled = true;
            await UnlockNoteAsync();
        }
    }

    private async Task UnlockNoteAsync()
    {
        string password = LockedPasswordInput.Password;
        if (await ViewModel.UnlockSelectedNoteAsync(password))
            LockedPasswordInput.Password = string.Empty;
    }

    private async void ShowPasswordHint_Click(object sender, RoutedEventArgs args) =>
        await ViewModel.LoadPasswordHintAsync();

    private async void LockNoteNow_Click(object sender, RoutedEventArgs args) =>
        await ViewModel.LockAllNotesAsync();

    private async Task AddFolderAsync()
    {
        string? name = await PromptForFolderNameAsync("NewFolderText");
        if (name is not null)
            await ViewModel.AddFolderAsync(name);
    }

    private async Task ShowAppearanceSettingsAsync()
    {
        ElementTheme[] themes = [ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark];
        var picker = new ComboBox
        {
            Header = ViewModel.Text("AppearanceText"),
            ItemsSource = new[] { ViewModel.Text("ThemeSystem"), ViewModel.Text("ThemeLight"), ViewModel.Text("ThemeDark") },
            SelectedIndex = Array.IndexOf(themes, RequestedTheme),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetAutomationId(picker, "AppearanceTheme");
        var dialog = CreateDialog("SettingsText", "ApplyText", picker);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            RequestedTheme = themes[picker.SelectedIndex];
    }

    private void FolderItem_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!ViewModel.CanBrowse || sender is not NavigationViewItem item
            || FolderForItem(item) is not { Kind: FolderKind.Folder } folder)
            return;

        var menu = new MenuFlyout();
        AddMenuItem(menu, "RenameFolderText", async () => await RenameFolderAsync(folder));
        AddMenuItem(menu, "DeleteFolderText", async () => await DeleteFolderAsync(folder),
            ViewModel.CanRemoveFolder(folder));
        ShowContextMenu(menu, item, args);
    }

    private void NotesList_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!ViewModel.CanBrowse)
            return;

        var (note, anchor) = ContextItem<NoteEntry>(args.OriginalSource, ViewModel.SelectedNote, NotesList);
        if (note is null || note.IsDraft)
            return;

        var menu = new MenuFlyout();
        if (note.IsTrashed)
        {
            AddMenuItem(menu, "RestoreNoteText", () => ViewModel.RestoreNoteAsync(note));
            menu.Items.Add(new MenuFlyoutSeparator());
            AddMenuItem(menu, "DeletePermanentlyText", () => DeleteNotePermanentlyAsync(note));
        }
        else
        {
            AddMenuItem(menu, note.IsPinned ? "UnpinNoteText" : "PinNoteText", () => ViewModel.TogglePinAsync(note));
            AddMenuItem(menu, "MoveNoteText", async () => await MoveNoteAsync(note),
                ViewModel.GetMoveDestinations(note).Count > 0);
            if (!note.IsLocked)
                AddMenuItem(menu, "NoteExportMarkdownText", () => ExportMarkdownAsync(note));
            menu.Items.Add(new MenuFlyoutSeparator());
            AddMenuItem(menu, "DeleteNoteText", async () => await DeleteNoteAsync(note));
        }

        ShowContextMenu(menu, anchor, args);
    }

    private void AddMenuItem(MenuFlyout menu, string textKey, Func<Task> invoke, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = ViewModel.Text(textKey), IsEnabled = enabled };
        AutomationProperties.SetAutomationId(item, textKey);
        item.Click += async (_, _) =>
        {
            if (await FlushEditorAsync())
                await invoke();
        };
        menu.Items.Add(item);
    }

    private static (T? Item, FrameworkElement Anchor) ContextItem<T>(
        object originalSource, T? selected, FrameworkElement list) where T : class
    {
        for (var element = originalSource as DependencyObject;
            element is not null && element != list;
            element = VisualTreeHelper.GetParent(element))
        {
            if (element is FrameworkElement { DataContext: T item } anchor)
                return (item, anchor);
        }

        return (selected, list);
    }

    private static void ShowContextMenu(MenuFlyout menu, FrameworkElement anchor, ContextRequestedEventArgs args)
    {
        if (args.TryGetPosition(anchor, out var position))
            menu.ShowAt(anchor, new FlyoutShowOptions { Position = position });
        else
            menu.ShowAt(anchor);

        args.Handled = true;
    }

    private async Task RenameFolderAsync(NotesFolder folder)
    {
        string? name = await PromptForFolderNameAsync("RenameFolderText", folder.Name);
        if (name is not null)
        {
            await ViewModel.RenameFolderAsync(folder, name);
            if (FindFolderItem(folder.Id) is { } item)
                AutomationProperties.SetName(item, folder.Name);
        }
    }

    private async Task<string?> PromptForFolderNameAsync(string titleKey, string currentName = "")
    {
        var input = new TextBox
        {
            Header = ViewModel.Text("FolderName"),
            Text = currentName,
            MaxLength = 80,
        };
        AutomationProperties.SetAutomationId(input, "FolderNameInput");
        var dialog = CreateDialog(titleKey, "SaveText", input);
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(currentName);
        input.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(input.Text);
        dialog.Opened += (_, _) =>
        {
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text : null;
    }

    private async Task MoveNoteAsync(NoteEntry note)
    {
        var destinations = new ComboBox
        {
            Header = ViewModel.Text("DestinationFolder"),
            ItemsSource = ViewModel.GetMoveDestinations(note),
            DisplayMemberPath = nameof(NotesFolder.Name),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetAutomationId(destinations, "MoveDestination");
        var dialog = CreateDialog("MoveNoteText", "MoveText", destinations);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && destinations.SelectedItem is NotesFolder folder)
            await ViewModel.MoveNoteAsync(note, folder);
    }

    private async Task DeleteNoteAsync(NoteEntry note)
    {
        var dialog = CreateDialog("DeleteNoteText", "DeleteText",
            ViewModel.Text(ViewModel.IsPreview ? "DeleteNoteMessage" : "CloudTrashNoteMessage"));
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.ToggleTrashAsync(note);
    }

    private async Task DeleteNotePermanentlyAsync(NoteEntry note)
    {
        string message = string.Format(
            ViewModel.Text(ViewModel.IsPreview ? "DeletePermanentlyPreviewMessage" : "DeletePermanentlyCloudMessage"),
            note.Title);
        var dialog = CreateDialog("DeletePermanentlyText", "DeletePermanentlyAction", message);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.DeletePermanentlyAsync(note);
    }

    private async Task DeleteFolderAsync(NotesFolder folder)
    {
        var dialog = CreateDialog("DeleteFolderText", "DeleteText",
            ViewModel.Text(ViewModel.IsPreview ? "DeleteFolderMessage" : "CloudDeleteFolderMessage"));
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.RemoveFolderAsync(folder);
    }

    private async Task AttachFileAsync()
    {
        if (!ViewModel.CanAttachFile || !await FlushEditorAsync())
            return;

        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
        picker.FileTypeFilter.Add("*");
        StorageFile? file = await picker.PickSingleFileAsync();
        if (file is null)
            return;

        bool ok = await ViewModel.AttachFileAsync(file.Path);
        ShowActionStatus(ViewModel.Text(ok ? "AttachmentAddedNotice" : "AttachmentAddFailed"),
            ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    private async Task ExportMarkdownAsync(NoteEntry? target = null)
    {
        NoteEntry? note = target ?? ViewModel.SelectedNote;
        if (note is null)
            return;

        if (!await FlushEditorAsync())
            return;

        string? markdown = await ViewModel.ExportMarkdownAsync(note);
        if (markdown is null)
        {
            ShowActionStatus(ViewModel.Text("ExportMarkdownFailed"), InfoBarSeverity.Error);
            return;
        }

        var picker = new FileSavePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
        string stem = string.Concat((string.IsNullOrWhiteSpace(note.Title) ? "note" : note.Title)
            .Split(Path.GetInvalidFileNameChars())).Trim();
        picker.SuggestedFileName = stem.Length > 0 ? stem : "note";
        picker.FileTypeChoices.Add("Markdown", new List<string> { ".md" });
        StorageFile? destination = await picker.PickSaveFileAsync();
        if (destination is null)
            return;

        await FileIO.WriteTextAsync(destination, markdown);
        ShowActionStatus(ViewModel.Text("ExportMarkdownSuccess"), InfoBarSeverity.Success);
    }

    private void ShowActionStatus(string message, InfoBarSeverity severity)
    {
        ActionStatusBar.Severity = severity;
        ActionStatusBar.Message = message;
        ActionStatusBar.IsOpen = true;
    }

    private ContentDialog CreateDialog(string titleKey, string primaryKey, object content) => new()
    {
        XamlRoot = XamlRoot,
        RequestedTheme = ActualTheme,
        Title = ViewModel.Text(titleKey),
        Content = content,
        PrimaryButtonText = ViewModel.Text(primaryKey),
        CloseButtonText = ViewModel.Text("CancelText"),
        DefaultButton = ContentDialogButton.Close,
    };
}
