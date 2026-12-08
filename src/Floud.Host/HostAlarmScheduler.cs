using System.Globalization;
using System.Security;
using Floud.Core.Host;
using Skykeep.Sdk;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Floud.Host;

/// <summary>
/// Precision single-timer alarm scheduler for Reminders backed by <c>quince_core::alarms</c>.
/// Evaluates due alarms (including a 24-hour sleep/wake catch-up window), deduplicates via
/// <see cref="LocalCloudBackend.MarkReminderAlarmFiredAsync"/>, dispatches Windows Toast
/// notifications attributed to Floud Reminders with <c>floud-alert:</c> protocol actions,
/// and caps timer sleeps to 1 hour so DST/timezone boundaries stay accurate.
/// </summary>
internal sealed class HostAlarmScheduler : IAsyncDisposable
{
    private const long MaxCatchUpWindowSeconds = 24 * 60 * 60;
    private const long MaxTimerStepSeconds = 60 * 60;

    private readonly LocalCloudBackend backend;
    private readonly HostPowerAndNetworkMonitor powerMonitor;
    private readonly Func<HostSettings> getSettings;
    private readonly SemaphoreSlim runGate = new(1);
    private readonly object timerLock = new();

    private CancellationTokenSource? timerCts;
    private volatile bool disposed;

    public HostAlarmScheduler(
        LocalCloudBackend backend,
        HostPowerAndNetworkMonitor powerMonitor,
        Func<HostSettings> getSettings)
    {
        this.backend = backend;
        this.powerMonitor = powerMonitor;
        this.getSettings = getSettings;
    }

    public void RefreshSchedule()
    {
        if (disposed || powerMonitor.IsSuspended || !backend.IsOpen || !backend.IsLibraryReady)
            return;

        if (!getSettings().RemindersNotificationsEnabled)
        {
            CancelTimer();
            return;
        }

        _ = Task.Run(CheckAndScheduleCoreAsync);
    }

    public void OnSystemSuspending() => CancelTimer();

    public void OnSystemResumed() => RefreshSchedule();

    public void OnTimeChanged() => RefreshSchedule();

    private async Task CheckAndScheduleCoreAsync()
    {
        if (!await runGate.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            if (disposed || powerMonitor.IsSuspended || !backend.IsOpen || !backend.IsLibraryReady)
                return;

            HostSettings currentSettings = getSettings();
            if (!currentSettings.RemindersNotificationsEnabled)
            {
                CancelTimer();
                return;
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            IReadOnlyList<ReminderDueAlarm> dueAlarms = await backend.ReminderDueAlarmsAsync(now).ConfigureAwait(false);
            foreach (ReminderDueAlarm alarm in dueAlarms)
            {
                if (disposed)
                    return;

                bool withinCatchUp = (now - alarm.FiresAtUnixSeconds) <= MaxCatchUpWindowSeconds;
                if (withinCatchUp)
                    ShowReminderToast(alarm, currentSettings.RemindersAumid);

                try
                {
                    await backend.MarkReminderAlarmFiredAsync(alarm.Key, alarm.FiresAtUnixSeconds, now)
                        .ConfigureAwait(false);
                }
                catch
                {
                }
            }

            long? nextFire = await backend.NextReminderAlarmAfterAsync(now).ConfigureAwait(false);
            if (nextFire is long nextTimestamp)
            {
                long deltaSeconds = Math.Clamp(nextTimestamp - now, 1, MaxTimerStepSeconds);
                ScheduleNextCheck(TimeSpan.FromSeconds(deltaSeconds));
            }
            else
            {
                // Re-check periodically (hourly) in case of timezone/DST transitions or all-day rollovers.
                ScheduleNextCheck(TimeSpan.FromSeconds(MaxTimerStepSeconds));
            }
        }
        catch
        {
            // Retry gently in 60s if SQLite or session was momentarily unavailable.
            if (!disposed && !powerMonitor.IsSuspended)
                ScheduleNextCheck(TimeSpan.FromSeconds(60));
        }
        finally
        {
            runGate.Release();
        }
    }

    private void ScheduleNextCheck(TimeSpan delay)
    {
        lock (timerLock)
        {
            if (disposed)
                return;

            timerCts?.Cancel();
            timerCts?.Dispose();
            var cts = new CancellationTokenSource();
            timerCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, cts.Token).ConfigureAwait(false);
                    if (!cts.IsCancellationRequested && !disposed && !powerMonitor.IsSuspended)
                        await CheckAndScheduleCoreAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            });
        }
    }

    private void CancelTimer()
    {
        lock (timerLock)
        {
            timerCts?.Cancel();
            timerCts?.Dispose();
            timerCts = null;
        }
    }

    internal static void ShowReminderToast(ReminderDueAlarm alarm, string? remindersAumid)
    {
        try
        {
            bool isChinese = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            string completeLabel = isChinese ? "完成" : "Complete";
            string snoozeLabel = isChinese ? "1 小时后提醒" : "Snooze 1 hour";

            string title = SecurityElement.Escape(string.IsNullOrWhiteSpace(alarm.Title)
                ? (isChinese ? "提醒事项" : "Reminder")
                : alarm.Title) ?? string.Empty;

            string bodyLine = !string.IsNullOrWhiteSpace(alarm.Notes)
                ? alarm.Notes.Trim()
                : (!string.IsNullOrWhiteSpace(alarm.ListTitle) ? alarm.ListTitle : string.Empty);
            string escapedBody = SecurityElement.Escape(bodyLine) ?? string.Empty;

            string attribution = !string.IsNullOrWhiteSpace(alarm.ListTitle) && !string.IsNullOrWhiteSpace(alarm.Notes)
                ? SecurityElement.Escape(alarm.ListTitle) ?? string.Empty
                : string.Empty;

            string idParam = Uri.EscapeDataString(alarm.ReminderId);
            string listParam = string.IsNullOrWhiteSpace(alarm.ListId) ? string.Empty : Uri.EscapeDataString(alarm.ListId);

            string openUri = SecurityElement.Escape(
                string.IsNullOrEmpty(listParam)
                    ? $"floud-alert://open?id={idParam}"
                    : $"floud-alert://open?id={idParam}&list={listParam}") ?? string.Empty;
            string completeUri = SecurityElement.Escape($"floud-alert://complete?id={idParam}") ?? string.Empty;
            string snoozeUri = SecurityElement.Escape($"floud-alert://snooze?id={idParam}&minutes=60") ?? string.Empty;

            string bodyXml = escapedBody.Length > 0 ? $"<text>{escapedBody}</text>" : string.Empty;
            string attrXml = attribution.Length > 0 ? $"<text placement=\"attribution\">{attribution}</text>" : string.Empty;

            string xml =
                $"<toast scenario=\"reminder\" activationType=\"protocol\" launch=\"{openUri}\">" +
                "<visual><binding template=\"ToastGeneric\">" +
                $"<text>{title}</text>" +
                bodyXml +
                attrXml +
                "</binding></visual>" +
                "<actions>" +
                $"<action content=\"{completeLabel}\" activationType=\"protocol\" arguments=\"{completeUri}\" />" +
                $"<action content=\"{snoozeLabel}\" activationType=\"protocol\" arguments=\"{snoozeUri}\" />" +
                "</actions>" +
                "</toast>";

            var doc = new XmlDocument();
            doc.LoadXml(xml);

            var toast = new ToastNotification(doc)
            {
                Tag = BuildToastTag(alarm.ReminderId),
                Group = "floud-reminders",
            };

            ToastNotifier notifier = !string.IsNullOrWhiteSpace(remindersAumid)
                ? ToastNotificationManager.CreateToastNotifier(remindersAumid)
                : ToastNotificationManager.CreateToastNotifier();
            notifier.Show(toast);
        }
        catch
        {
        }
    }

    private static string BuildToastTag(string reminderId)
    {
        // Windows Toast Tag must be <= 64 characters.
        string clean = reminderId.Replace("-", string.Empty, StringComparison.Ordinal);
        return clean.Length <= 60 ? clean : clean[..60];
    }

    public ValueTask DisposeAsync()
    {
        disposed = true;
        CancelTimer();
        runGate.Dispose();
        return ValueTask.CompletedTask;
    }
}
