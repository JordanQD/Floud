using Floud.UI;
using Microsoft.UI.Xaml;

namespace Floud.Reminders;

public partial class App : Application
{
    private MainWindow? window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool preview = args.Arguments.Trim().Equals("--preview", StringComparison.Ordinal)
            || Environment.GetCommandLineArgs().Skip(1).Contains("--preview", StringComparer.Ordinal);

        window = new MainWindow(new RemindersWorkspaceViewModel(preview));
        window.Activate();
    }
}
