using Floud.UI;
using Microsoft.UI.Xaml;

namespace Floud.Notes;

public partial class App : Application
{
    private MainWindow? window;

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool preview = args.Arguments.Trim().Equals("--preview", StringComparison.Ordinal)
            || Environment.GetCommandLineArgs().Skip(1).Contains("--preview", StringComparer.Ordinal);
        FileStream? onboarding = null;
        if (!preview && (onboarding = await CloudWindow.ClaimOnboardingAsync()) is null)
        {
            Exit();
            return;
        }

        window = new MainWindow(new NotesWorkspaceViewModel(preview), onboarding);
        window.Activate();
    }
}
