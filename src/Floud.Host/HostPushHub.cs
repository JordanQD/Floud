using System.Collections.Concurrent;
using Floud.Core;
using Floud.Core.Host;
using Skykeep.Sdk;

namespace Floud.Host;

/// <summary>
/// Maintains a single shared Apple CloudKit Web Push watcher (subscribing to both Notes and Reminders)
/// and broadcasts push notifications to all subscribed IPC client connections.
/// </summary>
internal sealed class HostPushHub : IAsyncDisposable
{
    private static readonly string[] AllContainers = ["com.apple.notes", "com.apple.reminders"];

    private readonly LocalCloudBackend backend;
    private readonly HostPowerAndNetworkMonitor powerMonitor;
    private readonly Func<long, HostPushEvent, Task> sendPushEvent;
    private readonly Action<CloudLibrary?> onBackgroundChanged;
    private readonly SemaphoreSlim gate = new(1);
    private readonly ConcurrentDictionary<(long ClientId, CloudLibrary Library), PushWindowPresence> subscriptions = new();

    private CloudPushWatcher? watcher;
    private CancellationTokenSource? loopCts;
    private Task? loopTask;
    private volatile bool keepAliveInBackground;
    private volatile bool isChannelUp;
    private volatile bool disposed;

    public HostPushHub(
        LocalCloudBackend backend,
        HostPowerAndNetworkMonitor powerMonitor,
        Func<long, HostPushEvent, Task> sendPushEvent,
        Action<CloudLibrary?> onBackgroundChanged,
        bool keepAliveInBackground)
    {
        this.backend = backend;
        this.powerMonitor = powerMonitor;
        this.sendPushEvent = sendPushEvent;
        this.onBackgroundChanged = onBackgroundChanged;
        this.keepAliveInBackground = keepAliveInBackground;
    }

    public bool HasSubscriber(CloudLibrary library) =>
        subscriptions.Keys.Any(key => key.Library == library);

    public async Task SetKeepAliveInBackgroundAsync(bool keepAlive)
    {
        keepAliveInBackground = keepAlive;
        if (keepAlive && backend.IsOpen && backend.IsLibraryReady)
        {
            await EnsureWatcherRunningAsync().ConfigureAwait(false);
            ApplyAggregatedPresence();
        }
        else if (!keepAlive && subscriptions.IsEmpty)
        {
            await StopWatcherAsync().ConfigureAwait(false);
        }
    }

    public async Task EnsureBackgroundWatcherAsync()
    {
        if (disposed || !keepAliveInBackground || !backend.IsOpen || !backend.IsLibraryReady)
            return;

        await EnsureWatcherRunningAsync().ConfigureAwait(false);
        ApplyAggregatedPresence();
    }

    public void RefreshPresenceForPowerChange() => ApplyAggregatedPresence();

    public async Task SubscribeAsync(long clientId, CloudLibrary library, PushWindowPresence presence)
    {
        if (disposed)
            return;

        subscriptions[(clientId, library)] = presence;
        await EnsureWatcherRunningAsync().ConfigureAwait(false);
        ApplyAggregatedPresence();

        if (isChannelUp)
        {
            await sendPushEvent(clientId, new HostPushEvent(library, new PushNotification(PushEventKind.ChannelUp)))
                .ConfigureAwait(false);
        }
    }

    public async Task UnsubscribeAsync(long clientId, CloudLibrary library)
    {
        subscriptions.TryRemove((clientId, library), out _);
        ApplyAggregatedPresence();
        if (subscriptions.IsEmpty && !keepAliveInBackground)
            await StopWatcherAsync().ConfigureAwait(false);
    }

    public async Task RemoveClientAsync(long clientId)
    {
        bool removed = false;
        foreach (var key in subscriptions.Keys)
        {
            if (key.ClientId == clientId && subscriptions.TryRemove(key, out _))
                removed = true;
        }

        if (!removed)
            return;

        ApplyAggregatedPresence();
        if (subscriptions.IsEmpty && !keepAliveInBackground)
            await StopWatcherAsync().ConfigureAwait(false);
    }

    public void UpdatePresence(long clientId, CloudLibrary library, PushWindowPresence presence)
    {
        if (subscriptions.ContainsKey((clientId, library)))
        {
            subscriptions[(clientId, library)] = presence;
            ApplyAggregatedPresence();
        }
    }

    public void Wake() => watcher?.Wake();

    public Task ResetForSignOutAsync() => StopWatcherAsync();

    private async Task EnsureWatcherRunningAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed || watcher is not null || !backend.IsOpen)
                return;

            CloudPushWatcher created = await backend.OpenRawPushWatcherAsync(AllContainers).ConfigureAwait(false);
            var cts = new CancellationTokenSource();
            watcher = created;
            loopCts = cts;
            isChannelUp = false;
            ApplyAggregatedPresenceUnlocked();
            loopTask = Task.Run(() => RunWatcherLoopAsync(created, cts));
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task RunWatcherLoopAsync(CloudPushWatcher activeWatcher, CancellationTokenSource cts)
    {
        try
        {
            while (!cts.IsCancellationRequested && !disposed)
            {
                PushNotification ev = await activeWatcher.NextEventAsync(10_000, cts.Token).ConfigureAwait(false);
                if (cts.IsCancellationRequested || disposed)
                    break;

                switch (ev.Kind)
                {
                    case PushEventKind.Timeout:
                        continue;
                    case PushEventKind.ChannelUp:
                        isChannelUp = true;
                        await BroadcastAsync(null, ev).ConfigureAwait(false);
                        break;
                    case PushEventKind.ChannelDown:
                        isChannelUp = false;
                        await BroadcastAsync(null, ev).ConfigureAwait(false);
                        break;
                    case PushEventKind.Changed:
                        CloudLibrary? target = MapService(ev.Service);
                        await BroadcastAsync(target, ev).ConfigureAwait(false);
                        // If no UI client is subscribed for the changed library, pull incrementally in background.
                        if (target is null)
                        {
                            if (!HasSubscriber(CloudLibrary.Notes) || !HasSubscriber(CloudLibrary.Reminders))
                                onBackgroundChanged(null);
                        }
                        else if (!HasSubscriber(target.Value))
                        {
                            onBackgroundChanged(target);
                        }
                        break;
                    case PushEventKind.ReauthRequired:
                        isChannelUp = false;
                        await BroadcastAsync(null, ev).ConfigureAwait(false);
                        return;
                    case PushEventKind.Stopped:
                        isChannelUp = false;
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            isChannelUp = false;
        }
    }

    private async Task BroadcastAsync(CloudLibrary? targetLibrary, PushNotification notification)
    {
        var snapshot = subscriptions.Keys.ToArray();
        foreach (var (clientId, library) in snapshot)
        {
            if (targetLibrary.HasValue && targetLibrary.Value != library)
                continue;
            try
            {
                await sendPushEvent(clientId, new HostPushEvent(library, notification)).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private static CloudLibrary? MapService(string? service)
    {
        if (string.IsNullOrWhiteSpace(service))
            return null;
        if (service.Contains("notes", StringComparison.OrdinalIgnoreCase))
            return CloudLibrary.Notes;
        if (service.Contains("reminders", StringComparison.OrdinalIgnoreCase))
            return CloudLibrary.Reminders;
        return null;
    }

    private void ApplyAggregatedPresence()
    {
        ApplyAggregatedPresenceUnlocked();
    }

    private void ApplyAggregatedPresenceUnlocked()
    {
        CloudPushWatcher? active = watcher;
        if (active is null)
            return;

        PushWindowPresence effective = PushWindowPresence.Hidden;
        if (!powerMonitor.IsSuspended)
        {
            foreach (PushWindowPresence presence in subscriptions.Values)
            {
                if (presence == PushWindowPresence.Focused)
                {
                    effective = PushWindowPresence.Focused;
                    break;
                }
                if (presence == PushWindowPresence.Open)
                    effective = PushWindowPresence.Open;
            }

            // Power-aware throttling (aligned with Skykeep push.rs + power.rs):
            // - Battery Saver downgrades Focused -> Open, Open -> Hidden.
            // - On Battery downgrades Open -> Hidden (keeps Focused responsive while typing).
            if (powerMonitor.IsBatterySaver)
            {
                effective = effective == PushWindowPresence.Focused
                    ? PushWindowPresence.Open
                    : PushWindowPresence.Hidden;
            }
            else if (powerMonitor.IsOnBattery && effective == PushWindowPresence.Open)
            {
                effective = PushWindowPresence.Hidden;
            }
        }

        active.SetPresence(effective);
    }

    private async Task StopWatcherAsync()
    {
        CloudPushWatcher? oldWatcher;
        CancellationTokenSource? oldCts;
        Task? oldTask;

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            oldWatcher = watcher;
            oldCts = loopCts;
            oldTask = loopTask;
            watcher = null;
            loopCts = null;
            loopTask = null;
            isChannelUp = false;
        }
        finally
        {
            gate.Release();
        }

        if (oldCts is not null)
        {
            oldCts.Cancel();
            oldCts.Dispose();
        }
        if (oldWatcher is not null)
        {
            try
            {
                oldWatcher.Stop();
            }
            catch
            {
            }
        }
        if (oldTask is not null)
        {
            try
            {
                await oldTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
            }
        }
        if (oldWatcher is not null)
        {
            try
            {
                await oldWatcher.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        await StopWatcherAsync().ConfigureAwait(false);
    }
}
