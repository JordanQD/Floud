using System.Globalization;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using Floud.Core.Host;

namespace Floud.Core.Updating;

public sealed class AppUpdateService
{
    private const string LatestReleaseEndpoint = "https://api.github.com/repos/JordanQD/Floud/releases/latest";
    private const long AutoCheckIntervalSeconds = 24 * 60 * 60;

    public static AppUpdateService Shared { get; } = new();

    private readonly SemaphoreSlim gate = new(1, 1);
    private CancellationTokenSource? downloadCts;
    private AppUpdateSnapshot current = new(AppUpdateState.Idle);

    public AppUpdateSnapshot Current => current;

    public event EventHandler<AppUpdateSnapshot>? StateChanged;

    public static string UpdatesDirectory => Path.Combine(
        Path.GetDirectoryName(FloudProfile.StateDirectory) ?? FloudProfile.StateDirectory,
        "Updates");

    public void CleanupOldInstallers(Version currentVersion)
    {
        try
        {
            string dir = UpdatesDirectory;
            if (!Directory.Exists(dir))
                return;

            foreach (string file in Directory.EnumerateFiles(dir))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(file);
                    continue;
                }

                if (name.EndsWith(".msix", StringComparison.OrdinalIgnoreCase)
                    && TryParseVersionFromAssetName(name, out Version? fileVersion)
                    && fileVersion <= currentVersion)
                {
                    TryDeleteFile(file);
                }
            }
        }
        catch
        {
        }
    }

    public async Task<AppUpdateSnapshot> CheckForUpdatesAsync(
        Version currentVersion,
        bool isManual,
        bool isMeteredNetwork,
        CancellationToken cancellationToken = default)
    {
        HostSettings settings = HostSettingsStore.Load();
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!isManual && settings.LastUpdateCheckUnixSeconds is long last
            && nowUnix - last < AutoCheckIntervalSeconds)
        {
            return current;
        }

        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return current;

        AppReleaseInfo? releaseToAutoDownload = null;
        try
        {
            SetState(new AppUpdateSnapshot(AppUpdateState.Checking));

            using HttpClient http = CreateHttpClient(currentVersion);
            using HttpResponseMessage response = await http.GetAsync(LatestReleaseEndpoint, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            AppReleaseInfo? latest = ParseLatestRelease(json);

            HostSettings updatedSettings = HostSettingsStore.Load() with { LastUpdateCheckUnixSeconds = nowUnix };
            HostSettingsStore.Save(updatedSettings);

            if (latest is null || latest.Version <= currentVersion)
            {
                SetState(new AppUpdateSnapshot(AppUpdateState.UpToDate, latest));
                return current;
            }

            string localPath = Path.Combine(UpdatesDirectory, latest.AssetName);
            if (File.Exists(localPath) && (latest.AssetSize <= 0 || new FileInfo(localPath).Length == latest.AssetSize))
            {
                SetState(new AppUpdateSnapshot(AppUpdateState.ReadyToInstall, latest, 100, localPath));
                return current;
            }

            SetState(new AppUpdateSnapshot(AppUpdateState.UpdateAvailable, latest));
            if (updatedSettings.AutoDownloadUpdates && !isMeteredNetwork)
                releaseToAutoDownload = latest;
        }
        catch (OperationCanceledException)
        {
            SetState(new AppUpdateSnapshot(AppUpdateState.Idle));
        }
        catch (Exception ex)
        {
            SetState(new AppUpdateSnapshot(AppUpdateState.Error, ErrorMessage: ex.Message));
        }
        finally
        {
            gate.Release();
        }

        if (releaseToAutoDownload is not null)
            return await DownloadUpdateAsync(currentVersion, cancellationToken).ConfigureAwait(false);

        return current;
    }

    public async Task<AppUpdateSnapshot> DownloadUpdateAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        AppReleaseInfo? release = current.Release;
        if (release is null)
            return current;

        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return current;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        downloadCts = linkedCts;
        string? partPath = null;
        try
        {
            Directory.CreateDirectory(UpdatesDirectory);
            string finalPath = Path.Combine(UpdatesDirectory, release.AssetName);
            if (File.Exists(finalPath) && (release.AssetSize <= 0 || new FileInfo(finalPath).Length == release.AssetSize))
            {
                SetState(new AppUpdateSnapshot(AppUpdateState.ReadyToInstall, release, 100, finalPath));
                return current;
            }

            partPath = finalPath + ".part";
            TryDeleteFile(partPath);
            SetState(new AppUpdateSnapshot(AppUpdateState.Downloading, release, 0));

            using HttpClient http = CreateHttpClient(currentVersion);
            http.Timeout = TimeSpan.FromMinutes(15);
            using HttpResponseMessage response = await http.GetAsync(
                release.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                linkedCts.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? release.AssetSize;
            await using Stream input = await response.Content.ReadAsStreamAsync(linkedCts.Token).ConfigureAwait(false);
            await using (FileStream output = new(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long received = 0;
                int lastReportedPercent = -1;

                while (true)
                {
                    int read = await input.ReadAsync(buffer, linkedCts.Token).ConfigureAwait(false);
                    if (read <= 0)
                        break;

                    await output.WriteAsync(buffer.AsMemory(0, read), linkedCts.Token).ConfigureAwait(false);
                    received += read;

                    if (totalBytes > 0)
                    {
                        int percent = (int)Math.Clamp(received * 100L / totalBytes, 0, 100);
                        if (percent != lastReportedPercent)
                        {
                            lastReportedPercent = percent;
                            SetState(new AppUpdateSnapshot(AppUpdateState.Downloading, release, percent));
                        }
                    }
                }
            }

            File.Move(partPath, finalPath, overwrite: true);
            partPath = null;
            SetState(new AppUpdateSnapshot(AppUpdateState.ReadyToInstall, release, 100, finalPath));
            return current;
        }
        catch (OperationCanceledException)
        {
            if (partPath is not null)
                TryDeleteFile(partPath);
            SetState(new AppUpdateSnapshot(AppUpdateState.UpdateAvailable, release));
            return current;
        }
        catch (Exception ex)
        {
            if (partPath is not null)
                TryDeleteFile(partPath);
            SetState(new AppUpdateSnapshot(AppUpdateState.Error, release, ErrorMessage: ex.Message));
            return current;
        }
        finally
        {
            downloadCts = null;
            gate.Release();
        }
    }

    public void CancelDownload()
    {
        try
        {
            downloadCts?.Cancel();
        }
        catch
        {
        }
    }

    private void SetState(AppUpdateSnapshot snapshot)
    {
        current = snapshot;
        StateChanged?.Invoke(this, snapshot);
    }

    private static HttpClient CreateHttpClient(Version currentVersion)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Floud", currentVersion.ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static AppReleaseInfo? ParseLatestRelease(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (root.TryGetProperty("draft", out JsonElement draft) && draft.GetBoolean())
            return null;

        string? tag = root.TryGetProperty("tag_name", out JsonElement tagEl) ? tagEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag) || !TryParseTagVersion(tag, out Version? version))
            return null;

        string htmlUrl = root.TryGetProperty("html_url", out JsonElement htmlEl)
            ? htmlEl.GetString() ?? "https://github.com/JordanQD/Floud/releases"
            : "https://github.com/JordanQD/Floud/releases";
        string body = root.TryGetProperty("body", out JsonElement bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;

        string archTag = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? "arm64"
            : "x64";
        string fullSuffix = $"_{archTag}.msix";
        string liteSuffix = $"_{archTag}_Lite.msix";
        bool preferLite = !File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"));

        if (!root.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
            return null;

        AppReleaseInfo? fullAsset = null;
        AppReleaseInfo? liteAsset = null;
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            string? name = asset.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString() : null;
            string? downloadUrl = asset.TryGetProperty("browser_download_url", out JsonElement urlEl) ? urlEl.GetString() : null;
            long size = asset.TryGetProperty("size", out JsonElement sizeEl) && sizeEl.TryGetInt64(out long s) ? s : 0;

            if (string.IsNullOrWhiteSpace(name)
                || string.IsNullOrWhiteSpace(downloadUrl)
                || !name.StartsWith("Floud_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.EndsWith(liteSuffix, StringComparison.OrdinalIgnoreCase))
                liteAsset ??= new AppReleaseInfo(version, tag, htmlUrl, name, downloadUrl, size, body);
            else if (name.EndsWith(fullSuffix, StringComparison.OrdinalIgnoreCase))
                fullAsset ??= new AppReleaseInfo(version, tag, htmlUrl, name, downloadUrl, size, body);
        }

        return preferLite ? (liteAsset ?? fullAsset) : (fullAsset ?? liteAsset);
    }

    public static bool TryParseTagVersion(string tag, out Version version)
    {
        string trimmed = tag.Trim().TrimStart('v', 'V');
        int dash = trimmed.IndexOf('-');
        if (dash >= 0)
            trimmed = trimmed[..dash];

        string[] parts = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is >= 2 and <= 4)
        {
            int[] nums = [0, 0, 0, 0];
            bool ok = true;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out nums[i]))
                {
                    ok = false;
                    break;
                }
            }

            if (ok)
            {
                version = new Version(nums[0], nums[1], nums[2], nums[3]);
                return true;
            }
        }

        version = new Version(0, 0, 0, 0);
        return false;
    }

    private static bool TryParseVersionFromAssetName(string fileName, out Version version)
    {
        // Expected pattern: Floud_0.5.2.0_x64.msix
        string[] parts = fileName.Split('_');
        if (parts.Length >= 3 && TryParseTagVersion(parts[1], out version))
            return true;

        version = new Version(0, 0, 0, 0);
        return false;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
