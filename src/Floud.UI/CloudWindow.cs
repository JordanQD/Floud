using System.ComponentModel;
using System.Runtime.InteropServices;
using Floud.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Skykeep.Sdk;
using Windows.Graphics;

namespace Floud.UI;

public static class CloudWindow
{
    private const string OnboardingTitle = "Floud · iCloud";

    public static async Task<FileStream?> ClaimOnboardingAsync()
    {
        // Short polling covers the interval between a simultaneous launch taking the lease
        // and showing its window. The lease also releases if that process exits.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var lease = ProfileLease.TryAcquireOnboarding();
            if (lease is not null)
                return lease;

            nint existing = FindWindow(null, OnboardingTitle);
            if (existing != 0)
            {
                if (IsIconic(existing))
                    ShowWindowAsync(existing, 9); // SW_RESTORE
                if (!SetForegroundWindow(existing))
                    FlashWindow(existing, true);
                return null;
            }

            await Task.Delay(75);
        }

        return null;
    }

    public static void Configure(
        Window window, FrameworkElement workspace, UIElement workspaceTitleBar, string workspaceTitle,
        int workspaceWidth, int workspaceHeight, CloudAccountViewModel account, bool isPreview,
        Func<Task<bool>>? beforeClose = null,
        INotifyPropertyChanged? workspaceReadySource = null,
        Func<bool>? isWorkspaceReady = null)
    {
        Grid? launchHost = null;
        FloudLaunchOverlay? launchOverlay = null;
        bool launchDismissed = false;
        bool initialRestoreCompleted = false;

        bool IsShowingWorkspace() =>
            ReferenceEquals(window.Content, workspace)
            || (launchHost is not null && ReferenceEquals(window.Content, launchHost));

        workspace.RegisterPropertyChangedCallback(FrameworkElement.RequestedThemeProperty, (_, _) =>
        {
            if (launchHost is not null)
                launchHost.RequestedTheme = workspace.RequestedTheme;
            if (launchOverlay is not null)
                launchOverlay.RequestedTheme = workspace.RequestedTheme;
            if (IsShowingWorkspace())
                ApplyTitleBarTheme(window, workspace);
        });

        void MountWorkspaceWithLaunchOverlay()
        {
            window.Title = workspaceTitle;
            workspace.Opacity = 0;
            launchOverlay = new FloudLaunchOverlay(account.Library) { RequestedTheme = workspace.RequestedTheme };
            launchHost = new Grid { RequestedTheme = workspace.RequestedTheme };
            launchHost.Children.Add(workspace);
            launchHost.Children.Add(launchOverlay);
            window.Content = launchHost;
            window.ExtendsContentIntoTitleBar = true;
            if (AppWindowTitleBar.IsCustomizationSupported() && window.AppWindow.TitleBar.ExtendsContentIntoTitleBar)
                window.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            window.SetTitleBar(workspaceTitleBar);
            ApplyTitleBarTheme(window, workspace);
            Resize(window, workspaceWidth, workspaceHeight);
        }

        async Task TryDismissLaunchOverlayAsync()
        {
            if (launchDismissed || launchOverlay is null)
                return;
            if (!isPreview && !account.ShowLibrary)
                return;
            if (isWorkspaceReady is not null && !isWorkspaceReady())
                return;

            launchDismissed = true;
            await launchOverlay.DismissAsync(workspace);
            if (launchHost is not null && ReferenceEquals(window.Content, launchHost))
            {
                launchHost.Children.Remove(launchOverlay);
                launchOverlay = null;
            }
        }

        if (workspaceReadySource is not null)
        {
            workspaceReadySource.PropertyChanged += async (_, _) =>
            {
                if (!launchDismissed && (isPreview || account.ShowLibrary) && isWorkspaceReady?.Invoke() == true)
                    await TryDismissLaunchOverlayAsync();
            };
        }

        if (isPreview)
        {
            CloudSettings.RestoreAppearance(workspace);
            MountWorkspaceWithLaunchOverlay();
            if (isWorkspaceReady is null || isWorkspaceReady())
                _ = TryDismissLaunchOverlayAsync();
            return;
        }

        FileStream? onboarding = null;
        CloudSettings.RestoreAppearance(workspace);
        MountWorkspaceWithLaunchOverlay();
        window.Activated += RestoreOnActivation;
        window.Activated += (_, args) => UpdatePresence(window, account, args.WindowActivationState != WindowActivationState.Deactivated);
        window.AppWindow.Changed += (_, args) =>
        {
            if (args.DidPresenterChange || args.DidVisibilityChange)
                UpdatePresence(window, account, null);
        };
        window.Closed += (_, _) => onboarding?.Dispose();
        OwnSession(window, account, beforeClose);
        account.PropertyChanged += async (_, args) =>
        {
            if (args.PropertyName != nameof(CloudAccountViewModel.ShowLibrary))
                return;

            bool showingWorkspace = IsShowingWorkspace();
            if (account.ShowLibrary)
            {
                if (!showingWorkspace)
                {
                    ShowWorkspace();
                }
                else
                {
                    await TryDismissLaunchOverlayAsync();
                }
                onboarding?.Dispose();
                onboarding = null;
            }
            else if (!account.ShowLibrary && showingWorkspace && initialRestoreCompleted)
            {
                launchDismissed = true;
                onboarding = await ClaimOnboardingAsync();
                if (onboarding is null)
                {
                    window.Close();
                    return;
                }
                ShowOnboarding();
            }
        };

        async void RestoreOnActivation(object sender, WindowActivatedEventArgs args)
        {
            window.Activated -= RestoreOnActivation;
            await account.RestoreOnLaunchAsync();
            initialRestoreCompleted = true;
            if (account.ShowLibrary)
            {
                await TryDismissLaunchOverlayAsync();
                return;
            }

            launchDismissed = true;
            if (onboarding is null)
            {
                onboarding = await ClaimOnboardingAsync();
                if (onboarding is null)
                {
                    window.Close();
                    return;
                }
            }
            ShowOnboarding();
        }

        void ShowOnboarding()
        {
            launchHost?.Children.Clear();
            launchHost = null;
            launchOverlay = null;
            workspace.Opacity = 1;
            window.Title = OnboardingTitle;
            window.ExtendsContentIntoTitleBar = false;
            window.SetTitleBar(null);
            var panel = new CloudAccountPanel(account) { RequestedTheme = workspace.RequestedTheme };
            window.Content = panel;
            ApplyTitleBarTheme(window, panel);
            Resize(window, 540, 610);
        }

        void ShowWorkspace()
        {
            launchHost?.Children.Clear();
            launchHost = null;
            launchOverlay = null;
            workspace.Opacity = 1;
            window.Title = workspaceTitle;
            window.Content = workspace;
            window.ExtendsContentIntoTitleBar = true;
            if (AppWindowTitleBar.IsCustomizationSupported() && window.AppWindow.TitleBar.ExtendsContentIntoTitleBar)
                window.AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            window.SetTitleBar(workspaceTitleBar);
            ApplyTitleBarTheme(window, workspace);
            Resize(window, workspaceWidth, workspaceHeight);
        }
    }

    private static void ApplyTitleBarTheme(Window window, FrameworkElement root)
    {
        if (AppWindowTitleBar.IsCustomizationSupported())
            window.AppWindow.TitleBar.PreferredTheme = root.RequestedTheme switch
            {
                ElementTheme.Light => TitleBarTheme.Light,
                ElementTheme.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
    }

    private static void Resize(Window window, int widthDip, int heightDip)
    {
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / 96d;
        var appWindow = window.AppWindow;
        RectInt32 workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min((int)Math.Round(widthDip * scale), workArea.Width);
        int height = Math.Min((int)Math.Round(heightDip * scale), workArea.Height);
        PointInt32 position = appWindow.Position;
        appWindow.MoveAndResize(new RectInt32(
            Math.Clamp(position.X, workArea.X, workArea.X + workArea.Width - width),
            Math.Clamp(position.Y, workArea.Y, workArea.Y + workArea.Height - height),
            width, height));
    }

    private static void UpdatePresence(Window window, CloudAccountViewModel account, bool? isFocused)
    {
        bool minimized = window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        if (minimized || !window.AppWindow.IsVisible)
        {
            account.UpdateWindowPresence(PushWindowPresence.Hidden);
            return;
        }
        account.UpdateWindowPresence(isFocused == true ? PushWindowPresence.Focused : PushWindowPresence.Open);
    }

    private static void OwnSession(Window window, CloudAccountViewModel account, Func<Task<bool>>? beforeClose)
    {
        bool closing = false;
        bool released = false;
        window.AppWindow.Closing += async (_, args) =>
        {
            if (released)
                return;

            args.Cancel = true;
            if (closing)
                return;

            closing = true;
            if (beforeClose is not null && !await beforeClose())
            {
                closing = false;
                return;
            }

            try
            {
                // Bounded 4-second flush of any queued local edits before closing; offline or slow networks
                // exit safely with changes preserved in the durable local outbox.
                await account.FlushBeforeCloseAsync(TimeSpan.FromSeconds(4));
                await account.DisposeAsync();
            }
            finally
            {
                released = true;
                window.Close();
            }
        };
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string title);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool FlashWindow(nint window, bool invert);
}
