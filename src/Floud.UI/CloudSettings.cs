using Floud.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
        ElementTheme[] themes = [ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark];
        var appearance = new ComboBox
        {
            Header = account.Text("CloudAppearance"),
            ItemsSource = new[] { account.Text("CloudSystem"), account.Text("CloudLight"), account.Text("CloudDark") },
            SelectedIndex = Array.IndexOf(themes, root.RequestedTheme),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = account.Text("CloudSignedIn") });
        content.Children.Add(new TextBlock { Text = account.Activity, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(appearance);
        content.Children.Add(new TextBlock { Text = string.Format(account.Text("CloudVersion"), typeof(CloudSettings).Assembly.GetName().Version?.ToString(3), await FloudProfile.GetSdkVersionAsync()) });
        content.Children.Add(new HyperlinkButton { Content = "Floud · GitHub", NavigateUri = new Uri("https://github.com/JordanQD/Floud") });
        content.Children.Add(new HyperlinkButton { Content = account.Text("CloudSdkSource"), NavigateUri = new Uri("https://github.com/JordanQD/iCloud-Windows-SDK") });
        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            Title = account.Text("CloudSettings"),
            Content = content,
            PrimaryButtonText = account.Text("CloudApply"),
            SecondaryButtonText = account.Text("CloudSignOut"),
            CloseButtonText = account.Text("CloudClose"),
            DefaultButton = ContentDialogButton.Close,
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary && appearance.SelectedIndex >= 0)
        {
            root.RequestedTheme = themes[appearance.SelectedIndex];
            ApplicationData.Current.LocalSettings.Values[AppearanceKey] = (int)root.RequestedTheme;
        }
        else if (result == ContentDialogResult.Secondary)
        {
            var confirm = new ContentDialog
            {
                XamlRoot = root.XamlRoot,
                Title = account.Text("CloudSignOut"),
                Content = account.Text("CloudConfirmSignOut"),
                PrimaryButtonText = account.Text("CloudSignOut"),
                CloseButtonText = account.Text("CloudCancel"),
                DefaultButton = ContentDialogButton.Close,
            };
            if (await confirm.ShowAsync() == ContentDialogResult.Primary)
                await account.SignOutAsync();
        }
    }
}
