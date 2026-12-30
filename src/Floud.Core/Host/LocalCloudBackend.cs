using Skykeep.Sdk;

namespace Floud.Core.Host;

/// <summary>
/// Single-owner direct wrapper around <see cref="ICloudClient"/> and <see cref="ProfileLease"/>.
/// Hosted inside <c>Floud.Host</c> for shared multi-app access, and used directly as an in-process
/// fallback when <c>Floud.Host.exe</c> is not present beside the calling executable.
/// </summary>
public sealed class LocalCloudBackend : IAsyncDisposable
{
    private readonly SemaphoreSlim lifecycle = new(1);
    private readonly SemaphoreSlim authGate = new(1);
    private FileStream? owner;
    private volatile ICloudClient? client;
    private volatile bool closing;
    private volatile bool libraryReady;

    public bool IsOpen => client is not null;
    public bool IsLibraryReady => libraryReady;

    public async Task<bool> OpenAsync()
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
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
                var created = FloudProfile.CreateClient();
                await created.Account.InitializeAsync().ConfigureAwait(false);
                client = created;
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
            lifecycle.Release();
        }
    }

    public Task<bool> HasSessionAsync() => RunAsync(c => c.Account.HasSessionAsync());

    public async Task<SessionRoute> RestoreAsync()
    {
        await authGate.WaitAsync().ConfigureAwait(false);
        try
        {
            // Fast path: if another window already restored this shared host into Library state,
            // verify the session still exists and return immediately without re-running restore.
            if (libraryReady && await HasSessionAsync().ConfigureAwait(false))
                return SessionRoute.Library;

            SessionRoute route = await RunAsync(c => c.Account.RestoreSessionAsync()).ConfigureAwait(false);
            libraryReady = route == SessionRoute.Library;
            return route;
        }
        finally
        {
            authGate.Release();
        }
    }

    public async Task<SessionRoute> SignInAsync(string id, string password)
    {
        await authGate.WaitAsync().ConfigureAwait(false);
        try
        {
            SessionRoute route = await RunAsync(c => c.Account.SignInAsync(id, password)).ConfigureAwait(false);
            libraryReady = route == SessionRoute.Library;
            return route;
        }
        finally
        {
            authGate.Release();
        }
    }

    public Task<VerificationOptions> VerificationOptionsAsync() => RunAsync(c => c.Account.GetVerificationOptionsAsync());

    public Task SendCodeAsync(ulong? phone) => RunAsync(async c =>
    {
        if (phone is ulong id)
            await c.Account.SendSmsAsync(id).ConfigureAwait(false);
        else
            await c.Account.ResendToTrustedDevicesAsync().ConfigureAwait(false);
        return true;
    });

    public async Task<SessionRoute> VerifyAsync(string code, ulong? phone)
    {
        await authGate.WaitAsync().ConfigureAwait(false);
        try
        {
            SessionRoute route = await RunAsync(async c =>
            {
                if (phone is ulong id)
                    await c.Account.SubmitSmsCodeAsync(id, code).ConfigureAwait(false);
                else
                    await c.Account.SubmitTrustedDeviceCodeAsync(code).ConfigureAwait(false);
                return SessionRoute.Library;
            }).ConfigureAwait(false);
            libraryReady = route == SessionRoute.Library;
            return route;
        }
        finally
        {
            authGate.Release();
        }
    }

    public async Task<ReadAccess> AccessAsync()
    {
        ReadAccess access = await RunAsync(c => c.Account.GetReadAccessAsync()).ConfigureAwait(false);
        if (access.State == ReadAccessState.Open)
            libraryReady = true;
        return access;
    }

    public async Task<ReadAccess> RequestAccessAsync()
    {
        ReadAccess access = await RunAsync(c => c.Account.RequestReadAccessAsync()).ConfigureAwait(false);
        if (access.State == ReadAccessState.Open)
            libraryReady = true;
        return access;
    }

    public async Task<ReadAccess> FollowAccessAsync()
    {
        ReadAccess access = await RunAsync(c => c.Account.FollowReadAccessAsync()).ConfigureAwait(false);
        if (access.State == ReadAccessState.Open)
            libraryReady = true;
        return access;
    }

    public Task<AccountInfo> AccountInfoAsync() => RunAsync(c => c.Account.GetAccountInfoAsync());

    public Task<AccountProfileInfo> AccountProfileAsync() => RunAsync(c => c.Account.GetProfileAsync());

    private static string AvatarCachePath => Path.Combine(
        Path.GetDirectoryName(FloudProfile.StateDirectory) ?? FloudProfile.StateDirectory,
        "account-avatar.img");

    public async Task<byte[]?> AccountAvatarAsync()
    {
        string cachePath = AvatarCachePath;
        try
        {
            if (File.Exists(cachePath))
            {
                byte[] cached = await File.ReadAllBytesAsync(cachePath).ConfigureAwait(false);
                if (cached.Length > 0)
                    return cached;
            }
        }
        catch
        {
        }

        byte[]? bytes = await RunAsync(c => c.Account.GetAvatarAsync(128)).ConfigureAwait(false);
        if (bytes is { Length: > 0 })
        {
            try
            {
                string? dir = Path.GetDirectoryName(cachePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                await File.WriteAllBytesAsync(cachePath, bytes).ConfigureAwait(false);
            }
            catch
            {
            }
        }
        return bytes;
    }

    public async Task<bool> ResumeSessionAsync()
    {
        bool resumed = await RunAsync(c => c.Account.ResumeSessionAsync()).ConfigureAwait(false);
        if (resumed)
            libraryReady = true;
        return resumed;
    }

    public async Task<SessionHealth> EnsureSessionAsync()
    {
        SessionHealth health = await RunAsync(c => c.Account.EnsureSessionAsync()).ConfigureAwait(false);
        if (health is SessionHealth.SignIn or SessionHealth.Code or SessionHealth.SignedOut)
            libraryReady = false;
        return health;
    }

    public async Task DisconnectAsync()
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(closing, this);
            libraryReady = false;
            await ReleaseAsync().ConfigureAwait(false);
        }
        finally
        {
            lifecycle.Release();
        }
    }

    public async Task SignOutAsync(bool forgetLocalData = false)
    {
        await authGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await lifecycle.WaitAsync().ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(closing, this);
                libraryReady = false;
                var active = client;
                if (active is null)
                    return;
                if (forgetLocalData)
                    await active.Account.ForgetLocalAccountAsync().ConfigureAwait(false);
                await active.Account.SignOutAsync().ConfigureAwait(false);
                await ReleaseAsync().ConfigureAwait(false);
                try
                {
                    if (File.Exists(AvatarCachePath))
                        File.Delete(AvatarCachePath);
                }
                catch
                {
                }
            }
            finally
            {
                lifecycle.Release();
            }
        }
        finally
        {
            authGate.Release();
        }
    }

    public Task<IReadOnlyList<NoteFolder>> NoteFoldersAsync() => RunAsync(c => c.Notes.GetFoldersAsync());
    public Task<IReadOnlyList<NoteTagGroup>> NoteTagsAsync() => RunAsync<IReadOnlyList<NoteTagGroup>>(async c =>
    {
        var summaries = await c.Notes.GetNotesAsync(null).ConfigureAwait(false);
        var byKey = new Dictionary<string, (string DisplayTag, HashSet<string> NoteIds)>(StringComparer.OrdinalIgnoreCase);
        var attachmentTagCache = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (NoteSummary summary in summaries)
        {
            if (summary.Locked)
                continue;

            NoteDocument doc;
            try
            {
                doc = await c.Notes.GetNoteAsync(summary.Id).ConfigureAwait(false);
            }
            catch
            {
                continue;
            }

            foreach (NoteSpan span in doc.Spans)
            {
                if (string.IsNullOrWhiteSpace(span.AttachmentId))
                    continue;

                if (!attachmentTagCache.TryGetValue(span.AttachmentId, out string? tag))
                {
                    tag = null;
                    try
                    {
                        NoteAttachment att = await c.Notes.GetAttachmentAsync(span.AttachmentId).ConfigureAwait(false);
                        if (att.Uti.EndsWith(".hashtag", StringComparison.OrdinalIgnoreCase))
                        {
                            string? raw = !string.IsNullOrWhiteSpace(att.Title) ? att.Title : att.Name;
                            string trimmed = (raw ?? string.Empty).Trim().TrimStart('#').Trim();
                            if (trimmed.Length > 0)
                                tag = trimmed;
                        }
                    }
                    catch
                    {
                    }
                    attachmentTagCache[span.AttachmentId] = tag;
                }

                if (tag is null)
                    continue;

                if (!byKey.TryGetValue(tag, out var entry))
                {
                    entry = (tag, new HashSet<string>(StringComparer.Ordinal));
                    byKey[tag] = entry;
                }
                entry.NoteIds.Add(summary.Id);
            }
        }

        return byKey.Values
            .OrderByDescending(entry => entry.NoteIds.Count)
            .ThenBy(entry => entry.DisplayTag, StringComparer.CurrentCultureIgnoreCase)
            .Select(entry => new NoteTagGroup(entry.DisplayTag, entry.NoteIds.ToArray()))
            .ToArray();
    });
    public Task<IReadOnlyList<NoteSummary>> NotesAsync(string? folder, string query) => RunAsync(c =>
        query.Length == 0 ? c.Notes.GetNotesAsync(folder) : c.Notes.SearchAsync(query));
    public Task<NoteDocument> NoteAsync(string id) => RunAsync(c => c.Notes.GetNoteAsync(id));
    public Task<NoteAttachment> NoteAttachmentAsync(string id) => RunAsync(c => c.Notes.GetAttachmentAsync(id));
    public Task<IReadOnlyDictionary<string, string>> NoteFirstPicturesAsync() =>
        RunAsync(c => c.Notes.GetFirstPicturesAsync());
    public Task RenderDrawingInkAsync(string sourcePath, string destinationPath, bool darkMode) =>
        RunAsync(c => c.Notes.RenderDrawingInkAsync(sourcePath, destinationPath, darkMode));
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
        RunAsync(async c =>
        {
            await c.Notes.SetChecklistItemAsync(original, offset, isChecked).ConfigureAwait(false);
            return await c.Notes.GetNoteAsync(original.Id).ConfigureAwait(false);
        });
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
    public Task<NoteUnlockResult> UnlockNoteAsync(string id, string? password = null) =>
        RunAsync(c => c.Notes.UnlockNoteAsync(id, password));
    public Task LockAllNotesAsync() =>
        RunAsync(c => c.Notes.LockAllNotesAsync());
    public Task<string> ExportNoteMarkdownAsync(string id) =>
        RunAsync(c => c.Notes.ExportMarkdownAsync(id));
    public Task<AddedNoteAttachment> AddNoteAttachmentAsync(NoteDocument original, string filePath, uint offsetUtf16) =>
        RunAsync(c => c.Notes.AddAttachmentAsync(original, filePath, offsetUtf16));
    public Task RemoveNoteAttachmentAsync(NoteDocument original, string attachmentId) =>
        RunAsync(c => c.Notes.RemoveAttachmentAsync(original, attachmentId));
    public Task CreateNoteFolderAsync(string name) => RunAsync(c => c.Notes.CreateFolderAsync(name));
    public Task RenameNoteFolderAsync(string id, string name) => RunAsync(c =>
    {
        if (string.Equals(id, "DefaultFolder-CloudKit", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The default Notes folder cannot be renamed.");
        return c.Notes.RenameFolderAsync(id, name);
    });
    public Task DeleteEmptyNoteFolderAsync(string id) => RunAsync(async c =>
    {
        if (string.Equals(id, "DefaultFolder-CloudKit", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The default Notes folder cannot be deleted.");
        var folders = await c.Notes.GetFoldersAsync().ConfigureAwait(false);
        if (folders.FirstOrDefault(folder => folder.Id == id) is not { Trash: false, Count: 0 }
            || folders.Any(folder => folder.ParentId == id)
            || (await c.Notes.GetNotesAsync(id).ConfigureAwait(false)).Count != 0)
            throw new InvalidOperationException("The Notes folder must be empty.");
        await c.Notes.DeleteFolderAsync(id).ConfigureAwait(false);
    });

    public Task<IReadOnlyList<ReminderList>> ReminderListsAsync() => RunAsync(c => c.Reminders.GetListsAsync());
    public Task<IReadOnlyList<ReminderGroup>> ReminderGroupsAsync() => RunAsync(c => c.Reminders.GetGroupsAsync());
    public Task<IReadOnlyList<ReminderSection>> ReminderSectionsAsync(string listId) => RunAsync(c => c.Reminders.GetSectionsAsync(listId));
    public Task<ReminderCounts> ReminderCountsAsync() => RunAsync(c => c.Reminders.GetCountsAsync());
    public Task<IReadOnlyList<ReminderItem>> RemindersAsync(ReminderView view) => RunAsync(c => c.Reminders.GetRemindersAsync(view));
    public Task<IReadOnlyList<ReminderItem>> ListRemindersAsync(string id, bool includeCompleted = true) =>
        RunAsync(c => c.Reminders.GetListRemindersAsync(id, includeCompleted));
    public Task<IReadOnlyList<ReminderItem>> SearchRemindersAsync(string query) =>
        RunAsync(c => c.Reminders.SearchAsync(query));
    public Task<IReadOnlyList<string>> EndingRepeatingReminderIdsAsync() =>
        RunAsync(c => c.Reminders.GetEndingRepeatingIdsAsync());
    public Task<ReminderDetail> ReminderDetailAsync(string id) =>
        RunAsync(c => c.Reminders.GetDetailAsync(id));
    public Task<ReminderMore> ReminderMoreAsync(string id, bool fetchUrgent = false) =>
        RunAsync(c => c.Reminders.GetMoreAsync(id, fetchUrgent));
    public Task<IReadOnlyList<ReminderMarks>> ReminderMarksAsync(IReadOnlyList<string> ids) =>
        RunAsync(c => c.Reminders.GetMarksAsync(ids));
    public Task<IReadOnlyList<ReminderTagCount>> ReminderTagsAsync() =>
        RunAsync(c => c.Reminders.GetTagsAsync());
    public Task<IReadOnlyList<ReminderItem>> RemindersByTagAsync(string tagName) =>
        RunAsync(c => c.Reminders.GetRemindersByTagAsync(tagName));
    public Task<ReminderExtras> ReminderExtrasAsync() =>
        RunAsync(c => c.Reminders.GetExtrasAsync());
    public Task<IReadOnlyList<ReminderSmartList>> ReminderSmartListsAsync() =>
        RunAsync(c => c.Reminders.GetSmartListsAsync());
    public Task<ReminderSmartListContents> SmartListRemindersAsync(string smartListId) =>
        RunAsync(c => c.Reminders.GetSmartListRemindersAsync(smartListId));
    public Task<IReadOnlyList<ReminderItem>> RemindersDueBetweenAsync(long fromUnixSeconds, long toUnixSeconds) =>
        RunAsync(c => c.Reminders.GetRemindersDueBetweenAsync(fromUnixSeconds, toUnixSeconds));
    public Task<byte[]?> ReminderAttachmentBytesAsync(string attachmentId) => RunAsync(async c =>
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("Floud-rem-attachment-");
        try
        {
            string file = Path.Combine(directory.FullName, "attachment");
            bool downloaded = await c.Reminders.DownloadAttachmentAsync(attachmentId, file).ConfigureAwait(false);
            return downloaded && File.Exists(file) ? await File.ReadAllBytesAsync(file).ConfigureAwait(false) : null;
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    });
    public Task<string> CreateReminderAsync(string list, string title, long? due, bool allDay) =>
        RunAsync(c => c.Reminders.CreateReminderAsync(list, title, due, allDay));
    public Task<string> CreateReminderAsync(ReminderCreateOptions options) =>
        RunAsync(c => c.Reminders.CreateReminderAsync(options));
    public Task UpdateReminderAsync(string id, ReminderUpdate update) => RunAsync(c => c.Reminders.UpdateReminderAsync(id, update));
    public Task CompleteReminderAsync(string id, bool completed) => RunAsync(c => c.Reminders.SetCompletedAsync(id, completed));
    public Task DeleteReminderAsync(string id) => RunAsync(c => c.Reminders.DeleteReminderAsync(id));
    public Task<string> DeleteReminderWithUndoAsync(string id) => RunAsync(c => c.Reminders.DeleteReminderWithUndoAsync(id));
    public Task RestoreDeletedReminderAsync(string undoToken) => RunAsync(c => c.Reminders.RestoreDeletedReminderAsync(undoToken));
    public Task<int> CountCompletedRemindersAsync(string listId, DateTimeOffset? completedBefore = null) => RunAsync(async c =>
        (int)await c.Reminders.CountCompletedAsync(listId, completedBefore?.ToUnixTimeSeconds()).ConfigureAwait(false));
    public Task<int> ClearCompletedRemindersAsync(string listId, DateTimeOffset? completedBefore = null) => RunAsync(async c =>
        (int)await c.Reminders.ClearCompletedAsync(listId, completedBefore?.ToUnixTimeSeconds()).ConfigureAwait(false));
    public Task SetReminderListSortingAsync(string listId, string sorting) =>
        RunAsync(c => c.Reminders.SetListSortingAsync(listId, sorting));
    public Task<IReadOnlyList<ReminderDueAlarm>> ReminderDueAlarmsAsync(long nowUnixSeconds) =>
        RunAsync(c => c.Reminders.GetDueAlarmsAsync(nowUnixSeconds));
    public Task<long?> NextReminderAlarmAfterAsync(long nowUnixSeconds) =>
        RunAsync(c => c.Reminders.GetNextAlarmAfterAsync(nowUnixSeconds));
    public Task MarkReminderAlarmFiredAsync(string key, long firesAtUnixSeconds, long nowUnixSeconds) =>
        RunAsync(c => c.Reminders.MarkAlarmFiredAsync(key, firesAtUnixSeconds, nowUnixSeconds));
    public Task SnoozeReminderAsync(string id, long untilUnixSeconds) =>
        RunAsync(c => c.Reminders.SnoozeReminderAsync(id, untilUnixSeconds));
    public Task SetReminderRepeatAsync(string id, long? frequency, long? interval = null,
        long? endAtUnixSeconds = null, IReadOnlyList<long>? daysOfWeek = null) =>
        RunAsync(c => c.Reminders.SetRepeatAsync(id, frequency, interval, endAtUnixSeconds, daysOfWeek));
    public Task ReorderReminderAsync(string listId, string id, string? beforeId = null) =>
        RunAsync(c => c.Reminders.ReorderReminderAsync(listId, id, beforeId));
    public Task AddReminderTagAsync(string id, string tagName) => RunAsync(c => c.Reminders.AddTagAsync(id, tagName));
    public Task RemoveReminderTagAsync(string id, string tagName) => RunAsync(c => c.Reminders.RemoveTagAsync(id, tagName));
    public Task SetReminderUrlAsync(string id, string? url) => RunAsync(c => c.Reminders.SetUrlAsync(id, url));
    public Task SetReminderEarlyAlertAsync(string id, long? count, long? unit = null) =>
        RunAsync(c => c.Reminders.SetEarlyAlertAsync(id, count, unit));
    public Task<ReminderSection> CreateReminderSectionAsync(string listId, string title) =>
        RunAsync(c => c.Reminders.CreateSectionAsync(listId, title));
    public Task RenameReminderSectionAsync(string sectionId, string title) =>
        RunAsync(c => c.Reminders.RenameSectionAsync(sectionId, title));
    public Task MoveReminderToSectionAsync(string listId, string id, string? sectionId) =>
        RunAsync(c => c.Reminders.MoveToSectionAsync(listId, id, sectionId));
    public Task DeleteReminderSectionAsync(string listId, string sectionId) =>
        RunAsync(c => c.Reminders.DeleteSectionAsync(listId, sectionId));
    public Task ReorderReminderSectionsAsync(string listId, IReadOnlyList<string> orderedSectionIds) =>
        RunAsync(c => c.Reminders.ReorderSectionsAsync(listId, orderedSectionIds));
    public Task CreateReminderListAsync(string name) => RunAsync(c => c.Reminders.CreateListAsync(name));
    public Task<ReminderList?> CreateReminderListAsync(string name, string? colourName) => RunAsync(async c =>
    {
        var before = (await c.Reminders.GetListsAsync().ConfigureAwait(false))
            .Select(list => list.Id).ToHashSet(StringComparer.Ordinal);
        await c.Reminders.CreateListAsync(name).ConfigureAwait(false);
        var after = await c.Reminders.GetListsAsync().ConfigureAwait(false);
        var created = after.FirstOrDefault(list => !before.Contains(list.Id))
            ?? after.LastOrDefault(list => string.Equals(list.Title, name, StringComparison.Ordinal));
        if (created is not null && !string.IsNullOrWhiteSpace(colourName))
        {
            await c.Reminders.SetListColourAsync(created.Id, colourName).ConfigureAwait(false);
            after = await c.Reminders.GetListsAsync().ConfigureAwait(false);
            created = after.FirstOrDefault(list => list.Id == created.Id) ?? created;
        }
        return created;
    });
    public Task RenameReminderListAsync(string id, string name) => RunAsync(c => c.Reminders.RenameListAsync(id, name));
    public Task ColourReminderListAsync(string id, string colour) => RunAsync(c => c.Reminders.SetListColourAsync(id, colour));
    public Task DeleteReminderListAsync(string id) => RunAsync(c => c.Reminders.DeleteListAsync(id));
    public Task DeleteEmptyReminderListAsync(string id) => RunAsync(async c =>
    {
        if ((await c.Reminders.GetListRemindersAsync(id, includeCompleted: true).ConfigureAwait(false)).Count != 0)
            throw new InvalidOperationException("The Reminders list must be empty.");
        await c.Reminders.DeleteListAsync(id).ConfigureAwait(false);
    });

    public Task<IReadOnlyList<RefusedChange>> RefusedChangesAsync() => RunAsync(c => c.Sync.GetRefusedChangesAsync());
    public Task<string?> ResendRefusedChangeAsync(long changeId) => RunAsync(c => c.Sync.ResendRefusedChangeAsync(changeId));
    public Task DiscardRefusedChangeAsync(long changeId) => RunAsync(c => c.Sync.DiscardRefusedChangeAsync(changeId));
    public Task<uint> PendingAsync(CloudLibrary? library = null) => RunAsync(c => c.Sync.GetPendingCountAsync(ServiceName(library)));
    public Task<IReadOnlyList<PendingChange>> PendingChangesAsync(CloudLibrary? library = null) =>
        RunAsync(c => c.Sync.GetPendingChangesAsync(ServiceName(library)));
    public Task<bool> AppleReachableAsync() => RunAsync(c => c.Account.CheckAppleReachabilityAsync());
    public Task<CloudPushWatcher> OpenRawPushWatcherAsync(IReadOnlyList<string> containers) =>
        RunAsync(c => c.Push.OpenWatcherAsync(containers));
    public Task<SyncResult> DrainOutboxAsync(CloudLibrary library) => RunAsync(c => library == CloudLibrary.Notes
        ? c.Sync.DrainNotesOutboxAsync()
        : c.Sync.DrainRemindersOutboxAsync());
    public Task<SyncResult> PullIncrementalAsync(CloudLibrary library) => RunAsync(c => library == CloudLibrary.Notes
        ? c.Sync.PullNotesIncrementalAsync()
        : c.Sync.PullRemindersIncrementalAsync());
    public Task<SyncResult> SyncAsync(CloudLibrary library, bool uploadPendingChanges) => RunAsync(c => library == CloudLibrary.Notes
        ? c.Sync.ReconcileNotesAsync(uploadPendingChanges)
        : c.Sync.SyncRemindersAsync(uploadPendingChanges));

    private static string? ServiceName(CloudLibrary? library) => library switch
    {
        CloudLibrary.Notes => "notes",
        CloudLibrary.Reminders => "reminders",
        _ => null,
    };

    private Task RunAsync(Func<ICloudClient, Task> action) => RunAsync(async c =>
    {
        await action(c).ConfigureAwait(false);
        return true;
    });

    private Task<T> RunAsync<T>(Func<ICloudClient, Task<T>> action)
    {
        ObjectDisposedException.ThrowIf(closing, this);
        var active = client ?? throw new InvalidOperationException("Cloud session is not open.");
        return action(active);
    }

    private async Task ReleaseAsync()
    {
        var active = client;
        client = null;
        if (active is not null)
            await active.DisposeAsync().ConfigureAwait(false);
        owner?.Dispose();
        owner = null;
    }

    public async ValueTask DisposeAsync()
    {
        await lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            closing = true;
            libraryReady = false;
            await ReleaseAsync().ConfigureAwait(false);
        }
        finally
        {
            lifecycle.Release();
        }
    }
}
