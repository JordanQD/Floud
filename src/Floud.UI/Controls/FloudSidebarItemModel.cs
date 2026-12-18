// Sidebar architecture adapted from files-community/Files SidebarView (MIT License).
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace Floud.UI.Controls;

public sealed partial class FloudSidebarItemModel : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public bool IsSeparator { get; set; }
    public bool IsHeader { get; set; }
    public bool IsExpandable { get; set; }
    public bool IsSelectable { get; set; } = true;
    public bool CanReorder { get; set; }
    public double IndentWidth { get; set; }
    public string? IconGlyph { get; set; }
    public Func<UIElement>? CustomIconFactory { get; set; }
    public bool IsShared { get; set; }
    public string? SharedBy { get; set; }
    public object? Tag { get; set; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }
}
