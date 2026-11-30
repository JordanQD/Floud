using Skykeep.Sdk;

namespace Floud.Core;

public enum CloudLibrary { Notes, Reminders }

public sealed class CloudSession : IAsyncDisposable
{
    private readonly SemaphoreSlim operations = new(1);
    private FileStream? owner;
    private ICloudClient? client;
    private bool closing;

    public async Task<bool> OpenAsync()
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(closing, this);
            if (client is not null)
                return true;

            owner = ProfileLease.TryAcquire(FloudProfile.StateDirectory);
            if (owner is null)
                return false;

            try
            {
                client = FloudProfile.CreateClient();
                await client.Account.InitializeAsync().ConfigureAwait(false);
                return true;
            }
            catch
            {
                await ReleaseAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            operations.Release();
        }
    }

    public Task<bool> HasSessionAsync() => RunAsync(c => c.Account.HasSessionAsync());
    public Task<SessionRoute> RestoreAsync() => RunAsync(c => c.Account.RestoreSessionAsync());
    public Task<SessionRoute> SignInAsync(string id, string password) => RunAsync(c => c.Account.SignInAsync(id, password));
    public Task<VerificationOptions> VerificationOptionsAsync() => RunAsync(c => c.Account.GetVerificationOptionsAsync());
    public Task SendCodeAsync(ulong? phone) => RunAsync(async c =>
    {
        if (phone is ulong id)
            await c.Account.SendSmsAsync(id).ConfigureAwait(false);
        else
            await c.Account.ResendToTrustedDevicesAsync().ConfigureAwait(false);
        return true;
    });
    public Task<SessionRoute> VerifyAsync(string code, ulong? phone) => RunAsync(async c =>
    {
        if (phone is ulong id)
            await c.Account.SubmitSmsCodeAsync(id, code).ConfigureAwait(false);
        else
            await c.Account.SubmitTrustedDeviceCodeAsync(code).ConfigureAwait(false);
        return SessionRoute.Library;
    });

    public Task<ReadAccess> AccessAsync() => RunAsync(c => c.Account.GetReadAccessAsync());
    public Task<ReadAccess> RequestAccessAsync() => RunAsync(c => c.Account.RequestReadAccessAsync());
    public Task<ReadAccess> FollowAccessAsync() => RunAsync(c => c.Account.FollowReadAccessAsync());

    public async Task DisconnectAsync()
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(closing, this);
            await ReleaseAsync().ConfigureAwait(false);
        }
        finally
        {
            operations.Release();
        }
    }

    public async Task SignOutAsync()
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(closing, this);
            await (client ?? throw new InvalidOperationException()).Account.SignOutAsync().ConfigureAwait(false);
            await ReleaseAsync().ConfigureAwait(false);
        }
        finally
        {
            operations.Release();
        }
    }

    public Task<IReadOnlyList<NoteFolder>> NoteFoldersAsync() => RunAsync(c => c.Notes.GetFoldersAsync());
    public Task<IReadOnlyList<NoteSummary>> NotesAsync(string? folder, string query) => RunAsync(c =>
        query.Length == 0 ? c.Notes.GetNotesAsync(folder) : c.Notes.SearchAsync(query));
    public Task<NoteDocument> NoteAsync(string id) => RunAsync(c => c.Notes.GetNoteAsync(id));
    public Task<IReadOnlyList<ReminderList>> ReminderListsAsync() => RunAsync(c => c.Reminders.GetListsAsync());
    public Task<ReminderCounts> ReminderCountsAsync() => RunAsync(c => c.Reminders.GetCountsAsync());
    public Task<IReadOnlyList<ReminderItem>> RemindersAsync(ReminderView view) => RunAsync(c => c.Reminders.GetRemindersAsync(view));
    public Task<IReadOnlyList<ReminderItem>> ListRemindersAsync(string id) =>
        RunAsync(c => c.Reminders.GetListRemindersAsync(id, includeCompleted: true));

    public Task<uint> PendingAsync() => RunAsync(c => c.Reminders.GetUnsentChangesAsync());
    public Task<bool> AppleReachableAsync() => RunAsync(c => c.Account.CheckAppleReachabilityAsync());
    public Task<SyncResult> SyncAsync(CloudLibrary library) => RunAsync(c => library == CloudLibrary.Notes
        ? c.Sync.SyncNotesAsync()
        : c.Sync.SyncRemindersAsync());

    private async Task<T> RunAsync<T>(Func<ICloudClient, Task<T>> action)
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(closing, this);
            return await action(client ?? throw new InvalidOperationException()).ConfigureAwait(false);
        }
        finally
        {
            operations.Release();
        }
    }

    private async Task ReleaseAsync()
    {
        if (client is not null)
            await client.DisposeAsync().ConfigureAwait(false);
        client = null;
        owner?.Dispose();
        owner = null;
    }

    public async ValueTask DisposeAsync()
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            closing = true;
            await ReleaseAsync().ConfigureAwait(false);
        }
        finally
        {
            operations.Release();
        }
    }
}
