using CommunityToolkit.Mvvm.ComponentModel;
using Floud.Core;
using Microsoft.Windows.ApplicationModel.Resources;
using Skykeep.Sdk;

namespace Floud.UI;

public enum AccountStep { Welcome, SignIn, Code, AccessNeeded, AccessWaiting, ProfileBusy, Library }

public sealed record CodeDelivery(string Label, ulong? PhoneId)
{
    public override string ToString() => Label;
}

public sealed partial class CloudAccountViewModel(CloudLibrary library) : ObservableObject, IAsyncDisposable
{
    private readonly ResourceLoader resources = new();
    private readonly CloudSession session = new();
    private CancellationTokenSource? autoSyncDelay;
    private bool isBackgroundSyncing;
    private bool shuttingDown;

    public CloudSession Session => session;
    public Func<bool>? CanAutoSync { get; set; }
    public Func<string?>? SelectedNoteIdProvider { get; set; }
    public event EventHandler? LibraryRefreshed;
    public event EventHandler? BackgroundSyncCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSignIn), nameof(ShowCode),
        nameof(ShowApproval), nameof(ShowLibrary), nameof(ShowBack), nameof(ShowConnect), nameof(ConnectAction),
        nameof(Title), nameof(Description), nameof(ApprovalAction))]
    public partial AccountStep Step { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAct), nameof(CanVerify), nameof(CanSend))]
    public partial bool IsBusy { get; private set; }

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

    public string Text(string key) => resources.GetString(key);

    public Task RestoreOnLaunchAsync() => OpenAsync(showSignIn: false);

    public Task ConnectAsync() => OpenAsync(showSignIn: true);

    private Task OpenAsync(bool showSignIn) => ActAsync("CloudOpenFailed", async () =>
    {
        if (!await session.OpenAsync())
        {
            Step = AccountStep.ProfileBusy;
            return;
        }

        if (await session.HasSessionAsync())
            await ApplyRouteAsync(await session.RestoreAsync());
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

    public Task SyncAsync(string? selectedNoteId = null)
    {
        CancelAutoSync();
        return ActAsync("CloudSyncFailed", async () =>
        {
            if (!ShowLibrary)
                return;

            Activity = Text("CloudSyncRunning");
            try
            {
                if (!await session.AppleReachableAsync())
                {
                    Activity = Text("CloudOffline");
                    return;
                }

                SyncResult result = await session.SyncAsync(library, uploadPendingChanges: true);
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
                LibraryRefreshed?.Invoke(this, EventArgs.Empty);
                uint pending = await session.PendingAsync();
                Activity = result.Paused || result.Refused.Count > 0 || result.Waiting > 0
                    ? Text("CloudSyncIncomplete")
                    : selectedNoteReadFailed ? Text("CloudReadFailed")
                    : pending != 0 ? string.Format(Text("CloudSyncPending"), pending)
                    : string.Format(Text("CloudSyncComplete"), DateTimeOffset.Now);
            }
            catch (Exception error) when (IsSdkFailure(error))
            {
                Activity = Text("CloudSyncFailed");
            }
        });
    }

    public async Task<bool> SaveQueuedAsync(Func<CloudSession, Task> write)
    {
        if (!ShowLibrary || shuttingDown)
            return false;

        CancelAutoSync();
        try
        {
            await write(session);
            Error = string.Empty;
            Activity = Text("CloudWriteQueued");
            if (ShowLibrary && !shuttingDown)
                ScheduleAutoSync();
            return true;
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Error = Text("CloudWriteFailed");
            return false;
        }
    }

    public async Task<bool> WriteAsync(Func<CloudSession, Task> write, bool queued = true, bool refreshLibrary = true)
    {
        if (!ShowLibrary || !CanAct || shuttingDown)
            return false;

        CancelAutoSync();
        bool saved = false;
        try
        {
            await ActAsync("CloudWriteFailed", async () =>
            {
                await write(session);
                saved = true;
                Activity = Text(queued ? "CloudWriteQueued" : "CloudWriteComplete");
            });
            if (saved && queued && ShowLibrary && !shuttingDown)
                ScheduleAutoSync();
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

        CancelAutoSync();
        try
        {
            uint pending = await session.PendingAsync();
            if (pending == 0)
                return (true, null);

            Activity = Text("CloudSyncRunning");
            SyncResult result = await session.SyncAsync(library, uploadPendingChanges: true);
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
    }

    /// <summary>
    /// Executes a direct CloudKit write serialized through <see cref="CloudSession"/> without silently
    /// failing while background sync is running, and surfaces the specific engine error message on refusal.
    /// </summary>
    public async Task<(bool Ok, string? ErrorMessage)> WriteDirectAsync(Func<CloudSession, Task> write)
    {
        if (!ShowLibrary || shuttingDown)
            return (false, Text("CloudWriteFailed"));

        CancelAutoSync();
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

    private string FormatSdkError(Exception error)
    {
        string raw = error.Message?.Trim() ?? string.Empty;
        if (raw.Length == 0)
            return Text("CloudWriteFailed");
        return raw;
    }

    public void DeferAutoSync()
    {
        if (autoSyncDelay is not null)
            ScheduleAutoSync();
    }

    private void CancelAutoSync()
    {
        autoSyncDelay?.Cancel();
        autoSyncDelay?.Dispose();
        autoSyncDelay = null;
    }

    private void ScheduleAutoSync()
    {
        CancelAutoSync();
        var cts = new CancellationTokenSource();
        autoSyncDelay = cts;
        _ = RunAutoSyncAsync(cts);
    }

    private async Task RunAutoSyncAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
            if (cts.IsCancellationRequested || shuttingDown || !ShowLibrary)
                return;
            if (IsBusy || isBackgroundSyncing || CanAutoSync?.Invoke() == false)
            {
                ScheduleAutoSync();
                return;
            }
            await SyncInBackgroundAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SyncInBackgroundAsync()
    {
        if (IsBusy || isBackgroundSyncing || shuttingDown || !ShowLibrary)
            return;

        isBackgroundSyncing = true;
        try
        {
            Activity = Text("CloudSyncRunning");
            if (!await session.AppleReachableAsync())
            {
                Activity = Text("CloudOffline");
                return;
            }

            SyncResult result = await session.SyncAsync(library, uploadPendingChanges: true);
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

            uint pending = await session.PendingAsync();
            Activity = result.Paused || result.Refused.Count > 0 || result.Waiting > 0
                ? Text("CloudSyncIncomplete")
                : pending != 0 ? string.Format(Text("CloudSyncPending"), pending)
                : string.Format(Text("CloudSyncComplete"), DateTimeOffset.Now);

            if (ShowLibrary && !shuttingDown)
                BackgroundSyncCompleted?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Activity = Text("CloudSyncFailed");
        }
        finally
        {
            isBackgroundSyncing = false;
        }
    }

    public Task SignOutAsync() => ActAsync("CloudSignOutFailed", async () =>
    {
        CancelAutoSync();
        await session.SignOutAsync();
        Reset();
    });

    public Task BackAsync() => ActAsync("CloudOpenFailed", async () =>
    {
        CancelAutoSync();
        await session.DisconnectAsync();
        Reset();
    });

    private void Reset()
    {
        Deliveries = [];
        DeliveryIndex = -1;
        Activity = string.Empty;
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

        Step = AccountStep.AccessNeeded;
        ApplyAccess(await session.AccessAsync());
    }

    public Task RetryVerificationAsync() => ActAsync("CloudCodeFailed", LoadVerificationAsync);

    private async Task LoadVerificationAsync()
    {
        VerificationOptions options = await session.VerificationOptionsAsync();
        var deliveries = new List<CodeDelivery>();
        if (!options.SecurityKeyRequired)
        {
            // The reported count is a delivery hint. The user may already have a device code.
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
        Step = access.State switch
        {
            ReadAccessState.Open => AccountStep.Library,
            ReadAccessState.Waiting => AccountStep.AccessWaiting,
            _ => AccountStep.AccessNeeded,
        };
        if (ShowLibrary)
        {
            Activity = string.Empty;
            _ = RefreshPendingAsync();
            LibraryRefreshed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task RefreshPendingAsync()
    {
        try
        {
            uint pending = await session.PendingAsync();
            if (ShowLibrary && !shuttingDown && Activity.Length == 0 && pending != 0)
                Activity = string.Format(Text("CloudSyncPending"), pending);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            if (ShowLibrary && !shuttingDown && Activity.Length == 0)
                Activity = Text("CloudReadFailed");
        }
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
        }
    }

    private static bool IsSdkFailure(Exception error) => error is SkykeepException or InvalidOperationException
        or IOException or UnauthorizedAccessException or DllNotFoundException or BadImageFormatException
        or TypeInitializationException or EntryPointNotFoundException or PlatformNotSupportedException;

    public async ValueTask DisposeAsync()
    {
        shuttingDown = true;
        CancelAutoSync();
        await session.DisposeAsync();
    }
}
