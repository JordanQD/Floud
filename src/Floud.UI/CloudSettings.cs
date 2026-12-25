using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;

namespace Floud.UI;

public static class CloudSettings
{
    private const string AppearanceKey = "CloudAppearance";
    internal const string StartupTaskId = "FloudBackgroundHost";

    public static void RestoreAppearance(FrameworkElement root)
    {
        if (ApplicationData.Current.LocalSettings.Values.TryGetValue(AppearanceKey, out object? value)
            && value is int theme && Enum.IsDefined((ElementTheme)theme))
            root.RequestedTheme = (ElementTheme)theme;
    }

    public static void ApplyAppearance(FrameworkElement root, ElementTheme theme)
    {
        root.RequestedTheme = theme;
        try
        {
            ApplicationData.Current.LocalSettings.Values[AppearanceKey] = (int)theme;
        }
        catch
        {
        }
    }

    public static async Task ShowSignOutConfirmationAsync(FrameworkElement root, CloudAccountViewModel account)
    {
        if (root.XamlRoot is null)
            return;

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
        }.EnableEscapeClose();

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
