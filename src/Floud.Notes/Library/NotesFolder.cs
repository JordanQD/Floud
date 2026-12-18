using CommunityToolkit.Mvvm.ComponentModel;

namespace Floud.Notes.Library;

public enum FolderKind
{
    All,
    Folder,
    Trash,
    Tag,
}

public sealed partial class NotesFolder(string id, string name, FolderKind kind, int count = 0, string? sharedBy = null, bool isDefault = false) : ObservableObject
{
    public string Id { get; } = id;
    public FolderKind Kind { get; } = kind;
    public string? SharedBy { get; } = sharedBy;
    public bool IsShared => SharedBy is not null;
    public bool IsDefault { get; } = isDefault;

    [ObservableProperty]
    public partial string Name { get; set; } = name;

    [ObservableProperty]
    public partial int Count { get; set; } = count;
}
