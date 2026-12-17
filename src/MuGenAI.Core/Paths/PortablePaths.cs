using MuGenAI.Core.Services;

namespace MuGenAI.Core.Paths;

public sealed class PortablePaths
{
    public PortablePaths(string? baseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(baseDirectory);

        DataDirectory = Path.Combine(BaseDirectory, "data");
        CefDirectory = Path.Combine(DataDirectory, "cef");
        CefVersionFilePath = Path.Combine(CefDirectory, CefRuntimeFileValidator.VersionMarkerFileName);
        SettingsFilePath = Path.Combine(DataDirectory, "settings.json");
        WindowStateFilePath = Path.Combine(DataDirectory, "window-state.json");
        ProfilesDirectory = Path.Combine(DataDirectory, "profiles");
        MuseProfileDirectory = Path.Combine(ProfilesDirectory, "muse");
        GeminiProfileDirectory = Path.Combine(ProfilesDirectory, "gemini");
        DownloadsDirectory = Path.Combine(DataDirectory, "downloads");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        UpdatesDirectory = Path.Combine(DataDirectory, "updates");
    }

    public string BaseDirectory { get; }
    public string DataDirectory { get; }
    public string CefDirectory { get; }
    public string CefVersionFilePath { get; }
    public string SettingsFilePath { get; }
    public string WindowStateFilePath { get; }
    public string ProfilesDirectory { get; }
    public string MuseProfileDirectory { get; }
    public string GeminiProfileDirectory { get; }
    public string DownloadsDirectory { get; }
    public string LogsDirectory { get; }
    public string UpdatesDirectory { get; }

    public string GetProfileDirectory(string profileFolderName) =>
        Path.Combine(ProfilesDirectory, profileFolderName);

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(CefDirectory);
        Directory.CreateDirectory(ProfilesDirectory);
        Directory.CreateDirectory(MuseProfileDirectory);
        Directory.CreateDirectory(GeminiProfileDirectory);
        Directory.CreateDirectory(DownloadsDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
    }
}
