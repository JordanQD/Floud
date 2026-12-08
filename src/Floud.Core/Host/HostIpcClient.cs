using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Threading.Channels;
using Skykeep.Sdk;

namespace Floud.Core.Host;

/// <summary>
/// Multiplexed Named Pipes IPC client for <c>Floud.Host</c> with on-demand process launch,
/// server push event delivery, and automatic crash recovery.
/// </summary>
internal sealed class HostIpcClient : IAsyncDisposable
{
    private readonly SemaphoreSlim connectGate = new(1);
    private readonly SemaphoreSlim writeGate = new(1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<IpcFrame>> pending = new();
    private readonly ConcurrentDictionary<CloudLibrary, HostPushSubscription> pushSubscriptions = new();

    private NamedPipeClientStream? pipe;
    private CancellationTokenSource? readerCts;
    private long nextRequestId;
    private volatile bool disposed;
    private volatile bool sessionOpened;
    private volatile bool sessionRestored;
    private volatile bool recovering;

    public event EventHandler<HostAccountStateEvent>? AccountStateChanged;
    public event EventHandler? HostReconnected;

    public static string HostExecutablePath => Path.Combine(AppContext.BaseDirectory, HostConstants.HostExecutableName);
    public static bool IsHostExecutableAvailable() => File.Exists(HostExecutablePath);

    public void MarkSessionOpened(bool opened) => sessionOpened = opened;
    public void MarkSessionRestored(bool restored) => sessionRestored = restored;

    public async Task EnsureConnectedAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (pipe is { IsConnected: true })
            return;

        await connectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (pipe is { IsConnected: true })
                return;

            NamedPipeClientStream connected = await ConnectOrLaunchHostAsync(cancellationToken).ConfigureAwait(false);
            var cts = new CancellationTokenSource();
            pipe = connected;
            readerCts = cts;
            _ = Task.Run(() => ReadLoopAsync(connected, cts));

            // Handshake over the newly established pipe.
            var hello = new HelloRequest(
                HostConstants.ProtocolVersion,
                AppDomain.CurrentDomain.FriendlyName,
                Environment.ProcessId);
            await SendRequestInternalAsync<HelloResponse>(connected, "Host.Hello", hello, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            connectGate.Release();
        }
    }

    public async Task<T> CallAsync<T>(string method, object? payload = null, CancellationToken cancellationToken = default)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
            NamedPipeClientStream? active = pipe;
            if (active is null || !active.IsConnected)
                continue;

            try
            {
                return await SendRequestInternalAsync<T>(active, method, payload, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (IOException) when (attempt == 0 && !disposed)
            {
                await HandlePipeBrokenAsync(active).ConfigureAwait(false);
                if (sessionOpened && method != "Session.Open")
                    await ReinitializeSessionOnNewHostAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        throw new IOException($"Failed to complete IPC call '{method}' to Floud.Host.");
    }

    public async Task CallVoidAsync(string method, object? payload = null, CancellationToken cancellationToken = default)
    {
        _ = await CallAsync<object?>(method, payload, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ICloudPushSubscription> SubscribePushAsync(CloudLibrary library, PushWindowPresence initialPresence)
    {
        var subscription = new HostPushSubscription(this, library, initialPresence);
        if (pushSubscriptions.TryRemove(library, out var previous))
            previous.CompleteStopped();
        pushSubscriptions[library] = subscription;

        try
        {
            await CallVoidAsync("Push.Subscribe", new PushSubscribeRequest(library, initialPresence)).ConfigureAwait(false);
            return subscription;
        }
        catch
        {
            pushSubscriptions.TryRemove(library, out _);
            subscription.CompleteStopped();
            throw;
        }
    }

    internal async Task UnsubscribePushAsync(CloudLibrary library, HostPushSubscription subscription)
    {
        if (pushSubscriptions.TryGetValue(library, out var current) && ReferenceEquals(current, subscription))
            pushSubscriptions.TryRemove(library, out _);

        if (disposed || pipe is not { IsConnected: true })
            return;

        try
        {
            await CallVoidAsync("Push.Unsubscribe", library).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    internal void SendPushPresenceFireAndForget(CloudLibrary library, PushWindowPresence presence)
    {
        if (disposed || pipe is not { IsConnected: true })
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await CallVoidAsync("Push.SetPresence", new PushPresenceRequest(library, presence)).ConfigureAwait(false);
            }
            catch
            {
            }
        });
    }

    internal void SendPushWakeFireAndForget(CloudLibrary library)
    {
        if (disposed || pipe is not { IsConnected: true })
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await CallVoidAsync("Push.Wake", new PushWakeRequest(library)).ConfigureAwait(false);
            }
            catch
            {
            }
        });
    }

    private async Task<T> SendRequestInternalAsync<T>(
        NamedPipeClientStream stream,
        string method,
        object? payload,
        CancellationToken cancellationToken)
    {
        long id = Interlocked.Increment(ref nextRequestId);
        var tcs = new TaskCompletionSource<IpcFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = tcs;

        using CancellationTokenRegistration reg = cancellationToken.Register(() =>
        {
            if (pending.TryRemove(id, out var removed))
                removed.TrySetCanceled(cancellationToken);
        });

        try
        {
            var frame = new IpcFrame("req", Id: id, Method: method, Payload: payload is null ? null : HostJson.ToElement(payload));
            await IpcFraming.WriteFrameAsync(stream, frame, writeGate, cancellationToken).ConfigureAwait(false);
            IpcFrame response = await tcs.Task.ConfigureAwait(false);
            if (!string.IsNullOrEmpty(response.ErrorMessage) || !string.IsNullOrEmpty(response.ErrorKind))
            {
                string message = response.ErrorMessage ?? "Floud.Host request failed.";
                throw response.ErrorKind switch
                {
                    "IO" => new IOException(message),
                    "Unauthorized" => new UnauthorizedAccessException(message),
                    _ => new CloudHostException(message, response.ErrorKind),
                };
            }

            if (typeof(T) == typeof(object))
                return default!;
            return HostJson.Deserialize<T>(response.Payload);
        }
        catch
        {
            pending.TryRemove(id, out _);
            throw;
        }
    }

    private async Task ReadLoopAsync(NamedPipeClientStream stream, CancellationTokenSource cts)
    {
        try
        {
            while (!cts.IsCancellationRequested && !disposed && stream.IsConnected)
            {
                IpcFrame? frame = await IpcFraming.ReadFrameAsync(stream, cts.Token).ConfigureAwait(false);
                if (frame is null)
                    break;

                if (frame.Kind == "res")
                {
                    if (pending.TryRemove(frame.Id, out var tcs))
                        tcs.TrySetResult(frame);
                }
                else if (frame.Kind == "evt")
                {
                    DispatchEvent(frame);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
        finally
        {
            if (!disposed)
            {
                await HandlePipeBrokenAsync(stream).ConfigureAwait(false);
                _ = Task.Run(RecoverHostInBackgroundAsync);
            }
        }
    }

    private void DispatchEvent(IpcFrame frame)
    {
        try
        {
            switch (frame.Event)
            {
                case "push":
                {
                    var push = HostJson.Deserialize<HostPushEvent>(frame.Payload);
                    if (pushSubscriptions.TryGetValue(push.Library, out var sub))
                        sub.Enqueue(push.Notification);
                    break;
                }
                case "accountState":
                {
                    var ev = HostJson.Deserialize<HostAccountStateEvent>(frame.Payload);
                    if (ev.Kind == CloudAccountEventKind.SignedOut)
                        sessionRestored = false;
                    else if (ev.Kind == CloudAccountEventKind.SignedIn)
                        sessionRestored = true;
                    AccountStateChanged?.Invoke(this, ev);
                    break;
                }
            }
        }
        catch
        {
        }
    }

    private async Task HandlePipeBrokenAsync(NamedPipeClientStream brokenStream)
    {
        await connectGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(pipe, brokenStream))
                return;

            pipe = null;
            readerCts?.Cancel();
            readerCts?.Dispose();
            readerCts = null;
        }
        finally
        {
            connectGate.Release();
        }

        try
        {
            await brokenStream.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
        }

        foreach (var pair in pending)
        {
            if (pending.TryRemove(pair.Key, out var tcs))
                tcs.TrySetException(new IOException("Connection to Floud.Host was lost."));
        }

        foreach (var sub in pushSubscriptions.Values)
            sub.Enqueue(new PushNotification(PushEventKind.ChannelDown, Reason: "Floud.Host restarted"));
    }

    private async Task RecoverHostInBackgroundAsync()
    {
        if (disposed || !sessionOpened || recovering)
            return;

        recovering = true;
        try
        {
            await Task.Delay(350).ConfigureAwait(false);
            if (disposed)
                return;

            await EnsureConnectedAsync().ConfigureAwait(false);
            await ReinitializeSessionOnNewHostAsync(CancellationToken.None).ConfigureAwait(false);

            foreach (var pair in pushSubscriptions)
            {
                try
                {
                    await CallVoidAsync("Push.Subscribe", new PushSubscribeRequest(pair.Key, pair.Value.CurrentPresence))
                        .ConfigureAwait(false);
                }
                catch
                {
                }
            }

            HostReconnected?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
        }
        finally
        {
            recovering = false;
        }
    }

    private async Task ReinitializeSessionOnNewHostAsync(CancellationToken cancellationToken)
    {
        NamedPipeClientStream? active = pipe;
        if (active is null || !active.IsConnected)
            return;

        bool opened = await SendRequestInternalAsync<bool>(active, "Session.Open", null, cancellationToken)
            .ConfigureAwait(false);
        if (opened && sessionRestored)
        {
            bool hasSession = await SendRequestInternalAsync<bool>(active, "Session.HasSession", null, cancellationToken)
                .ConfigureAwait(false);
            if (hasSession)
            {
                await SendRequestInternalAsync<SessionRoute>(active, "Session.Restore", null, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async Task<NamedPipeClientStream> ConnectOrLaunchHostAsync(CancellationToken cancellationToken)
    {
        if (await TryConnectPipeAsync(250, cancellationToken).ConfigureAwait(false) is { } existing)
            return existing;

        LaunchHostProcess();

        var deadline = DateTime.UtcNow.AddSeconds(8);
        int delayMs = 60;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await TryConnectPipeAsync(300, cancellationToken).ConfigureAwait(false) is { } started)
                return started;

            await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            delayMs = Math.Min(250, delayMs + 40);
        }

        throw new IOException("Timed out waiting for Floud.Host to start.");
    }

    private static async Task<NamedPipeClientStream?> TryConnectPipeAsync(int timeoutMs, CancellationToken cancellationToken)
    {
        var stream = new NamedPipeClientStream(
            serverName: ".",
            pipeName: HostConstants.PipeName,
            direction: PipeDirection.InOut,
            options: PipeOptions.Asynchronous,
            impersonationLevel: TokenImpersonationLevel.Identification);
        try
        {
            await stream.ConnectAsync(timeoutMs, cancellationToken).ConfigureAwait(false);
            return stream;
        }
        catch (TimeoutException)
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch (IOException)
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static void LaunchHostProcess()
    {
        string exe = HostExecutablePath;
        if (!File.Exists(exe))
            throw new FileNotFoundException("Floud.Host.exe was not found.", exe);

        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = "--ipc",
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        Process.Start(startInfo);
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;

        foreach (var sub in pushSubscriptions.Values)
            sub.CompleteStopped();
        pushSubscriptions.Clear();

        NamedPipeClientStream? active;
        await connectGate.WaitAsync().ConfigureAwait(false);
        try
        {
            active = pipe;
            pipe = null;
            readerCts?.Cancel();
            readerCts?.Dispose();
            readerCts = null;
        }
        finally
        {
            connectGate.Release();
        }

        if (active is not null)
        {
            try
            {
                await active.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        foreach (var pair in pending)
        {
            if (pending.TryRemove(pair.Key, out var tcs))
                tcs.TrySetCanceled();
        }
    }

    internal sealed class HostPushSubscription : ICloudPushSubscription
    {
        private readonly HostIpcClient owner;
        private readonly CloudLibrary library;
        private readonly Channel<PushNotification> channel = Channel.CreateUnbounded<PushNotification>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        private int disposed;

        public HostPushSubscription(HostIpcClient owner, CloudLibrary library, PushWindowPresence initialPresence)
        {
            this.owner = owner;
            this.library = library;
            CurrentPresence = initialPresence;
        }

        public PushWindowPresence CurrentPresence { get; private set; }

        public void Enqueue(PushNotification notification)
        {
            if (Volatile.Read(ref disposed) == 0)
                channel.Writer.TryWrite(notification);
        }

        public void CompleteStopped()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                channel.Writer.TryWrite(new PushNotification(PushEventKind.Stopped));
                channel.Writer.TryComplete();
            }
        }

        public async Task<PushNotification> NextEventAsync(int timeoutMs = 5_000, CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref disposed) != 0 || cancellationToken.IsCancellationRequested)
                return new PushNotification(PushEventKind.Stopped);

            if (channel.Reader.TryRead(out PushNotification? immediate))
                return immediate;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(Math.Clamp(timeoutMs, 50, 30_000));
            try
            {
                if (await channel.Reader.WaitToReadAsync(timeoutCts.Token).ConfigureAwait(false)
                    && channel.Reader.TryRead(out PushNotification? item))
                {
                    return item;
                }
                return new PushNotification(PushEventKind.Stopped);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && Volatile.Read(ref disposed) == 0)
            {
                return new PushNotification(PushEventKind.Timeout);
            }
            catch (OperationCanceledException)
            {
                return new PushNotification(PushEventKind.Stopped);
            }
        }

        public void SetPresence(PushWindowPresence presence)
        {
            CurrentPresence = presence;
            if (Volatile.Read(ref disposed) == 0)
                owner.SendPushPresenceFireAndForget(library, presence);
        }

        public void Wake()
        {
            if (Volatile.Read(ref disposed) == 0)
                owner.SendPushWakeFireAndForget(library);
        }

        public void Stop() => CompleteStopped();

        public async ValueTask DisposeAsync()
        {
            CompleteStopped();
            await owner.UnsubscribePushAsync(library, this).ConfigureAwait(false);
        }
    }
}
