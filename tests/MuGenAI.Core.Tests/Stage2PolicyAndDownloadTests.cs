using MuGenAI.Core.Models;
using MuGenAI.Core.Services;

namespace MuGenAI.Core.Tests;

public sealed class Stage2PolicyAndDownloadTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "MuGenAI_Stage2_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SanitizeFileName_StripsTraversalAndInvalidChars()
    {
        Assert.Equal("report_2026_.pdf", DownloadFileHelper.ResolveSafeFileName(@"..\..\report:2026?.pdf", null));
        Assert.Equal("download", DownloadFileHelper.SanitizeFileName("   ...  "));
        Assert.Equal("_CON.txt", DownloadFileHelper.SanitizeFileName("CON.txt"));
    }

    [Fact]
    public void ResolveSafeFileName_FallsBackToUriSegment()
    {
        var sourceUri = new UriBuilder("https", "localhost", 443, "/files/my%20export%2001.png", "?token=abc").Uri.AbsoluteUri;
        var name = DownloadFileHelper.ResolveSafeFileName(
            suggestedPathOrName: null,
            sourceUri: sourceUri);

        Assert.Equal("my export 01.png", name);
    }

    [Fact]
    public void ResolveUniqueTargetPath_AppendsNumericSuffixOnCollision()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(Path.Combine(_tempDir, "notes.txt"), "v1");
        File.WriteAllText(Path.Combine(_tempDir, "notes (1).txt"), "v2");

        var resolved = DownloadFileHelper.ResolveUniqueTargetPath(_tempDir, "notes.txt", null);

        Assert.Equal(Path.Combine(_tempDir, "notes (2).txt"), resolved);
    }

    [Fact]
    public async Task ReserveUniqueTargetPath_AllocatesDistinctPathsUnderConcurrentRequests()
    {
        Directory.CreateDirectory(_tempDir);
        const int requestCount = 16;
        string[] reserved = [];
        try
        {
            reserved = await Task.WhenAll(Enumerable.Range(0, requestCount)
                .Select(_ => Task.Run(() => DownloadFileHelper.ReserveUniqueTargetPath(_tempDir, "report.pdf", null))));

            Assert.Equal(requestCount, reserved.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Contains(Path.GetFullPath(Path.Combine(_tempDir, "report.pdf")), reserved, StringComparer.OrdinalIgnoreCase);
            for (var i = 1; i < requestCount; i++)
                Assert.Contains(Path.GetFullPath(Path.Combine(_tempDir, $"report ({i}).pdf")), reserved, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            foreach (var path in reserved)
                DownloadFileHelper.ReleaseReservedTargetPath(path);
        }
    }

    [Fact]
    public void ReserveUniqueTargetPath_SkipsCrdownloadAndReleasesOnCancel()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(Path.Combine(_tempDir, "clip.mp4.crdownload"), "partial");

        var reservedClip = DownloadFileHelper.ReserveUniqueTargetPath(_tempDir, "clip.mp4", null);
        try
        {
            Assert.Equal(Path.GetFullPath(Path.Combine(_tempDir, "clip (1).mp4")), reservedClip);
        }
        finally
        {
            DownloadFileHelper.ReleaseReservedTargetPath(reservedClip);
        }

        var firstDraft = DownloadFileHelper.ReserveUniqueTargetPath(_tempDir, "draft.txt", null);
        var secondDraft = DownloadFileHelper.ReserveUniqueTargetPath(_tempDir, "draft.txt", null);
        try
        {
            Assert.Equal(Path.GetFullPath(Path.Combine(_tempDir, "draft.txt")), firstDraft);
            Assert.Equal(Path.GetFullPath(Path.Combine(_tempDir, "draft (1).txt")), secondDraft);

            DownloadFileHelper.ReleaseReservedTargetPath(firstDraft);
            var reusedDraft = DownloadFileHelper.ReserveUniqueTargetPath(_tempDir, "draft.txt", null);
            try
            {
                Assert.Equal(firstDraft, reusedDraft);
            }
            finally
            {
                DownloadFileHelper.ReleaseReservedTargetPath(reusedDraft);
            }
        }
        finally
        {
            DownloadFileHelper.ReleaseReservedTargetPath(firstDraft);
            DownloadFileHelper.ReleaseReservedTargetPath(secondDraft);
        }
    }

    [Fact]
    public void ServicePolicyHelper_RoutesAuthPopupsAndExternalLinksProperly()
    {
        var museHome = new Uri(ServiceCatalog.Muse.HomeUrl);
        var googleAuth = new UriBuilder("https", "accounts.google.com", 443, "/o/oauth2/v2/auth").Uri;
        var geminiApp = new UriBuilder("https", "gemini.google.com", 443, "/app").Uri;
        var external = new UriBuilder("https", "github.com", 443, "/aozora-kenzu/MuGenAI-CEF").Uri;

        Assert.True(ServicePolicyHelper.IsServiceHost(ServiceCatalog.Muse, museHome));
        Assert.True(ServicePolicyHelper.ShouldOpenInAuthPopup(ServiceCatalog.Muse, googleAuth));
        Assert.True(ServicePolicyHelper.ShouldOpenInAuthPopup(ServiceCatalog.Gemini, geminiApp));
        Assert.False(ServicePolicyHelper.ShouldOpenInAuthPopup(ServiceCatalog.Muse, external));

        // Navigasi eksternal satu-tab ke domain luar diarahkan ke browser default, bukan host layanan/OAuth.
        Assert.True(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Muse, external));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Muse, museHome));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Muse, googleAuth));

        // Kebijakan kamera/mikrofon dipisah dari allowlist popup OAuth dan dibatasi pada host tepat (exact host) layanan.
        var museWww = new UriBuilder("https", "www.muse.ai", 443, "/").Uri;
        var museSubdomain = new UriBuilder("https", "foo.muse.ai", 443, "/").Uri;
        var geminiSubdomain = new UriBuilder("https", "foo.gemini.google.com", 443, "/").Uri;

        Assert.False(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Gemini, external));
        Assert.False(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Muse, googleAuth));
        Assert.False(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Gemini, googleAuth));
        Assert.False(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Muse, museSubdomain));
        Assert.False(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Gemini, geminiSubdomain));
        Assert.True(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Gemini, geminiApp));
        Assert.True(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Muse, museHome));
        Assert.True(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Muse, museWww));

        // Subdomain layanan tetap diizinkan untuk navigasi internal (bukan eksternal), hanya media yang exact host.
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Muse, museSubdomain));
    }

    [Fact]
    public void ServicePolicyHelper_AllowsGoogleAccountCookiePropagationOnlyOnAuthPaths()
    {
        var setSid = new UriBuilder("https", "www.google.com", 443, "/accounts/SetSID", "?ssdc=1").Uri;
        var regionalSetSid = new UriBuilder("https", "www.google.co.id", 443, "/accounts/SetSID", "?ssdc=1").Uri;
        var bareRegionalSetSid = new UriBuilder("https", "google.co.id", 443, "/accounts/SetSID", "?ssdc=1").Uri;
        var regionalAccounts = new UriBuilder("https", "accounts.google.co.id", 443, "/accounts/SetSID", "?ssdc=1").Uri;
        var regionalConsent = new UriBuilder("https", "consent.google.co.id", 443, "/m").Uri;
        var checkCookie = new UriBuilder("https", "www.google.com", 443, "/CheckCookie").Uri;
        var mergeSession = new UriBuilder("https", "www.google.com", 443, "/MergeSession").Uri;
        var ytAccounts = new UriBuilder("https", "accounts.youtube.com", 443, "/accounts/SetSID").Uri;
        var wwwYtAccounts = new UriBuilder("https", "www.youtube.com", 443, "/accounts/SetSID").Uri;
        var googleSearch = new UriBuilder("https", "www.google.com", 443, "/search", "?q=mugenai").Uri;
        var regionalSearch = new UriBuilder("https", "www.google.co.id", 443, "/search", "?q=mugenai").Uri;
        var bareRegionalRoot = new UriBuilder("https", "google.co.id", 443, "/").Uri;
        var youtubeVideo = new UriBuilder("https", "www.youtube.com", 443, "/watch", "?v=dQw4w9WgXcQ").Uri;
        var googleRoot = new UriBuilder("https", "www.google.com", 443, "/").Uri;

        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, setSid));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, regionalSetSid));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, bareRegionalSetSid));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, regionalAccounts));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, regionalConsent));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, checkCookie));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, mergeSession));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, ytAccounts));
        Assert.False(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, wwwYtAccounts));

        // Halaman non-auth di google/youtube tetap diarahkan ke browser default.
        Assert.True(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, googleSearch));
        Assert.True(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, regionalSearch));
        Assert.True(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, bareRegionalRoot));
        Assert.True(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, youtubeVideo));
        Assert.True(ServicePolicyHelper.ShouldOpenInExternalBrowser(ServiceCatalog.Gemini, googleRoot));

        // Pastikan jalur propagasi cookie tidak membuka izin kamera/mikrofon.
        Assert.False(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Gemini, setSid));
        Assert.False(ServicePolicyHelper.IsMediaPermissionAllowed(ServiceCatalog.Gemini, regionalAccounts));
    }

    [Fact]
    public void ServicePolicyHelper_RedirectsPostSignInNoContinueToServiceHomeOnly()
    {
        var noContinue = new UriBuilder("https", "myaccount.google.com", 443, "/", "?utm_source=sign_in_no_continue").Uri;
        var noContinuePli = new UriBuilder("https", "myaccount.google.com", 443, "/", "?pli=1&utm_source=sign_in_no_continue").Uri;
        var regionalNoContinue = new UriBuilder("https", "myaccount.google.co.id", 443, "/", "?utm_source=sign_in_no_continue").Uri;
        var intentionalManageAccount = new UriBuilder("https", "myaccount.google.com", 443, "/", "?hl=en&utm_source=OGB&utm_medium=act").Uri;
        var securityPage = new UriBuilder("https", "myaccount.google.com", 443, "/security").Uri;
        var geminiApp = new UriBuilder("https", "gemini.google.com", 443, "/app").Uri;

        Assert.True(ServicePolicyHelper.ShouldRedirectPostSignInToHome(ServiceCatalog.Gemini, noContinue));
        Assert.True(ServicePolicyHelper.ShouldRedirectPostSignInToHome(ServiceCatalog.Gemini, noContinuePli));
        Assert.True(ServicePolicyHelper.ShouldRedirectPostSignInToHome(ServiceCatalog.Gemini, regionalNoContinue));

        // Halaman pengelolaan Google Account yang sengaja dibuka pengguna tidak boleh dialihkan.
        Assert.False(ServicePolicyHelper.ShouldRedirectPostSignInToHome(ServiceCatalog.Gemini, intentionalManageAccount));
        Assert.False(ServicePolicyHelper.ShouldRedirectPostSignInToHome(ServiceCatalog.Gemini, securityPage));
        Assert.False(ServicePolicyHelper.ShouldRedirectPostSignInToHome(ServiceCatalog.Gemini, geminiApp));
    }

    [Fact]
    public void ServicePolicyHelper_AllowsOnlySafeExternalUriSchemes()
    {
        Assert.True(ServicePolicyHelper.IsAllowedExternalUriScheme(new Uri("mailto:aozora@botsec.dev")));
        Assert.True(ServicePolicyHelper.IsAllowedExternalUriScheme(new Uri("tel:+628123456789")));

        Assert.False(ServicePolicyHelper.IsAllowedExternalUriScheme(new Uri("file:///C:/Windows/System32/cmd.exe")));
        Assert.False(ServicePolicyHelper.IsAllowedExternalUriScheme(new Uri("javascript:alert(1)")));
        Assert.False(ServicePolicyHelper.IsAllowedExternalUriScheme(new Uri("ms-msdt:/id")));
        Assert.False(ServicePolicyHelper.IsAllowedExternalUriScheme(null));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
