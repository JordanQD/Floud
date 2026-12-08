using Floud.Core;
using Floud.Core.Host;
using Skykeep.Sdk;

namespace Floud.Host;

/// <summary>
/// Autonomous background sync coordinator for <c>Floud.Host</c>:
/// drains pending outbox items with exponential backoff when windows are closed or after
/// network/resume recovery, pulls incremental updates on background push notifications,
/// and trims idle memory when running headless.
/// </summary>
internal sealed class HostBackgroundSyncWorker : IAsyncDisposable
{
    private readonly LocalCloudBackend backend;
    private readonly HostPowerAndNetworkMonitor powerMonitor;
    private readonly Func<bool> hasUiClients;
    private readonly Func<CloudLibrary, bool> hasLibrarySubscriber;
    private readonly Action onRemindersPulled;
    private readonly SemaphoreSlim drainGate = new(1);
    private readonly SemaphoreSlim pullGate = new(1);
    private readonly object retryLock = new();

    private CancellationTokenSource? retryCts;
    private int consecutiveFailures;
    private volatile bool disposed;

    public HostBackgroundSyncWorker(
        LocalCloudBackend backend,
        HostPowerAndNetworkMonitor powerMonitor,
        Func<bool> hasUiClients,
        Func<CloudLibrary, bool> hasLibrarySubscriber,
        Action onRemindersPulled)
    {
        this.backend = backend;
        this.powerMonitor = powerMonitor;
        this.hasUiClients = hasUiClients;
        this.hasLibrarySubscriber = hasLibrarySubscriber;
        this.onRemindersPulled = onRemindersPulled;
    }

    public void TriggerOutboxDrain(bool resetBackoff = false)
    {
        if (disposed || powerMonitor.IsSuspended || !backend.IsOpen || !backend.IsLibraryReady)
            return;

        if (resetBackoff)
        {
            CancelRetry();
            consecutiveFailures = 0;
        }

        _ = Task.Run(DrainOutboxCoreAsync);
    }

    public void TriggerBackgroundPull(CloudLibrary? targetLibrary)
    {
        if (disposed || powerMonitor.IsSuspended || !backend.IsOpen || !backend.IsLibraryReady)
            return;

        _ = Task.Run(() => PullBackgroundCoreAsync(targetLibrary));
    }

    public void OnSystemSuspending()
    {
        CancelRetry();
    }

    public void OnSystemResumed()
    {
        if (disposed || !backend.IsOpen || !backend.IsLibraryReady)
            return;

        TriggerOutboxDrain(resetBackoff: true);
        if (!hasUiClients())
            TriggerBackgroundPull(null);
    }

    public void OnNetworkRestored()
    {
        if (disposed || !backend.IsOpen || !backend.IsLibraryReady)
            return;

        TriggerOutboxDrain(resetBackoff: true);
    }

    /// <summary>
    /// Bounded best-effort drain of all pending Notes and Reminders edits before host exit.
    /// </summary>
    public async Task DrainAllWithTimeoutAsync(TimeSpan timeout)
    {
        if (!backend.IsOpen || !backend.IsLibraryReady)
            return;

        try
        {
            uint notesPending = await backend.PendingAsync(CloudLibrary.Notes).ConfigureAwait(false);
            uint remindersPending = await backend.PendingAsync(CloudLibrary.Reminders).ConfigureAwait(false);
            if (notesPending == 0 && remindersPending == 0)
                return;

            if (!await backend.AppleReachableAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false))
                return;

            var tasks = new List<Task>(2);
            if (notesPending > 0)
                tasks.Add(backend.DrainOutboxAsync(CloudLibrary.Notes));
            if (remindersPending > 0)
                tasks.Add(backend.DrainOutboxAsync(CloudLibrary.Reminders));

            await Task.WhenAll(tasks).WaitAsync(timeout).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private async Task DrainOutboxCoreAsync()
    {
        if (!await drainGate.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            if (disposed || powerMonitor.IsSuspended || !backend.IsOpen || !backend.IsLibraryReady)
                return;

            // Only drain libraries that have no active UI subscriber (avoid racing with active editor debouncing).
            bool drainNotes = !hasLibrarySubscriber(CloudLibrary.Notes)
                && await backend.PendingAsync(CloudLibrary.Notes).ConfigureAwait(false) > 0;
            bool drainReminders = !hasLibrarySubscriber(CloudLibrary.Reminders)
                && await backend.PendingAsync(CloudLibrary.Reminders).ConfigureAwait(false) > 0;

            if (!drainNotes && !drainReminders)
            {
                consecutiveFailures = 0;
                CancelRetry();
                return;
            }

            if (!await backend.AppleReachableAsync().ConfigureAwait(false))
            {
                ScheduleRetry();
                return;
            }

            bool anyRemaining = false;
            if (drainNotes && !disposed && !powerMonitor.IsSuspended)
            {
                SyncResult result = await backend.DrainOutboxAsync(CloudLibrary.Notes).ConfigureAwait(false);
                if (result.Paused || await backend.PendingAsync(CloudLibrary.Notes).ConfigureAwait(false) > 0)
                    anyRemaining = true;
            }
            if (drainReminders && !disposed && !powerMonitor.IsSuspended)
            {
                SyncResult result = await backend.DrainOutboxAsync(CloudLibrary.Reminders).ConfigureAwait(false);
                if (result.Paused || await backend.PendingAsync(CloudLibrary.Reminders).ConfigureAwait(false) > 0)
                    anyRemaining = true;
            }

            if (anyRemaining)
            {
                ScheduleRetry();
            }
            else
            {
                consecutiveFailures = 0;
                CancelRetry();
            }

            TrimIdleMemoryIfHeadless();
        }
        catch
        {
            ScheduleRetry();
        }
        finally
        {
            drainGate.Release();
        }
    }

    private async Task PullBackgroundCoreAsync(CloudLibrary? targetLibrary)
    {
        if (!await pullGate.WaitAsync(0).ConfigureAwait(false))
            return;

        try
        {
            if (disposed || powerMonitor.IsSuspended || !backend.IsOpen || !backend.IsLibraryReady)
                return;

            bool pullNotes = (targetLibrary is null || targetLibrary == CloudLibrary.Notes)
                && !hasLibrarySubscriber(CloudLibrary.Notes);
            bool pullReminders = (targetLibrary is null || targetLibrary == CloudLibrary.Reminders)
                && !hasLibrarySubscriber(CloudLibrary.Reminders);

            if (!pullNotes && !pullReminders)
                return;

            if (!await backend.AppleReachableAsync().ConfigureAwait(false))
                return;

            if (pullNotes && !disposed && !powerMonitor.IsSuspended)
                await backend.PullIncrementalAsync(CloudLibrary.Notes).ConfigureAwait(false);
            if (pullReminders && !disposed && !powerMonitor.IsSuspended)
            {
                await backend.PullIncrementalAsync(CloudLibrary.Reminders).ConfigureAwait(false);
                onRemindersPulled();
            }

            TrimIdleMemoryIfHeadless();
        }
        catch
        {
        }
        finally
        {
            pullGate.Release();
        }
    }

    private void ScheduleRetry()
    {
        if (disposed || powerMonitor.IsSuspended)
            return;

        lock (retryLock)
        {
            if (disposed)
                return;

            consecutiveFailures++;
            int shift = Math.Clamp(consecutiveFailures - 1, 0, 8);
            int baseSeconds = Math.Min(300, 2 * (1 << shift));
            if (powerMonitor.IsOnBattery || powerMonitor.IsBatterySaver)
                baseSeconds = Math.Min(600, baseSeconds * 2);

            retryCts?.Cancel();
            retryCts?.Dispose();
            var cts = new CancellationTokenSource();
            retryCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(baseSeconds), cts.Token).ConfigureAwait(false);
                    if (!cts.IsCancellationRequested && !disposed && !powerMonitor.IsSuspended)
                        await DrainOutboxCoreAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            });
        }
    }

    private void CancelRetry()
    {
        lock (retryLock)
        {
            retryCts?.Cancel();
            retryCts?.Dispose();
            retryCts = null;
        }
    }

    private void TrimIdleMemoryIfHeadless()
    {
        if (!hasUiClients())
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
    }

    public ValueTask DisposeAsync()
    {
        disposed = true;
        CancelRetry();
        drainGate.Dispose();
        pullGate.Dispose();
        return ValueTask.CompletedTask;
    }
}
