using System.Globalization;
using Floud.Core;
using Floud.Core.Host;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Skykeep.Sdk;
using Windows.ApplicationModel;
using Windows.Storage;

namespace Floud.UI;

public static class CloudSettings
{
    private const string AppearanceKey = "CloudAppearance";
    private const string StartupTaskId = "FloudBackgroundHost";

    public static void RestoreAppearance(FrameworkElement root)
    {
        if (ApplicationData.Current.LocalSettings.Values.TryGetValue(AppearanceKey, out object? value)
            && value is int theme && Enum.IsDefined((ElementTheme)theme))
            root.RequestedTheme = (ElementTheme)theme;
    }

    public static async Task ShowAsync(FrameworkElement root, CloudAccountViewModel account)
    {
        await account.RefreshQueueStatusAsync();
        ElementTheme[] themes = [ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark];
        var appearance = new ComboBox
        {
            Header = account.Text("CloudAppearance"),
            ItemsSource = new[] { account.Text("CloudSystem"), account.Text("CloudLight"), account.Text("CloudDark") },
            SelectedIndex = Array.IndexOf(themes, root.RequestedTheme),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = account.AccountDisplayName,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        string regionSuffix = account.AccountInfo?.IsRegional == true
            ? $" · {account.Text("CloudRegionChina")}"
            : string.Empty;
        string adpText = account.DataAccessState switch
        {
            ReadAccessState.Open => account.Text("CloudAdpOpen"),
            ReadAccessState.Waiting => account.Text("CloudAdpWaiting"),
            _ => account.Text("CloudAdpNeeded"),
        };
        content.Children.Add(new TextBlock
        {
            Text = $"{account.ChannelStatusLabel}{regionSuffix} · {adpText}",
            Opacity = 0.8,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        });

        if (!string.IsNullOrWhiteSpace(account.Activity))
        {
            content.Children.Add(new TextBlock
            {
                Text = account.Activity,
                Opacity = 0.75,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        bool openQueueDialog = false;
        ContentDialog? mainDialog = null;
        if (account.HasPendingChanges || account.HasRefusedChanges)
        {
            var queueBtn = new Button
            {
                Content = string.Format(CultureInfo.CurrentCulture, account.Text("CloudManageQueueButton"),
                    account.PendingCount, account.RefusedChanges.Count),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            queueBtn.Click += (_, _) =>
            {
                openQueueDialog = true;
                mainDialog?.Hide();
            };
            content.Children.Add(queueBtn);
        }

        HostSettings hostSettings = HostSettingsStore.Load();
        try
        {
            hostSettings = await account.Session.GetHostSettingsAsync();
        }
        catch
        {
        }

        var backgroundSyncToggle = new ToggleSwitch
        {
            Header = account.Text("CloudBackgroundSyncHeader"),
            IsOn = hostSettings.KeepRunningInBackground,
            OnContent = account.Text("CloudToggleOn"),
            OffContent = account.Text("CloudToggleOff"),
        };

        var notificationsToggle = new ToggleSwitch
        {
            Header = account.Text("CloudReminderNotificationsHeader"),
            IsOn = hostSettings.RemindersNotificationsEnabled,
            OnContent = account.Text("CloudToggleOn"),
            OffContent = account.Text("CloudToggleOff"),
        };

        StartupTask? startupTask = null;
        try
        {
            startupTask = await StartupTask.GetAsync(StartupTaskId);
        }
        catch
        {
        }

        ToggleSwitch? startupToggle = null;
        TextBlock? startupHint = null;
        if (startupTask is not null)
        {
            bool isEnabled = startupTask.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            bool isBlocked = startupTask.State is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy;
            startupToggle = new ToggleSwitch
            {
                Header = account.Text("CloudStartupSyncHeader"),
                IsOn = isEnabled,
                IsEnabled = !isBlocked && startupTask.State != StartupTaskState.EnabledByPolicy,
                OnContent = account.Text("CloudToggleOn"),
                OffContent = account.Text("CloudToggleOff"),
            };
            if (isBlocked)
            {
                startupHint = new TextBlock
                {
                    Text = account.Text("CloudStartupDisabledBySystem"),
                    Opacity = 0.75,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                };
            }
        }

        content.Children.Add(appearance);
        content.Children.Add(backgroundSyncToggle);
        content.Children.Add(notificationsToggle);
        if (startupToggle is not null)
            content.Children.Add(startupToggle);
        if (startupHint is not null)
            content.Children.Add(startupHint);
        content.Children.Add(new TextBlock
        {
            Text = string.Format(account.Text("CloudVersion"),
                typeof(CloudSettings).Assembly.GetName().Version?.ToString(3),
                await FloudProfile.GetSdkVersionAsync()),
            Opacity = 0.75,
            FontSize = 12,
        });
        content.Children.Add(new HyperlinkButton { Content = "Floud · GitHub", NavigateUri = new Uri("https://github.com/JordanQD/Floud") });
        content.Children.Add(new HyperlinkButton { Content = account.Text("CloudSdkSource"), NavigateUri = new Uri("https://github.com/JordanQD/iCloud-Windows-SDK") });

        mainDialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            RequestedTheme = root.ActualTheme,
            Title = account.Text("CloudSettings"),
            Content = content,
            PrimaryButtonText = account.Text("CloudApply"),
            SecondaryButtonText = account.Text("CloudSignOut"),
            CloseButtonText = account.Text("CloudClose"),
            DefaultButton = ContentDialogButton.Close,
        };

        var result = await mainDialog.ShowAsync();
        if (openQueueDialog)
        {
            await SyncChangesDialog.ShowAsync(root, account);
            return;
        }

        if (result == ContentDialogResult.Primary)
        {
            if (appearance.SelectedIndex >= 0)
            {
                root.RequestedTheme = themes[appearance.SelectedIndex];
                ApplicationData.Current.LocalSettings.Values[AppearanceKey] = (int)root.RequestedTheme;
            }

            if (backgroundSyncToggle.IsOn != hostSettings.KeepRunningInBackground
                || notificationsToggle.IsOn != hostSettings.RemindersNotificationsEnabled)
            {
                var updated = hostSettings with
                {
                    KeepRunningInBackground = backgroundSyncToggle.IsOn,
                    RemindersNotificationsEnabled = notificationsToggle.IsOn,
                };
                try
                {
                    await account.Session.SetHostSettingsAsync(updated);
                }
                catch
                {
                    HostSettingsStore.Save(updated);
                }
            }

            if (startupTask is not null && startupToggle is not null && startupToggle.IsEnabled)
            {
                bool wasEnabled = startupTask.State == StartupTaskState.Enabled;
                if (startupToggle.IsOn && !wasEnabled)
                {
                    try { await startupTask.RequestEnableAsync(); } catch { }
                }
                else if (!startupToggle.IsOn && wasEnabled)
                {
                    try { startupTask.Disable(); } catch { }
                }
            }
        }
        else if (result == ContentDialogResult.Secondary)
        {
            await ShowSignOutConfirmationAsync(root, account);
        }
    }

    private static async Task ShowSignOutConfirmationAsync(FrameworkElement root, CloudAccountViewModel account)
    {
        uint totalPending = await account.GetTotalPendingCountAsync();
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = totalPending > 0
                ? string.Format(CultureInfo.CurrentCulture, account.Text("CloudSignOutPendingWarning"), totalPending)
                : account.Text("CloudConfirmSignOut"),
            TextWrapping = TextWrapping.Wrap,
        });

        var forgetCheck = new CheckBox
        {
            Content = account.Text("CloudForgetLocalCopy"),
            IsChecked = false,
        };
        body.Children.Add(forgetCheck);

        var confirm = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            RequestedTheme = root.ActualTheme,
            Title = account.Text("CloudSignOut"),
            Content = body,
            PrimaryButtonText = totalPending > 0 ? account.Text("CloudUploadAndSignOut") : account.Text("CloudSignOut"),
            SecondaryButtonText = totalPending > 0 ? account.Text("CloudSignOutAnyway") : string.Empty,
            CloseButtonText = account.Text("CloudCancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        var answer = await confirm.ShowAsync();
        bool forgetLocal = forgetCheck.IsChecked == true;
        if (totalPending > 0 && answer == ContentDialogResult.Primary)
        {
            await account.UploadPendingNowAsync();
            await account.SignOutAsync(forgetLocalData: forgetLocal);
        }
        else if ((totalPending == 0 && answer == ContentDialogResult.Primary)
            || (totalPending > 0 && answer == ContentDialogResult.Secondary))
        {
            await account.SignOutAsync(forgetLocalData: forgetLocal);
        }
    }
}
