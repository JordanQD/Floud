using Floud.UI;
using Microsoft.UI.Xaml;

namespace Floud.Reminders;

public sealed partial class MainWindow : Window
{
    public MainWindow(RemindersWorkspaceViewModel viewModel, FileStream? onboarding)
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        var workspace = new RemindersWorkspacePage(viewModel);
        CloudWindow.Configure(this, workspace, workspace.AppTitleBar, viewModel.Text("AppTitle"),
            1120, 740, viewModel.Account, onboarding);
    }
}
