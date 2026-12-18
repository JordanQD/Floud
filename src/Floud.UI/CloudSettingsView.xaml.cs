using System.ComponentModel;
using System.Globalization;
using Floud.Core;
using Floud.Core.Host;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Skykeep.Sdk;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;

namespace Floud.UI;

public sealed partial class CloudSettingsView : UserControl
{
    private static readonly ElementTheme[] Themes = [ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark];

    private FrameworkElement? themeRoot;
    private CloudAccountViewModel? account;
    private bool isPreview;
    private bool syncing;
    private HostSettings currentHostSettings = new();
    private StartupTask? startupTask;
    private byte[]? appliedAvatarBytes;

    public CloudSettingsView()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => RefreshDisabledToggleTheme();
    }

    public void Configure(FrameworkElement root, CloudAccountViewModel accountViewModel, string appDisplayName, bool preview)
    {
        if (account is not null)
            account.PropertyChanged -= Account_PropertyChanged;

        themeRoot = root;
        account = accountViewModel;
        isPreview = preview;
        account.PropertyChanged += Account_PropertyChanged;

        ApplyStaticLabels(appDisplayName);
        UpdateSectionVisibility();
        SyncThemeCombo();
        SyncAccountSummary();
    }

    public async Task RefreshAsync()
    {
        if (account is null)
            return;

        SyncThemeCombo();
        UpdateSectionVisibility();
        VersionSummaryText.Text = GetUnifiedVersion();

        if (isPreview)
            return;

        await account.RefreshQueueStatusAsync();
        SyncAccountSummary();

        HostSettings loaded = HostSettingsStore.Load();
        try
        {
            loaded = await account.Session.GetHostSettingsAsync();
        }
        catch
        {
        }
        currentHostSettings = loaded;

        try
        {
            startupTask = await StartupTask.GetAsync(CloudSettings.StartupTaskId);
        }
        catch
        {
            startupTask = null;
        }

        syncing = true;
        try
        {
            BackgroundSyncToggle.IsOn = currentHostSettings.KeepRunningInBackground;
            NotificationsToggle.IsOn = currentHostSettings.RemindersNotificationsEnabled;
            SyncStartupCard();
        }
        finally
        {
            syncing = false;
        }
    }

    private static string GetUnifiedVersion()
    {
        try
        {
            PackageVersion v = Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        }
        catch
        {
            return typeof(CloudSettingsView).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
        }
    }

    private void ApplyStaticLabels(string appDisplayName)
    {
        if (account is null)
            return;

        PageHeader.Text = account.Text("CloudSettings");
        AccountSectionHeader.Text = account.Text("SettingsAccountSection");
        SignOutButton.Content = account.Text("CloudSignOut");
        SyncQueueCard.Header = account.Text("SettingsSyncQueueHeader");
        SyncQueueCard.Description = account.Text("SettingsSyncQueueDescription");

        AppearanceSectionHeader.Text = account.Text("SettingsAppearanceSection");
        ThemeCard.Header = account.Text("SettingsThemeHeader");
        ThemeCard.Description = account.Text("SettingsThemeDescription");

        syncing = true;
        try
        {
            ThemeCombo.ItemsSource = new[]
            {
                account.Text("CloudSystem"),
                account.Text("CloudLight"),
                account.Text("CloudDark"),
            };
        }
        finally
        {
            syncing = false;
        }

        bool isReminders = account.Library == CloudLibrary.Reminders;
        BackgroundSectionHeader.Text = account.Text(isReminders
            ? "SettingsBackgroundNotificationsSection"
            : "SettingsBackgroundSection");

        BackgroundSyncCard.Header = account.Text("SettingsBackgroundSyncHeader");
        BackgroundSyncCard.Description = account.Text("SettingsBackgroundSyncDescription");
        BackgroundSyncToggle.OnContent = account.Text("CloudToggleOn");
        BackgroundSyncToggle.OffContent = account.Text("CloudToggleOff");

        NotificationsCard.Header = account.Text("SettingsReminderNotificationsHeader");
        NotificationsCard.Description = account.Text("SettingsReminderNotificationsDescription");
        NotificationsToggle.OnContent = account.Text("CloudToggleOn");
        NotificationsToggle.OffContent = account.Text("CloudToggleOff");

        StartupSyncCard.Header = account.Text("SettingsStartupSyncHeader");
        StartupSyncCard.Description = account.Text("SettingsStartupSyncDescription");
        StartupSyncToggle.OnContent = account.Text("CloudToggleOn");
        StartupSyncToggle.OffContent = account.Text("CloudToggleOff");

        AboutSectionHeader.Text = account.Text("SettingsAboutSection");
        AboutExpander.Header = appDisplayName;
        AboutExpander.Description = "© 2026 Floud";
        AboutAppIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(
            isReminders ? "ms-appx:///Assets/Reminders/AppIcon.ico" : "ms-appx:///Assets/Notes/AppIcon.ico"));
        CloneRepoCard.Header = account.Text("SettingsCloneRepoHeader");
        ReportBugCard.Header = account.Text("SettingsReportBugHeader");
        DependenciesCard.Header = account.Text("SettingsDependenciesHeader");
        DisclaimerCard.Header = account.Text("SettingsDisclaimerText");
        PrivacyPolicyLink.Content = account.Text("SettingsPrivacyPolicy");
        ThirdPartyNoticesLink.Content = account.Text("SettingsThirdPartyNotices");
    }

    private void UpdateSectionVisibility()
    {
        Visibility cloudVis = isPreview ? Visibility.Collapsed : Visibility.Visible;
        AccountSectionPanel.Visibility = cloudVis;
        BackgroundSectionPanel.Visibility = cloudVis;
        NotificationsCard.Visibility = !isPreview && account?.Library == CloudLibrary.Reminders
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SyncThemeCombo()
    {
        if (themeRoot is null)
            return;

        syncing = true;
        try
        {
            int idx = Array.IndexOf(Themes, themeRoot.RequestedTheme);
            ThemeCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            syncing = false;
        }
    }

    private void SyncAccountSummary()
    {
        if (account is null || isPreview)
            return;

        string primaryName = account.AccountPrimaryName;
        string? email = account.AccountEmail;
        AccountAvatar.DisplayName = primaryName;
        string trimmedName = primaryName.Trim();
        AccountAvatar.Initials = trimmedName.Length > 0 && trimmedName[0] > 127
            ? trimmedName[..1]
            : string.Empty;
        AccountNameText.Text = primaryName;
        bool showEmail = !string.IsNullOrWhiteSpace(email)
            && !string.Equals(email, primaryName, StringComparison.OrdinalIgnoreCase);
        AccountEmailText.Text = showEmail ? email! : string.Empty;
        AccountEmailText.Visibility = showEmail ? Visibility.Visible : Visibility.Collapsed;
        _ = SyncAvatarPictureAsync(account.AccountAvatarBytes);

        if (account.HasPendingChanges || account.HasRefusedChanges)
        {
            SyncQueueStatusText.Text = string.Format(
                CultureInfo.CurrentCulture,
                account.Text("SettingsSyncQueueCounts"),
                account.PendingCount,
                account.RefusedChanges.Count);
        }
        else
        {
            SyncQueueStatusText.Text = account.Text("SettingsSyncQueueClean");
        }
    }

    private void SyncStartupCard()
    {
        if (account is null || startupTask is null)
        {
            StartupSyncCard.Visibility = Visibility.Collapsed;
            return;
        }

        StartupSyncCard.Visibility = Visibility.Visible;
        bool isEnabled = startupTask.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        bool isBlocked = startupTask.State is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy;
        StartupSyncToggle.IsOn = isEnabled;
        StartupSyncToggle.IsEnabled = !isBlocked && startupTask.State != StartupTaskState.EnabledByPolicy;
        StartupSyncCard.Description = isBlocked
            ? account.Text("CloudStartupDisabledBySystem")
            : account.Text("SettingsStartupSyncDescription");
    }

    private void Account_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CloudAccountViewModel.AccountDisplayName)
            or nameof(CloudAccountViewModel.AccountPrimaryName)
            or nameof(CloudAccountViewModel.AccountEmail)
            or nameof(CloudAccountViewModel.AccountAvatarBytes)
            or nameof(CloudAccountViewModel.PendingCount)
            or nameof(CloudAccountViewModel.RefusedChanges))
        {
            SyncAccountSummary();
        }
    }

    private async Task SyncAvatarPictureAsync(byte[]? bytes)
    {
        if (ReferenceEquals(appliedAvatarBytes, bytes))
            return;

        appliedAvatarBytes = bytes;
        if (bytes is not { Length: > 0 })
        {
            AccountAvatar.ProfilePicture = null;
            return;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = 64,
                DecodePixelType = DecodePixelType.Physical,
            };
            await bitmap.SetSourceAsync(stream);
            if (ReferenceEquals(appliedAvatarBytes, bytes))
                AccountAvatar.ProfilePicture = bitmap;
        }
        catch
        {
            if (ReferenceEquals(appliedAvatarBytes, bytes))
                AccountAvatar.ProfilePicture = null;
        }
    }

    private void SettingsScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width > 0 && e.NewSize.Width < 640;
        double sidePad = compact ? 16 : 36;
        SettingsScroll.Padding = new Thickness(sidePad, 0, sidePad, 0);
        SettingsContent.Margin = compact ? new Thickness(0, 16, 0, 24) : new Thickness(0, 24, 0, 36);
        SettingsContent.Width = Math.Min(1064, Math.Max(0, e.NewSize.Width - sidePad * 2));
    }

    private void RefreshDisabledToggleTheme()
    {
        if (!StartupSyncToggle.IsEnabled)
        {
            StartupSyncToggle.IsEnabled = true;
            StartupSyncToggle.IsEnabled = false;
        }
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || themeRoot is null || ThemeCombo.SelectedIndex < 0 || ThemeCombo.SelectedIndex >= Themes.Length)
            return;

        CloudSettings.ApplyAppearance(themeRoot, Themes[ThemeCombo.SelectedIndex]);
    }

    private async void BackgroundSyncToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (syncing || account is null)
            return;

        await PersistHostSettingsAsync(currentHostSettings with { KeepRunningInBackground = BackgroundSyncToggle.IsOn });
    }

    private async void NotificationsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (syncing || account is null)
            return;

        await PersistHostSettingsAsync(currentHostSettings with { RemindersNotificationsEnabled = NotificationsToggle.IsOn });
    }

    private async Task PersistHostSettingsAsync(HostSettings updated)
    {
        currentHostSettings = updated;
        if (account is null)
            return;

        try
        {
            await account.Session.SetHostSettingsAsync(updated);
        }
        catch
        {
            HostSettingsStore.Save(updated);
        }
    }

    private async void StartupSyncToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (syncing || startupTask is null || !StartupSyncToggle.IsEnabled)
            return;

        bool target = StartupSyncToggle.IsOn;
        try
        {
            if (target)
                await startupTask.RequestEnableAsync();
            else
                startupTask.Disable();
        }
        catch
        {
        }

        syncing = true;
        try
        {
            SyncStartupCard();
        }
        finally
        {
            syncing = false;
        }
    }

    private async void SyncQueueCard_Click(object sender, RoutedEventArgs e)
    {
        if (account is not null && !isPreview)
        {
            await SyncChangesDialog.ShowAsync(this, account);
            await account.RefreshQueueStatusAsync();
            SyncAccountSummary();
        }
    }

    private async void SignOutButton_Click(object sender, RoutedEventArgs e)
    {
        if (account is not null && !isPreview)
            await CloudSettings.ShowSignOutConfirmationAsync(this, account);
    }

    private void CloneRepoCard_Click(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(CloneCommandText.Text);
        Clipboard.SetContent(package);
    }

    private async void ReportBugCard_Click(object sender, RoutedEventArgs e) =>
        await Launcher.LaunchUriAsync(new Uri("https://github.com/JordanQD/Floud/issues/new/choose"));
}
