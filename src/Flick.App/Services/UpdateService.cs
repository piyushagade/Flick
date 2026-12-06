using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Flick.Core.Services;

namespace Flick.App.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string LatestVersion,
    string ReleaseNotes,
    string HtmlUrl,
    ReleaseAssetInfo? Asset,
    string? ErrorMessage = null);

/// <summary>
/// Checks GitHub Releases for new versions and performs 1-click download, extraction, and relaunch.
/// </summary>
public sealed class UpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/piyushagade/Flick/releases/latest";

    public static UpdateService Instance { get; } = new();

    private readonly HttpClient _http;
    private bool _isBusy;

    public Version CurrentVersion { get; }
    public string CurrentVersionDisplay => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{Math.Max(0, CurrentVersion.Build)}";
    public UpdateCheckResult? LatestResult { get; private set; }

    public event Action<UpdateCheckResult>? UpdateStatusChanged;

    private UpdateService()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        CurrentVersion = ver is not null && ver.Major > 0
            ? new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build), 0)
            : new Version(1, 9, 0, 0);

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Flick", CurrentVersionDisplay));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var err = new UpdateCheckResult(
                    false,
                    CurrentVersionDisplay,
                    string.Empty,
                    "https://github.com/piyushagade/Flick/releases",
                    null,
                    $"GitHub returned HTTP {(int)response.StatusCode}.");
                LatestResult = err;
                UpdateStatusChanged?.Invoke(err);
                return err;
            }

            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            string body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl)
                ? urlEl.GetString() ?? "https://github.com/piyushagade/Flick/releases"
                : "https://github.com/piyushagade/Flick/releases";

            var assets = new List<ReleaseAssetInfo>();
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var assetEl in assetsEl.EnumerateArray())
                {
                    string name = assetEl.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                    string dl = assetEl.TryGetProperty("browser_download_url", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                    long size = assetEl.TryGetProperty("size", out var s) && s.TryGetInt64(out long sz) ? sz : 0;
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(dl))
                    {
                        assets.Add(new ReleaseAssetInfo(name, dl, size));
                    }
                }
            }

            bool isNewer = ReleaseVersionHelper.IsNewerVersion(tag, CurrentVersion);
            var bestAsset = ReleaseVersionHelper.SelectBestAsset(assets);
            var result = new UpdateCheckResult(
                isNewer,
                string.IsNullOrWhiteSpace(tag) ? CurrentVersionDisplay : tag,
                body.Trim(),
                htmlUrl,
                bestAsset);

            LatestResult = result;
            UpdateStatusChanged?.Invoke(result);
            return result;
        }
        catch (Exception ex)
        {
            var err = new UpdateCheckResult(
                false,
                CurrentVersionDisplay,
                string.Empty,
                "https://github.com/piyushagade/Flick/releases",
                null,
                ex.Message);
            LatestResult = err;
            UpdateStatusChanged?.Invoke(err);
            return err;
        }
    }

    public async Task<bool> DownloadAndInstallAsync(
        UpdateCheckResult update,
        IProgress<(double Percent, string Status)>? progress = null,
        CancellationToken ct = default)
    {
        if (_isBusy) return false;
        _isBusy = true;

        try
        {
            if (update.Asset is null)
            {
                progress?.Report((100, "Opening release page..."));
                Process.Start(new ProcessStartInfo(update.HtmlUrl) { UseShellExecute = true });
                return false;
            }

            string workDir = Path.Combine(Path.GetTempPath(), "FlickUpdate");
            try
            {
                if (Directory.Exists(workDir))
                {
                    Directory.Delete(workDir, recursive: true);
                }
            }
            catch
            {
                // Best effort cleanup
            }
            Directory.CreateDirectory(workDir);

            string localAssetPath = Path.Combine(workDir, update.Asset.Name);
            progress?.Report((0, $"Downloading {update.Asset.Name}..."));

            using (var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                dlClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Flick", CurrentVersionDisplay));
                using var response = await dlClient.GetAsync(update.Asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                long totalBytes = response.Content.Headers.ContentLength ?? update.Asset.SizeBytes;
                await using var netStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fileStream = new FileStream(localAssetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                var buffer = new byte[81920];
                long readTotal = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    readTotal += read;
                    if (totalBytes > 0)
                    {
                        double pct = Math.Clamp(readTotal * 100.0 / totalBytes, 0, 100);
                        progress?.Report((pct, $"Downloading {update.LatestVersion}... {pct:0}%"));
                    }
                    else
                    {
                        progress?.Report((50, $"Downloading {update.LatestVersion}... ({readTotal / 1024 / 1024.0:0.0} MB)"));
                    }
                }
            }

            progress?.Report((100, "Preparing installation..."));

            if (localAssetPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                string extractDir = Path.Combine(workDir, "extracted");
                ZipFile.ExtractToDirectory(localAssetPath, extractDir, overwriteFiles: true);

                string sourceRoot = FindExtractedAppRoot(extractDir);
                string targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                LaunchFolderSwapAndRestart(workDir, sourceRoot, targetDir);
                App.RequestExit();
                return true;
            }

            if (string.Equals(update.Asset.Name, "Flick.exe", StringComparison.OrdinalIgnoreCase))
            {
                string targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string singleFileDir = Path.Combine(workDir, "single");
                Directory.CreateDirectory(singleFileDir);
                File.Copy(localAssetPath, Path.Combine(singleFileDir, "Flick.exe"), overwrite: true);
                LaunchFolderSwapAndRestart(workDir, singleFileDir, targetDir);
                App.RequestExit();
                return true;
            }

            // Installer .exe (e.g. FlickSetup.exe)
            progress?.Report((100, "Launching installer..."));
            Process.Start(new ProcessStartInfo(localAssetPath) { UseShellExecute = true });
            App.RequestExit();
            return true;
        }
        finally
        {
            _isBusy = false;
        }
    }

    private static string FindExtractedAppRoot(string extractDir)
    {
        if (File.Exists(Path.Combine(extractDir, "Flick.exe")))
        {
            return extractDir;
        }

        foreach (string subDir in Directory.GetDirectories(extractDir))
        {
            if (File.Exists(Path.Combine(subDir, "Flick.exe")))
            {
                return subDir;
            }
        }

        return extractDir;
    }

    private static void LaunchFolderSwapAndRestart(string workDir, string sourceDir, string targetDir)
    {
        int pid = Environment.ProcessId;
        string scriptPath = Path.Combine(workDir, "apply_update.ps1");
        string escapedSource = sourceDir.Replace("'", "''");
        string escapedTarget = targetDir.Replace("'", "''");
        string escapedWork = workDir.Replace("'", "''");

        string script =
            "$ErrorActionPreference = 'SilentlyContinue'\r\n" +
            $"Wait-Process -Id {pid} -Timeout 20\r\n" +
            "Start-Sleep -Milliseconds 350\r\n" +
            $"Copy-Item -Path '{escapedSource}\\*' -Destination '{escapedTarget}' -Recurse -Force\r\n" +
            $"Start-Process -FilePath '{escapedTarget}\\Flick.exe'\r\n" +
            "Start-Sleep -Seconds 2\r\n" +
            $"Remove-Item -Path '{escapedWork}' -Recurse -Force\r\n";

        File.WriteAllText(scriptPath, script);

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }
}
