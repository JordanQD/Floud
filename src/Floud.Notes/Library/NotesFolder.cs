using CommunityToolkit.Mvvm.ComponentModel;

namespace Floud.Notes.Library;

public enum FolderKind
{
    All,
    Folder,
    Trash,
}

public sealed partial class NotesFolder(string id, string name, FolderKind kind, int count = 0) : ObservableObject
{
    public string Id { get; } = id;
    public FolderKind Kind { get; } = kind;

    [ObservableProperty]
    public partial string Name { get; set; } = name;

    [ObservableProperty]
    public partial int Count { get; set; } = count;
}
