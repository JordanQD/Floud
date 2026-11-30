using System.Globalization;
using System.Text.Json;

namespace Floud.Notes.Library;

internal sealed record PreviewFolder(string Id, string Name);

internal sealed record NotesPreviewData(PreviewFolder[] Folders, NoteEntry[] Notes)
{
    public static async Task<NotesPreviewData> LoadAsync()
    {
        string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh-CN" : "en-US";
        string path = Path.Combine(AppContext.BaseDirectory, "Preview", $"Notes-{language}.json");
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<NotesPreviewData>(stream, JsonSerializerOptions.Web)
            ?? throw new JsonException("The preview library is empty.");
    }
}
