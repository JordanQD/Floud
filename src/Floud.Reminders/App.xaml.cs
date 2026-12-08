using Floud.Core;
using Floud.Core.Host;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Skykeep.Sdk;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Notifications;
using AppLifecycleInstance = Microsoft.Windows.AppLifecycle.AppInstance;

namespace Floud.Reminders;

public partial class App : Application
{
    private const string SingleInstanceKey = "Floud.Reminders.Main";

    private MainWindow? window;
    private RemindersWorkspaceViewModel? viewModel;
    private DispatcherQueue? uiDispatcher;

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        try
        {
            await OnLaunchedCoreAsync(args);
        }
        catch
        {
            Exit();
        }
    }

    private async Task OnLaunchedCoreAsync(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        PersistRemindersAumid();

        AppActivationArguments activationArgs = AppLifecycleInstance.GetCurrent().GetActivatedEventArgs();
        Uri? alertUri = TryGetAlertUri(activationArgs);

        AppLifecycleInstance mainInstance = AppLifecycleInstance.FindOrRegisterForKey(SingleInstanceKey);
        if (!mainInstance.IsCurrent)
        {
            try
            {
                await mainInstance.RedirectActivationToAsync(activationArgs);
            }
            catch
            {
            }
            Exit();
            return;
        }

        mainInstance.Activated += OnRedirectedActivation;

        // Cold-launched directly from a Toast action button (Complete / Snooze): execute quietly without flashing a window.
        if (alertUri is not null && TryParseAlertUri(alertUri, out string action, out string reminderId, out string? listId, out int snoozeMinutes))
        {
            if (action is "complete" or "snooze")
            {
                await HandleHeadlessAlertActionAsync(action, reminderId, snoozeMinutes);
                Exit();
                return;
            }
        }

        bool preview = args.Arguments.Trim().Equals("--preview", StringComparison.Ordinal)
            || Environment.GetCommandLineArgs().Skip(1).Contains("--preview", StringComparer.Ordinal);

        uiDispatcher = DispatcherQueue.GetForCurrentThread();
        viewModel = new RemindersWorkspaceViewModel(preview);
        if (alertUri is not null && TryParseAlertUri(alertUri, out string openAction, out string openId, out string? openListId, out _)
            && openAction == "open")
        {
            viewModel.QueueAlertFocus(openId, openListId);
        }

        window = new MainWindow(viewModel);
        window.Activate();
    }

    private void OnRedirectedActivation(object? sender, AppActivationArguments args)
    {
        Uri? alertUri = TryGetAlertUri(args);
        uiDispatcher?.TryEnqueue(async () =>
        {
            if (alertUri is not null && TryParseAlertUri(alertUri, out string action, out string reminderId, out string? listId, out int snoozeMinutes))
            {
                DismissToast(reminderId);
                if (action == "complete" && viewModel is not null)
                {
                    await viewModel.CompleteFromAlertAsync(reminderId);
                    return;
                }
                if (action == "snooze" && viewModel is not null)
                {
                    await viewModel.SnoozeFromAlertAsync(reminderId, snoozeMinutes);
                    return;
                }
                if (action == "open" && viewModel is not null)
                {
                    viewModel.QueueAlertFocus(reminderId, listId);
                }
            }

            window?.Activate();
        });
    }

    private static async Task HandleHeadlessAlertActionAsync(string action, string reminderId, int snoozeMinutes)
    {
        DismissToast(reminderId);
        try
        {
            await using var session = new CloudSession();
            if (!await session.OpenAsync().ConfigureAwait(false))
                return;
            if (!await session.HasSessionAsync().ConfigureAwait(false))
                return;

            SessionRoute route = await session.RestoreAsync().ConfigureAwait(false);
            if (route != SessionRoute.Library)
                return;

            if (action == "complete")
            {
                await session.CompleteReminderAsync(reminderId, true).ConfigureAwait(false);
                if (await session.AppleReachableAsync().ConfigureAwait(false))
                    await session.DrainOutboxAsync(CloudLibrary.Reminders).ConfigureAwait(false);
            }
            else if (action == "snooze")
            {
                long until = DateTimeOffset.UtcNow.AddMinutes(Math.Clamp(snoozeMinutes, 1, 24 * 60)).ToUnixTimeSeconds();
                await session.SnoozeReminderAsync(reminderId, until).ConfigureAwait(false);
            }
        }
        catch
        {
        }
    }

    private static void PersistRemindersAumid()
    {
        try
        {
            string? aumid = AppInfo.Current?.AppUserModelId;
            if (string.IsNullOrWhiteSpace(aumid))
                return;

            HostSettings current = HostSettingsStore.Load();
            if (!string.Equals(current.RemindersAumid, aumid, StringComparison.Ordinal))
                HostSettingsStore.Save(current with { RemindersAumid = aumid });
        }
        catch
        {
        }
    }

    private static void DismissToast(string reminderId)
    {
        try
        {
            string clean = reminderId.Replace("-", string.Empty, StringComparison.Ordinal);
            string tag = clean.Length <= 60 ? clean : clean[..60];
            ToastNotificationManager.History.Remove(tag, "floud-reminders");
        }
        catch
        {
        }
    }

    private static Uri? TryGetAlertUri(AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.Protocol && args.Data is IProtocolActivatedEventArgs protocolArgs
            && string.Equals(protocolArgs.Uri.Scheme, "floud-alert", StringComparison.OrdinalIgnoreCase))
        {
            return protocolArgs.Uri;
        }
        return null;
    }

    private static bool TryParseAlertUri(Uri uri, out string action, out string reminderId, out string? listId, out int snoozeMinutes)
    {
        action = uri.Host.ToLowerInvariant();
        reminderId = string.Empty;
        listId = null;
        snoozeMinutes = 60;

        string query = uri.Query.TrimStart('?');
        foreach (string part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            string key = Uri.UnescapeDataString(part[..eq]);
            string val = Uri.UnescapeDataString(part[(eq + 1)..]);
            if (string.Equals(key, "id", StringComparison.OrdinalIgnoreCase))
                reminderId = val;
            else if (string.Equals(key, "list", StringComparison.OrdinalIgnoreCase))
                listId = val;
            else if (string.Equals(key, "minutes", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int parsed))
                snoozeMinutes = parsed;
        }

        return action is "open" or "complete" or "snooze" && reminderId.Length > 0;
    }
}
