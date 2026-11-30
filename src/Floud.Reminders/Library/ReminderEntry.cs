namespace Floud.Reminders.Library;

public sealed record ReminderEntry(
    string Id,
    string ListId,
    string Title,
    string Notes,
    DateOnly? Date = null,
    TimeOnly? Time = null,
    int Priority = 0,
    bool IsFlagged = false,
    bool IsCompleted = false)
{
    public override string ToString() => Title;
}

public sealed record ReminderRow(ReminderEntry Entry, string Metadata, string CompletionLabel, bool CanChange)
{
    public string Id => Entry.Id;
    public string Title => Entry.Title;
    public string Notes => Entry.Notes;
    public bool IsCompleted => Entry.IsCompleted;
    public bool IsFlagged => Entry.IsFlagged;
    public override string ToString() => Title;
}

public sealed record ReminderDestination(string Id, string Name, int Count, int? ColorIndex = null, string? CloudColor = null);
