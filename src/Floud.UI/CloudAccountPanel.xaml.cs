using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Floud.UI;

public sealed partial class CloudAccountPanel : UserControl
{
    public CloudAccountPanel(CloudAccountViewModel account)
    {
        Account = account;
        InitializeComponent();
        AppleId.Header = Account.Text("CloudAppleId");
        Password.Header = Account.Text("CloudPassword");
        SignInButton.Content = Account.Text("CloudSignIn");
        DeliveryPicker.Header = Account.Text("CloudDelivery");
        Code.Header = Account.Text("CloudCode");
        VerifyButton.Content = Account.Text("CloudVerify");
        SendButton.Content = Account.Text("CloudSend");
        ReloadDelivery.Content = Account.Text("CloudReloadOptions");
        BackButton.Content = Account.Text("CloudBack");
    }

    public CloudAccountViewModel Account { get; }
    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private async void Connect_Click(object sender, RoutedEventArgs args)
    {
        await Account.ConnectAsync();
        if (Account.ShowSignIn)
            AppleId.Focus(FocusState.Programmatic);
    }

    private async Task SignInAsync()
    {
        string password = Password.Password;
        Password.Password = string.Empty;
        await Account.SignInAsync(AppleId.Text, password);
        if (!Account.ShowSignIn)
            AppleId.Text = string.Empty;
    }

    private async void SignIn_Click(object sender, RoutedEventArgs args) => await SignInAsync();
    private async void Password_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter)
        {
            args.Handled = true;
            await SignInAsync();
        }
    }

    private async Task VerifyAsync()
    {
        string code = Code.Password;
        Code.Password = string.Empty;
        await Account.VerifyAsync(code);
    }

    private async void Verify_Click(object sender, RoutedEventArgs args) => await VerifyAsync();
    private async void Code_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter)
        {
            args.Handled = true;
            await VerifyAsync();
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs args) => await Account.SendCodeAsync();
    private async void ReloadDelivery_Click(object sender, RoutedEventArgs args) => await Account.RetryVerificationAsync();
    private async void Approve_Click(object sender, RoutedEventArgs args) => await Account.ApproveAsync();
    private async void Back_Click(object sender, RoutedEventArgs args)
    {
        AppleId.Text = string.Empty;
        Password.Password = string.Empty;
        Code.Password = string.Empty;
        await Account.BackAsync();
    }

    private void DeliveryPicker_SelectionChanged(object sender, SelectionChangedEventArgs args) =>
        Code.Password = string.Empty;
}
