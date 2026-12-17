using Floud.UI;
using Microsoft.UI.Xaml;

namespace Floud.Notes;

public sealed partial class MainWindow : Window
{
    public MainWindow(NotesWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Notes", "AppIcon.ico"));
        var workspace = new NotesWorkspacePage(viewModel, WinRT.Interop.WindowNative.GetWindowHandle(this));
        CloudWindow.Configure(this, workspace, workspace.AppTitleBar, viewModel.Text("AppTitle"),
            1210, 770, viewModel.Account, viewModel.IsPreview, workspace.SaveBeforeCloseAsync,
            viewModel, () => viewModel.IsReady || viewModel.HasLoadError);
    }
}
