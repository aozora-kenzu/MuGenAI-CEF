using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.Core.Tests;

public sealed class PortableCoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "MuGenAI_Test_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void EnsureDirectories_CreatesPortableStructure()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();

        Assert.True(Directory.Exists(paths.DataDirectory));
        Assert.True(Directory.Exists(paths.CefDirectory));
        Assert.True(Directory.Exists(paths.MuseProfileDirectory));
        Assert.True(Directory.Exists(paths.GeminiProfileDirectory));
        Assert.True(Directory.Exists(paths.DownloadsDirectory));
        Assert.True(Directory.Exists(paths.LogsDirectory));
        Assert.True(Directory.Exists(paths.UpdatesDirectory));
    }

    [Fact]
    public void SettingsStore_PersistsAndRecoversFromCorruptJson()
    {
        var paths = new PortablePaths(_tempRoot);
        paths.EnsureDirectories();
        var store = new SettingsStore(paths);

        store.SaveSettings(new AppSettings
        {
            ActiveService = ServiceId.Gemini,
            CloseToTray = false
        });

        var loaded = store.LoadSettings();
        Assert.Equal(ServiceId.Gemini, loaded.ActiveService);
        Assert.False(loaded.CloseToTray);

        File.WriteAllText(paths.SettingsFilePath, "{ invalid json");
        var fallback = store.LoadSettings();
        Assert.Equal(ServiceId.Muse, fallback.ActiveService);
        Assert.True(fallback.CloseToTray);
    }

    [Fact]
    public void ServiceCatalog_ValidatesAllowedAuthHosts()
    {
        Assert.True(ServiceCatalog.IsAllowedAuthHost(ServiceId.Muse, new Uri("https://accounts.google.com/o/oauth2/auth")));
        Assert.True(ServiceCatalog.IsAllowedAuthHost(ServiceId.Gemini, new Uri("https://gemini.google.com/app")));
        Assert.False(ServiceCatalog.IsAllowedAuthHost(ServiceId.Muse, new Uri("https://example.com")));
    }

    [Fact]
    public void LogHub_RecordsAndClearsEntries()
    {
        var paths = new PortablePaths(_tempRoot);
        var log = new LogHub(paths, maxEntries: 3);

        log.Info("Satu");
        log.Warn("Dua");
        log.Error("Tiga");
        log.Info("Empat");

        Assert.Equal(3, log.Entries.Count);
        Assert.Equal("Dua", log.Entries[0].Message);

        log.Clear();
        Assert.Empty(log.Entries);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }
}
