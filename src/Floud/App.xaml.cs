using Floud.Core;
using Floud.Core.Host;
using Floud.Notes;
using Floud.Reminders;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Skykeep.Sdk;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.UI.Notifications;
using AppLifecycleInstance = Microsoft.Windows.AppLifecycle.AppInstance;

namespace Floud;

public partial class App : Application
{
    private const string NotesInstanceKey = "Floud.Notes.Main";
    private const string RemindersInstanceKey = "Floud.Reminders.Main";

    private Window? window;
    private RemindersWorkspaceViewModel? remindersViewModel;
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
        AppActivationArguments activationArgs = AppLifecycleInstance.GetCurrent().GetActivatedEventArgs();
        Uri? alertUri = TryGetAlertUri(activationArgs);
        bool isReminders = ResolveIsReminders(args.Arguments, alertUri);

        if (isReminders)
            await LaunchRemindersAsync(args, activationArgs, alertUri);
        else
            await LaunchNotesAsync(args, activationArgs);
    }

    private static bool ResolveIsReminders(string launchArguments, Uri? alertUri)
    {
        if (alertUri is not null)
            return true;

        bool remindersRequested = HasLaunchArgument(launchArguments, "--reminders");
        try
        {
            string? id = AppInfo.Current?.Id;

            // Visual Studio starts the default MSIX entry and supplies the selected profile's arguments.
            if (Package.Current.Id.Name == "Floud.Dev")
            {
                if (remindersRequested)
                    return true;
                if (HasLaunchArgument(launchArguments, "--notes"))
                    return false;
            }

            if (string.Equals(id, "Reminders", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(id, "Notes", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        catch
        {
        }

        return remindersRequested;
    }

    private async Task LaunchNotesAsync(Microsoft.UI.Xaml.LaunchActivatedEventArgs args, AppActivationArguments activationArgs)
    {
        AppLifecycleInstance mainInstance = AppLifecycleInstance.FindOrRegisterForKey(NotesInstanceKey);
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

        uiDispatcher = DispatcherQueue.GetForCurrentThread();
        mainInstance.Activated += (_, _) => uiDispatcher?.TryEnqueue(() => window?.Activate());

        bool preview = IsPreviewRequested(args.Arguments);
        window = new Floud.Notes.MainWindow(new NotesWorkspaceViewModel(preview));
        window.Activate();
    }

    private async Task LaunchRemindersAsync(Microsoft.UI.Xaml.LaunchActivatedEventArgs args, AppActivationArguments activationArgs, Uri? alertUri)
    {
        PersistRemindersAumid();

        AppLifecycleInstance mainInstance = AppLifecycleInstance.FindOrRegisterForKey(RemindersInstanceKey);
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

        mainInstance.Activated += OnRemindersRedirectedActivation;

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

        bool preview = IsPreviewRequested(args.Arguments);
        uiDispatcher = DispatcherQueue.GetForCurrentThread();
        remindersViewModel = new RemindersWorkspaceViewModel(preview);
        if (alertUri is not null && TryParseAlertUri(alertUri, out string openAction, out string openId, out string? openListId, out _)
            && openAction == "open")
        {
            remindersViewModel.QueueAlertFocus(openId, openListId);
        }

        window = new Floud.Reminders.MainWindow(remindersViewModel);
        window.Activate();
    }

    private static bool IsPreviewRequested(string launchArguments) =>
        HasLaunchArgument(launchArguments, "--preview");

    private static bool HasLaunchArgument(string launchArguments, string argument) =>
        launchArguments.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Contains(argument, StringComparer.OrdinalIgnoreCase)
        || Environment.GetCommandLineArgs().Skip(1).Contains(argument, StringComparer.OrdinalIgnoreCase);

    private void OnRemindersRedirectedActivation(object? sender, AppActivationArguments args)
    {
        Uri? alertUri = TryGetAlertUri(args);
        uiDispatcher?.TryEnqueue(async () =>
        {
            if (alertUri is not null && TryParseAlertUri(alertUri, out string action, out string reminderId, out string? listId, out int snoozeMinutes))
            {
                DismissToast(reminderId);
                if (action == "complete" && remindersViewModel is not null)
                {
                    await remindersViewModel.CompleteFromAlertAsync(reminderId);
                    return;
                }
                if (action == "snooze" && remindersViewModel is not null)
                {
                    await remindersViewModel.SnoozeFromAlertAsync(reminderId, snoozeMinutes);
                    return;
                }
                if (action == "open" && remindersViewModel is not null)
                {
                    remindersViewModel.QueueAlertFocus(reminderId, listId);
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
            AppInfo? appInfo = AppInfo.Current;
            // A Reminders window opened through a Notes debugging activation still has the Notes AUMID.
            if (!string.Equals(appInfo?.Id, "Reminders", StringComparison.OrdinalIgnoreCase))
                return;

            string? aumid = appInfo?.AppUserModelId;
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
        if (args.Kind == ExtendedActivationKind.Protocol && args.Data is IProtocolActivatedEventArgs proto)
            return proto.Uri;
        return null;
    }

    private static bool TryParseAlertUri(Uri uri, out string action, out string reminderId, out string? listId, out int snoozeMinutes)
    {
        action = string.Empty;
        reminderId = string.Empty;
        listId = null;
        snoozeMinutes = 60;

        if (!string.Equals(uri.Scheme, "floud-alert", StringComparison.OrdinalIgnoreCase))
            return false;

        action = uri.Host.ToLowerInvariant();
        if (action is not ("open" or "complete" or "snooze"))
            return false;

        string query = uri.Query.TrimStart('?');
        foreach (string part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            string key = Uri.UnescapeDataString(part[..eq]);
            string val = Uri.UnescapeDataString(part[(eq + 1)..]);
            if (key == "id")
                reminderId = val;
            else if (key == "list" && !string.IsNullOrWhiteSpace(val))
                listId = val;
            else if (key == "minutes" && int.TryParse(val, out int mins))
                snoozeMinutes = mins;
        }

        return !string.IsNullOrWhiteSpace(reminderId);
    }
}
