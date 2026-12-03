using System.Collections.ObjectModel;

namespace Floud.Notes.Library;

public sealed class NoteGroup(string name, IEnumerable<NoteEntry> notes) : ObservableCollection<NoteEntry>(notes)
{
    public string Name { get; } = name;

    public override string ToString() => Name;
}
