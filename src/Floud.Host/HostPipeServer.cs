using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Floud.Core;
using Floud.Core.Host;

namespace Floud.Host;

internal sealed class HostPipeServer : IAsyncDisposable
{
    private static readonly TimeSpan IdleShutdownDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ExitDrainTimeout = TimeSpan.FromSeconds(30);

    private readonly LocalCloudBackend backend = new();
    private readonly HostPowerAndNetworkMonitor powerMonitor = new();
    private readonly HostPushHub pushHub;
    private readonly HostBackgroundSyncWorker backgroundWorker;
    private readonly HostAlarmScheduler alarmScheduler;
    private readonly HostRpcDispatcher dispatcher;
    private readonly ConcurrentDictionary<long, ClientConnection> clients = new();
    private readonly CancellationTokenSource serverCts = new();
    private readonly object idleLock = new();

    private HostSettings settings;
    private CancellationTokenSource? idleShutdownCts;
    private long nextClientId;

    public HostPipeServer()
    {
        settings = HostSettingsStore.Load();
        alarmScheduler = new HostAlarmScheduler(backend, powerMonitor, () => settings);
        pushHub = new HostPushHub(
            backend,
            powerMonitor,
            SendPushEventAsync,
            target => backgroundWorker!.TriggerBackgroundPull(target),
            settings.KeepRunningInBackground);
        backgroundWorker = new HostBackgroundSyncWorker(
            backend,
            powerMonitor,
            () => !clients.IsEmpty,
            pushHub.HasSubscriber,
            () => alarmScheduler.RefreshSchedule());
        dispatcher = new HostRpcDispatcher(
            backend,
            pushHub,
            BroadcastAccountStateAsync,
            () => settings,
            UpdateSettingsAsync,
            () => alarmScheduler.RefreshSchedule());

        powerMonitor.PowerStateChanged += (_, _) => pushHub.RefreshPresenceForPowerChange();
        powerMonitor.SystemSuspending += (_, _) =>
        {
            pushHub.RefreshPresenceForPowerChange();
            backgroundWorker.OnSystemSuspending();
            alarmScheduler.OnSystemSuspending();
        };
        powerMonitor.SystemResumed += (_, _) =>
        {
            pushHub.RefreshPresenceForPowerChange();
            pushHub.Wake();
            backgroundWorker.OnSystemResumed();
            alarmScheduler.OnSystemResumed();
        };
        powerMonitor.NetworkRestored += (_, _) =>
        {
            pushHub.Wake();
            backgroundWorker.OnNetworkRestored();
        };
        powerMonitor.TimeChanged += (_, _) => alarmScheduler.OnTimeChanged();
    }

    public async Task RunAsync(bool backgroundLaunch = false)
    {
        if (backgroundLaunch)
        {
            bool stayedResident = await TryStartBackgroundSessionAsync().ConfigureAwait(false);
            if (!stayedResident)
                ScheduleIdleShutdown(TimeSpan.FromSeconds(15));
        }
        else
        {
            // If no client connects within 15 seconds after initial IPC spawn, exit cleanly.
            ScheduleIdleShutdown(TimeSpan.FromSeconds(15));
        }

        try
        {
            while (!serverCts.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = CreateCurrentUserPipe();
                try
                {
                    await pipe.WaitForConnectionAsync(serverCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    break;
                }
                catch
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    if (serverCts.IsCancellationRequested)
                        break;
                    await Task.Delay(100, serverCts.Token).ConfigureAwait(false);
                    continue;
                }

                CancelIdleShutdown();
                long clientId = Interlocked.Increment(ref nextClientId);
                var connection = new ClientConnection(clientId, pipe);
                clients[clientId] = connection;
                _ = Task.Run(() => ServeClientAsync(connection));
            }
        }
        finally
        {
            await DrainPendingBeforeExitAsync().ConfigureAwait(false);
        }
    }

    private async Task ServeClientAsync(ClientConnection connection)
    {
        try
        {
            while (!serverCts.IsCancellationRequested && connection.Pipe.IsConnected)
            {
                IpcFrame? frame = await IpcFraming.ReadFrameAsync(connection.Pipe, serverCts.Token)
                    .ConfigureAwait(false);
                if (frame is null)
                    break;

                if (frame.Kind != "req")
                    continue;

                // Dispatch concurrently per request so reads never block behind sync or attachment downloads.
                _ = Task.Run(async () =>
                {
                    IpcFrame response = await dispatcher.DispatchAsync(connection.Id, frame).ConfigureAwait(false);
                    try
                    {
                        await connection.SendAsync(response, serverCts.Token).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                });
            }
        }
        catch
        {
        }
        finally
        {
            clients.TryRemove(connection.Id, out _);
            await pushHub.RemoveClientAsync(connection.Id).ConfigureAwait(false);
            await connection.DisposeAsync().ConfigureAwait(false);

            if (clients.IsEmpty && !serverCts.IsCancellationRequested)
            {
                if (ShouldStayResidentInBackground())
                {
                    await pushHub.EnsureBackgroundWatcherAsync().ConfigureAwait(false);
                    backgroundWorker.TriggerOutboxDrain();
                }
                else
                {
                    ScheduleIdleShutdown(IdleShutdownDelay);
                }
            }
        }
    }

    private async Task SendPushEventAsync(long clientId, HostPushEvent pushEvent)
    {
        if (!clients.TryGetValue(clientId, out ClientConnection? connection))
            return;

        var frame = new IpcFrame("evt", Event: "push", Payload: HostJson.ToElement(pushEvent));
        await connection.SendAsync(frame, serverCts.Token).ConfigureAwait(false);
    }

    private async Task BroadcastAccountStateAsync(long originClientId, HostAccountStateEvent accountEvent)
    {
        var frame = new IpcFrame("evt", Event: "accountState", Payload: HostJson.ToElement(accountEvent));
        foreach (var pair in clients)
        {
            if (pair.Key == originClientId)
                continue;
            try
            {
                await pair.Value.SendAsync(frame, serverCts.Token).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private void ScheduleIdleShutdown(TimeSpan delay)
    {
        lock (idleLock)
        {
            idleShutdownCts?.Cancel();
            idleShutdownCts?.Dispose();
            var cts = new CancellationTokenSource();
            idleShutdownCts = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, cts.Token).ConfigureAwait(false);
                    if (!cts.IsCancellationRequested && clients.IsEmpty)
                        serverCts.Cancel();
                }
                catch (OperationCanceledException)
                {
                }
            });
        }
    }

    private void CancelIdleShutdown()
    {
        lock (idleLock)
        {
            idleShutdownCts?.Cancel();
            idleShutdownCts?.Dispose();
            idleShutdownCts = null;
        }
    }

    private bool ShouldStayResidentInBackground() =>
        settings.KeepRunningInBackground && backend.IsOpen && backend.IsLibraryReady;

    private async Task<bool> TryStartBackgroundSessionAsync()
    {
        if (!settings.KeepRunningInBackground)
            return false;

        try
        {
            if (!await backend.OpenAsync().ConfigureAwait(false))
                return false;
            if (!await backend.HasSessionAsync().ConfigureAwait(false))
                return false;

            Skykeep.Sdk.SessionRoute route = await backend.RestoreAsync().ConfigureAwait(false);
            if (route != Skykeep.Sdk.SessionRoute.Library)
                return false;

            await pushHub.EnsureBackgroundWatcherAsync().ConfigureAwait(false);
            backgroundWorker.TriggerOutboxDrain(resetBackoff: true);
            alarmScheduler.RefreshSchedule();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task UpdateSettingsAsync(HostSettings updated)
    {
        string? aumid = !string.IsNullOrWhiteSpace(updated.RemindersAumid)
            ? updated.RemindersAumid
            : settings.RemindersAumid;
        settings = updated with { RemindersAumid = aumid };
        HostSettingsStore.Save(settings);
        await pushHub.SetKeepAliveInBackgroundAsync(settings.KeepRunningInBackground).ConfigureAwait(false);
        alarmScheduler.RefreshSchedule();

        if (ShouldStayResidentInBackground())
        {
            CancelIdleShutdown();
        }
        else if (clients.IsEmpty && !serverCts.IsCancellationRequested)
        {
            ScheduleIdleShutdown(IdleShutdownDelay);
        }
    }

    private async Task DrainPendingBeforeExitAsync()
    {
        await backgroundWorker.DrainAllWithTimeoutAsync(ExitDrainTimeout).ConfigureAwait(false);
    }

    private static NamedPipeServerStream CreateCurrentUserPipe()
    {
        var security = new PipeSecurity();
        SecurityIdentifier? currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is not null)
        {
            security.AddAccessRule(new PipeAccessRule(
                currentUser,
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }

        return NamedPipeServerStreamAcl.Create(
            HostConstants.PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            pipeSecurity: security);
    }

    public async ValueTask DisposeAsync()
    {
        CancelIdleShutdown();
        serverCts.Cancel();
        powerMonitor.Dispose();
        await alarmScheduler.DisposeAsync().ConfigureAwait(false);
        await backgroundWorker.DisposeAsync().ConfigureAwait(false);
        foreach (var pair in clients)
        {
            try
            {
                await pair.Value.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }
        clients.Clear();
        await pushHub.DisposeAsync().ConfigureAwait(false);
        await backend.DisposeAsync().ConfigureAwait(false);
        serverCts.Dispose();
    }

    private sealed class ClientConnection : IAsyncDisposable
    {
        private readonly SemaphoreSlim writeLock = new(1);

        public ClientConnection(long id, NamedPipeServerStream pipe)
        {
            Id = id;
            Pipe = pipe;
        }

        public long Id { get; }
        public NamedPipeServerStream Pipe { get; }

        public Task SendAsync(IpcFrame frame, CancellationToken cancellationToken) =>
            IpcFraming.WriteFrameAsync(Pipe, frame, writeLock, cancellationToken);

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Pipe.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
            writeLock.Dispose();
        }
    }
}
