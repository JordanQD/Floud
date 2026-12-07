using System.Globalization;
using System.Text.Json;

namespace Floud.Reminders.Library;

internal sealed record PreviewLibrary(
    PreviewList[] Lists,
    PreviewReminder[] Reminders,
    PreviewGroup[]? Groups = null,
    PreviewSection[]? Sections = null,
    PreviewSmartList[]? SmartLists = null)
{
    public static async Task<PreviewLibrary> LoadAsync()
    {
        string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh-CN" : "en-US";
        await using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Preview", $"Reminders-{language}.json"));
        return await JsonSerializer.DeserializeAsync<PreviewLibrary>(stream, JsonSerializerOptions.Web)
            ?? throw new JsonException("The sample library is empty.");
    }
}

public sealed record PreviewGroup(string Id, string Name, long SortOrder = 0);

public sealed record PreviewSection(string Id, string ListId, string Title);

public sealed record PreviewSmartList(string Id, string Title, string? Colour = null, string? Emblem = null, string? TagFilter = null, bool Pinned = false);

public sealed record PreviewList(
    string Id,
    string Name,
    int ColorIndex,
    string? CloudColor = null,
    string? Emblem = null,
    string? GroupId = null,
    bool Pinned = false,
    long? PinnedAt = null,
    string? Sorting = null)
{
    public override string ToString() => Name;
}

internal sealed record PreviewReminder(
    string ListId,
    string Title,
    string Notes,
    int? DayOffset,
    int? Hour,
    int Priority,
    bool IsFlagged,
    bool IsCompleted,
    string? Id = null,
    string? ParentId = null,
    string? SectionId = null,
    long? RecurFrequency = null,
    long? RecurInterval = null,
    long[]? DaysOfWeek = null,
    string[]? Tags = null,
    string? Url = null,
    long? EarlyAlertCount = null,
    long? EarlyAlertUnit = null,
    bool IsUrgent = false,
    string? LocationText = null,
    string? MessagingText = null);
