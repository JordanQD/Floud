using CommunityToolkit.Mvvm.ComponentModel;
using Floud.Core;
using Floud.Core.Host;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.ApplicationModel.Resources;
using Skykeep.Sdk;
using Windows.Networking.Connectivity;

namespace Floud.UI;

public enum AccountStep { Welcome, SignIn, Code, AccessNeeded, AccessWaiting, ProfileBusy, Library }

public sealed record CodeDelivery(string Label, ulong? PhoneId)
{
    public override string ToString() => Label;
}

public sealed partial class CloudAccountViewModel : ObservableObject, IAsyncDisposable
{
    private readonly CloudLibrary library;
    private readonly ResourceLoader resources = new();
    private readonly CloudSession session = new();
    private DispatcherQueue? dispatcher;
    private CancellationTokenSource? autoUploadDelay;
    private CancellationTokenSource? retryBackoffCts;
    private CancellationTokenSource? pushLoopCts;
    private ICloudPushSubscription? pushWatcher;
    private PushWindowPresence currentPresence = PushWindowPresence.Focused;
    private bool isDrainingOutbox;
    private bool isPullingRemote;
    private bool isManualSyncing;
    private bool hasDeferredPull;
    private int consecutiveUploadFailures;
    private bool networkSubscribed;
    private bool shuttingDown;

    public CloudAccountViewModel(CloudLibrary library)
    {
        this.library = library;
        dispatcher = DispatcherQueue.GetForCurrentThread();
        session.AccountStateChanged += OnHostAccountStateChanged;
        session.HostReconnected += OnHostReconnected;
    }

    private void OnHostAccountStateChanged(object? sender, HostAccountStateEvent ev)
    {
        void Apply()
        {
            if (shuttingDown)
                return;

            if (ev.Kind == CloudAccountEventKind.SignedOut && ShowLibrary)
            {
                CancelAutoUpload();
                CancelRetryBackoff();
                _ = StopPushWatcherAsync();
                Reset();
            }
            else if (ev.Kind == CloudAccountEventKind.SignedIn && !ShowLibrary && !IsBusy)
            {
                _ = RestoreOnLaunchAsync();
            }
        }

        if (dispatcher is not null)
            dispatcher.TryEnqueue(Apply);
        else
            Apply();
    }

    private void OnHostReconnected(object? sender, EventArgs args)
    {
        void Apply()
        {
            if (shuttingDown || !ShowLibrary)
                return;
            _ = RefreshQueueStatusAsync();
            StartPushWatcherLoop();
            RequestBackgroundPull();
        }

        if (dispatcher is not null)
            dispatcher.TryEnqueue(Apply);
        else
            Apply();
    }

    public CloudLibrary Library => library;
    public CloudSession Session => session;
    public Func<bool>? CanAutoSync { get; set; }
    public Func<string?>? SelectedNoteIdProvider { get; set; }
    public event EventHandler? LibraryRefreshed;
    public event EventHandler? BackgroundSyncCompleted;
    public event EventHandler? RemoteChangesArrived;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSignIn), nameof(ShowCode),
        nameof(ShowApproval), nameof(ShowLibrary), nameof(ShowBack), nameof(ShowConnect), nameof(ConnectAction),
        nameof(Title), nameof(Description), nameof(ApprovalAction))]
    public partial AccountStep Step { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAct), nameof(CanVerify), nameof(CanSend), nameof(ShowSyncActivity))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSyncActivity))]
    public partial bool IsSyncing { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChannelStatusLabel))]
    public partial bool IsLivePushConnected { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingChanges))]
    public partial uint PendingCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefusedChanges), nameof(RefusedBannerTitle), nameof(FirstRefusedSummary))]
    public partial IReadOnlyList<RefusedChange> RefusedChanges { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountDisplayName), nameof(AccountPrimaryName), nameof(AccountEmail))]
    public partial AccountInfo? AccountInfo { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountDisplayName), nameof(AccountPrimaryName), nameof(AccountEmail))]
    public partial AccountProfileInfo? AccountProfile { get; private set; }

    [ObservableProperty]
    public partial byte[]? AccountAvatarBytes { get; private set; }

    [ObservableProperty]
    public partial ReadAccessState DataAccessState { get; private set; } = ReadAccessState.Open;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(StatusLine))]
    public partial string Error { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLine))]
    public partial string Activity { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeliveryLabels), nameof(CanVerify), nameof(CanSend))]
    public partial IReadOnlyList<CodeDelivery> Deliveries { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanVerify), nameof(CanSend))]
    public partial int DeliveryIndex { get; set; } = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    public partial bool CodeRequestsLimited { get; private set; }

    [ObservableProperty]
    public partial string VerificationNotice { get; private set; } = string.Empty;

    public bool ShowConnect => Step is AccountStep.Welcome or AccountStep.ProfileBusy;
    public bool ShowSignIn => Step == AccountStep.SignIn;
    public bool ShowCode => Step == AccountStep.Code;
    public bool ShowApproval => Step is AccountStep.AccessNeeded or AccountStep.AccessWaiting;
    public bool ShowLibrary => Step == AccountStep.Library;
    public bool ShowBack => ShowSignIn || ShowCode || ShowApproval;
    public bool CanAct => !IsBusy;
    public bool ShowSyncActivity => IsBusy || IsSyncing;
    public bool HasPendingChanges => PendingCount > 0;
    public bool HasRefusedChanges => RefusedChanges.Count > 0;
    private bool HasDelivery => DeliveryIndex >= 0 && DeliveryIndex < Deliveries.Count;
    public bool CanVerify => CanAct && HasDelivery;
    public bool CanSend => CanVerify && !CodeRequestsLimited;
    public IReadOnlyList<string> DeliveryLabels => Deliveries.Select(delivery => delivery.Label).ToArray();
    public string StatusLine => HasError ? Error : Activity;
    public bool HasError => Error.Length != 0;
    public string Title => Text("CloudTitle" + Step);
    public string Description => Text("CloudDescription" + Step);
    public string ConnectAction => Text(Step == AccountStep.ProfileBusy ? "CloudRetryConnection" : "CloudConnect");
    public string ApprovalAction => Text(Step == AccountStep.AccessWaiting ? "CloudCheckApproval" : "CloudRequestApproval");
    public string RefusedBannerTitle => string.Format(Text("CloudRefusedBannerTitle"), RefusedChanges.Count);
    public string FirstRefusedSummary => RefusedChanges.Count > 0
        ? $"{RefusedChanges[0].What} — {RefusedChanges[0].Reason}"
        : string.Empty;
    public string ChannelStatusLabel => Text(IsLivePushConnected ? "CloudChannelLive" : "CloudChannelPolling");
    public string? AccountEmail =>
        !string.IsNullOrWhiteSpace(AccountInfo?.AppleId)
            ? AccountInfo.AppleId
            : !string.IsNullOrWhiteSpace(AccountProfile?.Email)
                ? AccountProfile.Email
                : !string.IsNullOrWhiteSpace(AccountInfo?.AccountEmail)
                    ? AccountInfo.AccountEmail
                    : null;

    public string AccountPrimaryName
    {
        get
        {
            string? name = !string.IsNullOrWhiteSpace(AccountProfile?.Name)
                ? AccountProfile.Name
                : AccountInfo?.AccountName;
            return !string.IsNullOrWhiteSpace(name)
                ? name
                : AccountEmail ?? Text("CloudSignedIn");
        }
    }

    public string AccountDisplayName
    {
        get
        {
            string? name = !string.IsNullOrWhiteSpace(AccountProfile?.Name)
                ? AccountProfile.Name
                : AccountInfo?.AccountName;
            string? id = !string.IsNullOrWhiteSpace(AccountInfo?.AppleId)
                ? AccountInfo.AppleId
                : !string.IsNullOrWhiteSpace(AccountProfile?.Email)
                    ? AccountProfile.Email
                    : AccountInfo?.AccountEmail;
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
                return $"{name} ({id})";
            return id ?? name ?? Text("CloudSignedIn");
        }
    }

    public string Text(string key) => resources.GetString(key);

    public Task RestoreOnLaunchAsync() => OpenAsync(showSignIn: false);

    public Task ConnectAsync() => OpenAsync(showSignIn: true);

    private Task OpenAsync(bool showSignIn) => ActAsync("CloudOpenFailed", async () =>
    {
        dispatcher ??= DispatcherQueue.GetForCurrentThread();
        if (!await session.OpenAsync())
        {
            Step = AccountStep.ProfileBusy;
            return;
        }

        if (await session.HasSessionAsync())
        {
            if (await session.ResumeSessionAsync())
                await ApplyRouteAsync(SessionRoute.Library);
            else
                await ApplyRouteAsync(await session.RestoreAsync());
        }
        else if (showSignIn)
            Step = AccountStep.SignIn;
        else
        {
            await session.DisconnectAsync();
            Step = AccountStep.Welcome;
        }
    });

    public Task SignInAsync(string id, string password) => ActAsync("CloudSignInFailed", async () =>
    {
        if (string.IsNullOrWhiteSpace(id) || password.Length == 0)
        {
            Error = Text("CloudEnterCredentials");
            return;
        }

        await ApplyRouteAsync(await session.SignInAsync(id.Trim(), password));
    });

    public Task SendCodeAsync() => ActAsync("CloudCodeSendFailed", async () =>
    {
        if (!HasDelivery || CodeRequestsLimited)
            return;

        await session.SendCodeAsync(Deliveries[DeliveryIndex].PhoneId);
        VerificationNotice = Text("CloudCodeSent");
    });

    public Task VerifyAsync(string code) => ActAsync("CloudCodeFailed", async () =>
    {
        if (code.Length != 6 || !code.All(char.IsAsciiDigit) || !HasDelivery)
        {
            Error = Text("CloudEnterCode");
            return;
        }

        await ApplyRouteAsync(await session.VerifyAsync(code, Deliveries[DeliveryIndex].PhoneId));
    });

    public Task ApproveAsync() => ActAsync("CloudApprovalFailed", async () =>
    {
        var access = Step == AccountStep.AccessWaiting
            ? await session.FollowAccessAsync()
            : await session.RequestAccessAsync();
        ApplyAccess(access);
    });

    public async Task SyncAsync(string? selectedNoteId = null)
    {
        if (!ShowLibrary || IsBusy || isManualSyncing || shuttingDown)
            return;

        CancelAutoUpload();
        CancelRetryBackoff();
        isManualSyncing = true;
        IsSyncing = true;
        Error = string.Empty;
        Activity = Text("CloudSyncRunning");
        try
        {
            if (!await session.AppleReachableAsync())
            {
                Activity = Text("CloudOffline");
                return;
            }

            SyncResult result = await session.SyncAsync(library, uploadPendingChanges: true);
            if (shuttingDown || !ShowLibrary)
                return;

            bool selectedNoteReadFailed = false;
            if (!result.Paused && library == CloudLibrary.Notes && selectedNoteId is not null)
            {
                try
                {
                    await session.RefreshSelectedNoteAsync(selectedNoteId);
                }
                catch (Exception error) when (IsSdkFailure(error))
                {
                    selectedNoteReadFailed = true;
                }
            }
            consecutiveUploadFailures = 0;
            hasDeferredPull = false;
            await RefreshQueueStatusAsync();
            if (ShowLibrary && !shuttingDown)
                LibraryRefreshed?.Invoke(this, EventArgs.Empty);
            Activity = result.Paused || result.Refused.Count > 0 || result.Waiting > 0
                ? Text("CloudSyncIncomplete")
                : selectedNoteReadFailed ? Text("CloudReadFailed")
                : PendingCount != 0 ? string.Format(Text("CloudSyncPending"), PendingCount)
                : FormatSyncedActivity();
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Activity = Text("CloudSyncFailed");
        }
        finally
        {
            isManualSyncing = false;
            IsSyncing = isDrainingOutbox || isPullingRemote;
        }
    }

    public async Task<bool> SaveQueuedAsync(Func<CloudSession, Task> write, bool reportError = true)
    {
        if (!ShowLibrary || shuttingDown)
            return false;

        CancelAutoUpload();
        try
        {
            await write(session);
            Error = string.Empty;
            Activity = Text("CloudWriteQueued");
            await RefreshQueueStatusAsync();
            if (ShowLibrary && !shuttingDown)
                ScheduleAutoUpload();
            return true;
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            if (reportError)
                Error = Text("CloudWriteFailed");
            return false;
        }
    }

    public async Task<bool> WriteAsync(Func<CloudSession, Task> write, bool queued = true, bool refreshLibrary = true)
    {
        if (!ShowLibrary || !CanAct || shuttingDown)
            return false;

        CancelAutoUpload();
        bool saved = false;
        try
        {
            await ActAsync("CloudWriteFailed", async () =>
            {
                await write(session);
                saved = true;
                Activity = Text(queued ? "CloudWriteQueued" : "CloudWriteComplete");
            });
            if (saved)
                await RefreshQueueStatusAsync();
            if (saved && queued && ShowLibrary && !shuttingDown)
                ScheduleAutoUpload();
            return saved;
        }
        finally
        {
            if (refreshLibrary && ShowLibrary && !shuttingDown)
                LibraryRefreshed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Flushes any pending local outbox changes for this library before performing a direct CloudKit write
    /// (such as setting a reminder URL, repeat rule, early alert, tag, or section on a newly created or newly dated item).
    /// </summary>
    public async Task<(bool Ok, string? ErrorMessage)> FlushPendingForDirectWriteAsync()
    {
        if (!ShowLibrary || shuttingDown)
            return (false, Text("CloudWriteFailed"));

        CancelAutoUpload();
        try
        {
            uint pending = await session.PendingAsync(library);
            if (pending == 0)
                return (true, null);

            IsSyncing = true;
            Activity = Text("CloudSyncRunning");
            SyncResult result = await session.DrainOutboxAsync(library);
            await RefreshQueueStatusAsync();
            if (result.Paused)
                return (false, Text("CloudSyncIncomplete"));
            if (result.Refused.Count > 0)
                return (false, result.Refused[0]);
            return (true, null);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            string message = FormatSdkError(error);
            Error = message;
            return (false, message);
        }
        finally
        {
            IsSyncing = false;
        }
    }

    /// <summary>
    /// Executes a direct CloudKit write serialized through <see cref="CloudSession"/> without silently
    /// failing while background sync is running, and surfaces the specific engine error message on refusal.
    /// </summary>
    public async Task<(bool Ok, string? ErrorMessage)> WriteDirectAsync(Func<CloudSession, Task> write)
    {
        if (!ShowLibrary || shuttingDown)
            return (false, Text("CloudWriteFailed"));

        CancelAutoUpload();
        try
        {
            await write(session);
            Error = string.Empty;
            Activity = Text("CloudWriteComplete");
            return (true, null);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            string message = FormatSdkError(error);
            Error = message;
            return (false, message);
        }
    }

    public void UpdateWindowPresence(PushWindowPresence presence)
    {
        currentPresence = presence;
        pushWatcher?.SetPresence(presence);
        if (presence == PushWindowPresence.Focused && ShowLibrary && !shuttingDown)
        {
            pushWatcher?.Wake();
            if (PendingCount > 0)
                _ = DrainOutboxInBackgroundAsync();
            else if (hasDeferredPull && CanAutoSync?.Invoke() != false)
                _ = PullIncrementalInBackgroundAsync();
        }
    }

    public void NotifyEditingSettled()
    {
        if (!ShowLibrary || shuttingDown)
            return;
        if (hasDeferredPull && CanAutoSync?.Invoke() != false)
            _ = PullIncrementalInBackgroundAsync();
    }

    public void DeferAutoSync()
    {
        if (autoUploadDelay is not null)
            ScheduleAutoUpload();
    }

    public async Task RefreshQueueStatusAsync()
    {
        if (!ShowLibrary || shuttingDown)
            return;

        try
        {
            string serviceName = library == CloudLibrary.Notes ? "notes" : "reminders";
            uint pending = await session.PendingAsync(library);
            var allRefused = await session.RefusedChangesAsync();
            var serviceRefused = allRefused
                .Where(item => string.Equals(item.Service, serviceName, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            PendingCount = pending;
            RefusedChanges = serviceRefused;
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
        }
    }

    public Task<IReadOnlyList<PendingChange>> GetPendingChangesAsync() =>
        ShowLibrary && !shuttingDown
            ? session.PendingChangesAsync(library)
            : Task.FromResult<IReadOnlyList<PendingChange>>([]);

    public async Task<uint> GetTotalPendingCountAsync()
    {
        if (!ShowLibrary || shuttingDown)
            return 0;
        try
        {
            return await session.PendingAsync(null);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            return PendingCount;
        }
    }

    public async Task ResendRefusedChangeAsync(long changeId)
    {
        if (!ShowLibrary || shuttingDown)
            return;

        try
        {
            await session.ResendRefusedChangeAsync(changeId);
            await RefreshQueueStatusAsync();
            await DrainOutboxInBackgroundAsync();
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Error = FormatSdkError(error);
        }
    }

    public async Task DiscardRefusedChangeAsync(long changeId)
    {
        if (!ShowLibrary || shuttingDown)
            return;

        try
        {
            await session.DiscardRefusedChangeAsync(changeId);
            await RefreshQueueStatusAsync();
            await PullIncrementalInBackgroundAsync();
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Error = FormatSdkError(error);
        }
    }

    public async Task UploadPendingNowAsync()
    {
        if (!ShowLibrary || shuttingDown)
            return;
        CancelAutoUpload();
        CancelRetryBackoff();
        await DrainOutboxInBackgroundAsync();
    }

    /// <summary>
    /// Bounded best-effort upload of queued local edits when the window is closing.
    /// Never throws or blocks beyond <paramref name="timeout"/>; any unsent edits remain durable in SQLite outbox.
    /// </summary>
    public async Task FlushBeforeCloseAsync(TimeSpan timeout)
    {
        CancelAutoUpload();
        CancelRetryBackoff();
        await StopPushWatcherAsync();
        if (!ShowLibrary || shuttingDown)
            return;

        try
        {
            uint pending = await session.PendingAsync(library);
            if (pending == 0)
                return;

            Activity = Text("CloudSyncClosing");
            Task flushTask = Task.Run(async () =>
            {
                if (!await session.AppleReachableAsync().ConfigureAwait(false))
                    return;
                await session.DrainOutboxAsync(library).ConfigureAwait(false);
            });
            await Task.WhenAny(flushTask, Task.Delay(timeout));
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
        }
    }

    public Task SignOutAsync(bool forgetLocalData = false) => ActAsync("CloudSignOutFailed", async () =>
    {
        CancelAutoUpload();
        CancelRetryBackoff();
        await StopPushWatcherAsync();
        await session.SignOutAsync(forgetLocalData);
        Reset();
    });

    public Task BackAsync() => ActAsync("CloudOpenFailed", async () =>
    {
        CancelAutoUpload();
        CancelRetryBackoff();
        await StopPushWatcherAsync();
        await session.DisconnectAsync();
        Reset();
    });

    private void Reset()
    {
        UnsubscribeNetwork();
        Deliveries = [];
        DeliveryIndex = -1;
        Activity = string.Empty;
        PendingCount = 0;
        RefusedChanges = [];
        AccountInfo = null;
        AccountProfile = null;
        AccountAvatarBytes = null;
        IsLivePushConnected = false;
        isManualSyncing = false;
        IsSyncing = false;
        hasDeferredPull = false;
        consecutiveUploadFailures = 0;
        Step = AccountStep.Welcome;
    }

    public async Task<T?> ReadAsync<T>(Func<CloudSession, Task<T>> read) where T : class
    {
        if (!ShowLibrary || shuttingDown)
            return null;

        try
        {
            return await read(session);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            return null;
        }
    }

    private async Task ApplyRouteAsync(SessionRoute route)
    {
        if (route == SessionRoute.SignIn)
        {
            Step = AccountStep.SignIn;
            return;
        }

        if (route == SessionRoute.VerificationCode)
        {
            Step = AccountStep.Code;
            Deliveries = [];
            DeliveryIndex = -1;
            VerificationNotice = string.Empty;
            await LoadVerificationAsync();
            return;
        }

        ApplyAccess(await session.AccessAsync());
    }

    public Task RetryVerificationAsync() => ActAsync("CloudCodeFailed", LoadVerificationAsync);

    private async Task LoadVerificationAsync()
    {
        VerificationOptions options = await session.VerificationOptionsAsync();
        var deliveries = new List<CodeDelivery>();
        if (!options.SecurityKeyRequired)
        {
            deliveries.Add(new CodeDelivery(Text("CloudTrustedDevice"), null));
            deliveries.AddRange(options.Phones.Select(phone => new CodeDelivery(
                string.Format(Text("CloudSms"), phone.MaskedNumber), phone.Id)));
        }
        Deliveries = deliveries;
        DeliveryIndex = Deliveries.Count > 0 ? 0 : -1;
        CodeRequestsLimited = options.TooManyCodesSent;
        VerificationNotice = options.SecurityKeyRequired ? Text("CloudSecurityKey")
            : options.TooManyCodesSent ? Text("CloudCodeLimited") : string.Empty;
    }

    private void ApplyAccess(ReadAccess access)
    {
        DataAccessState = access.State;
        Step = access.State switch
        {
            ReadAccessState.Open => AccountStep.Library,
            ReadAccessState.Waiting => AccountStep.AccessWaiting,
            _ => AccountStep.AccessNeeded,
        };
        if (ShowLibrary)
        {
            Activity = string.Empty;
            SubscribeNetwork();
            _ = InitializeLibrarySessionAsync();
            LibraryRefreshed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task LoadAccountAvatarAsync()
    {
        try
        {
            byte[]? bytes = await session.AccountAvatarAsync();
            if (bytes is { Length: > 0 } && ShowLibrary && !shuttingDown)
                AccountAvatarBytes = bytes;
        }
        catch
        {
        }
    }

    private async Task InitializeLibrarySessionAsync()
    {
        try
        {
            AccountInfo = await session.AccountInfoAsync();
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
        }

        try
        {
            AccountProfile = await session.AccountProfileAsync();
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
        }

        if (AccountAvatarBytes is null)
            _ = LoadAccountAvatarAsync();

        await RefreshQueueStatusAsync();
        if (ShowLibrary && !shuttingDown)
        {
            StartPushWatcherLoop();
            if (PendingCount > 0)
            {
                hasDeferredPull = true;
                Activity = string.Format(Text("CloudSyncPending"), PendingCount);
                _ = DrainOutboxInBackgroundAsync();
            }
            else
            {
                RequestBackgroundPull();
            }
        }
    }

    private void RequestBackgroundPull()
    {
        if (!ShowLibrary || shuttingDown)
            return;

        if (IsBusy || isManualSyncing || isDrainingOutbox || CanAutoSync?.Invoke() == false)
        {
            hasDeferredPull = true;
            return;
        }

        _ = PullIncrementalInBackgroundAsync();
    }

    private void StartPushWatcherLoop()
    {
        _ = RunPushWatcherLifecycleAsync();
    }

    private async Task RunPushWatcherLifecycleAsync()
    {
        await StopPushWatcherAsync();
        if (!ShowLibrary || shuttingDown)
            return;

        var cts = new CancellationTokenSource();
        pushLoopCts = cts;
        try
        {
            ICloudPushSubscription watcher = await session.OpenPushWatcherAsync(library, currentPresence);
            if (cts.IsCancellationRequested || !ShowLibrary || shuttingDown)
            {
                await watcher.DisposeAsync();
                return;
            }
            pushWatcher = watcher;

            while (!cts.IsCancellationRequested && ShowLibrary && !shuttingDown)
            {
                PushNotification ev = await watcher.NextEventAsync(10_000, cts.Token);
                if (cts.IsCancellationRequested || !ShowLibrary || shuttingDown)
                    break;

                switch (ev.Kind)
                {
                    case PushEventKind.ChannelUp:
                        IsLivePushConnected = true;
                        break;
                    case PushEventKind.ChannelDown:
                        IsLivePushConnected = false;
                        break;
                    case PushEventKind.Changed:
                        await HandleRemoteChangeSignalAsync();
                        break;
                    case PushEventKind.ReauthRequired:
                        IsLivePushConnected = false;
                        bool recovered = await TryRenewSessionAsync();
                        if (recovered && !cts.IsCancellationRequested && ShowLibrary && !shuttingDown)
                        {
                            StartPushWatcherLoop();
                            return;
                        }
                        return;
                    case PushEventKind.Stopped:
                        IsLivePushConnected = false;
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            IsLivePushConnected = false;
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            IsLivePushConnected = false;
            if (!cts.IsCancellationRequested && ShowLibrary && !shuttingDown)
                _ = RetryPushWatcherAfterDelayAsync(cts);
        }
    }

    private async Task RetryPushWatcherAfterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), cts.Token);
            if (!cts.IsCancellationRequested && ShowLibrary && !shuttingDown && ReferenceEquals(pushLoopCts, cts))
                StartPushWatcherLoop();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task HandleRemoteChangeSignalAsync()
    {
        if (!ShowLibrary || shuttingDown)
            return;

        if (CanAutoSync?.Invoke() == false)
        {
            hasDeferredPull = true;
            return;
        }

        await PullIncrementalInBackgroundAsync();
    }

    private async Task<bool> TryRenewSessionAsync()
    {
        try
        {
            SessionHealth health = await session.EnsureSessionAsync();
            if (health == SessionHealth.Alive)
                return true;
            if (health is SessionHealth.SignIn or SessionHealth.Code or SessionHealth.SignedOut)
            {
                Error = Text("CloudSessionExpired");
                await RestoreOnLaunchAsync();
            }
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
        }
        return false;
    }

    private async Task StopPushWatcherAsync()
    {
        pushLoopCts?.Cancel();
        pushLoopCts?.Dispose();
        pushLoopCts = null;

        ICloudPushSubscription? watcher = pushWatcher;
        pushWatcher = null;
        IsLivePushConnected = false;
        if (watcher is not null)
        {
            try
            {
                await watcher.DisposeAsync();
            }
            catch
            {
            }
        }
    }

    private void ScheduleAutoUpload()
    {
        CancelAutoUpload();
        var cts = new CancellationTokenSource();
        autoUploadDelay = cts;
        _ = RunAutoUploadDelayAsync(cts);
    }

    private async Task RunAutoUploadDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), cts.Token);
            if (cts.IsCancellationRequested || shuttingDown || !ShowLibrary)
                return;
            if (IsBusy || isManualSyncing || isDrainingOutbox || CanAutoSync?.Invoke() == false)
            {
                ScheduleAutoUpload();
                return;
            }
            await DrainOutboxInBackgroundAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ScheduleRetryBackoff()
    {
        CancelRetryBackoff();
        if (!ShowLibrary || shuttingDown)
            return;

        int shift = Math.Clamp(consecutiveUploadFailures - 1, 0, 8);
        TimeSpan delay = TimeSpan.FromSeconds(Math.Min(300, 2 * (1 << shift)));
        var cts = new CancellationTokenSource();
        retryBackoffCts = cts;
        _ = RunRetryBackoffAsync(delay, cts);
    }

    private async Task RunRetryBackoffAsync(TimeSpan delay, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(delay, cts.Token);
            if (cts.IsCancellationRequested || shuttingDown || !ShowLibrary)
                return;
            if (PendingCount > 0)
                await DrainOutboxInBackgroundAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task DrainOutboxInBackgroundAsync()
    {
        if (IsBusy || isManualSyncing || isDrainingOutbox || shuttingDown || !ShowLibrary)
            return;
        if (isPullingRemote)
        {
            ScheduleAutoUpload();
            return;
        }

        isDrainingOutbox = true;
        IsSyncing = true;
        try
        {
            uint pending = await session.PendingAsync(library);
            PendingCount = pending;
            if (pending == 0)
            {
                consecutiveUploadFailures = 0;
                return;
            }

            Activity = Text("CloudSyncRunning");
            if (!await session.AppleReachableAsync())
            {
                Activity = Text("CloudOffline");
                consecutiveUploadFailures++;
                ScheduleRetryBackoff();
                return;
            }

            SyncResult result = await session.DrainOutboxAsync(library);
            if (shuttingDown || !ShowLibrary)
                return;

            await RefreshQueueStatusAsync();
            if (PendingCount == 0 && !result.Paused && result.Refused.Count == 0)
            {
                consecutiveUploadFailures = 0;
                CancelRetryBackoff();
                Activity = FormatSyncedActivity();
            }
            else if (result.Paused || result.Refused.Count > 0)
            {
                Activity = Text("CloudSyncIncomplete");
            }
            else
            {
                Activity = string.Format(Text("CloudSyncPending"), PendingCount);
                consecutiveUploadFailures++;
                ScheduleRetryBackoff();
            }

            if (ShowLibrary && !shuttingDown)
                BackgroundSyncCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Activity = Text("CloudSyncFailed");
            consecutiveUploadFailures++;
            ScheduleRetryBackoff();
        }
        finally
        {
            isDrainingOutbox = false;
            IsSyncing = isManualSyncing || isPullingRemote;
            if (hasDeferredPull && ShowLibrary && !shuttingDown && CanAutoSync?.Invoke() != false)
                _ = PullIncrementalInBackgroundAsync();
        }
    }

    private async Task PullIncrementalInBackgroundAsync()
    {
        if (IsBusy || isManualSyncing || isPullingRemote || shuttingDown || !ShowLibrary)
            return;
        if (isDrainingOutbox)
        {
            hasDeferredPull = true;
            return;
        }

        isPullingRemote = true;
        IsSyncing = true;
        hasDeferredPull = false;
        try
        {
            if (!await session.AppleReachableAsync())
            {
                Activity = Text("CloudOffline");
                return;
            }

            SyncResult result = await session.PullIncrementalAsync(library);
            if (shuttingDown || !ShowLibrary)
                return;

            string? selectedNoteId = CanAutoSync?.Invoke() != false ? SelectedNoteIdProvider?.Invoke() : null;
            if (!result.Paused && library == CloudLibrary.Notes && selectedNoteId is not null)
            {
                try
                {
                    await session.RefreshSelectedNoteAsync(selectedNoteId);
                }
                catch (Exception error) when (IsSdkFailure(error))
                {
                }
            }

            await RefreshQueueStatusAsync();
            if (PendingCount == 0 && !result.Paused && !HasRefusedChanges)
                Activity = FormatSyncedActivity();

            if (ShowLibrary && !shuttingDown)
            {
                RemoteChangesArrived?.Invoke(this, EventArgs.Empty);
                BackgroundSyncCompleted?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            // Keep quiet on transient background pull errors; push/poller retries automatically.
        }
        finally
        {
            isPullingRemote = false;
            IsSyncing = isManualSyncing || isDrainingOutbox;
        }
    }

    private string FormatSyncedActivity() =>
        string.Format(Text("CloudSyncComplete"), DateTimeOffset.Now);

    private void SubscribeNetwork()
    {
        if (networkSubscribed)
            return;
        try
        {
            NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
            networkSubscribed = true;
        }
        catch
        {
        }
    }

    private void UnsubscribeNetwork()
    {
        if (!networkSubscribed)
            return;
        try
        {
            NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
        }
        catch
        {
        }
        networkSubscribed = false;
    }

    private void OnNetworkStatusChanged(object? sender)
    {
        if (shuttingDown || !ShowLibrary)
            return;

        var profile = NetworkInformation.GetInternetConnectionProfile();
        bool online = profile is not null
            && profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
        if (!online)
            return;

        void Resume()
        {
            if (shuttingDown || !ShowLibrary)
                return;
            pushWatcher?.Wake();
            if (PendingCount > 0)
            {
                hasDeferredPull = true;
                CancelRetryBackoff();
                _ = DrainOutboxInBackgroundAsync();
            }
            else
            {
                RequestBackgroundPull();
            }
        }

        if (dispatcher is not null)
            dispatcher.TryEnqueue(Resume);
        else
            Resume();
    }

    private void CancelAutoUpload()
    {
        autoUploadDelay?.Cancel();
        autoUploadDelay?.Dispose();
        autoUploadDelay = null;
    }

    private void CancelRetryBackoff()
    {
        retryBackoffCts?.Cancel();
        retryBackoffCts?.Dispose();
        retryBackoffCts = null;
    }

    private string FormatSdkError(Exception error)
    {
        string raw = error.Message?.Trim() ?? string.Empty;
        return raw.Length == 0 ? Text("CloudWriteFailed") : raw;
    }

    private async Task ActAsync(string failure, Func<Task> run)
    {
        if (IsBusy || shuttingDown)
            return;

        Error = string.Empty;
        IsBusy = true;
        try
        {
            await run();
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Error = Text(failure);
        }
        finally
        {
            IsBusy = false;
            if (hasDeferredPull && ShowLibrary && !shuttingDown && !isManualSyncing
                && !isDrainingOutbox && !isPullingRemote && CanAutoSync?.Invoke() != false)
            {
                _ = PullIncrementalInBackgroundAsync();
            }
        }
    }

    private static bool IsSdkFailure(Exception error) => error is SkykeepException or InvalidOperationException
        or IOException or UnauthorizedAccessException or DllNotFoundException or BadImageFormatException
        or TypeInitializationException or EntryPointNotFoundException or PlatformNotSupportedException;

    public async ValueTask DisposeAsync()
    {
        shuttingDown = true;
        UnsubscribeNetwork();
        CancelAutoUpload();
        CancelRetryBackoff();
        await StopPushWatcherAsync();
        await session.DisposeAsync();
    }
}
