namespace Floud.Notes.Library;

public sealed record NoteEntry(
    string Id,
    string FolderId,
    string Title,
    string Body,
    DateTimeOffset? Modified,
    bool IsPinned = false,
    bool IsLocked = false,
    bool IsTrashed = false)
{
    public string? CloudSnippet { get; init; }
    public string Summary => IsLocked ? string.Empty : CloudSnippet ?? Body.Split('\n', 2)[0].Trim();
    public string ModifiedDate => Modified?.ToLocalTime().ToString("d") ?? string.Empty;
    public string ModifiedDateTime => Modified?.ToLocalTime().ToString("g") ?? string.Empty;

    public override string ToString() => Title;
}
