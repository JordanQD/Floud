using Floud.UI;
using Floud.UI.Controls;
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
    private bool isTagsExpanded;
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
        AppUpdateCoordinator.StartBackgroundUpdateCheck(
            DispatcherQueue,
            ViewModel.IsPreview,
            ViewModel.Account.Text,
            FloatingToast,
            () => _ = OpenSettingsAsync());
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
        ViewModel.TagFolders.CollectionChanged += (_, _) =>
        {
            if (ViewModel.IsReady)
                RefreshFolderNavigation();
        };
        InitializeSidebarFooter();
        ViewModel.Groups.CollectionChanged += (_, _) => SyncNotesListSelection();
        ViewModel.ListTransitionRequested += (_, _) => MotionHelper.PlayEntrance(NotesList);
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

    private static string GetFolderGlyph(FolderKind kind) => kind switch
    {
        FolderKind.All => "\uE7C3",
        FolderKind.Trash => "\uE74D",
        FolderKind.Tag => string.Empty,
        _ => "\uE8B7",
    };

    private void InitializeSidebarFooter()
    {
        FolderNavigation.FooterItems.Clear();
        FolderNavigation.FooterItems.Add(new FloudSidebarItemModel
        {
            Id = "new-folder",
            Text = ViewModel.Text("NewFolderText"),
            IconGlyph = "\uE8F4",
            IsSelectable = false,
        });
        FolderNavigation.FooterItems.Add(new FloudSidebarItemModel
        {
            Id = "settings",
            Text = ViewModel.Text("SettingsText"),
            CustomIconFactory = () => new AnimatedIcon
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(2, 0, 2, 0),
                Source = new Microsoft.UI.Xaml.Controls.AnimatedVisuals.AnimatedSettingsVisualSource(),
                FallbackIconSource = new SymbolIconSource { Symbol = Symbol.Setting },
            },
            IsSelectable = true,
        });
    }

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
                FolderNavigation.CanInteract = ViewModel.CanBrowse;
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
                    FloatingToast.Dismiss();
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
                if (ViewModel.SelectedNote is { } selected)
                    NotesList.ScrollIntoView(selected);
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
            var model = new FloudSidebarItemModel
            {
                Id = folder.Id,
                Text = folder.Name,
                Count = folder.Count,
                IconGlyph = GetFolderGlyph(folder.Kind),
                CanReorder = folder.Kind == FolderKind.Folder && !folder.IsDefault,
                IsShared = folder.IsShared,
                SharedBy = folder.SharedBy,
                Tag = folder,
            };
            folder.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(NotesFolder.Name))
                    model.Text = folder.Name;
                else if (args.PropertyName == nameof(NotesFolder.Count))
                    model.Count = folder.Count;
            };
            FolderNavigation.MenuItems.Add(model);
        }

        if (ViewModel.TagFolders.Count > 0)
        {
            FolderNavigation.MenuItems.Add(new FloudSidebarItemModel { Id = "sep-tags", IsSeparator = true });
            bool expanded = isTagsExpanded || ViewModel.SelectedFolder.Kind == FolderKind.Tag;
            isTagsExpanded = expanded;
            FolderNavigation.MenuItems.Add(new FloudSidebarItemModel
            {
                Id = "tags-group",
                Text = ViewModel.Text("TagsSectionTitle"),
                IconGlyph = "\uE8EC",
                IsExpandable = true,
                IsSelectable = false,
                IsExpanded = expanded,
            });

            if (expanded)
            {
                foreach (NotesFolder tagFolder in ViewModel.TagFolders)
                {
                    var tagModel = new FloudSidebarItemModel
                    {
                        Id = tagFolder.Id,
                        Text = tagFolder.Name,
                        Count = tagFolder.Count,
                        IndentWidth = 28,
                        Tag = tagFolder,
                    };
                    tagFolder.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(NotesFolder.Count))
                            tagModel.Count = tagFolder.Count;
                    };
                    FolderNavigation.MenuItems.Add(tagModel);
                }
            }
        }

        SelectCurrentFolderItem();
    }

    private void SelectCurrentFolderItem()
    {
        if (isSettingsOpen)
        {
            FolderNavigation.SelectById("settings");
            return;
        }

        FolderNavigation.SelectById(ViewModel.SelectedFolder.Id);
    }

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

    private async void FolderNavigation_ItemInvoked(object? sender, FloudSidebarItemModel item)
    {
        if (item.Id == "tags-group")
        {
            isTagsExpanded = !isTagsExpanded;
            RefreshFolderNavigation();
            return;
        }

        if (item.Id == "settings")
        {
            if (!isSettingsOpen)
                await OpenSettingsAsync();
            SelectCurrentFolderItem();
            if (!FolderNavigation.IsExpandedDisplayMode)
                FolderNavigation.IsPaneOpen = false;
            return;
        }

        if (item.Id == "new-folder")
        {
            if (ViewModel.CanCreateFolder)
                await AddFolderAsync();
            return;
        }

        if (!ViewModel.CanBrowse || item.Tag is not NotesFolder folder)
            return;

        SetSettingsOpen(false);
        if (await FlushEditorAsync())
            await ViewModel.SelectFolderAsync(folder);
        SelectCurrentFolderItem();
        showCompactDetail = false;
        if (!FolderNavigation.IsExpandedDisplayMode)
            FolderNavigation.IsPaneOpen = false;
        UpdateLayoutForWidth();
    }

    private void FolderNavigation_ItemReordered(object? sender, SidebarItemReorderedEventArgs args)
    {
        ViewModel.ReorderFolder(args.SourceId, args.TargetId, args.InsertAfter);
    }

    private void FolderNavigation_ItemContextRequested(object? sender, SidebarItemContextEventArgs args)
    {
        if (!ViewModel.CanBrowse || args.Item.Tag is not NotesFolder { Kind: FolderKind.Folder, IsDefault: false } folder)
            return;

        var menu = new MenuFlyout();
        AddMenuItem(menu, "RenameFolderText", async () => await RenameFolderAsync(folder),
            ViewModel.CanRenameFolder(folder));
        AddMenuItem(menu, "DeleteFolderText", async () => await DeleteFolderAsync(folder),
            ViewModel.CanRemoveFolder(folder));
        ShowContextMenu(menu, args.Anchor, args.RawArgs);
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
        if (!FolderNavigation.IsExpandedDisplayMode)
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
            await ViewModel.RenameFolderAsync(folder, name);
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

    private void ShowActionStatus(string message, InfoBarSeverity severity) =>
        FloatingToast.Show(message, severity);

    private ContentDialog CreateDialog(string titleKey, string primaryKey, object content) => new ContentDialog
    {
        XamlRoot = XamlRoot,
        RequestedTheme = ActualTheme,
        Title = ViewModel.Text(titleKey),
        Content = content,
        PrimaryButtonText = ViewModel.Text(primaryKey),
        CloseButtonText = ViewModel.Text("CancelText"),
        DefaultButton = ContentDialogButton.Close,
    }.EnableEscapeClose();
}
