using System.Text.Json;
using Floud.Core;
using Floud.Core.Host;
using Skykeep.Sdk;

namespace Floud.Host;

internal sealed class HostRpcDispatcher
{
    private readonly LocalCloudBackend backend;
    private readonly HostPushHub pushHub;
    private readonly Func<long, HostAccountStateEvent, Task> broadcastAccountState;
    private readonly Func<HostSettings> getSettings;
    private readonly Func<HostSettings, Task> updateSettings;
    private readonly Action onRemindersChanged;

    public HostRpcDispatcher(
        LocalCloudBackend backend,
        HostPushHub pushHub,
        Func<long, HostAccountStateEvent, Task> broadcastAccountState,
        Func<HostSettings> getSettings,
        Func<HostSettings, Task> updateSettings,
        Action onRemindersChanged)
    {
        this.backend = backend;
        this.pushHub = pushHub;
        this.broadcastAccountState = broadcastAccountState;
        this.getSettings = getSettings;
        this.updateSettings = updateSettings;
        this.onRemindersChanged = onRemindersChanged;
    }

    public async Task<IpcFrame> DispatchAsync(long clientId, IpcFrame request)
    {
        try
        {
            string method = request.Method ?? string.Empty;
            JsonElement? result = await HandleMethodAsync(clientId, method, request.Payload)
                .ConfigureAwait(false);
            if (MayAffectReminderAlarms(method))
                onRemindersChanged();
            return new IpcFrame("res", Id: request.Id, Payload: result);
        }
        catch (Exception error)
        {
            string kind = error switch
            {
                SkykeepException => "Skykeep",
                IOException => "IO",
                UnauthorizedAccessException => "Unauthorized",
                _ => "InvalidOperation",
            };
            return new IpcFrame("res", Id: request.Id, ErrorKind: kind, ErrorMessage: error.Message);
        }
    }

    private async Task<JsonElement?> HandleMethodAsync(long clientId, string method, JsonElement? payload)
    {
        switch (method)
        {
            case "Host.Hello":
            {
                var req = HostJson.Deserialize<HelloRequest>(payload);
                if (req.ProtocolVersion != HostConstants.ProtocolVersion)
                    throw new InvalidOperationException($"Unsupported IPC protocol version {req.ProtocolVersion}.");
                return HostJson.ToElement(new HelloResponse(
                    HostConstants.ProtocolVersion,
                    Environment.ProcessId,
                    FloudProfile.StateDirectory,
                    backend.IsOpen));
            }
            case "Host.GetSettings":
                return HostJson.ToElement(getSettings());
            case "Host.SetSettings":
            {
                var settings = HostJson.Deserialize<HostSettings>(payload) ?? new HostSettings();
                await updateSettings(settings).ConfigureAwait(false);
                return null;
            }

            // Account & Session
            case "Session.Open":
                return HostJson.ToElement(await backend.OpenAsync().ConfigureAwait(false));
            case "Session.HasSession":
                return HostJson.ToElement(await backend.HasSessionAsync().ConfigureAwait(false));
            case "Session.Restore":
                return HostJson.ToElement(await backend.RestoreAsync().ConfigureAwait(false));
            case "Session.SignIn":
            {
                var req = HostJson.Deserialize<SignInRequest>(payload);
                SessionRoute route = await backend.SignInAsync(req.Id, req.Password).ConfigureAwait(false);
                if (route == SessionRoute.Library)
                    await broadcastAccountState(clientId, new HostAccountStateEvent(CloudAccountEventKind.SignedIn)).ConfigureAwait(false);
                return HostJson.ToElement(route);
            }
            case "Session.VerificationOptions":
                return HostJson.ToElement(await backend.VerificationOptionsAsync().ConfigureAwait(false));
            case "Session.SendCode":
            {
                var req = HostJson.Deserialize<SendCodeRequest>(payload);
                await backend.SendCodeAsync(req.PhoneId).ConfigureAwait(false);
                return null;
            }
            case "Session.Verify":
            {
                var req = HostJson.Deserialize<VerifyRequest>(payload);
                SessionRoute route = await backend.VerifyAsync(req.Code, req.PhoneId).ConfigureAwait(false);
                if (route == SessionRoute.Library)
                    await broadcastAccountState(clientId, new HostAccountStateEvent(CloudAccountEventKind.SignedIn)).ConfigureAwait(false);
                return HostJson.ToElement(route);
            }
            case "Session.Access":
            {
                ReadAccess access = await backend.AccessAsync().ConfigureAwait(false);
                if (access.State == ReadAccessState.Open)
                    await broadcastAccountState(clientId, new HostAccountStateEvent(CloudAccountEventKind.SignedIn)).ConfigureAwait(false);
                return HostJson.ToElement(access);
            }
            case "Session.RequestAccess":
            {
                ReadAccess access = await backend.RequestAccessAsync().ConfigureAwait(false);
                if (access.State == ReadAccessState.Open)
                    await broadcastAccountState(clientId, new HostAccountStateEvent(CloudAccountEventKind.SignedIn)).ConfigureAwait(false);
                return HostJson.ToElement(access);
            }
            case "Session.FollowAccess":
            {
                ReadAccess access = await backend.FollowAccessAsync().ConfigureAwait(false);
                if (access.State == ReadAccessState.Open)
                    await broadcastAccountState(clientId, new HostAccountStateEvent(CloudAccountEventKind.SignedIn)).ConfigureAwait(false);
                return HostJson.ToElement(access);
            }
            case "Session.AccountInfo":
                return HostJson.ToElement(await backend.AccountInfoAsync().ConfigureAwait(false));
            case "Session.Profile":
                return HostJson.ToElement(await backend.AccountProfileAsync().ConfigureAwait(false));
            case "Session.Avatar":
                return HostJson.ToElement(await backend.AccountAvatarAsync().ConfigureAwait(false));
            case "Session.Resume":
            {
                bool resumed = await backend.ResumeSessionAsync().ConfigureAwait(false);
                if (resumed)
                    await broadcastAccountState(clientId, new HostAccountStateEvent(CloudAccountEventKind.SignedIn)).ConfigureAwait(false);
                return HostJson.ToElement(resumed);
            }
            case "Session.EnsureSession":
                return HostJson.ToElement(await backend.EnsureSessionAsync().ConfigureAwait(false));
            case "Session.Disconnect":
                // In shared-host mode, an unauthenticated client closing Welcome does not kill the host for other apps.
                return null;
            case "Session.SignOut":
            {
                var req = HostJson.Deserialize<SignOutRequest>(payload);
                await pushHub.ResetForSignOutAsync().ConfigureAwait(false);
                await backend.SignOutAsync(req.ForgetLocalData).ConfigureAwait(false);
                await broadcastAccountState(clientId, new HostAccountStateEvent(CloudAccountEventKind.SignedOut)).ConfigureAwait(false);
                return null;
            }

            // Notes
            case "Notes.Folders":
                return HostJson.ToElement(await backend.NoteFoldersAsync().ConfigureAwait(false));
            case "Notes.Tags":
                return HostJson.ToElement(await backend.NoteTagsAsync().ConfigureAwait(false));
            case "Notes.List":
            {
                var req = HostJson.Deserialize<NotesQueryRequest>(payload);
                return HostJson.ToElement(await backend.NotesAsync(req.Folder, req.Query).ConfigureAwait(false));
            }
            case "Notes.Get":
                return HostJson.ToElement(await backend.NoteAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Notes.Attachment":
                return HostJson.ToElement(await backend.NoteAttachmentAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Notes.FirstPictures":
                return HostJson.ToElement(await backend.NoteFirstPicturesAsync().ConfigureAwait(false));
            case "Notes.RenderDrawingInk":
            {
                var req = HostJson.Deserialize<RenderDrawingInkRequest>(payload);
                await backend.RenderDrawingInkAsync(req.SourcePath, req.DestinationPath, req.DarkMode).ConfigureAwait(false);
                return null;
            }
            case "Notes.AttachmentBytes":
            {
                var req = HostJson.Deserialize<NoteAttachmentBytesRequest>(payload);
                return HostJson.ToElement(await backend.NoteAttachmentBytesAsync(req.Id, req.Part).ConfigureAwait(false));
            }
            case "Notes.CheckItem":
            {
                var req = HostJson.Deserialize<CheckNoteItemRequest>(payload);
                return HostJson.ToElement(await backend.CheckNoteItemAsync(req.Original, req.Offset, req.IsChecked).ConfigureAwait(false));
            }
            case "Notes.RefreshSelected":
                return HostJson.ToElement(await backend.RefreshSelectedNoteAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Notes.Table":
                return HostJson.ToElement(await backend.NoteTableAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Notes.Create":
            {
                var req = HostJson.Deserialize<CreateNoteRequest>(payload);
                return HostJson.ToElement(await backend.CreateNoteAsync(req.Text, req.Folder).ConfigureAwait(false));
            }
            case "Notes.Save":
            {
                var req = HostJson.Deserialize<SaveNoteRequest>(payload);
                await backend.SaveNoteAsync(req.Original, req.Text).ConfigureAwait(false);
                return null;
            }
            case "Notes.StoreFormatted":
            {
                var req = HostJson.Deserialize<StoreFormattedNoteRequest>(payload);
                return HostJson.ToElement(await backend.StoreFormattedNoteAsync(req.Original, req.Text, req.Spans, req.FolderId).ConfigureAwait(false));
            }
            case "Notes.SetTableCell":
            {
                var req = HostJson.Deserialize<SetNoteTableCellRequest>(payload);
                return HostJson.ToElement(await backend.SetNoteTableCellAsync(req.Id, req.Row, req.Column, req.Text).ConfigureAwait(false));
            }
            case "Notes.Pin":
            {
                var req = HostJson.Deserialize<PinNoteRequest>(payload);
                await backend.PinNoteAsync(req.Id, req.Pinned).ConfigureAwait(false);
                return null;
            }
            case "Notes.Move":
            {
                var req = HostJson.Deserialize<MoveNoteRequest>(payload);
                await backend.MoveNoteAsync(req.Id, req.Folder).ConfigureAwait(false);
                return null;
            }
            case "Notes.Trash":
                await backend.TrashNoteAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;
            case "Notes.RestoreFromTrash":
            {
                var req = HostJson.Deserialize<RestoreNoteRequest>(payload);
                await backend.RestoreNoteFromTrashAsync(req.Id, req.FolderId).ConfigureAwait(false);
                return null;
            }
            case "Notes.DeletePermanently":
                await backend.DeleteNotePermanentlyAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;
            case "Notes.PasswordHint":
                return HostJson.ToElement(await backend.NotePasswordHintAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Notes.OpenLocked":
            {
                var req = HostJson.Deserialize<OpenLockedNoteRequest>(payload);
                return HostJson.ToElement(await backend.OpenLockedNoteAsync(req.Id, req.Password).ConfigureAwait(false));
            }
            case "Notes.Unlock":
            {
                var req = HostJson.Deserialize<UnlockNoteRequest>(payload);
                return HostJson.ToElement(await backend.UnlockNoteAsync(req.Id, req.Password).ConfigureAwait(false));
            }
            case "Notes.LockAll":
                await backend.LockAllNotesAsync().ConfigureAwait(false);
                return null;
            case "Notes.ExportMarkdown":
                return HostJson.ToElement(await backend.ExportNoteMarkdownAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Notes.AddAttachment":
            {
                var req = HostJson.Deserialize<AddNoteAttachmentRequest>(payload);
                return HostJson.ToElement(await backend.AddNoteAttachmentAsync(req.Original, req.FilePath, req.OffsetUtf16).ConfigureAwait(false));
            }
            case "Notes.RemoveAttachment":
            {
                var req = HostJson.Deserialize<RemoveNoteAttachmentRequest>(payload);
                await backend.RemoveNoteAttachmentAsync(req.Original, req.AttachmentId).ConfigureAwait(false);
                return null;
            }
            case "Notes.CreateFolder":
                await backend.CreateNoteFolderAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;
            case "Notes.RenameFolder":
            {
                var req = HostJson.Deserialize<RenameItemRequest>(payload);
                await backend.RenameNoteFolderAsync(req.Id, req.Name).ConfigureAwait(false);
                return null;
            }
            case "Notes.DeleteEmptyFolder":
                await backend.DeleteEmptyNoteFolderAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;

            // Reminders
            case "Reminders.Lists":
                return HostJson.ToElement(await backend.ReminderListsAsync().ConfigureAwait(false));
            case "Reminders.Groups":
                return HostJson.ToElement(await backend.ReminderGroupsAsync().ConfigureAwait(false));
            case "Reminders.Sections":
                return HostJson.ToElement(await backend.ReminderSectionsAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Reminders.Counts":
                return HostJson.ToElement(await backend.ReminderCountsAsync().ConfigureAwait(false));
            case "Reminders.ByView":
                return HostJson.ToElement(await backend.RemindersAsync(HostJson.Deserialize<ReminderView>(payload)).ConfigureAwait(false));
            case "Reminders.ByList":
            {
                var req = HostJson.Deserialize<ListRemindersRequest>(payload);
                return HostJson.ToElement(await backend.ListRemindersAsync(req.Id, req.IncludeCompleted).ConfigureAwait(false));
            }
            case "Reminders.Search":
                return HostJson.ToElement(await backend.SearchRemindersAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Reminders.EndingRepeatingIds":
                return HostJson.ToElement(await backend.EndingRepeatingReminderIdsAsync().ConfigureAwait(false));
            case "Reminders.Detail":
                return HostJson.ToElement(await backend.ReminderDetailAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Reminders.More":
            {
                var req = HostJson.Deserialize<ReminderMoreRequest>(payload);
                return HostJson.ToElement(await backend.ReminderMoreAsync(req.Id, req.FetchUrgent).ConfigureAwait(false));
            }
            case "Reminders.Marks":
                return HostJson.ToElement(await backend.ReminderMarksAsync(HostJson.Deserialize<IReadOnlyList<string>>(payload)).ConfigureAwait(false));
            case "Reminders.Tags":
                return HostJson.ToElement(await backend.ReminderTagsAsync().ConfigureAwait(false));
            case "Reminders.ByTag":
                return HostJson.ToElement(await backend.RemindersByTagAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Reminders.Extras":
                return HostJson.ToElement(await backend.ReminderExtrasAsync().ConfigureAwait(false));
            case "Reminders.SmartLists":
                return HostJson.ToElement(await backend.ReminderSmartListsAsync().ConfigureAwait(false));
            case "Reminders.SmartListReminders":
                return HostJson.ToElement(await backend.SmartListRemindersAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Reminders.DueBetween":
            {
                var req = HostJson.Deserialize<RemindersDueBetweenRequest>(payload);
                return HostJson.ToElement(await backend.RemindersDueBetweenAsync(req.FromUnixSeconds, req.ToUnixSeconds).ConfigureAwait(false));
            }
            case "Reminders.AttachmentBytes":
                return HostJson.ToElement(await backend.ReminderAttachmentBytesAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Reminders.CreateSimple":
            {
                var req = HostJson.Deserialize<CreateReminderSimpleRequest>(payload);
                return HostJson.ToElement(await backend.CreateReminderAsync(req.List, req.Title, req.Due, req.AllDay).ConfigureAwait(false));
            }
            case "Reminders.CreateOptions":
                return HostJson.ToElement(await backend.CreateReminderAsync(HostJson.Deserialize<ReminderCreateOptions>(payload)).ConfigureAwait(false));
            case "Reminders.Update":
            {
                var req = HostJson.Deserialize<UpdateReminderRequest>(payload);
                await backend.UpdateReminderAsync(req.Id, req.Update).ConfigureAwait(false);
                return null;
            }
            case "Reminders.Complete":
            {
                var req = HostJson.Deserialize<CompleteReminderRequest>(payload);
                await backend.CompleteReminderAsync(req.Id, req.Completed).ConfigureAwait(false);
                return null;
            }
            case "Reminders.Delete":
                await backend.DeleteReminderAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;
            case "Reminders.DeleteWithUndo":
                return HostJson.ToElement(await backend.DeleteReminderWithUndoAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false));
            case "Reminders.RestoreDeleted":
                await backend.RestoreDeletedReminderAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;
            case "Reminders.CountCompleted":
            {
                var req = HostJson.Deserialize<ClearCompletedRequest>(payload);
                DateTimeOffset? before = req.CompletedBeforeUnixSeconds is long ts
                    ? DateTimeOffset.FromUnixTimeSeconds(ts)
                    : null;
                return HostJson.ToElement(await backend.CountCompletedRemindersAsync(req.ListId, before).ConfigureAwait(false));
            }
            case "Reminders.ClearCompleted":
            {
                var req = HostJson.Deserialize<ClearCompletedRequest>(payload);
                DateTimeOffset? before = req.CompletedBeforeUnixSeconds is long ts
                    ? DateTimeOffset.FromUnixTimeSeconds(ts)
                    : null;
                return HostJson.ToElement(await backend.ClearCompletedRemindersAsync(req.ListId, before).ConfigureAwait(false));
            }
            case "Reminders.SetListSorting":
            {
                var req = HostJson.Deserialize<SetReminderListSortingRequest>(payload);
                await backend.SetReminderListSortingAsync(req.ListId, req.Sorting).ConfigureAwait(false);
                return null;
            }
            case "Reminders.DueAlarms":
                return HostJson.ToElement(await backend.ReminderDueAlarmsAsync(HostJson.Deserialize<long>(payload)).ConfigureAwait(false));
            case "Reminders.NextAlarmAfter":
                return HostJson.ToElement(await backend.NextReminderAlarmAfterAsync(HostJson.Deserialize<long>(payload)).ConfigureAwait(false));
            case "Reminders.MarkAlarmFired":
            {
                var req = HostJson.Deserialize<MarkAlarmFiredRequest>(payload);
                await backend.MarkReminderAlarmFiredAsync(req.Key, req.FiresAtUnixSeconds, req.NowUnixSeconds).ConfigureAwait(false);
                return null;
            }
            case "Reminders.Snooze":
            {
                var req = HostJson.Deserialize<SnoozeReminderRequest>(payload);
                await backend.SnoozeReminderAsync(req.Id, req.UntilUnixSeconds).ConfigureAwait(false);
                return null;
            }
            case "Reminders.SetRepeat":
            {
                var req = HostJson.Deserialize<SetReminderRepeatRequest>(payload);
                await backend.SetReminderRepeatAsync(req.Id, req.Frequency, req.Interval, req.EndAtUnixSeconds, req.DaysOfWeek).ConfigureAwait(false);
                return null;
            }
            case "Reminders.Reorder":
            {
                var req = HostJson.Deserialize<ReorderReminderRequest>(payload);
                await backend.ReorderReminderAsync(req.ListId, req.Id, req.BeforeId).ConfigureAwait(false);
                return null;
            }
            case "Reminders.AddTag":
            {
                var req = HostJson.Deserialize<ReminderTagRequest>(payload);
                await backend.AddReminderTagAsync(req.Id, req.TagName).ConfigureAwait(false);
                return null;
            }
            case "Reminders.RemoveTag":
            {
                var req = HostJson.Deserialize<ReminderTagRequest>(payload);
                await backend.RemoveReminderTagAsync(req.Id, req.TagName).ConfigureAwait(false);
                return null;
            }
            case "Reminders.SetUrl":
            {
                var req = HostJson.Deserialize<SetReminderUrlRequest>(payload);
                await backend.SetReminderUrlAsync(req.Id, req.Url).ConfigureAwait(false);
                return null;
            }
            case "Reminders.SetEarlyAlert":
            {
                var req = HostJson.Deserialize<SetReminderEarlyAlertRequest>(payload);
                await backend.SetReminderEarlyAlertAsync(req.Id, req.Count, req.Unit).ConfigureAwait(false);
                return null;
            }
            case "Reminders.CreateSection":
            {
                var req = HostJson.Deserialize<CreateSectionRequest>(payload);
                return HostJson.ToElement(await backend.CreateReminderSectionAsync(req.ListId, req.Title).ConfigureAwait(false));
            }
            case "Reminders.RenameSection":
            {
                var req = HostJson.Deserialize<RenameItemRequest>(payload);
                await backend.RenameReminderSectionAsync(req.Id, req.Name).ConfigureAwait(false);
                return null;
            }
            case "Reminders.MoveToSection":
            {
                var req = HostJson.Deserialize<MoveToSectionRequest>(payload);
                await backend.MoveReminderToSectionAsync(req.ListId, req.Id, req.SectionId).ConfigureAwait(false);
                return null;
            }
            case "Reminders.DeleteSection":
            {
                var req = HostJson.Deserialize<DeleteSectionRequest>(payload);
                await backend.DeleteReminderSectionAsync(req.ListId, req.SectionId).ConfigureAwait(false);
                return null;
            }
            case "Reminders.ReorderSections":
            {
                var req = HostJson.Deserialize<ReorderSectionsRequest>(payload);
                await backend.ReorderReminderSectionsAsync(req.ListId, req.OrderedSectionIds).ConfigureAwait(false);
                return null;
            }
            case "Reminders.CreateList":
                await backend.CreateReminderListAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;
            case "Reminders.CreateListWithColour":
            {
                var req = HostJson.Deserialize<CreateReminderListRequest>(payload);
                return HostJson.ToElement(await backend.CreateReminderListAsync(req.Name, req.ColourName).ConfigureAwait(false));
            }
            case "Reminders.RenameList":
            {
                var req = HostJson.Deserialize<RenameItemRequest>(payload);
                await backend.RenameReminderListAsync(req.Id, req.Name).ConfigureAwait(false);
                return null;
            }
            case "Reminders.ColourList":
            {
                var req = HostJson.Deserialize<ColourReminderListRequest>(payload);
                await backend.ColourReminderListAsync(req.Id, req.Colour).ConfigureAwait(false);
                return null;
            }
            case "Reminders.DeleteList":
                await backend.DeleteReminderListAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;
            case "Reminders.DeleteEmptyList":
                await backend.DeleteEmptyReminderListAsync(HostJson.Deserialize<string>(payload)).ConfigureAwait(false);
                return null;

            // Sync & Outbox
            case "Sync.RefusedChanges":
                return HostJson.ToElement(await backend.RefusedChangesAsync().ConfigureAwait(false));
            case "Sync.ResendRefused":
                return HostJson.ToElement(await backend.ResendRefusedChangeAsync(HostJson.Deserialize<long>(payload)).ConfigureAwait(false));
            case "Sync.DiscardRefused":
                await backend.DiscardRefusedChangeAsync(HostJson.Deserialize<long>(payload)).ConfigureAwait(false);
                return null;
            case "Sync.PendingCount":
            {
                var req = HostJson.Deserialize<PendingCountRequest>(payload);
                return HostJson.ToElement(await backend.PendingAsync(req.Library).ConfigureAwait(false));
            }
            case "Sync.PendingChanges":
            {
                var req = HostJson.Deserialize<PendingCountRequest>(payload);
                return HostJson.ToElement(await backend.PendingChangesAsync(req.Library).ConfigureAwait(false));
            }
            case "Sync.AppleReachable":
                return HostJson.ToElement(await backend.AppleReachableAsync().ConfigureAwait(false));
            case "Sync.DrainOutbox":
                return HostJson.ToElement(await backend.DrainOutboxAsync(HostJson.Deserialize<CloudLibrary>(payload)).ConfigureAwait(false));
            case "Sync.PullIncremental":
                return HostJson.ToElement(await backend.PullIncrementalAsync(HostJson.Deserialize<CloudLibrary>(payload)).ConfigureAwait(false));
            case "Sync.Full":
            {
                var req = HostJson.Deserialize<SyncRequest>(payload);
                return HostJson.ToElement(await backend.SyncAsync(req.Library, req.UploadPendingChanges).ConfigureAwait(false));
            }

            // Push Hub
            case "Push.Subscribe":
            {
                var req = HostJson.Deserialize<PushSubscribeRequest>(payload);
                await pushHub.SubscribeAsync(clientId, req.Library, req.Presence).ConfigureAwait(false);
                return null;
            }
            case "Push.Unsubscribe":
            {
                var lib = HostJson.Deserialize<CloudLibrary>(payload);
                await pushHub.UnsubscribeAsync(clientId, lib).ConfigureAwait(false);
                return null;
            }
            case "Push.SetPresence":
            {
                var req = HostJson.Deserialize<PushPresenceRequest>(payload);
                pushHub.UpdatePresence(clientId, req.Library, req.Presence);
                return null;
            }
            case "Push.Wake":
                pushHub.Wake();
                return null;

            default:
                throw new InvalidOperationException($"Unknown Floud.Host IPC method: {method}");
        }
    }

    private static bool MayAffectReminderAlarms(string method) => method is
        "Session.Restore" or "Session.SignIn" or "Session.Verify" or "Session.RequestAccess" or "Session.FollowAccess"
        or "Sync.PullIncremental" or "Sync.Full"
        or "Reminders.Create" or "Reminders.CreateWithOptions" or "Reminders.Update"
        or "Reminders.Complete" or "Reminders.Delete" or "Reminders.DeleteWithUndo" or "Reminders.RestoreDeleted"
        or "Reminders.Snooze" or "Reminders.SetEarlyAlert" or "Reminders.SetRepeat" or "Reminders.ClearCompleted";
}
