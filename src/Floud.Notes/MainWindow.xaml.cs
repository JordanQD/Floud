using Floud.UI;
using Microsoft.UI.Xaml;

namespace Floud.Notes;

public sealed partial class MainWindow : Window
{
    public MainWindow(NotesWorkspaceViewModel viewModel, FileStream? onboarding)
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        var workspace = new NotesWorkspacePage(viewModel, WinRT.Interop.WindowNative.GetWindowHandle(this));
        CloudWindow.Configure(this, workspace, workspace.AppTitleBar, viewModel.Text("AppTitle"),
            1210, 770, viewModel.Account, onboarding, workspace.SaveBeforeCloseAsync);
    }
}
