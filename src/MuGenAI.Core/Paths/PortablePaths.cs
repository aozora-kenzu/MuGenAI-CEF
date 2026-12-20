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
        ProfilesFilePath = Path.Combine(DataDirectory, "profiles.json");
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
    public string ProfilesFilePath { get; }
    public string ProfilesDirectory { get; }
    public string MuseProfileDirectory { get; }
    public string GeminiProfileDirectory { get; }
    public string DownloadsDirectory { get; }
    public string LogsDirectory { get; }
    public string UpdatesDirectory { get; }

    public string GetProfileDirectory(string profileFolderName)
    {
        if (!TryResolveProfileDirectory(profileFolderName, out var fullPath))
            throw new ArgumentException($"Invalid profile folder name: '{profileFolderName}'.", nameof(profileFolderName));

        return fullPath;
    }

    public bool TryResolveProfileDirectory(string? profileFolderName, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(profileFolderName))
            return false;

        var trimmed = profileFolderName.Trim();
        if (trimmed is "." or ".." ||
            trimmed.Equals("_shared", StringComparison.OrdinalIgnoreCase) ||
            trimmed.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
            Path.IsPathRooted(trimmed))
        {
            return false;
        }

        var rootFull = Path.GetFullPath(ProfilesDirectory);
        var rootWithSep = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(rootFull, trimmed));

        if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            return false;

        // Paksa hanya direktori anak satu tingkat tepat di bawah data/profiles/.
        var parentDir = Path.GetDirectoryName(candidate);
        if (string.IsNullOrEmpty(parentDir) ||
            !string.Equals(parentDir.TrimEnd(Path.DirectorySeparatorChar), rootFull.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(CefDirectory);
        Directory.CreateDirectory(ProfilesDirectory);
        if (!File.Exists(ProfilesFilePath))
        {
            Directory.CreateDirectory(MuseProfileDirectory);
            Directory.CreateDirectory(GeminiProfileDirectory);
        }
        Directory.CreateDirectory(DownloadsDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(UpdatesDirectory);
    }
}
