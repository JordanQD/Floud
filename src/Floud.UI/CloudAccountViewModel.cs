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
    private bool shuttingDown;

    public CloudSession Session => session;
    public event EventHandler? LibraryRefreshed;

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

    public Task SyncAsync() => ActAsync("CloudSyncFailed", async () =>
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
            LibraryRefreshed?.Invoke(this, EventArgs.Empty);
            uint pending = await session.PendingAsync();
            Activity = result.Paused || result.Refused.Count > 0 || result.Waiting > 0
                ? Text("CloudSyncIncomplete")
                : pending != 0 ? string.Format(Text("CloudSyncPending"), pending)
                : string.Format(Text("CloudSyncComplete"), DateTimeOffset.Now);
        }
        catch (Exception error) when (IsSdkFailure(error))
        {
            Activity = Text("CloudSyncFailed");
        }
    });

    public async Task<bool> WriteAsync(Func<CloudSession, Task> write, bool queued = true, bool refreshLibrary = true)
    {
        if (!ShowLibrary || !CanAct || shuttingDown)
            return false;

        bool saved = false;
        try
        {
            await ActAsync("CloudWriteFailed", async () =>
            {
                await write(session);
                saved = true;
                Activity = Text(queued ? "CloudWriteQueued" : "CloudWriteComplete");
            });
            return saved;
        }
        finally
        {
            if (refreshLibrary && ShowLibrary && !shuttingDown)
                LibraryRefreshed?.Invoke(this, EventArgs.Empty);
        }
    }

    public Task SignOutAsync() => ActAsync("CloudSignOutFailed", async () =>
    {
        await session.SignOutAsync();
        Reset();
    });

    public Task BackAsync() => ActAsync("CloudOpenFailed", async () =>
    {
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
            if (ShowLibrary && !shuttingDown)
                Activity = Text("CloudReadFailed");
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
        await session.DisposeAsync();
    }
}
