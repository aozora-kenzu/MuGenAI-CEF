namespace MuGenAI.Core.Services;

public sealed record CefRuntimeValidationResult(
    bool IsValid,
    IReadOnlyList<string> MissingFiles,
    string? InstalledVersion = null,
    bool VersionMismatch = false)
{
    public string BuildErrorMessage(string cefDirectory)
    {
        if (IsValid)
            return string.Empty;

        if (MissingFiles.Count > 0 && MissingFiles.Count == CefRuntimeFileValidator.RequiredRelativeFiles.Count)
        {
            return $"CEF runtime v{CefRuntimeFileValidator.ExpectedRuntimeVersion} is not installed in '{cefDirectory}'. " +
                   $"Click Download CEF Runtime to install it automatically, or manually extract {CefRuntimeFileValidator.RuntimeAssetFileName} into data\\cef\\ and click Retry.";
        }

        if (MissingFiles.Count > 0)
        {
            var list = string.Join(", ", MissingFiles);
            return $"Incomplete CEF runtime in '{cefDirectory}' (missing: {list}). " +
                   $"Click Download CEF Runtime to repair it automatically, or extract {CefRuntimeFileValidator.RuntimeAssetFileName} into data\\cef\\ and click Retry.";
        }

        if (VersionMismatch)
        {
            var detected = string.IsNullOrWhiteSpace(InstalledVersion) ? "unknown (missing .cef-version)" : $"v{InstalledVersion}";
            return $"CEF runtime ABI version mismatch in '{cefDirectory}': found {detected}, but MuGenAI-CEF requires v{CefRuntimeFileValidator.ExpectedRuntimeVersion}. " +
                   "Click Download CEF Runtime to install the matching runtime automatically.";
        }

        return $"CEF runtime validation failed in '{cefDirectory}'.";
    }
}

// Memvalidasi keberadaan berkas native, resource, dan kecocokan versi ABI CEF di data/cef/ sebelum inisialisasi.
public static class CefRuntimeFileValidator
{
    public const string ExpectedRuntimeVersion = "158.0.7";
    public const string VersionMarkerFileName = ".cef-version";
    public const string RuntimeReleaseTag = "cef-runtime-" + ExpectedRuntimeVersion;
    public const string RuntimeAssetFileName = "MuGenAI-CEF-runtime-" + ExpectedRuntimeVersion + "-win-x64.zip";
    public const string RuntimeChecksumFileName = RuntimeAssetFileName + ".sha256";

    public static IReadOnlyList<string> RequiredRelativeFiles { get; } =
    [
        "libcef.dll",
        "chrome_elf.dll",
        "icudtl.dat",
        "resources.pak",
        "chrome_100_percent.pak",
        "chrome_200_percent.pak",
        "v8_context_snapshot.bin",
        Path.Combine("locales", "en-US.pak")
    ];

    public static string? ReadInstalledVersion(string cefDirectory)
    {
        if (string.IsNullOrWhiteSpace(cefDirectory))
            return null;

        var markerPath = Path.Combine(cefDirectory, VersionMarkerFileName);
        if (!File.Exists(markerPath))
            return null;

        try
        {
            var raw = File.ReadAllText(markerPath).Trim();
            return string.IsNullOrWhiteSpace(raw) ? null : raw.TrimStart('v', 'V');
        }
        catch
        {
            return null;
        }
    }

    public static CefRuntimeValidationResult ValidateDirectory(string cefDirectory, bool requireVersionMatch = true)
    {
        if (string.IsNullOrWhiteSpace(cefDirectory) || !Directory.Exists(cefDirectory))
            return new CefRuntimeValidationResult(false, RequiredRelativeFiles.ToArray(), null, false);

        var missing = new List<string>();
        foreach (var relativePath in RequiredRelativeFiles)
        {
            var fullPath = Path.Combine(cefDirectory, relativePath);
            if (!File.Exists(fullPath))
                missing.Add(relativePath.Replace('\\', '/'));
        }

        var installedVersion = ReadInstalledVersion(cefDirectory);
        var versionMismatch = requireVersionMatch &&
                              !string.Equals(installedVersion, ExpectedRuntimeVersion, StringComparison.OrdinalIgnoreCase);

        var isValid = missing.Count == 0 && !versionMismatch;
        return new CefRuntimeValidationResult(isValid, missing, installedVersion, versionMismatch);
    }
}
