using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Skykeep.Sdk;

namespace Floud.UI;

/// <summary>
/// Shared management dialog for inspecting pending local outbox changes and retrying or discarding
/// changes refused by Apple iCloud across both Floud Notes and Floud Reminders.
/// </summary>
public static class SyncChangesDialog
{
    public static async Task ShowAsync(FrameworkElement root, CloudAccountViewModel account)
    {
        await account.RefreshQueueStatusAsync();
        IReadOnlyList<PendingChange> pending = await account.GetPendingChangesAsync();
        IReadOnlyList<RefusedChange> refused = account.RefusedChanges;

        var listPanel = new StackPanel { Spacing = 10 };
        var scroll = new ScrollViewer
        {
            MaxHeight = 420,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = listPanel,
        };

        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot,
            RequestedTheme = root.ActualTheme,
            Title = account.Text("CloudQueueDialogTitle"),
            Content = scroll,
            CloseButtonText = account.Text("CloudClose"),
            DefaultButton = ContentDialogButton.Close,
        }.EnableEscapeClose();

        void Populate(IReadOnlyList<RefusedChange> currentRefused, IReadOnlyList<PendingChange> currentPending)
        {
            listPanel.Children.Clear();
            dialog.PrimaryButtonText = currentPending.Count > 0 ? account.Text("CloudUploadNow") : string.Empty;

            if (currentRefused.Count == 0 && currentPending.Count == 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = account.Text("CloudQueueEmpty"),
                    Opacity = 0.75,
                    TextWrapping = TextWrapping.Wrap,
                });
                return;
            }

            if (currentRefused.Count > 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = string.Format(CultureInfo.CurrentCulture, account.Text("CloudRefusedSectionTitle"), currentRefused.Count),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                });

                foreach (RefusedChange item in currentRefused)
                {
                    long itemId = item.Id;
                    var cardStack = new StackPanel { Spacing = 6 };
                    cardStack.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(item.What) ? item.Kind : item.What,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap,
                    });
                    cardStack.Children.Add(new TextBlock
                    {
                        Text = item.Reason,
                        Opacity = 0.85,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12,
                    });
                    string when = DateTimeOffset.FromUnixTimeSeconds(item.MadeAtUnixSeconds)
                        .ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                    cardStack.Children.Add(new TextBlock
                    {
                        Text = when,
                        Opacity = 0.65,
                        FontSize = 11,
                    });

                    var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    var retryBtn = new Button { Content = account.Text("CloudQueueRetry") };
                    var discardBtn = new Button { Content = account.Text("CloudQueueDiscard") };
                    var confirmBtn = new Button
                    {
                        Content = account.Text("CloudQueueConfirmDiscard"),
                        Visibility = Visibility.Collapsed,
                    };

                    retryBtn.Click += async (_, _) =>
                    {
                        retryBtn.IsEnabled = false;
                        discardBtn.IsEnabled = false;
                        await account.ResendRefusedChangeAsync(itemId);
                        Populate(account.RefusedChanges, await account.GetPendingChangesAsync());
                    };
                    discardBtn.Click += (_, _) =>
                    {
                        discardBtn.Visibility = Visibility.Collapsed;
                        confirmBtn.Visibility = Visibility.Visible;
                    };
                    confirmBtn.Click += async (_, _) =>
                    {
                        retryBtn.IsEnabled = false;
                        confirmBtn.IsEnabled = false;
                        await account.DiscardRefusedChangeAsync(itemId);
                        Populate(account.RefusedChanges, await account.GetPendingChangesAsync());
                    };

                    actions.Children.Add(retryBtn);
                    actions.Children.Add(discardBtn);
                    actions.Children.Add(confirmBtn);
                    cardStack.Children.Add(actions);

                    listPanel.Children.Add(new Border
                    {
                        Padding = new Thickness(12, 10, 12, 10),
                        CornerRadius = new CornerRadius(6),
                        BorderThickness = new Thickness(1),
                        BorderBrush = ResolveThemeBrush(root.ActualTheme, "CardStrokeColorDefaultBrush"),
                        Background = ResolveThemeBrush(root.ActualTheme, "CardBackgroundFillColorDefaultBrush"),
                        Child = cardStack,
                    });
                }
            }

            if (currentPending.Count > 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = string.Format(CultureInfo.CurrentCulture, account.Text("CloudPendingSectionTitle"), currentPending.Count),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Margin = currentRefused.Count > 0 ? new Thickness(0, 6, 0, 0) : new Thickness(0),
                });

                foreach (PendingChange item in currentPending)
                {
                    var row = new StackPanel { Spacing = 2 };
                    row.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(item.What) ? item.Kind : item.What,
                        TextWrapping = TextWrapping.Wrap,
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = string.Format(CultureInfo.CurrentCulture, account.Text("CloudPendingItemDetail"), item.Kind, item.Attempts),
                        Opacity = 0.7,
                        FontSize = 11,
                    });
                    listPanel.Children.Add(new Border
                    {
                        Padding = new Thickness(12, 8, 12, 8),
                        CornerRadius = new CornerRadius(6),
                        BorderThickness = new Thickness(1),
                        BorderBrush = ResolveThemeBrush(root.ActualTheme, "CardStrokeColorDefaultBrush"),
                        Child = row,
                    });
                }
            }
        }

        Populate(refused, pending);

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary)
            await account.UploadPendingNowAsync();
    }

    private static Microsoft.UI.Xaml.Media.Brush ResolveThemeBrush(ElementTheme theme, string key)
    {
        string dictKey = theme == ElementTheme.Light ? "Light" : "Default";
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue(dictKey, out object? dictObj)
            && dictObj is ResourceDictionary dict
            && dict.TryGetValue(key, out object? brushObj)
            && brushObj is Microsoft.UI.Xaml.Media.Brush themedBrush)
        {
            return themedBrush;
        }
        return (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[key];
    }
}
