using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using MuGenAI.Core.Services;

namespace MuGenAI.Core.Tests;

public sealed class Stage4UpdateServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "MuGenAI_Stage4_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void IsNewerVersion_ComparesSemVerCorrectly()
    {
        Assert.True(UpdateService.IsNewerVersion("1.0.0", "1.0.1"));
        Assert.True(UpdateService.IsNewerVersion("v1.0.0", "v1.2.0"));
        Assert.False(UpdateService.IsNewerVersion("1.0.0", "1.0.0"));
        Assert.False(UpdateService.IsNewerVersion("1.1.0", "1.0.9"));
    }

    [Fact]
    public void ParseSha256Hex_ParsesStandardChecksumFile()
    {
        const string expected = "a90207131cd330c46b90c177dcb8c11122c4985746d25e04ed5a4cfcd4022c77";
        var actual = UpdateService.ParseSha256Hex($"{expected}  MuGenAI-CEF.exe\r\n");

        Assert.Equal(expected, actual);
        Assert.Null(UpdateService.ParseSha256Hex("not-a-hash"));
    }

    [Fact]
    public void BuildSelfReplaceScript_ContainsPidWaitSubprocessCheckRollbackAndPreservesData()
    {
        var script = UpdateService.BuildSelfReplaceScript(
            currentPid: 4321,
            currentExePath: @"C:\Portable\MuGenAI-CEF\MuGenAI-CEF.exe",
            stagedExePath: @"C:\Portable\MuGenAI-CEF\data\updates\MuGenAI-CEF-v1.0.1.exe.new",
            updatesDir: @"C:\Portable\MuGenAI-CEF\data\updates");

        Assert.Contains("$targetPid = 4321", script);
        Assert.Contains("function Get-AppProcesses", script);
        Assert.Contains("Move-Item -LiteralPath $curExe -Destination $bakExe -Force", script);
        Assert.Contains("Move-Item -LiteralPath $newExe -Destination $curExe -Force", script);
        Assert.Contains("Move-Item -LiteralPath $bakExe -Destination $curExe -Force", script);
        Assert.Contains("Update failed and rolled back:", script);
        Assert.Contains("preserving data/ and data/cef/", script);
        Assert.Contains("\r\n", script);
        Assert.All(script, ch => Assert.True(ch <= 127, $"Non-ASCII character U+{(int)ch:X4} found in updater script."));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_Handles404Gracefully()
    {
        using var handler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var httpClient = new HttpClient(handler);
        using var updater = new UpdateService(httpClient);

        var result = await updater.CheckForUpdatesAsync("1.0.0");

        Assert.True(result.Success);
        Assert.False(result.UpdateAvailable);
        Assert.Contains("1.0.0", result.Message);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_SelectsSingleFileExeAndSha256Assets()
    {
        var releaseUrl = new UriBuilder("https", "localhost", 443, "/releases/tag/v1.0.1").Uri.AbsoluteUri;
        var exeUrl = new UriBuilder("https", "localhost", 443, "/release/MuGenAI-CEF.exe").Uri.AbsoluteUri;
        var exeShaUrl = new UriBuilder("https", "localhost", 443, "/release/MuGenAI-CEF.exe.sha256").Uri.AbsoluteUri;

        var releaseJson = $$"""
            {
              "tag_name": "v1.0.1",
              "html_url": "{{releaseUrl}}",
              "assets": [
                {
                  "name": "MuGenAI-CEF.exe",
                  "browser_download_url": "{{exeUrl}}"
                },
                {
                  "name": "MuGenAI-CEF.exe.sha256",
                  "browser_download_url": "{{exeShaUrl}}"
                }
              ]
            }
            """;

        using var handler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(releaseJson, Encoding.UTF8, "application/json")
        });
        using var httpClient = new HttpClient(handler);
        using var updater = new UpdateService(httpClient);

        var result = await updater.CheckForUpdatesAsync("1.0.0");

        Assert.True(result.Success);
        Assert.True(result.UpdateAvailable);
        Assert.True(result.CanSelfUpdate);
        Assert.EndsWith("MuGenAI-CEF.exe", result.ExeDownloadUrl);
        Assert.EndsWith("MuGenAI-CEF.exe.sha256", result.ChecksumDownloadUrl);
    }

    [Fact]
    public async Task DownloadAndVerifyUpdateAsync_ValidatesSha256AndCleansUpOnMismatch()
    {
        var payload = Encoding.UTF8.GetBytes("FAKE-MUGENAI-CEF-SINGLE-FILE-v1.0.1");
        var validHash = Convert.ToHexStringLower(SHA256.HashData(payload));
        var exeUrl = new UriBuilder("https", "localhost", 443, "/release/MuGenAI-CEF.exe").Uri.AbsoluteUri;
        var shaUrl = new UriBuilder("https", "localhost", 443, "/release/MuGenAI-CEF.exe.sha256").Uri.AbsoluteUri;
        var badShaUrl = new UriBuilder("https", "localhost", 443, "/release/bad.sha256").Uri.AbsoluteUri;

        using var handler = new FakeHttpHandler(req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("MuGenAI-CEF.exe", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
            if (path.EndsWith("MuGenAI-CEF.exe.sha256", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{validHash}  MuGenAI-CEF.exe") };
            if (path.EndsWith("bad.sha256", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('0', 64) + "  MuGenAI-CEF.exe") };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var updater = new UpdateService(httpClient);

        var okRelease = new AppUpdateCheckResult
        {
            Success = true,
            UpdateAvailable = true,
            LatestVersion = "1.0.1",
            ExeDownloadUrl = exeUrl,
            ChecksumDownloadUrl = shaUrl
        };

        var staged = await updater.DownloadAndVerifyUpdateAsync(okRelease, _tempDir);
        Assert.True(File.Exists(staged));
        Assert.Equal(payload, await File.ReadAllBytesAsync(staged));

        var badRelease = new AppUpdateCheckResult
        {
            Success = true,
            UpdateAvailable = true,
            LatestVersion = "1.0.2",
            ExeDownloadUrl = exeUrl,
            ChecksumDownloadUrl = badShaUrl
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updater.DownloadAndVerifyUpdateAsync(badRelease, _tempDir));
        Assert.False(File.Exists(Path.Combine(_tempDir, "MuGenAI-CEF-v1.0.2.exe.new")));

        // Fail-closed: rilis tanpa asset .sha256 tidak boleh CanSelfUpdate dan harus ditolak saat unduh.
        var missingChecksumRelease = new AppUpdateCheckResult
        {
            Success = true,
            UpdateAvailable = true,
            CurrentVersion = "1.0.0",
            LatestVersion = "1.0.3",
            ExeDownloadUrl = exeUrl,
            ChecksumDownloadUrl = string.Empty
        };

        Assert.False(missingChecksumRelease.CanSelfUpdate);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            updater.DownloadAndVerifyUpdateAsync(missingChecksumRelease, _tempDir));
    }

    [Fact]
    public async Task CefRuntimeInstallerService_DownloadsVerifiesSha256AndInstallsIntoDataCef()
    {
        Directory.CreateDirectory(_tempDir);
        var zipBytes = CreateCefRuntimeZipBytes(rootPrefix: "", includeAllCefFiles: true, versionMarker: CefRuntimeFileValidator.ExpectedRuntimeVersion);
        var validHash = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        var releaseUrl = new UriBuilder("https", "localhost", 443, $"/releases/tag/{CefRuntimeFileValidator.RuntimeReleaseTag}").Uri.AbsoluteUri;
        var zipUrl = new UriBuilder("https", "localhost", 443, $"/download/{CefRuntimeFileValidator.RuntimeAssetFileName}").Uri.AbsoluteUri;
        var shaUrl = new UriBuilder("https", "localhost", 443, $"/download/{CefRuntimeFileValidator.RuntimeChecksumFileName}").Uri.AbsoluteUri;

        var releaseJson = $$"""
            {
              "tag_name": "{{CefRuntimeFileValidator.RuntimeReleaseTag}}",
              "html_url": "{{releaseUrl}}",
              "assets": [
                {
                  "name": "{{CefRuntimeFileValidator.RuntimeAssetFileName}}",
                  "browser_download_url": "{{zipUrl}}"
                },
                {
                  "name": "{{CefRuntimeFileValidator.RuntimeChecksumFileName}}",
                  "browser_download_url": "{{shaUrl}}"
                }
              ]
            }
            """;

        using var handler = new FakeHttpHandler(req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith($"/releases/tags/{CefRuntimeFileValidator.RuntimeReleaseTag}", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(releaseJson, Encoding.UTF8, "application/json") };
            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var content = new ByteArrayContent(zipBytes);
                content.Headers.ContentLength = zipBytes.Length;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }
            if (path.EndsWith(".zip.sha256", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{validHash}  {CefRuntimeFileValidator.RuntimeAssetFileName}") };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var installer = new CefRuntimeInstallerService(httpClient);

        var cefDir = Path.Combine(_tempDir, "data", "cef");
        var updatesDir = Path.Combine(_tempDir, "data", "updates");
        var reports = new List<CefDownloadProgress>();
        var progress = new SyncProgress<CefDownloadProgress>(reports.Add);

        await installer.InstallRuntimeAsync(cefDir, updatesDir, progress);

        var validation = CefRuntimeFileValidator.ValidateDirectory(cefDir, requireVersionMatch: true);
        Assert.True(validation.IsValid);
        Assert.Equal(CefRuntimeFileValidator.ExpectedRuntimeVersion, validation.InstalledVersion);
        Assert.Contains(reports, r => r.Percentage == 100);
        Assert.Empty(Directory.GetFiles(updatesDir, "*.part"));
    }

    [Fact]
    public async Task CefRuntimeInstallerService_RejectsMissingOrMismatchedSha256()
    {
        Directory.CreateDirectory(_tempDir);
        var zipBytes = CreateCefRuntimeZipBytes(includeAllCefFiles: true);
        var zipUrl = new UriBuilder("https", "localhost", 443, $"/download/{CefRuntimeFileValidator.RuntimeAssetFileName}").Uri.AbsoluteUri;
        var badShaUrl = new UriBuilder("https", "localhost", 443, $"/download/{CefRuntimeFileValidator.RuntimeChecksumFileName}").Uri.AbsoluteUri;

        // 1. Fail-closed bila aset .sha256 tidak ada pada rilis.
        var noShaJson = $$"""
            {
              "tag_name": "{{CefRuntimeFileValidator.RuntimeReleaseTag}}",
              "assets": [
                {
                  "name": "{{CefRuntimeFileValidator.RuntimeAssetFileName}}",
                  "browser_download_url": "{{zipUrl}}"
                }
              ]
            }
            """;

        using (var noShaHandler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(noShaJson, Encoding.UTF8, "application/json")
        }))
        using (var noShaClient = new HttpClient(noShaHandler))
        using (var installer = new CefRuntimeInstallerService(noShaClient))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                installer.InstallRuntimeAsync(Path.Combine(_tempDir, "cef-nosha"), Path.Combine(_tempDir, "upd-nosha")));
        }

        // 2. Fail-closed bila SHA-256 tidak cocok (dan tidak boleh menimpa data/cef).
        var badShaJson = $$"""
            {
              "tag_name": "{{CefRuntimeFileValidator.RuntimeReleaseTag}}",
              "assets": [
                {
                  "name": "{{CefRuntimeFileValidator.RuntimeAssetFileName}}",
                  "browser_download_url": "{{zipUrl}}"
                },
                {
                  "name": "{{CefRuntimeFileValidator.RuntimeChecksumFileName}}",
                  "browser_download_url": "{{badShaUrl}}"
                }
              ]
            }
            """;

        using (var badShaHandler = new FakeHttpHandler(req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.Contains("/releases/tags/", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(badShaJson, Encoding.UTF8, "application/json") };
            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('0', 64) + "  bad.zip") };
        }))
        using (var badShaClient = new HttpClient(badShaHandler))
        using (var installer = new CefRuntimeInstallerService(badShaClient))
        {
            var cefDir = Path.Combine(_tempDir, "cef-badsha");
            var updDir = Path.Combine(_tempDir, "upd-badsha");
            await Assert.ThrowsAsync<InvalidOperationException>(() => installer.InstallRuntimeAsync(cefDir, updDir));
            Assert.False(Directory.Exists(cefDir));
            Assert.Empty(Directory.GetFiles(updDir, "*.part"));
        }
    }

    [Fact]
    public void CefRuntimeInstallerService_ExtractRejectsTraversalDataDirIncompleteAndWrongVersion()
    {
        Directory.CreateDirectory(_tempDir);

        var traversalZip = Path.Combine(_tempDir, "traversal.zip");
        File.WriteAllBytes(traversalZip, CreateCefRuntimeZipBytes(extraEntries: [("../escape.dll", "evil")]));
        Assert.Throws<InvalidOperationException>(() =>
            CefRuntimeInstallerService.ExtractAndValidateRuntimeArchive(traversalZip, Path.Combine(_tempDir, "out-traversal")));

        var dataDirZip = Path.Combine(_tempDir, "with-data.zip");
        File.WriteAllBytes(dataDirZip, CreateCefRuntimeZipBytes(extraEntries: [("data/settings.json", "{}")]));
        Assert.Throws<InvalidOperationException>(() =>
            CefRuntimeInstallerService.ExtractAndValidateRuntimeArchive(dataDirZip, Path.Combine(_tempDir, "out-data")));

        var incompleteZip = Path.Combine(_tempDir, "incomplete.zip");
        File.WriteAllBytes(incompleteZip, CreateCefRuntimeZipBytes(includeAllCefFiles: false));
        Assert.Throws<InvalidOperationException>(() =>
            CefRuntimeInstallerService.ExtractAndValidateRuntimeArchive(incompleteZip, Path.Combine(_tempDir, "out-incomplete")));

        var wrongVerZip = Path.Combine(_tempDir, "wrong-ver.zip");
        File.WriteAllBytes(wrongVerZip, CreateCefRuntimeZipBytes(includeAllCefFiles: true, versionMarker: "140.0.1"));
        Assert.Throws<InvalidOperationException>(() =>
            CefRuntimeInstallerService.ExtractAndValidateRuntimeArchive(wrongVerZip, Path.Combine(_tempDir, "out-wrong-ver")));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_PropagatesCancellationOnShutdown()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var handler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        using var updater = new UpdateService(httpClient);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            updater.CheckForUpdatesAsync("1.0.0", cts.Token));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private static byte[] CreateCefRuntimeZipBytes(
        string rootPrefix = "",
        bool includeAllCefFiles = true,
        string? versionMarker = null,
        IReadOnlyList<(string EntryPath, string Content)>? extraEntries = null)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (includeAllCefFiles)
            {
                foreach (var rel in CefRuntimeFileValidator.RequiredRelativeFiles)
                    WriteZipEntry(archive, rootPrefix + rel.Replace('\\', '/'), "CEF-STUB");
            }
            else
            {
                WriteZipEntry(archive, rootPrefix + "libcef.dll", "CEF-STUB");
            }

            if (versionMarker is not null)
                WriteZipEntry(archive, rootPrefix + CefRuntimeFileValidator.VersionMarkerFileName, versionMarker + "\r\n");

            if (extraEntries is not null)
            {
                foreach (var (entryPath, content) in extraEntries)
                    WriteZipEntry(archive, entryPath, content);
            }
        }

        return ms.ToArray();
    }

    private static void WriteZipEntry(ZipArchive archive, string entryPath, string content)
    {
        var entry = archive.CreateEntry(entryPath);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
            _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }
}
