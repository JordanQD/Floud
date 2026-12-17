using Floud.UI;
using Microsoft.UI.Xaml;

namespace Floud.Reminders;

public sealed partial class MainWindow : Window
{
    public MainWindow(RemindersWorkspaceViewModel viewModel)
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Reminders", "AppIcon.ico"));
        var workspace = new RemindersWorkspacePage(viewModel);
        CloudWindow.Configure(this, workspace, workspace.AppTitleBar, viewModel.Text("AppTitle"),
            1120, 740, viewModel.Account, viewModel.IsPreview,
            workspaceReadySource: viewModel, isWorkspaceReady: () => viewModel.IsReady || viewModel.HasLoadError);
    }
}
