using System.Globalization;
using Floud.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Skykeep.Sdk;
using Windows.Storage;

namespace Floud.UI;

public static class CloudSettings
{
    private const string AppearanceKey = "CloudAppearance";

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

        content.Children.Add(appearance);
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

        if (result == ContentDialogResult.Primary && appearance.SelectedIndex >= 0)
        {
            root.RequestedTheme = themes[appearance.SelectedIndex];
            ApplicationData.Current.LocalSettings.Values[AppearanceKey] = (int)root.RequestedTheme;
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
