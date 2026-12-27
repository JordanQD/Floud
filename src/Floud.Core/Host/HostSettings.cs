using System.Text.Json;

namespace Floud.Core.Host;

/// <summary>
/// Shared background-sync preferences persisted alongside the user's Floud profile
/// so Floud.Notes, Floud.Reminders, and Floud.Host always share the same configuration.
/// </summary>
public sealed record HostSettings(
    bool KeepRunningInBackground = true,
    bool RemindersNotificationsEnabled = true,
    string? RemindersAumid = null,
    string[]? NotesFolderOrder = null,
    bool AutoDownloadUpdates = true,
    bool ShowUpdateNotifications = true,
    long? LastUpdateCheckUnixSeconds = null);

public static class HostSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static string SettingsPath => Path.Combine(
        Path.GetDirectoryName(FloudProfile.StateDirectory) ?? FloudProfile.StateDirectory,
        "host-settings.json");

    public static HostSettings Load()
    {
        try
        {
            string path = SettingsPath;
            if (!File.Exists(path))
                return new HostSettings();

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<HostSettings>(json, JsonOptions) ?? new HostSettings();
        }
        catch
        {
            return new HostSettings();
        }
    }

    public static void Save(HostSettings settings)
    {
        try
        {
            string path = SettingsPath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
        }
    }
}
