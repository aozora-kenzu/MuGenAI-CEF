using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MuGenAI.Core.Services;

public sealed record CefDownloadProgress(
    string StageMessage,
    double? Percentage,
    long BytesReceived = 0,
    long? TotalBytes = null);

public sealed record CefRuntimeReleaseAssets(
    string TagName,
    string ReleaseUrl,
    string ZipFileName,
    string ZipDownloadUrl,
    string ChecksumDownloadUrl);

// Mengunduh, memverifikasi SHA-256 secara fail-closed, mengekstrak secara aman (anti zip-slip),
// dan memasang runtime CEF secara atomik ke data/cef/ dari rilis GitHub tag cef-runtime-<versi>.
public sealed class CefRuntimeInstallerService : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public CefRuntimeInstallerService(HttpClient? httpClient = null)
    {
        if (httpClient is null)
        {
            _httpClient = CreateDefaultHttpClient();
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
    }

    public static string ManualReleasePageUrl =>
        new UriBuilder("https", "github.com", -1, $"/{UpdateService.RepoOwner}/{UpdateService.RepoName}/releases/tag/{CefRuntimeFileValidator.RuntimeReleaseTag}").Uri.AbsoluteUri;

    public static string RuntimeReleaseApiUrl =>
        $"https://api.github.com/repos/{UpdateService.RepoOwner}/{UpdateService.RepoName}/releases/tags/{CefRuntimeFileValidator.RuntimeReleaseTag}";

    public async Task<CefRuntimeReleaseAssets> ResolveRuntimeReleaseAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync(RuntimeReleaseApiUrl, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            if (code == 404)
            {
                throw new InvalidOperationException(
                    $"CEF runtime release '{CefRuntimeFileValidator.RuntimeReleaseTag}' was not found on GitHub Releases yet. " +
                    "Use Manual Download or publish the CEF runtime tag first.");
            }

            throw new InvalidOperationException($"GitHub Releases API returned HTTP {code} while resolving CEF runtime assets.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagEl)
            ? tagEl.GetString() ?? CefRuntimeFileValidator.RuntimeReleaseTag
            : CefRuntimeFileValidator.RuntimeReleaseTag;
        var htmlUrl = root.TryGetProperty("html_url", out var urlEl)
            ? urlEl.GetString() ?? ManualReleasePageUrl
            : ManualReleasePageUrl;

        var assets = new List<(string Name, string Url)>();
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() ?? string.Empty : string.Empty;
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(dl))
                    assets.Add((name, dl));
            }
        }

        var zipAsset = assets.FirstOrDefault(a =>
            string.Equals(a.Name, CefRuntimeFileValidator.RuntimeAssetFileName, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrEmpty(zipAsset.Url))
        {
            zipAsset = assets.FirstOrDefault(a =>
                a.Name.StartsWith("MuGenAI-CEF-runtime-", StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase));
        }

        if (string.IsNullOrEmpty(zipAsset.Url))
        {
            throw new InvalidOperationException(
                $"Release '{tag}' does not contain the expected archive '{CefRuntimeFileValidator.RuntimeAssetFileName}'.");
        }

        var expectedShaName = zipAsset.Name + ".sha256";
        var shaAsset = assets.FirstOrDefault(a =>
            string.Equals(a.Name, expectedShaName, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrEmpty(shaAsset.Url))
        {
            throw new InvalidOperationException(
                $"Release '{tag}' is missing the required SHA-256 checksum asset '{expectedShaName}' (fail-closed verification).");
        }

        return new CefRuntimeReleaseAssets(tag, htmlUrl, zipAsset.Name, zipAsset.Url, shaAsset.Url);
    }

    public async Task InstallRuntimeAsync(
        string cefDirectory,
        string updatesDirectory,
        IProgress<CefDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(cefDirectory))
            throw new ArgumentException("CEF directory is required.", nameof(cefDirectory));
        if (string.IsNullOrWhiteSpace(updatesDirectory))
            throw new ArgumentException("Updates directory is required.", nameof(updatesDirectory));

        Directory.CreateDirectory(updatesDirectory);

        progress?.Report(new CefDownloadProgress(
            $"Checking GitHub Releases ({CefRuntimeFileValidator.RuntimeReleaseTag})...",
            Percentage: null));

        var release = await ResolveRuntimeReleaseAsync(cancellationToken).ConfigureAwait(false);

        var tempZipPath = Path.Combine(updatesDirectory, $"{release.ZipFileName}.part");
        var stagingDir = Path.Combine(updatesDirectory, $"cef-staging-{CefRuntimeFileValidator.ExpectedRuntimeVersion}-{Guid.NewGuid():N}");
        var backupDir = Path.Combine(updatesDirectory, $"cef-backup-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}");

        try
        {
            TryDeleteFile(tempZipPath);

            // 1. Unduh paket runtime CEF dengan laporan progres berbasis byte (0% - 85%).
            using (var response = await _httpClient.GetAsync(release.ZipDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var totalBytes = response.Content.Headers.ContentLength;
                await using var netStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var fileStream = File.Create(tempZipPath);

                var buffer = new byte[81920];
                long received = 0;
                var lastReportTicks = Environment.TickCount64 - 250;

                while (true)
                {
                    var read = await netStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        break;

                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    received += read;

                    var now = Environment.TickCount64;
                    if (now - lastReportTicks >= 120)
                    {
                        lastReportTicks = now;
                        ReportDownloadProgress(progress, received, totalBytes);
                    }
                }

                await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                ReportDownloadProgress(progress, received, totalBytes);
            }

            // 2. Verifikasi SHA-256 wajib (fail-closed) sebelum ekstraksi.
            progress?.Report(new CefDownloadProgress("Verifying SHA-256 checksum...", Percentage: 87));
            var checksumRaw = await _httpClient.GetStringAsync(release.ChecksumDownloadUrl, cancellationToken).ConfigureAwait(false);
            var expectedHash = UpdateService.ParseSha256Hex(checksumRaw)
                ?? throw new InvalidOperationException("Failed to parse expected SHA-256 checksum for CEF runtime archive.");

            var actualHash = await UpdateService.ComputeFileSha256Async(tempZipPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"CEF runtime SHA-256 mismatch (expected {expectedHash[..12]}..., got {actualHash[..12]}...).");
            }

            // 3. Ekstrak secara aman (anti zip-slip) ke folder staging dan validasi seluruh berkas CEF.
            progress?.Report(new CefDownloadProgress("Extracting CEF runtime files...", Percentage: 92));
            ExtractAndValidateRuntimeArchive(tempZipPath, stagingDir, cancellationToken);
            TryDeleteFile(tempZipPath);

            // 4. Pasang secara atomik ke data/cef/ dengan rollback bila gagal.
            progress?.Report(new CefDownloadProgress("Installing CEF runtime into data\\cef\\...", Percentage: 97));
            SwapStagingIntoTarget(stagingDir, cefDirectory, backupDir);

            progress?.Report(new CefDownloadProgress(
                $"CEF runtime v{CefRuntimeFileValidator.ExpectedRuntimeVersion} installed successfully.",
                Percentage: 100));
        }
        catch
        {
            TryDeleteFile(tempZipPath);
            TryDeleteDirectory(stagingDir);
            throw;
        }
    }

    public static void ExtractAndValidateRuntimeArchive(
        string zipPath,
        string destinationDirectory,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException("CEF runtime archive not found.", zipPath);

        TryDeleteDirectory(destinationDirectory);
        Directory.CreateDirectory(destinationDirectory);

        var destFullPath = Path.GetFullPath(destinationDirectory);
        var destWithSep = destFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? destFullPath
            : destFullPath + Path.DirectorySeparatorChar;

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            if (archive.Entries.Count == 0)
                throw new InvalidOperationException("CEF runtime archive is empty.");

            var commonPrefix = DetectSingleRootFolderPrefix(archive.Entries);
            var extractedCount = 0;

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var normalized = entry.FullName.Replace('\\', '/');
                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                if (normalized.StartsWith('/') || normalized.Contains(':'))
                    throw new InvalidOperationException($"Rejected unsafe archive entry path: {entry.FullName}");

                if (!string.IsNullOrEmpty(commonPrefix) &&
                    normalized.StartsWith(commonPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    normalized = normalized[commonPrefix.Length..];
                }

                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length == 0)
                    continue;

                if (segments.Any(static s => s is "." or ".."))
                    throw new InvalidOperationException($"Rejected path traversal archive entry: {entry.FullName}");

                if (segments[0].Equals("data", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("CEF runtime archive must not contain a 'data/' directory.");

                var isDirectory = normalized.EndsWith('/');
                var targetPath = Path.GetFullPath(Path.Combine(destFullPath, Path.Combine(segments)));
                if (!targetPath.StartsWith(destWithSep, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Rejected archive entry escaping staging directory: {entry.FullName}");

                if (isDirectory)
                {
                    Directory.CreateDirectory(targetPath);
                    continue;
                }

                var parentDir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(parentDir))
                    Directory.CreateDirectory(parentDir);

                entry.ExtractToFile(targetPath, overwrite: true);
                extractedCount++;
            }

            if (extractedCount == 0)
                throw new InvalidOperationException("CEF runtime archive did not contain any files.");
        }

        // Pastikan marker .cef-version ada dan cocok dengan versi ABI aplikasi.
        var existingMarker = CefRuntimeFileValidator.ReadInstalledVersion(destFullPath);
        if (existingMarker is not null &&
            !string.Equals(existingMarker, CefRuntimeFileValidator.ExpectedRuntimeVersion, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"CEF runtime archive version v{existingMarker} does not match required v{CefRuntimeFileValidator.ExpectedRuntimeVersion}.");
        }

        if (existingMarker is null)
        {
            var markerPath = Path.Combine(destFullPath, CefRuntimeFileValidator.VersionMarkerFileName);
            File.WriteAllText(markerPath, CefRuntimeFileValidator.ExpectedRuntimeVersion + "\r\n", Encoding.ASCII);
        }

        var validation = CefRuntimeFileValidator.ValidateDirectory(destFullPath, requireVersionMatch: true);
        if (!validation.IsValid)
            throw new InvalidOperationException(validation.BuildErrorMessage(destFullPath));
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }

    private static void SwapStagingIntoTarget(string stagingDir, string targetDir, string backupDir)
    {
        var fullTarget = Path.GetFullPath(targetDir);
        var parentDir = Path.GetDirectoryName(fullTarget);
        if (!string.IsNullOrEmpty(parentDir))
            Directory.CreateDirectory(parentDir);

        var hadExisting = Directory.Exists(fullTarget);
        var movedBackup = false;

        try
        {
            if (hadExisting)
            {
                TryDeleteDirectory(backupDir);
                Directory.Move(fullTarget, backupDir);
                movedBackup = true;
            }

            Directory.Move(stagingDir, fullTarget);

            var finalCheck = CefRuntimeFileValidator.ValidateDirectory(fullTarget, requireVersionMatch: true);
            if (!finalCheck.IsValid)
                throw new InvalidOperationException(finalCheck.BuildErrorMessage(fullTarget));

            if (movedBackup)
                TryDeleteDirectory(backupDir);
        }
        catch
        {
            TryDeleteDirectory(fullTarget);
            if (movedBackup && Directory.Exists(backupDir))
            {
                try { Directory.Move(backupDir, fullTarget); } catch { }
            }
            throw;
        }
    }

    private static void ReportDownloadProgress(
        IProgress<CefDownloadProgress>? progress,
        long bytesReceived,
        long? totalBytes)
    {
        if (progress is null)
            return;

        var receivedMb = bytesReceived / (1024.0 * 1024.0);
        if (totalBytes.HasValue && totalBytes.Value > 0)
        {
            var totalMb = totalBytes.Value / (1024.0 * 1024.0);
            var rawRatio = Math.Clamp((double)bytesReceived / totalBytes.Value, 0.0, 1.0);
            var displayPct = Math.Round(rawRatio * 100.0);
            progress.Report(new CefDownloadProgress(
                $"Downloading CEF runtime v{CefRuntimeFileValidator.ExpectedRuntimeVersion}... {receivedMb:F1} MB / {totalMb:F1} MB ({displayPct:F0}%)",
                Percentage: rawRatio * 85.0,
                BytesReceived: bytesReceived,
                TotalBytes: totalBytes));
        }
        else
        {
            progress.Report(new CefDownloadProgress(
                $"Downloading CEF runtime v{CefRuntimeFileValidator.ExpectedRuntimeVersion}... {receivedMb:F1} MB",
                Percentage: null,
                BytesReceived: bytesReceived,
                TotalBytes: null));
        }
    }

    private static string DetectSingleRootFolderPrefix(IReadOnlyCollection<ZipArchiveEntry> entries)
    {
        string? firstRoot = null;
        foreach (var entry in entries)
        {
            var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrWhiteSpace(normalized))
                continue;

            var slashIdx = normalized.IndexOf('/');
            if (slashIdx <= 0)
                return string.Empty;

            var rootSegment = normalized[..slashIdx];
            if (rootSegment.Equals("locales", StringComparison.OrdinalIgnoreCase))
                return string.Empty;

            if (firstRoot is null)
                firstRoot = rootSegment;
            else if (!firstRoot.Equals(rootSegment, StringComparison.OrdinalIgnoreCase))
                return string.Empty;
        }

        return firstRoot is null ? string.Empty : firstRoot + "/";
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MuGenAI-CEF", "1.0.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path))
            return;

        try { File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        try { Directory.Delete(path, recursive: true); } catch { }
    }
}
