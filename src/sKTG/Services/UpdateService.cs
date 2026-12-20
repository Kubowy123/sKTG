using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using sKTG.Core.Updates;

namespace sKTG.Services;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable
}

public enum UpdateErrorKind
{
    Network,
    Http,
    InvalidRelease,
    NoInstaller,
    MissingChecksums,
    ChecksumMismatch,
    DownloadFailed,
    LaunchFailed
}

public sealed class UpdateException : Exception
{
    public UpdateErrorKind Kind { get; }

    public UpdateException(UpdateErrorKind kind, string message, Exception? inner = null) : base(message, inner)
        => Kind = kind;
}

public sealed record UpdateInfo(
    string Version,
    string TagName,
    string Title,
    string HtmlUrl,
    string? Notes,
    string InstallerName,
    string InstallerUrl,
    long InstallerSize,
    string ChecksumsUrl);

public sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateInfo? Update, string CurrentVersion);

public readonly record struct UpdateProgress(long BytesReceived, long TotalBytes)
{
    public int Percent => TotalBytes > 0 ? (int)Math.Clamp(BytesReceived * 100L / TotalBytes, 0, 100) : -1;
}

/// <summary>Checks GitHub releases, downloads the installer, verifies its SHA-256 and launches it.</summary>
public sealed class UpdateService : IDisposable
{
    public const string ReleasesApiUrl = "https://api.github.com/repos/Kubowy123/sKTG/releases/latest";
    private const string FallbackReleaseUrl = "https://github.com/Kubowy123/sKTG/releases/latest";

    private readonly HttpClient _http;
    private readonly UpdateVersion _currentVersion;

    public UpdateService(string currentVersion)
    {
        UpdateVersion.TryParse(currentVersion, out _currentVersion);

        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("sKTG/" + currentVersion);
    }

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        string json;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApiUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new UpdateException(UpdateErrorKind.Http, $"GitHub API returned HTTP {(int)response.StatusCode}.");
            json = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (UpdateException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new UpdateException(UpdateErrorKind.Network, "Timed out while checking GitHub for updates.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException(UpdateErrorKind.Network, ex.Message, ex);
        }
        catch (IOException ex)
        {
            throw new UpdateException(UpdateErrorKind.Network, ex.Message, ex);
        }

        var release = GitHubReleaseParser.Parse(json)
            ?? throw new UpdateException(UpdateErrorKind.InvalidRelease, "GitHub returned an invalid release payload.");

        if (release.IsDraft || release.IsPrerelease)
            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, SystemIntegration.AppVersion);

        if (!UpdateVersion.TryParse(release.TagName, out var remoteVersion))
            throw new UpdateException(UpdateErrorKind.InvalidRelease, $"Release tag '{release.TagName}' is not a valid version.");

        if (remoteVersion <= _currentVersion)
            return new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, SystemIntegration.AppVersion);

        if (release.InstallerName is null || release.InstallerUrl is null)
            throw new UpdateException(UpdateErrorKind.NoInstaller, "The release does not contain an installer.");

        if (release.ChecksumsUrl is null)
            throw new UpdateException(UpdateErrorKind.MissingChecksums, "The release does not contain a SHA256SUMS file.");

        var info = new UpdateInfo(
            Version: remoteVersion.ToString(),
            TagName: release.TagName,
            Title: release.Title,
            HtmlUrl: string.IsNullOrWhiteSpace(release.HtmlUrl) ? FallbackReleaseUrl : release.HtmlUrl,
            Notes: release.Notes,
            InstallerName: release.InstallerName,
            InstallerUrl: release.InstallerUrl,
            InstallerSize: release.InstallerSize,
            ChecksumsUrl: release.ChecksumsUrl);

        return new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, info, SystemIntegration.AppVersion);
    }

    /// <summary>Downloads the installer to a temp folder, verifies it against SHA256SUMS and returns its path.</summary>
    public async Task<string> DownloadInstallerAsync(UpdateInfo info, IProgress<UpdateProgress>? progress, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(info.ChecksumsUrl, UriKind.Absolute, out var checksumsUri) ||
            checksumsUri.Scheme != Uri.UriSchemeHttps)
            throw new UpdateException(UpdateErrorKind.InvalidRelease, "Invalid checksum URL.");

        if (!Uri.TryCreate(info.InstallerUrl, UriKind.Absolute, out var installerUri) ||
            installerUri.Scheme != Uri.UriSchemeHttps)
            throw new UpdateException(UpdateErrorKind.InvalidRelease, "Invalid installer URL.");

        string checksums = await DownloadTextAsync(info.ChecksumsUrl, cancellationToken);
        string? expectedHash = Sha256Sums.FindHash(checksums, info.InstallerName);
        if (expectedHash is null)
            throw new UpdateException(UpdateErrorKind.MissingChecksums, "No checksum found for the installer.");

        string directory = Path.Combine(Path.GetTempPath(), "sKTG", "update");
        string finalPath = Path.Combine(directory, Path.GetFileName(info.InstallerName));
        string partPath = finalPath + ".part";

        try
        {
            Directory.CreateDirectory(directory);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));

            using var request = new HttpRequestMessage(HttpMethod.Get, info.InstallerUrl);
            request.Headers.Accept.Clear();
            request.Headers.Accept.ParseAdd("application/octet-stream");

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new UpdateException(UpdateErrorKind.Http, $"Download failed with HTTP {(int)response.StatusCode}.");

            long total = response.Content.Headers.ContentLength is long length && length > 0
                ? length
                : info.InstallerSize;
            long received = 0;
            int lastPercent = -2;
            progress?.Report(new UpdateProgress(0, total));

            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var destination = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                    received += read;

                    int percent = total > 0 ? (int)Math.Clamp(received * 100L / total, 0, 100) : -1;
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Report(new UpdateProgress(received, total));
                    }
                }
            }

            string actualHash;
            await using (var stream = new FileStream(partPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            {
                byte[] digest = await SHA256.HashDataAsync(stream, timeout.Token);
                actualHash = Convert.ToHexString(digest).ToLowerInvariant();
            }

            if (!CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.ASCII.GetBytes(actualHash),
                    System.Text.Encoding.ASCII.GetBytes(expectedHash)))
            {
                throw new UpdateException(UpdateErrorKind.ChecksumMismatch, "The downloaded installer failed SHA-256 verification.");
            }

            File.Move(partPath, finalPath, overwrite: true);
            progress?.Report(new UpdateProgress(received, Math.Max(total, received)));
            return finalPath;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDelete(partPath);
            throw;
        }
        catch (UpdateException)
        {
            TryDelete(partPath);
            throw;
        }
        catch (OperationCanceledException ex)
        {
            TryDelete(partPath);
            throw new UpdateException(UpdateErrorKind.DownloadFailed, "Timed out while downloading the update.", ex);
        }
        catch (HttpRequestException ex)
        {
            TryDelete(partPath);
            throw new UpdateException(UpdateErrorKind.Network, ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(partPath);
            throw new UpdateException(UpdateErrorKind.DownloadFailed, ex.Message, ex);
        }
    }

    private async Task<string> DownloadTextAsync(string url, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/octet-stream");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new UpdateException(UpdateErrorKind.Http, $"Download failed with HTTP {(int)response.StatusCode}.");
            return await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (UpdateException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new UpdateException(UpdateErrorKind.Network, ex.Message, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException(UpdateErrorKind.Network, ex.Message, ex);
        }
        catch (IOException ex)
        {
            throw new UpdateException(UpdateErrorKind.Network, ex.Message, ex);
        }
    }

    /// <summary>Starts the downloaded installer silently, keeping the app closed while it updates and relaunching afterwards.</summary>
    public static void LaunchInstaller(string installerPath)
    {
        if (string.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
            throw new UpdateException(UpdateErrorKind.LaunchFailed, "The downloaded installer could not be found.");

        try
        {
            var startInfo = new ProcessStartInfo(installerPath)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1"
            };
            Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            throw new UpdateException(UpdateErrorKind.LaunchFailed, ex.Message, ex);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // a leftover .part file must never mask the real update error
        }
    }

    public void Dispose() => _http.Dispose();
}
