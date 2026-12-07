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

    private readonly LocalCloudBackend backend = new();
    private readonly HostPushHub pushHub;
    private readonly HostRpcDispatcher dispatcher;
    private readonly ConcurrentDictionary<long, ClientConnection> clients = new();
    private readonly CancellationTokenSource serverCts = new();
    private readonly object idleLock = new();

    private CancellationTokenSource? idleShutdownCts;
    private long nextClientId;

    public HostPipeServer()
    {
        pushHub = new HostPushHub(backend, SendPushEventAsync);
        dispatcher = new HostRpcDispatcher(backend, pushHub, BroadcastAccountStateAsync);
    }

    public async Task RunAsync()
    {
        // If no client connects within 15 seconds after initial spawn, exit cleanly.
        ScheduleIdleShutdown(TimeSpan.FromSeconds(15));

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
                ScheduleIdleShutdown(IdleShutdownDelay);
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

    private async Task DrainPendingBeforeExitAsync()
    {
        if (!backend.IsOpen || !backend.IsLibraryReady)
            return;

        try
        {
            uint notesPending = await backend.PendingAsync(CloudLibrary.Notes).ConfigureAwait(false);
            uint remindersPending = await backend.PendingAsync(CloudLibrary.Reminders).ConfigureAwait(false);
            if (notesPending == 0 && remindersPending == 0)
                return;

            var tasks = new List<Task>(2);
            if (notesPending > 0)
                tasks.Add(backend.DrainOutboxAsync(CloudLibrary.Notes));
            if (remindersPending > 0)
                tasks.Add(backend.DrainOutboxAsync(CloudLibrary.Reminders));

            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
        }
        catch
        {
        }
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
