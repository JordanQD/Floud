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
    public Task<NoteAttachment> NoteAttachmentAsync(string id) => RunAsync(c => c.Notes.GetAttachmentAsync(id));
    public Task<byte[]> NoteAttachmentBytesAsync(string id, NoteAttachmentPart part) => RunAsync(async c =>
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("Floud-attachment-");
        try
        {
            string file = Path.Combine(directory.FullName, "attachment");
            await c.Notes.DownloadAttachmentAsync(id, part, file).ConfigureAwait(false);
            return await File.ReadAllBytesAsync(file).ConfigureAwait(false);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    });

    public Task<NoteDocument> CheckNoteItemAsync(NoteDocument original, uint offset, bool isChecked) =>
        RunAsync(c => c.Notes.SetChecklistItemInCloudAsync(original, offset, isChecked));

    public Task<bool> RefreshSelectedNoteAsync(string id) =>
        RunAsync(c => c.Notes.RefreshNoteFromCloudAsync(id));

    public Task<NoteTable> NoteTableAsync(string id) => RunAsync(async c =>
        await c.Notes.GetTableAsync(id).ConfigureAwait(false) ?? new NoteTable(id, []));
    public Task<string> CreateNoteAsync(string text, string? folder) => RunAsync(c => c.Notes.CreateNoteAsync(text, folder));
    public Task SaveNoteAsync(NoteDocument original, string text) => RunAsync(c => c.Notes.SavePlainTextAsync(original, text));
    public Task<NoteDocument> StoreFormattedNoteAsync(NoteDocument? original, string text,
        IReadOnlyList<NoteSpan> spans, string? folderId) => RunAsync(async c =>
    {
        if (original is null)
        {
            string id = await c.Notes.CreateFormattedAsync(text, spans, folderId).ConfigureAwait(false);
            return await c.Notes.GetNoteAsync(id).ConfigureAwait(false);
        }

        await c.Notes.SaveFormattedAsync(original, text, spans).ConfigureAwait(false);
        return await c.Notes.GetNoteAsync(original.Id).ConfigureAwait(false);
    });
    public Task<NoteTable> SetNoteTableCellAsync(string id, uint row, uint column, string text) =>
        RunAsync(c => c.Notes.SetTableCellAsync(id, row, column, text));
    public Task PinNoteAsync(string id, bool pinned) => RunAsync(c => c.Notes.SetPinnedAsync(id, pinned));
    public Task MoveNoteAsync(string id, string folder) => RunAsync(c => c.Notes.MoveNoteAsync(id, folder));
    public Task TrashNoteAsync(string id) => RunAsync(c => c.Notes.MoveToTrashAsync(id));
    public Task RestoreNoteFromTrashAsync(string id, string? folderId = null) =>
        RunAsync(c => c.Notes.RestoreFromTrashAsync(id, folderId));
    public Task DeleteNotePermanentlyAsync(string id) =>
        RunAsync(c => c.Notes.DeletePermanentlyAsync(id));
    public Task<string?> NotePasswordHintAsync(string id) =>
        RunAsync(c => c.Notes.GetNotePasswordHintAsync(id));
    public Task<OpenedNote> OpenLockedNoteAsync(string id, string password) =>
        RunAsync(c => c.Notes.OpenLockedNoteAsync(id, password));
    public Task<string> ExportNoteMarkdownAsync(string id) =>
        RunAsync(c => c.Notes.ExportMarkdownAsync(id));
    public Task<AddedNoteAttachment> AddNoteAttachmentAsync(NoteDocument original, string filePath, uint offsetUtf16) =>
        RunAsync(c => c.Notes.AddAttachmentAsync(original, filePath, offsetUtf16));
    public Task RemoveNoteAttachmentAsync(NoteDocument original, string attachmentId) =>
        RunAsync(c => c.Notes.RemoveAttachmentAsync(original, attachmentId));
    public Task CreateNoteFolderAsync(string name) => RunAsync(c => c.Notes.CreateFolderAsync(name));
    public Task RenameNoteFolderAsync(string id, string name) => RunAsync(c => c.Notes.RenameFolderAsync(id, name));
    public Task DeleteEmptyNoteFolderAsync(string id) => RunAsync(async c =>
    {
        var folders = await c.Notes.GetFoldersAsync();
        if (folders.FirstOrDefault(folder => folder.Id == id) is not { Trash: false, Count: 0 }
            || folders.Any(folder => folder.ParentId == id)
            || (await c.Notes.GetNotesAsync(id)).Count != 0)
            throw new InvalidOperationException("The Notes folder must be empty.");
        await c.Notes.DeleteFolderAsync(id);
    });

    public Task<IReadOnlyList<ReminderList>> ReminderListsAsync() => RunAsync(c => c.Reminders.GetListsAsync());
    public Task<ReminderCounts> ReminderCountsAsync() => RunAsync(c => c.Reminders.GetCountsAsync());
    public Task<IReadOnlyList<ReminderItem>> RemindersAsync(ReminderView view) => RunAsync(c => c.Reminders.GetRemindersAsync(view));
    public Task<IReadOnlyList<ReminderItem>> ListRemindersAsync(string id) =>
        RunAsync(c => c.Reminders.GetListRemindersAsync(id, includeCompleted: true));
    public Task<string> CreateReminderAsync(string list, string title, long? due, bool allDay) =>
        RunAsync(c => c.Reminders.CreateReminderAsync(list, title, due, allDay));
    public Task UpdateReminderAsync(string id, ReminderUpdate update) => RunAsync(c => c.Reminders.UpdateReminderAsync(id, update));
    public Task CompleteReminderAsync(string id, bool completed) => RunAsync(c => c.Reminders.SetCompletedAsync(id, completed));
    public Task DeleteReminderAsync(string id) => RunAsync(c => c.Reminders.DeleteReminderAsync(id));
    public Task CreateReminderListAsync(string name) => RunAsync(c => c.Reminders.CreateListAsync(name));
    public Task RenameReminderListAsync(string id, string name) => RunAsync(c => c.Reminders.RenameListAsync(id, name));
    public Task ColourReminderListAsync(string id, string colour) => RunAsync(c => c.Reminders.SetListColourAsync(id, colour));
    public Task DeleteEmptyReminderListAsync(string id) => RunAsync(async c =>
    {
        if ((await c.Reminders.GetListRemindersAsync(id, includeCompleted: true)).Count != 0)
            throw new InvalidOperationException("The Reminders list must be empty.");
        await c.Reminders.DeleteListAsync(id);
    });

    public Task<uint> PendingAsync() => RunAsync(c => c.Reminders.GetUnsentChangesAsync());
    public Task<bool> AppleReachableAsync() => RunAsync(c => c.Account.CheckAppleReachabilityAsync());
    public Task<SyncResult> SyncAsync(CloudLibrary library, bool uploadPendingChanges) => RunAsync(c => library == CloudLibrary.Notes
        ? c.Sync.SyncNotesAsync(uploadPendingChanges)
        : c.Sync.SyncRemindersAsync(uploadPendingChanges));

    private Task RunAsync(Func<ICloudClient, Task> action) => RunAsync(async c =>
    {
        await action(c).ConfigureAwait(false);
        return true;
    });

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
