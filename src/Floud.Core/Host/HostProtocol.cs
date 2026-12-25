using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Skykeep.Sdk;

namespace Floud.Core.Host;

public static class HostConstants
{
    public const int ProtocolVersion = 1;
    public const int MaxFrameBytes = 64 * 1024 * 1024;
    public const string HostExecutableName = "Floud.Host.exe";

    public static string PipeName => BuildUserScopedName("Floud.Host.Ipc.v1");
    public static string MutexName => @"Local\" + BuildUserScopedName("Floud.Host.Instance.v1");

    private static string BuildUserScopedName(string prefix)
    {
        // Scope pipe and mutex per-user and per-profile directory so different users or test profiles never collide.
        string seed = $"{Environment.UserDomainName}\\{Environment.UserName}|{FloudProfile.StateDirectory}".ToUpperInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return $"{prefix}.{Convert.ToHexString(hash.AsSpan(0, 8))}";
    }
}

public static class HostJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static JsonElement? ToElement<T>(T value) =>
        value is null ? null : JsonSerializer.SerializeToElement(value, Options);

    public static T Deserialize<T>(JsonElement? element)
    {
        if (element is null || element.Value.ValueKind == JsonValueKind.Null)
            return default!;
        return element.Value.Deserialize<T>(Options)!;
    }
}

public sealed record IpcFrame(
    string Kind,
    long Id = 0,
    string? Method = null,
    string? Event = null,
    JsonElement? Payload = null,
    string? ErrorKind = null,
    string? ErrorMessage = null);

public static class IpcFraming
{
    public static async Task WriteFrameAsync(
        Stream stream,
        IpcFrame frame,
        SemaphoreSlim writeLock,
        CancellationToken cancellationToken = default)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(frame, HostJson.Options);
        if (body.Length > HostConstants.MaxFrameBytes)
            throw new InvalidOperationException($"IPC frame exceeds maximum size ({body.Length} bytes).");

        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);

        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    public static async Task<IpcFrame?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        byte[] header = new byte[4];
        int firstRead = await ReadUpToAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (firstRead == 0)
            return null; // Clean EOF
        if (firstRead < 4)
            throw new EndOfStreamException("Incomplete IPC frame header.");

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > HostConstants.MaxFrameBytes)
            throw new IOException($"Invalid IPC frame length: {length}.");

        byte[] body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<IpcFrame>(body, HostJson.Options)
            ?? throw new IOException("Empty IPC frame payload.");
    }

    private static async Task<int> ReadUpToAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                return total;
            total += read;
        }
        return total;
    }
}

public sealed class CloudHostException : InvalidOperationException
{
    public CloudHostException(string message, string? errorKind = null) : base(message)
    {
        ErrorKind = errorKind ?? "Skykeep";
    }

    public string ErrorKind { get; }
}

public enum CloudAccountEventKind { SignedIn, SignedOut }

public sealed record HostAccountStateEvent(CloudAccountEventKind Kind);

public sealed record HostPushEvent(CloudLibrary Library, PushNotification Notification);

public interface ICloudPushSubscription : IAsyncDisposable
{
    Task<PushNotification> NextEventAsync(int timeoutMs = 5_000, CancellationToken cancellationToken = default);
    void SetPresence(PushWindowPresence presence);
    void Wake();
    void Stop();
}

internal sealed class LocalPushSubscription : ICloudPushSubscription
{
    private readonly CloudPushWatcher inner;

    public LocalPushSubscription(CloudPushWatcher inner) => this.inner = inner;

    public Task<PushNotification> NextEventAsync(int timeoutMs = 5_000, CancellationToken cancellationToken = default) =>
        inner.NextEventAsync(timeoutMs, cancellationToken);

    public void SetPresence(PushWindowPresence presence) => inner.SetPresence(presence);
    public void Wake() => inner.Wake();
    public void Stop() => inner.Stop();
    public ValueTask DisposeAsync() => inner.DisposeAsync();
}

// IPC Request / Response DTOs
public sealed record HelloRequest(int ProtocolVersion, string ClientName, int ClientPid);
public sealed record HelloResponse(int ProtocolVersion, int HostPid, string StateDirectory, bool SessionOpen);
public sealed record SignInRequest(string Id, string Password);
public sealed record SendCodeRequest(ulong? PhoneId);
public sealed record VerifyRequest(string Code, ulong? PhoneId);
public sealed record SignOutRequest(bool ForgetLocalData);
public sealed record NotesQueryRequest(string? Folder, string Query);
public sealed record NoteTagGroup(string Tag, IReadOnlyList<string> NoteIds);
public sealed record NoteAttachmentBytesRequest(string Id, NoteAttachmentPart Part);
public sealed record RenderDrawingInkRequest(string SourcePath, string DestinationPath, bool DarkMode);
public sealed record CheckNoteItemRequest(NoteDocument Original, uint Offset, bool IsChecked);
public sealed record CreateNoteRequest(string Text, string? Folder);
public sealed record SaveNoteRequest(NoteDocument Original, string Text);
public sealed record StoreFormattedNoteRequest(NoteDocument? Original, string Text, IReadOnlyList<NoteSpan> Spans, string? FolderId);
public sealed record SetNoteTableCellRequest(string Id, uint Row, uint Column, string Text);
public sealed record PinNoteRequest(string Id, bool Pinned);
public sealed record MoveNoteRequest(string Id, string Folder);
public sealed record RestoreNoteRequest(string Id, string? FolderId);
public sealed record OpenLockedNoteRequest(string Id, string Password);
public sealed record UnlockNoteRequest(string Id, string? Password);
public sealed record AddNoteAttachmentRequest(NoteDocument Original, string FilePath, uint OffsetUtf16);
public sealed record RemoveNoteAttachmentRequest(NoteDocument Original, string AttachmentId);
public sealed record RenameItemRequest(string Id, string Name);
public sealed record ListRemindersRequest(string Id, bool IncludeCompleted);
public sealed record ReminderMoreRequest(string Id, bool FetchUrgent);
public sealed record RemindersDueBetweenRequest(long FromUnixSeconds, long ToUnixSeconds);
public sealed record CreateReminderSimpleRequest(string List, string Title, long? Due, bool AllDay);
public sealed record UpdateReminderRequest(string Id, ReminderUpdate Update);
public sealed record CompleteReminderRequest(string Id, bool Completed);
public sealed record ClearCompletedRequest(string ListId, long? CompletedBeforeUnixSeconds);
public sealed record SetReminderRepeatRequest(string Id, long? Frequency, long? Interval, long? EndAtUnixSeconds, IReadOnlyList<long>? DaysOfWeek);
public sealed record ReorderReminderRequest(string ListId, string Id, string? BeforeId);
public sealed record ReminderTagRequest(string Id, string TagName);
public sealed record SetReminderUrlRequest(string Id, string? Url);
public sealed record SetReminderEarlyAlertRequest(string Id, long? Count, long? Unit);
public sealed record CreateSectionRequest(string ListId, string Title);
public sealed record MoveToSectionRequest(string ListId, string Id, string? SectionId);
public sealed record DeleteSectionRequest(string ListId, string SectionId);
public sealed record ReorderSectionsRequest(string ListId, string[] OrderedSectionIds);
public sealed record CreateReminderListRequest(string Name, string? ColourName);
public sealed record ColourReminderListRequest(string Id, string Colour);
public sealed record SetReminderListSortingRequest(string ListId, string Sorting);
public sealed record MarkAlarmFiredRequest(string Key, long FiresAtUnixSeconds, long NowUnixSeconds);
public sealed record SnoozeReminderRequest(string Id, long UntilUnixSeconds);
public sealed record SyncRequest(CloudLibrary Library, bool UploadPendingChanges);
public sealed record PendingCountRequest(CloudLibrary? Library);
public sealed record PushSubscribeRequest(CloudLibrary Library, PushWindowPresence Presence);
public sealed record PushPresenceRequest(CloudLibrary Library, PushWindowPresence Presence);
public sealed record PushWakeRequest(CloudLibrary Library);
