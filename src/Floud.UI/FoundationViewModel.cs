using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Floud.Core;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Floud.UI;

public sealed partial class FoundationViewModel : ObservableObject
{
    private readonly ResourceLoader resources = new();

    [ObservableProperty]
    public partial string Status { get; private set; }

    public FoundationViewModel()
    {
        Title = resources.GetString("AppTitle");
        Status = resources.GetString("SdkChecking");
    }

    public string Title { get; }

    public async Task LoadAsync()
    {
        try
        {
            string version = await FloudProfile.GetSdkVersionAsync();
            Status = string.Format(CultureInfo.CurrentCulture, resources.GetString("SdkVersion"), version);
        }
        catch (Exception error) when (error is TypeInitializationException or DllNotFoundException
            or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException
            or PlatformNotSupportedException or Skykeep.Sdk.SkykeepException)
        {
            Status = resources.GetString("SdkUnavailable");
        }
    }
}
