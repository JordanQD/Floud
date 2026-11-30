using System.Globalization;
using System.Text.Json;

namespace Floud.Reminders.Library;

internal sealed record PreviewLibrary(PreviewList[] Lists, PreviewReminder[] Reminders)
{
    public static async Task<PreviewLibrary> LoadAsync()
    {
        string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh-CN" : "en-US";
        await using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Preview", $"Reminders-{language}.json"));
        return await JsonSerializer.DeserializeAsync<PreviewLibrary>(stream, JsonSerializerOptions.Web)
            ?? throw new JsonException("The sample library is empty.");
    }
}

public sealed record PreviewList(string Id, string Name, int ColorIndex)
{
    public override string ToString() => Name;
}

internal sealed record PreviewReminder(string ListId, string Title, string Notes, int? DayOffset,
    int? Hour, int Priority, bool IsFlagged, bool IsCompleted);
