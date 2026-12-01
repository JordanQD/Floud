using Floud.UI;
using System.ComponentModel;
using Floud.Notes.Library;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Floud.Notes;

public sealed partial class NotesWorkspacePage : Page
{
    private const double SideBySideWidth = 720;
    private static readonly SvgImageSource NoteImage = new(new Uri("ms-appx:///Assets/NoteIcons/DocumentText.svg"));
    private static readonly SvgImageSource LockedImage = new(new Uri("ms-appx:///Assets/NoteIcons/DocumentLock.svg"));
    private bool showCompactDetail;

    public NotesWorkspacePage(NotesWorkspaceViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        WorkspaceTitleBar.Title = ViewModel.Text("AppTitle");
        if (ViewModel.IsPreview)
            WorkspaceTitleBar.Subtitle = ViewModel.Text("PreviewLabel");
        ViewModel.Folders.CollectionChanged += (_, _) =>
        {
            if (ViewModel.IsReady)
                RefreshFolderNavigation();
        };
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Loaded += Workspace_Loaded;
    }

    public NotesWorkspaceViewModel ViewModel { get; }

    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hide(bool value) => Show(!value);

    public static ImageSource GetNoteImage(bool isLocked) => isLocked ? LockedImage : NoteImage;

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
        UpdateLayoutForWidth();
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
            case nameof(NotesWorkspaceViewModel.IsEditing):
                UpdateLayoutForWidth();
                break;
            case nameof(NotesWorkspaceViewModel.SelectedNote):
                ReaderScroll.ChangeView(null, 0, null, true);
                break;
        }
    }

    private void RefreshFolderNavigation()
    {
        FolderNavigation.MenuItems.Clear();
        foreach (NotesFolder folder in ViewModel.Folders)
        {
            var item = new NavigationViewItem
            {
                Content = folder.Name,
                Icon = new SymbolIcon(GetFolderIcon(folder.Kind)),
                IsEnabled = ViewModel.CanBrowse,
                Tag = folder.Id,
            };
            item.ContextRequested += FolderItem_ContextRequested;
            FolderNavigation.MenuItems.Add(item);
        }
        SelectCurrentFolderItem();
    }

    private NavigationViewItem? FindFolderItem(string id) =>
        FolderNavigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => Equals(item.Tag, id));

    private void SelectCurrentFolderItem() =>
        FolderNavigation.SelectedItem = FindFolderItem(ViewModel.SelectedFolder.Id);

    private NotesFolder? FolderForItem(NavigationViewItemBase? item) =>
        item?.Tag is string id ? ViewModel.Folders.FirstOrDefault(folder => folder.Id == id) : null;

    private void OnSizeChanged(object sender, SizeChangedEventArgs args) => UpdateLayoutForWidth();

    private void UpdateLayoutForWidth()
    {
        bool sideBySide = ActualWidth >= SideBySideWidth;
        bool showDetail = sideBySide || showCompactDetail || ViewModel.IsEditing;
        bool showList = sideBySide || !showDetail;
        ListPane.Visibility = Show(showList);
        DetailPane.Visibility = Show(showDetail);
        ListColumn.Width = sideBySide
            ? new GridLength(Math.Clamp(ActualWidth * 0.28, 265, 340))
            : showList ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        DetailColumn.Width = showDetail ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ListPane.BorderThickness = new Thickness(0, 0, sideBySide ? 1 : 0, 0);
        WorkspaceTitleBar.IsBackButtonVisible = !sideBySide && showDetail && !ViewModel.IsEditing;
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        showCompactDetail = false;
        UpdateLayoutForWidth();
        NotesList.Focus(FocusState.Programmatic);
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) =>
        FolderNavigation.IsPaneOpen = !FolderNavigation.IsPaneOpen;

    private void FolderNavigation_Loaded(object sender, RoutedEventArgs args)
    {
        if (FolderNavigation.SettingsItem is NavigationViewItem settings)
            settings.SelectsOnInvoked = false;
    }

    private void FolderNavigation_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!ViewModel.CanBrowse || FolderForItem(args.SelectedItemContainer) is not { } folder)
            return;

        ViewModel.SelectFolder(folder);
        showCompactDetail = false;
        UpdateLayoutForWidth();
    }

    private async void FolderNavigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is { Tag: "cloud-sync" })
        {
            await ViewModel.Account.SyncAsync();
            return;
        }

        if (args.IsSettingsInvoked && !ViewModel.IsPreview)
        {
            await Task.Yield();
            await CloudSettings.ShowAsync(this, ViewModel.Account);
            return;
        }

        if (args.IsSettingsInvoked)
        {
            await Task.Yield();
            await ShowAppearanceSettingsAsync();
        }
        else if (ViewModel.CanCreateFolder && args.InvokedItemContainer is { Tag: "new-folder" })
        {
            await AddFolderAsync();
        }
        else if (ViewModel.CanBrowse && showCompactDetail && FolderForItem(args.InvokedItemContainer) is not null)
        {
            showCompactDetail = false;
            UpdateLayoutForWidth();
        }
    }

    private async void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) =>
        await ViewModel.SearchLiveAsync();

    private void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (args.AddedItems.FirstOrDefault() is NoteEntry note)
            ViewModel.SelectNote(note);
    }

    private void NotesList_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is not NoteEntry note)
            return;

        ViewModel.SelectNote(note);
        showCompactDetail = true;
        UpdateLayoutForWidth();
    }

    private void NewNote_Click(object sender, RoutedEventArgs args)
    {
        ViewModel.BeginNewNote();
        FocusDraft();
    }

    private void EditNote_Click(object sender, RoutedEventArgs args)
    {
        ViewModel.BeginEdit();
        FocusDraft();
    }

    private void FocusDraft()
    {
        if (!ViewModel.IsEditing)
            return;

        showCompactDetail = true;
        if (FolderNavigation.DisplayMode != NavigationViewDisplayMode.Expanded)
            FolderNavigation.IsPaneOpen = false;
        UpdateLayoutForWidth();
        (ViewModel.IsPreview ? DraftTitleBox : DraftBodyBox).Focus(FocusState.Programmatic);
    }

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
        if (note is null)
            return;

        var menu = new MenuFlyout();
        if (note.IsTrashed)
        {
            if (!ViewModel.IsPreview)
                return;
            AddMenuItem(menu, "RestoreNoteText", () => ViewModel.ToggleTrashAsync(note));
        }
        else
        {
            AddMenuItem(menu, note.IsPinned ? "UnpinNoteText" : "PinNoteText", () => ViewModel.TogglePinAsync(note));
            AddMenuItem(menu, "MoveNoteText", async () => await MoveNoteAsync(note),
                ViewModel.GetMoveDestinations(note).Count > 0);
            menu.Items.Add(new MenuFlyoutSeparator());
            AddMenuItem(menu, "DeleteNoteText", async () => await DeleteNoteAsync(note));
        }

        ShowContextMenu(menu, anchor, args);
    }

    private void AddMenuItem(MenuFlyout menu, string textKey, Func<Task> invoke, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = ViewModel.Text(textKey), IsEnabled = enabled };
        AutomationProperties.SetAutomationId(item, textKey);
        item.Click += async (_, _) => await invoke();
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
                item.Content = folder.Name;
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

    private async Task DeleteFolderAsync(NotesFolder folder)
    {
        var dialog = CreateDialog("DeleteFolderText", "DeleteText",
            ViewModel.Text(ViewModel.IsPreview ? "DeleteFolderMessage" : "CloudDeleteFolderMessage"));
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.RemoveFolderAsync(folder);
    }

    private ContentDialog CreateDialog(string titleKey, string primaryKey, object content) => new()
    {
        XamlRoot = XamlRoot,
        Title = ViewModel.Text(titleKey),
        Content = content,
        PrimaryButtonText = ViewModel.Text(primaryKey),
        CloseButtonText = ViewModel.Text("CancelText"),
        DefaultButton = ContentDialogButton.Close,
    };
}
