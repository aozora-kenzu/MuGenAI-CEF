using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuGenAI.Core.Services;

// Hasil pengecekan pembaruan single-file MuGenAI-CEF.exe dari GitHub Releases.
public sealed class AppUpdateCheckResult
{
    public bool Success { get; set; }
    public bool UpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string ReleaseUrl { get; set; } = string.Empty;
    public string ExeDownloadUrl { get; set; } = string.Empty;
    public string ChecksumDownloadUrl { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    public bool CanSelfUpdate =>
        UpdateAvailable &&
        !string.IsNullOrWhiteSpace(ExeDownloadUrl) &&
        !string.IsNullOrWhiteSpace(ChecksumDownloadUrl);
}

// Layanan pengecekan rilis terbaru GitHub Releases (aozora-kenzu/MuGenAI-CEF), verifikasi SHA-256 wajib (fail-closed),
// dan pembuat skrip penggantian single-file MuGenAI-CEF.exe yang menunggu seluruh subprocess CEF keluar
// serta menjaga penuh folder data/ (termasuk data/cef/ dan data/profiles/).
public sealed partial class UpdateService : IDisposable
{
    public const string RepoOwner = "aozora-kenzu";
    public const string RepoName = "MuGenAI-CEF";
    public const string ExecutableFileName = "MuGenAI-CEF.exe";
    public const string ChecksumFileName = ExecutableFileName + ".sha256";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public UpdateService(HttpClient? httpClient = null)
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

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var apiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
            using var response = await _httpClient.GetAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var statusMsg = (int)response.StatusCode == 404
                    ? $"No published release found yet. Running MuGenAI-CEF v{NormalizeVersion(currentVersion)}."
                    : $"Release check returned HTTP {(int)response.StatusCode}.";

                return new AppUpdateCheckResult
                {
                    Success = (int)response.StatusCode == 404,
                    UpdateAvailable = false,
                    CurrentVersion = NormalizeVersion(currentVersion),
                    Message = statusMsg
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? string.Empty : string.Empty;
            var latestClean = NormalizeVersion(tag);
            var currentClean = NormalizeVersion(currentVersion);

            string exeUrl = string.Empty;
            string shaUrl = string.Empty;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? string.Empty : string.Empty;
                    var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() ?? string.Empty : string.Empty;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dl))
                        continue;

                    if (string.Equals(name, ExecutableFileName, StringComparison.OrdinalIgnoreCase))
                        exeUrl = dl;
                    else if (string.Equals(name, ChecksumFileName, StringComparison.OrdinalIgnoreCase))
                        shaUrl = dl;
                }
            }

            var isNewer = IsNewerVersion(currentClean, latestClean);
            var hasVerifiedAssets = !string.IsNullOrWhiteSpace(exeUrl) && !string.IsNullOrWhiteSpace(shaUrl);
            var message = isNewer
                ? (hasVerifiedAssets
                    ? $"New version v{latestClean} is available."
                    : $"New version v{latestClean} is available, but verified executable or SHA-256 asset is missing.")
                : $"MuGenAI-CEF v{currentClean} is up to date.";

            return new AppUpdateCheckResult
            {
                Success = true,
                UpdateAvailable = isNewer,
                CurrentVersion = currentClean,
                LatestVersion = latestClean,
                ReleaseUrl = htmlUrl,
                ExeDownloadUrl = exeUrl,
                ChecksumDownloadUrl = shaUrl,
                Message = message
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult
            {
                Success = false,
                CurrentVersion = NormalizeVersion(currentVersion),
                Message = $"Update check failed: {ex.Message}"
            };
        }
    }

    // Mengunduh biner MuGenAI-CEF.exe terbaru dan memverifikasi SHA-256 secara fail-closed.
    public async Task<string> DownloadAndVerifyUpdateAsync(
        AppUpdateCheckResult release,
        string updatesDir,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (string.IsNullOrWhiteSpace(release.ExeDownloadUrl))
            throw new InvalidOperationException($"{ExecutableFileName} download URL was not found in the GitHub release.");
        if (string.IsNullOrWhiteSpace(release.ChecksumDownloadUrl))
            throw new InvalidOperationException("SHA-256 checksum asset is required for verified self-update.");

        Directory.CreateDirectory(updatesDir);
        var safeVersion = Regex.Replace(
            string.IsNullOrWhiteSpace(release.LatestVersion) ? "latest" : release.LatestVersion,
            @"[^A-Za-z0-9._-]",
            "_");
        var stagedPath = Path.Combine(updatesDir, $"MuGenAI-CEF-v{safeVersion}.exe.new");

        try
        {
            progress?.Report($"Downloading MuGenAI-CEF v{release.LatestVersion}...");
            using (var response = await _httpClient.GetAsync(release.ExeDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var netStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var fileStream = File.Create(stagedPath);
                await netStream.CopyToAsync(fileStream, cancellationToken).ConfigureAwait(false);
            }

            progress?.Report("Verifying SHA-256 checksum...");
            var checksumRaw = await _httpClient.GetStringAsync(release.ChecksumDownloadUrl, cancellationToken).ConfigureAwait(false);
            var expectedHash = ParseSha256Hex(checksumRaw)
                ?? throw new InvalidOperationException("Failed to parse expected SHA-256 checksum from release asset.");

            var actualHash = await ComputeFileSha256Async(stagedPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"SHA-256 verification failed (expected {expectedHash[..12]}..., got {actualHash[..12]}...).");

            return stagedPath;
        }
        catch
        {
            TryDeleteFile(stagedPath);
            throw;
        }
    }

    public static void LaunchSelfReplaceUpdater(
        int currentPid,
        string currentExePath,
        string stagedExePath,
        string updatesDir)
    {
        Directory.CreateDirectory(updatesDir);
        var scriptPath = Path.Combine(updatesDir, "apply-update.ps1");
        var scriptContent = BuildSelfReplaceScript(currentPid, currentExePath, stagedExePath, updatesDir);

        // Skrip PowerShell wajib ASCII-only + CRLF agar stabil pada Windows PowerShell bawaan.
        File.WriteAllText(scriptPath, scriptContent, Encoding.ASCII);

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            WorkingDirectory = updatesDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }

    public static string BuildSelfReplaceScript(
        int currentPid,
        string currentExePath,
        string stagedExePath,
        string updatesDir)
    {
        var curExe = EscapePowerShellSingleQuoted(Path.GetFullPath(currentExePath));
        var newExe = EscapePowerShellSingleQuoted(Path.GetFullPath(stagedExePath));
        var updDir = EscapePowerShellSingleQuoted(Path.GetFullPath(updatesDir).TrimEnd('\\', '/'));

        var sb = new StringBuilder();
        sb.Append("$ErrorActionPreference = 'Stop'\r\n");
        sb.Append($"$targetPid = {currentPid}\r\n");
        sb.Append($"$curExe = '{curExe}'\r\n");
        sb.Append($"$newExe = '{newExe}'\r\n");
        sb.Append($"$updatesDir = '{updDir}'\r\n");
        sb.Append("$appDir = Split-Path -Parent $curExe\r\n");
        sb.Append("$bakExe = $curExe + '.bak'\r\n");
        sb.Append("$logPath = Join-Path $updatesDir 'update-last.log'\r\n");
        sb.Append("function Write-UpdateLog([string]$msg) {\r\n");
        sb.Append("  [System.IO.File]::WriteAllText($logPath, $msg + \"`r`n\", [System.Text.Encoding]::ASCII)\r\n");
        sb.Append("}\r\n");
        sb.Append("function Get-AppProcesses {\r\n");
        sb.Append("  $found = @()\r\n");
        sb.Append("  foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {\r\n");
        sb.Append("    if ($p.Id -eq $targetPid) { $found += $p; continue }\r\n");
        sb.Append("    try {\r\n");
        sb.Append("      $pPath = $p.MainModule.FileName\r\n");
        sb.Append("      if ($pPath -and [string]::Equals($pPath, $curExe, [System.StringComparison]::OrdinalIgnoreCase)) { $found += $p }\r\n");
        sb.Append("    } catch { }\r\n");
        sb.Append("  }\r\n");
        sb.Append("  return $found\r\n");
        sb.Append("}\r\n");
        sb.Append("try {\r\n");
        sb.Append("  if (-not (Test-Path -LiteralPath $newExe) -or (Get-Item -LiteralPath $newExe).Length -le 0) {\r\n");
        sb.Append("    throw 'Staged executable is missing or empty.'\r\n");
        sb.Append("  }\r\n");
        sb.Append("  $exited = $false\r\n");
        sb.Append("  for ($i = 0; $i -lt 45; $i++) {\r\n");
        sb.Append("    if ((Get-AppProcesses).Count -eq 0) { $exited = $true; break }\r\n");
        sb.Append("    Start-Sleep -Milliseconds 1000\r\n");
        sb.Append("  }\r\n");
        sb.Append("  if (-not $exited) { throw 'Timed out waiting for MuGenAI-CEF and CEF subprocesses to exit.' }\r\n");
        sb.Append("  Start-Sleep -Milliseconds 400\r\n");
        sb.Append("  if (Test-Path -LiteralPath $bakExe) { Remove-Item -LiteralPath $bakExe -Force }\r\n");
        sb.Append("  $backedUp = $false\r\n");
        sb.Append("  for ($r = 0; $r -lt 15; $r++) {\r\n");
        sb.Append("    try {\r\n");
        sb.Append("      Move-Item -LiteralPath $curExe -Destination $bakExe -Force\r\n");
        sb.Append("      $backedUp = $true\r\n");
        sb.Append("      break\r\n");
        sb.Append("    } catch {\r\n");
        sb.Append("      Start-Sleep -Milliseconds 400\r\n");
        sb.Append("    }\r\n");
        sb.Append("  }\r\n");
        sb.Append("  if (-not $backedUp) { throw 'Failed to back up current MuGenAI-CEF.exe.' }\r\n");
        sb.Append("  Move-Item -LiteralPath $newExe -Destination $curExe -Force\r\n");
        sb.Append("  if (-not (Test-Path -LiteralPath $curExe) -or (Get-Item -LiteralPath $curExe).Length -le 0) {\r\n");
        sb.Append("    throw 'Updated executable verification failed.'\r\n");
        sb.Append("  }\r\n");
        sb.Append("  if (Test-Path -LiteralPath $bakExe) { Remove-Item -LiteralPath $bakExe -Force -ErrorAction SilentlyContinue }\r\n");
        sb.Append("  Write-UpdateLog '[OK] Updated MuGenAI-CEF.exe successfully while preserving data/ and data/cef/.'\r\n");
        sb.Append("  Start-Process -FilePath $curExe -WorkingDirectory $appDir\r\n");
        sb.Append("  exit 0\r\n");
        sb.Append("} catch {\r\n");
        sb.Append("  $err = $_.Exception.Message\r\n");
        sb.Append("  if ((Test-Path -LiteralPath $bakExe) -and -not (Test-Path -LiteralPath $curExe)) {\r\n");
        sb.Append("    Move-Item -LiteralPath $bakExe -Destination $curExe -Force -ErrorAction SilentlyContinue\r\n");
        sb.Append("  }\r\n");
        sb.Append("  Write-UpdateLog ('[ERROR] Update failed and rolled back: ' + $err)\r\n");
        sb.Append("  if (Test-Path -LiteralPath $curExe) { Start-Process -FilePath $curExe -WorkingDirectory $appDir }\r\n");
        sb.Append("  exit 1\r\n");
        sb.Append("}\r\n");
        return sb.ToString();
    }

    public static string? ParseSha256Hex(string? rawChecksumContent)
    {
        if (string.IsNullOrWhiteSpace(rawChecksumContent))
            return null;

        var match = Sha256HexRegex().Match(rawChecksumContent);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    public static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(filePath);
        var bytes = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(bytes);
    }

    public static string NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "0.0.0";

        var trimmed = raw.Trim().TrimStart('v', 'V');
        var sepIdx = trimmed.IndexOfAny(['+', '-']);
        return sepIdx > 0 ? trimmed[..sepIdx] : trimmed;
    }

    public static bool IsNewerVersion(string currentVersion, string latestVersion)
    {
        if (!Version.TryParse(NormalizeVersion(currentVersion), out var current))
            return false;
        if (!Version.TryParse(NormalizeVersion(latestVersion), out var latest))
            return false;

        return NormalizeFourPart(latest) > NormalizeFourPart(current);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }

    private static string EscapePowerShellSingleQuoted(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path))
            return;

        try { File.Delete(path); } catch { }
    }

    private static Version NormalizeFourPart(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MuGenAI-CEF", "1.0.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    [GeneratedRegex(@"\b([0-9a-fA-F]{64})\b")]
    private static partial Regex Sha256HexRegex();
}
