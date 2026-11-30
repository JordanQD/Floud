using Skykeep.Sdk;

namespace Floud.Core;

public static class FloudProfile
{
    /// <summary>Creates a client for Floud's existing local profile. The host owns its lifetime.</summary>
    public static ICloudClient CreateClient() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Floud", "Skykeep"));
}
