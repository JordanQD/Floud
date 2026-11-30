using Microsoft.UI.Xaml.Controls;

namespace Floud.UI;

public sealed partial class FoundationPage : Page
{
    internal FoundationViewModel ViewModel { get; }

    public FoundationPage(FoundationViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }
}
