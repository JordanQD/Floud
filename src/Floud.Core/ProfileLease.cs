namespace Floud.Core;

public static class ProfileLease
{
    /// <summary>Each cooperating process keeps this handle open until after SDK disposal.</summary>
    public static FileStream? TryAcquire(string profileDirectory)
    {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profileDirectory)) + ".floud-owner.lock";
        return TryAcquireFile(path);
    }

    public static FileStream? TryAcquireOnboarding() => TryAcquireFile(
        Path.Combine(Path.GetDirectoryName(FloudProfile.StateDirectory)!, "Onboarding.floud-owner.lock"));

    private static FileStream? TryAcquireFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33)
        {
            return null;
        }
    }
}
