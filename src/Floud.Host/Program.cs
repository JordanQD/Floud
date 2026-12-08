using Floud.Core.Host;

namespace Floud.Host;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        using var instanceMutex = new Mutex(initiallyOwned: true, HostConstants.MutexName, out bool createdNew);
        if (!createdNew)
            return 0; // Another Floud.Host instance is already serving this user's profile.

        bool ipcLaunch = args.Any(arg => string.Equals(arg, "--ipc", StringComparison.OrdinalIgnoreCase));
        bool backgroundLaunch = !ipcLaunch || args.Any(arg => string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase));

        try
        {
            await using var server = new HostPipeServer();
            await server.RunAsync(backgroundLaunch).ConfigureAwait(false);
            return 0;
        }
        finally
        {
            try
            {
                instanceMutex.ReleaseMutex();
            }
            catch
            {
            }
        }
    }
}
