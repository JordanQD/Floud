using Skykeep.Sdk;

namespace Floud.Core;

public static class FloudProfile
{
    public static string StateDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Floud", "Skykeep");

    internal static ICloudClient CreateClient() => new(StateDirectory);

    /// <summary>Reads the native engine version without opening the account or its state directory.</summary>
    public static async Task<string> GetSdkVersionAsync()
    {
        await using var client = CreateClient();
        return await client.Account.GetSdkVersionAsync().ConfigureAwait(false);
    }
}
