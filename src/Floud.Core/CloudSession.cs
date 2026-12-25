using Floud.Core.Host;
using Skykeep.Sdk;

namespace Floud.Core;

public enum CloudLibrary { Notes, Reminders }

/// <summary>
/// Unified session facade for <c>Floud.Notes</c> and <c>Floud.Reminders</c>.
/// Connects over a user-scoped Named Pipe to the shared <c>Floud.Host</c> process when bundled,
/// allowing both apps to run concurrently on the same iCloud profile without <c>ProfileBusy</c>
/// contention; falls back transparently to an in-process <see cref="LocalCloudBackend"/> when
/// <c>Floud.Host.exe</c> is not present.
/// </summary>
public sealed class CloudSession : IAsyncDisposable
{
    private readonly HostIpcClient? hostClient;
    private readonly LocalCloudBackend? localBackend;

    public CloudSession()
    {
        if (HostIpcClient.IsHostExecutableAvailable())
        {
            hostClient = new HostIpcClient();
            hostClient.AccountStateChanged += (_, ev) => AccountStateChanged?.Invoke(this, ev);
            hostClient.HostReconnected += (_, _) => HostReconnected?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            localBackend = new LocalCloudBackend();
        }
    }

    public bool IsSharedHost => hostClient is not null;

    public event EventHandler<HostAccountStateEvent>? AccountStateChanged;
    public event EventHandler? HostReconnected;

    public async Task<bool> OpenAsync()
    {
        if (hostClient is not null)
        {
            bool opened = await hostClient.CallAsync<bool>("Session.Open").ConfigureAwait(false);
            hostClient.MarkSessionOpened(opened);
            return opened;
        }
        return await localBackend!.OpenAsync().ConfigureAwait(false);
    }

    public Task<bool> HasSessionAsync() => hostClient is not null
        ? hostClient.CallAsync<bool>("Session.HasSession")
        : localBackend!.HasSessionAsync();

    public async Task<SessionRoute> RestoreAsync()
    {
        if (hostClient is not null)
        {
            SessionRoute route = await hostClient.CallAsync<SessionRoute>("Session.Restore").ConfigureAwait(false);
            hostClient.MarkSessionRestored(route == SessionRoute.Library);
            return route;
        }
        return await localBackend!.RestoreAsync().ConfigureAwait(false);
    }

    public async Task<SessionRoute> SignInAsync(string id, string password)
    {
        if (hostClient is not null)
        {
            SessionRoute route = await hostClient.CallAsync<SessionRoute>("Session.SignIn", new SignInRequest(id, password)).ConfigureAwait(false);
            hostClient.MarkSessionRestored(route == SessionRoute.Library);
            return route;
        }
        return await localBackend!.SignInAsync(id, password).ConfigureAwait(false);
    }

    public Task<VerificationOptions> VerificationOptionsAsync() => hostClient is not null
        ? hostClient.CallAsync<VerificationOptions>("Session.VerificationOptions")
        : localBackend!.VerificationOptionsAsync();

    public Task SendCodeAsync(ulong? phone) => hostClient is not null
        ? hostClient.CallVoidAsync("Session.SendCode", new SendCodeRequest(phone))
        : localBackend!.SendCodeAsync(phone);

    public async Task<SessionRoute> VerifyAsync(string code, ulong? phone)
    {
        if (hostClient is not null)
        {
            SessionRoute route = await hostClient.CallAsync<SessionRoute>("Session.Verify", new VerifyRequest(code, phone)).ConfigureAwait(false);
            hostClient.MarkSessionRestored(route == SessionRoute.Library);
            return route;
        }
        return await localBackend!.VerifyAsync(code, phone).ConfigureAwait(false);
    }

    public async Task<ReadAccess> AccessAsync()
    {
        if (hostClient is not null)
        {
            ReadAccess access = await hostClient.CallAsync<ReadAccess>("Session.Access").ConfigureAwait(false);
            if (access.State == ReadAccessState.Open)
                hostClient.MarkSessionRestored(true);
            return access;
        }
        return await localBackend!.AccessAsync().ConfigureAwait(false);
    }

    public async Task<ReadAccess> RequestAccessAsync()
    {
        if (hostClient is not null)
        {
            ReadAccess access = await hostClient.CallAsync<ReadAccess>("Session.RequestAccess").ConfigureAwait(false);
            if (access.State == ReadAccessState.Open)
                hostClient.MarkSessionRestored(true);
            return access;
        }
        return await localBackend!.RequestAccessAsync().ConfigureAwait(false);
    }

    public async Task<ReadAccess> FollowAccessAsync()
    {
        if (hostClient is not null)
        {
            ReadAccess access = await hostClient.CallAsync<ReadAccess>("Session.FollowAccess").ConfigureAwait(false);
            if (access.State == ReadAccessState.Open)
                hostClient.MarkSessionRestored(true);
            return access;
        }
        return await localBackend!.FollowAccessAsync().ConfigureAwait(false);
    }

    public Task<AccountInfo> AccountInfoAsync() => hostClient is not null
        ? hostClient.CallAsync<AccountInfo>("Session.AccountInfo")
        : localBackend!.AccountInfoAsync();

    public Task<AccountProfileInfo> AccountProfileAsync() => hostClient is not null
        ? hostClient.CallAsync<AccountProfileInfo>("Session.Profile")
        : localBackend!.AccountProfileAsync();

    public Task<byte[]?> AccountAvatarAsync() => hostClient is not null
        ? hostClient.CallAsync<byte[]?>("Session.Avatar")
        : localBackend!.AccountAvatarAsync();

    public async Task<bool> ResumeSessionAsync()
    {
        if (hostClient is not null)
        {
            bool resumed = await hostClient.CallAsync<bool>("Session.Resume").ConfigureAwait(false);
            if (resumed)
                hostClient.MarkSessionRestored(true);
            return resumed;
        }
        return await localBackend!.ResumeSessionAsync().ConfigureAwait(false);
    }

    public Task<SessionHealth> EnsureSessionAsync() => hostClient is not null
        ? hostClient.CallAsync<SessionHealth>("Session.EnsureSession")
        : localBackend!.EnsureSessionAsync();

    public Task DisconnectAsync() => hostClient is not null
        ? hostClient.CallVoidAsync("Session.Disconnect")
        : localBackend!.DisconnectAsync();

    public async Task SignOutAsync(bool forgetLocalData = false)
    {
        if (hostClient is not null)
        {
            hostClient.MarkSessionRestored(false);
            await hostClient.CallVoidAsync("Session.SignOut", new SignOutRequest(forgetLocalData)).ConfigureAwait(false);
            return;
        }
        await localBackend!.SignOutAsync(forgetLocalData).ConfigureAwait(false);
    }

    // Notes
    public Task<IReadOnlyList<NoteFolder>> NoteFoldersAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<NoteFolder>>("Notes.Folders")
        : localBackend!.NoteFoldersAsync();

    public Task<IReadOnlyList<NoteTagGroup>> NoteTagsAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<NoteTagGroup>>("Notes.Tags")
        : localBackend!.NoteTagsAsync();

    public Task<IReadOnlyList<NoteSummary>> NotesAsync(string? folder, string query) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<NoteSummary>>("Notes.List", new NotesQueryRequest(folder, query))
        : localBackend!.NotesAsync(folder, query);

    public Task<NoteDocument> NoteAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<NoteDocument>("Notes.Get", id)
        : localBackend!.NoteAsync(id);

    public Task<NoteAttachment> NoteAttachmentAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<NoteAttachment>("Notes.Attachment", id)
        : localBackend!.NoteAttachmentAsync(id);

    public Task<IReadOnlyDictionary<string, string>> NoteFirstPicturesAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyDictionary<string, string>>("Notes.FirstPictures")
        : localBackend!.NoteFirstPicturesAsync();

    public Task RenderDrawingInkAsync(string sourcePath, string destinationPath, bool darkMode) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.RenderDrawingInk", new RenderDrawingInkRequest(sourcePath, destinationPath, darkMode))
        : localBackend!.RenderDrawingInkAsync(sourcePath, destinationPath, darkMode);

    public Task<byte[]> NoteAttachmentBytesAsync(string id, NoteAttachmentPart part) => hostClient is not null
        ? hostClient.CallAsync<byte[]>("Notes.AttachmentBytes", new NoteAttachmentBytesRequest(id, part))
        : localBackend!.NoteAttachmentBytesAsync(id, part);

    public Task<NoteDocument> CheckNoteItemAsync(NoteDocument original, uint offset, bool isChecked) => hostClient is not null
        ? hostClient.CallAsync<NoteDocument>("Notes.CheckItem", new CheckNoteItemRequest(original, offset, isChecked))
        : localBackend!.CheckNoteItemAsync(original, offset, isChecked);

    public Task<bool> RefreshSelectedNoteAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<bool>("Notes.RefreshSelected", id)
        : localBackend!.RefreshSelectedNoteAsync(id);

    public Task<NoteTable> NoteTableAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<NoteTable>("Notes.Table", id)
        : localBackend!.NoteTableAsync(id);

    public Task<string> CreateNoteAsync(string text, string? folder) => hostClient is not null
        ? hostClient.CallAsync<string>("Notes.Create", new CreateNoteRequest(text, folder))
        : localBackend!.CreateNoteAsync(text, folder);

    public Task SaveNoteAsync(NoteDocument original, string text) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.Save", new SaveNoteRequest(original, text))
        : localBackend!.SaveNoteAsync(original, text);

    public Task<NoteDocument> StoreFormattedNoteAsync(NoteDocument? original, string text,
        IReadOnlyList<NoteSpan> spans, string? folderId) => hostClient is not null
        ? hostClient.CallAsync<NoteDocument>("Notes.StoreFormatted", new StoreFormattedNoteRequest(original, text, spans, folderId))
        : localBackend!.StoreFormattedNoteAsync(original, text, spans, folderId);

    public Task<NoteTable> SetNoteTableCellAsync(string id, uint row, uint column, string text) => hostClient is not null
        ? hostClient.CallAsync<NoteTable>("Notes.SetTableCell", new SetNoteTableCellRequest(id, row, column, text))
        : localBackend!.SetNoteTableCellAsync(id, row, column, text);

    public Task PinNoteAsync(string id, bool pinned) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.Pin", new PinNoteRequest(id, pinned))
        : localBackend!.PinNoteAsync(id, pinned);

    public Task MoveNoteAsync(string id, string folder) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.Move", new MoveNoteRequest(id, folder))
        : localBackend!.MoveNoteAsync(id, folder);

    public Task TrashNoteAsync(string id) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.Trash", id)
        : localBackend!.TrashNoteAsync(id);

    public Task RestoreNoteFromTrashAsync(string id, string? folderId = null) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.RestoreFromTrash", new RestoreNoteRequest(id, folderId))
        : localBackend!.RestoreNoteFromTrashAsync(id, folderId);

    public Task DeleteNotePermanentlyAsync(string id) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.DeletePermanently", id)
        : localBackend!.DeleteNotePermanentlyAsync(id);

    public Task<string?> NotePasswordHintAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<string?>("Notes.PasswordHint", id)
        : localBackend!.NotePasswordHintAsync(id);

    public Task<OpenedNote> OpenLockedNoteAsync(string id, string password) => hostClient is not null
        ? hostClient.CallAsync<OpenedNote>("Notes.OpenLocked", new OpenLockedNoteRequest(id, password))
        : localBackend!.OpenLockedNoteAsync(id, password);

    public Task<NoteUnlockResult> UnlockNoteAsync(string id, string? password = null) => hostClient is not null
        ? hostClient.CallAsync<NoteUnlockResult>("Notes.Unlock", new UnlockNoteRequest(id, password))
        : localBackend!.UnlockNoteAsync(id, password);

    public Task LockAllNotesAsync() => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.LockAll")
        : localBackend!.LockAllNotesAsync();

    public Task<string> ExportNoteMarkdownAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<string>("Notes.ExportMarkdown", id)
        : localBackend!.ExportNoteMarkdownAsync(id);

    public Task<AddedNoteAttachment> AddNoteAttachmentAsync(NoteDocument original, string filePath, uint offsetUtf16) => hostClient is not null
        ? hostClient.CallAsync<AddedNoteAttachment>("Notes.AddAttachment", new AddNoteAttachmentRequest(original, filePath, offsetUtf16))
        : localBackend!.AddNoteAttachmentAsync(original, filePath, offsetUtf16);

    public Task RemoveNoteAttachmentAsync(NoteDocument original, string attachmentId) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.RemoveAttachment", new RemoveNoteAttachmentRequest(original, attachmentId))
        : localBackend!.RemoveNoteAttachmentAsync(original, attachmentId);

    public Task CreateNoteFolderAsync(string name) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.CreateFolder", name)
        : localBackend!.CreateNoteFolderAsync(name);

    public Task RenameNoteFolderAsync(string id, string name) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.RenameFolder", new RenameItemRequest(id, name))
        : localBackend!.RenameNoteFolderAsync(id, name);

    public Task DeleteEmptyNoteFolderAsync(string id) => hostClient is not null
        ? hostClient.CallVoidAsync("Notes.DeleteEmptyFolder", id)
        : localBackend!.DeleteEmptyNoteFolderAsync(id);

    // Reminders
    public Task<IReadOnlyList<ReminderList>> ReminderListsAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderList>>("Reminders.Lists")
        : localBackend!.ReminderListsAsync();

    public Task<IReadOnlyList<ReminderGroup>> ReminderGroupsAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderGroup>>("Reminders.Groups")
        : localBackend!.ReminderGroupsAsync();

    public Task<IReadOnlyList<ReminderSection>> ReminderSectionsAsync(string listId) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderSection>>("Reminders.Sections", listId)
        : localBackend!.ReminderSectionsAsync(listId);

    public Task<ReminderCounts> ReminderCountsAsync() => hostClient is not null
        ? hostClient.CallAsync<ReminderCounts>("Reminders.Counts")
        : localBackend!.ReminderCountsAsync();

    public Task<IReadOnlyList<ReminderItem>> RemindersAsync(ReminderView view) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderItem>>("Reminders.ByView", view)
        : localBackend!.RemindersAsync(view);

    public Task<IReadOnlyList<ReminderItem>> ListRemindersAsync(string id, bool includeCompleted = true) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderItem>>("Reminders.ByList", new ListRemindersRequest(id, includeCompleted))
        : localBackend!.ListRemindersAsync(id, includeCompleted);

    public Task<IReadOnlyList<ReminderItem>> SearchRemindersAsync(string query) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderItem>>("Reminders.Search", query)
        : localBackend!.SearchRemindersAsync(query);

    public Task<IReadOnlyList<string>> EndingRepeatingReminderIdsAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<string>>("Reminders.EndingRepeatingIds")
        : localBackend!.EndingRepeatingReminderIdsAsync();

    public Task<ReminderDetail> ReminderDetailAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<ReminderDetail>("Reminders.Detail", id)
        : localBackend!.ReminderDetailAsync(id);

    public Task<ReminderMore> ReminderMoreAsync(string id, bool fetchUrgent = false) => hostClient is not null
        ? hostClient.CallAsync<ReminderMore>("Reminders.More", new ReminderMoreRequest(id, fetchUrgent))
        : localBackend!.ReminderMoreAsync(id, fetchUrgent);

    public Task<IReadOnlyList<ReminderMarks>> ReminderMarksAsync(IReadOnlyList<string> ids) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderMarks>>("Reminders.Marks", ids)
        : localBackend!.ReminderMarksAsync(ids);

    public Task<IReadOnlyList<ReminderTagCount>> ReminderTagsAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderTagCount>>("Reminders.Tags")
        : localBackend!.ReminderTagsAsync();

    public Task<IReadOnlyList<ReminderItem>> RemindersByTagAsync(string tagName) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderItem>>("Reminders.ByTag", tagName)
        : localBackend!.RemindersByTagAsync(tagName);

    public Task<ReminderExtras> ReminderExtrasAsync() => hostClient is not null
        ? hostClient.CallAsync<ReminderExtras>("Reminders.Extras")
        : localBackend!.ReminderExtrasAsync();

    public Task<IReadOnlyList<ReminderSmartList>> ReminderSmartListsAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderSmartList>>("Reminders.SmartLists")
        : localBackend!.ReminderSmartListsAsync();

    public Task<ReminderSmartListContents> SmartListRemindersAsync(string smartListId) => hostClient is not null
        ? hostClient.CallAsync<ReminderSmartListContents>("Reminders.SmartListReminders", smartListId)
        : localBackend!.SmartListRemindersAsync(smartListId);

    public Task<IReadOnlyList<ReminderItem>> RemindersDueBetweenAsync(long fromUnixSeconds, long toUnixSeconds) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderItem>>("Reminders.DueBetween", new RemindersDueBetweenRequest(fromUnixSeconds, toUnixSeconds))
        : localBackend!.RemindersDueBetweenAsync(fromUnixSeconds, toUnixSeconds);

    public Task<byte[]?> ReminderAttachmentBytesAsync(string attachmentId) => hostClient is not null
        ? hostClient.CallAsync<byte[]?>("Reminders.AttachmentBytes", attachmentId)
        : localBackend!.ReminderAttachmentBytesAsync(attachmentId);

    public Task<string> CreateReminderAsync(string list, string title, long? due, bool allDay) => hostClient is not null
        ? hostClient.CallAsync<string>("Reminders.CreateSimple", new CreateReminderSimpleRequest(list, title, due, allDay))
        : localBackend!.CreateReminderAsync(list, title, due, allDay);

    public Task<string> CreateReminderAsync(ReminderCreateOptions options) => hostClient is not null
        ? hostClient.CallAsync<string>("Reminders.CreateOptions", options)
        : localBackend!.CreateReminderAsync(options);

    public Task UpdateReminderAsync(string id, ReminderUpdate update) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.Update", new UpdateReminderRequest(id, update))
        : localBackend!.UpdateReminderAsync(id, update);

    public Task CompleteReminderAsync(string id, bool completed) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.Complete", new CompleteReminderRequest(id, completed))
        : localBackend!.CompleteReminderAsync(id, completed);

    public Task DeleteReminderAsync(string id) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.Delete", id)
        : localBackend!.DeleteReminderAsync(id);

    public Task<string> DeleteReminderWithUndoAsync(string id) => hostClient is not null
        ? hostClient.CallAsync<string>("Reminders.DeleteWithUndo", id)
        : localBackend!.DeleteReminderWithUndoAsync(id);

    public Task RestoreDeletedReminderAsync(string undoToken) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.RestoreDeleted", undoToken)
        : localBackend!.RestoreDeletedReminderAsync(undoToken);

    public Task<int> CountCompletedRemindersAsync(string listId, DateTimeOffset? completedBefore = null) => hostClient is not null
        ? hostClient.CallAsync<int>("Reminders.CountCompleted", new ClearCompletedRequest(listId, completedBefore?.ToUnixTimeSeconds()))
        : localBackend!.CountCompletedRemindersAsync(listId, completedBefore);

    public Task<int> ClearCompletedRemindersAsync(string listId, DateTimeOffset? completedBefore = null) => hostClient is not null
        ? hostClient.CallAsync<int>("Reminders.ClearCompleted", new ClearCompletedRequest(listId, completedBefore?.ToUnixTimeSeconds()))
        : localBackend!.ClearCompletedRemindersAsync(listId, completedBefore);

    public Task SetReminderListSortingAsync(string listId, string sorting) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.SetListSorting", new SetReminderListSortingRequest(listId, sorting))
        : localBackend!.SetReminderListSortingAsync(listId, sorting);

    public Task<IReadOnlyList<ReminderDueAlarm>> ReminderDueAlarmsAsync(long nowUnixSeconds) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<ReminderDueAlarm>>("Reminders.DueAlarms", nowUnixSeconds)
        : localBackend!.ReminderDueAlarmsAsync(nowUnixSeconds);

    public Task<long?> NextReminderAlarmAfterAsync(long nowUnixSeconds) => hostClient is not null
        ? hostClient.CallAsync<long?>("Reminders.NextAlarmAfter", nowUnixSeconds)
        : localBackend!.NextReminderAlarmAfterAsync(nowUnixSeconds);

    public Task MarkReminderAlarmFiredAsync(string key, long firesAtUnixSeconds, long nowUnixSeconds) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.MarkAlarmFired", new MarkAlarmFiredRequest(key, firesAtUnixSeconds, nowUnixSeconds))
        : localBackend!.MarkReminderAlarmFiredAsync(key, firesAtUnixSeconds, nowUnixSeconds);

    public Task SnoozeReminderAsync(string id, long untilUnixSeconds) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.Snooze", new SnoozeReminderRequest(id, untilUnixSeconds))
        : localBackend!.SnoozeReminderAsync(id, untilUnixSeconds);

    public Task SetReminderRepeatAsync(string id, long? frequency, long? interval = null,
        long? endAtUnixSeconds = null, IReadOnlyList<long>? daysOfWeek = null) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.SetRepeat", new SetReminderRepeatRequest(id, frequency, interval, endAtUnixSeconds, daysOfWeek))
        : localBackend!.SetReminderRepeatAsync(id, frequency, interval, endAtUnixSeconds, daysOfWeek);

    public Task ReorderReminderAsync(string listId, string id, string? beforeId = null) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.Reorder", new ReorderReminderRequest(listId, id, beforeId))
        : localBackend!.ReorderReminderAsync(listId, id, beforeId);

    public Task AddReminderTagAsync(string id, string tagName) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.AddTag", new ReminderTagRequest(id, tagName))
        : localBackend!.AddReminderTagAsync(id, tagName);

    public Task RemoveReminderTagAsync(string id, string tagName) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.RemoveTag", new ReminderTagRequest(id, tagName))
        : localBackend!.RemoveReminderTagAsync(id, tagName);

    public Task SetReminderUrlAsync(string id, string? url) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.SetUrl", new SetReminderUrlRequest(id, url))
        : localBackend!.SetReminderUrlAsync(id, url);

    public Task SetReminderEarlyAlertAsync(string id, long? count, long? unit = null) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.SetEarlyAlert", new SetReminderEarlyAlertRequest(id, count, unit))
        : localBackend!.SetReminderEarlyAlertAsync(id, count, unit);

    public Task<ReminderSection> CreateReminderSectionAsync(string listId, string title) => hostClient is not null
        ? hostClient.CallAsync<ReminderSection>("Reminders.CreateSection", new CreateSectionRequest(listId, title))
        : localBackend!.CreateReminderSectionAsync(listId, title);

    public Task RenameReminderSectionAsync(string sectionId, string title) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.RenameSection", new RenameItemRequest(sectionId, title))
        : localBackend!.RenameReminderSectionAsync(sectionId, title);

    public Task MoveReminderToSectionAsync(string listId, string id, string? sectionId) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.MoveToSection", new MoveToSectionRequest(listId, id, sectionId))
        : localBackend!.MoveReminderToSectionAsync(listId, id, sectionId);

    public Task DeleteReminderSectionAsync(string listId, string sectionId) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.DeleteSection", new DeleteSectionRequest(listId, sectionId))
        : localBackend!.DeleteReminderSectionAsync(listId, sectionId);

    public Task ReorderReminderSectionsAsync(string listId, IReadOnlyList<string> orderedSectionIds) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.ReorderSections", new ReorderSectionsRequest(listId, [.. orderedSectionIds]))
        : localBackend!.ReorderReminderSectionsAsync(listId, orderedSectionIds);

    public Task CreateReminderListAsync(string name) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.CreateList", name)
        : localBackend!.CreateReminderListAsync(name);

    public Task<ReminderList?> CreateReminderListAsync(string name, string? colourName) => hostClient is not null
        ? hostClient.CallAsync<ReminderList?>("Reminders.CreateListWithColour", new CreateReminderListRequest(name, colourName))
        : localBackend!.CreateReminderListAsync(name, colourName);

    public Task RenameReminderListAsync(string id, string name) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.RenameList", new RenameItemRequest(id, name))
        : localBackend!.RenameReminderListAsync(id, name);

    public Task ColourReminderListAsync(string id, string colour) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.ColourList", new ColourReminderListRequest(id, colour))
        : localBackend!.ColourReminderListAsync(id, colour);

    public Task DeleteReminderListAsync(string id) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.DeleteList", id)
        : localBackend!.DeleteReminderListAsync(id);

    public Task DeleteEmptyReminderListAsync(string id) => hostClient is not null
        ? hostClient.CallVoidAsync("Reminders.DeleteEmptyList", id)
        : localBackend!.DeleteEmptyReminderListAsync(id);

    // Sync & Outbox
    public Task<IReadOnlyList<RefusedChange>> RefusedChangesAsync() => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<RefusedChange>>("Sync.RefusedChanges")
        : localBackend!.RefusedChangesAsync();

    public Task<string?> ResendRefusedChangeAsync(long changeId) => hostClient is not null
        ? hostClient.CallAsync<string?>("Sync.ResendRefused", changeId)
        : localBackend!.ResendRefusedChangeAsync(changeId);

    public Task DiscardRefusedChangeAsync(long changeId) => hostClient is not null
        ? hostClient.CallVoidAsync("Sync.DiscardRefused", changeId)
        : localBackend!.DiscardRefusedChangeAsync(changeId);

    public Task<uint> PendingAsync(CloudLibrary? library = null) => hostClient is not null
        ? hostClient.CallAsync<uint>("Sync.PendingCount", new PendingCountRequest(library))
        : localBackend!.PendingAsync(library);

    public Task<IReadOnlyList<PendingChange>> PendingChangesAsync(CloudLibrary? library = null) => hostClient is not null
        ? hostClient.CallAsync<IReadOnlyList<PendingChange>>("Sync.PendingChanges", new PendingCountRequest(library))
        : localBackend!.PendingChangesAsync(library);

    public Task<bool> AppleReachableAsync() => hostClient is not null
        ? hostClient.CallAsync<bool>("Sync.AppleReachable")
        : localBackend!.AppleReachableAsync();

    public async Task<ICloudPushSubscription> OpenPushWatcherAsync(CloudLibrary library, PushWindowPresence initialPresence = PushWindowPresence.Focused)
    {
        if (hostClient is not null)
            return await hostClient.SubscribePushAsync(library, initialPresence).ConfigureAwait(false);

        string container = library == CloudLibrary.Notes ? "com.apple.notes" : "com.apple.reminders";
        CloudPushWatcher watcher = await localBackend!.OpenRawPushWatcherAsync([container]).ConfigureAwait(false);
        watcher.SetPresence(initialPresence);
        return new LocalPushSubscription(watcher);
    }

    public Task<SyncResult> DrainOutboxAsync(CloudLibrary library) => hostClient is not null
        ? hostClient.CallAsync<SyncResult>("Sync.DrainOutbox", library)
        : localBackend!.DrainOutboxAsync(library);

    public Task<SyncResult> PullIncrementalAsync(CloudLibrary library) => hostClient is not null
        ? hostClient.CallAsync<SyncResult>("Sync.PullIncremental", library)
        : localBackend!.PullIncrementalAsync(library);

    public Task<SyncResult> SyncAsync(CloudLibrary library, bool uploadPendingChanges) => hostClient is not null
        ? hostClient.CallAsync<SyncResult>("Sync.Full", new SyncRequest(library, uploadPendingChanges))
        : localBackend!.SyncAsync(library, uploadPendingChanges);

    public Task<HostSettings> GetHostSettingsAsync() => hostClient is not null
        ? hostClient.CallAsync<HostSettings>("Host.GetSettings")
        : Task.FromResult(HostSettingsStore.Load());

    public Task SetHostSettingsAsync(HostSettings settings)
    {
        HostSettingsStore.Save(settings);
        return hostClient is not null
            ? hostClient.CallVoidAsync("Host.SetSettings", settings)
            : Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (hostClient is not null)
            await hostClient.DisposeAsync().ConfigureAwait(false);
        if (localBackend is not null)
            await localBackend.DisposeAsync().ConfigureAwait(false);
    }
}
