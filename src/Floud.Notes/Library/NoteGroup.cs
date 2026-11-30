namespace Floud.Notes.Library;

public sealed class NoteGroup(string name, IEnumerable<NoteEntry> notes) : List<NoteEntry>(notes)
{
    public string Name { get; } = name;

    public override string ToString() => Name;
}
