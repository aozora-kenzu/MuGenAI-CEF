namespace MuGenAI.Core.Services;

// Pembantu sanitasi nama berkas dan resolusi path unik untuk unduhan portabel ke data/downloads.
public static class DownloadFileHelper
{
    private static readonly object ReservationSync = new();
    private static readonly HashSet<string> ActiveReservations = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string ResolveSafeFileName(string? suggestedPathOrName, string? sourceUri)
    {
        var candidate = ExtractFileName(suggestedPathOrName);
        if (string.IsNullOrWhiteSpace(candidate))
            candidate = ExtractFileNameFromUri(sourceUri);

        return SanitizeFileName(candidate);
    }

    public static string ExtractFileName(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
            return string.Empty;

        // Normalisasi pemisah agar potensi traversal (../ atau ..\) tidak lolos
        var normalized = pathOrName.Replace('\\', '/');
        var lastSlash = normalized.LastIndexOf('/');
        return lastSlash >= 0 ? normalized[(lastSlash + 1)..] : normalized;
    }

    public static string ExtractFileNameFromUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri) || !Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
            return string.Empty;

        var segment = parsed.Segments.LastOrDefault()?.Trim('/');
        if (string.IsNullOrWhiteSpace(segment))
            return string.Empty;

        try
        {
            return Uri.UnescapeDataString(segment);
        }
        catch
        {
            return segment;
        }
    }

    public static string SanitizeFileName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return "download";

        var invalid = Path.GetInvalidFileNameChars();
        var buffer = new char[rawName.Length];
        for (var i = 0; i < rawName.Length; i++)
        {
            var c = rawName[i];
            buffer[i] = Array.IndexOf(invalid, c) >= 0 || c == '/' || c == '\\' || char.IsControl(c)
                ? '_'
                : c;
        }

        var cleaned = new string(buffer).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned is "." or "..")
            return "download";

        // Batasi panjang nama berkas agar tetap aman di Windows path
        if (cleaned.Length > 140)
        {
            var ext = Path.GetExtension(cleaned);
            var stem = Path.GetFileNameWithoutExtension(cleaned);
            var maxStem = Math.Max(1, 140 - ext.Length);
            cleaned = stem[..Math.Min(stem.Length, maxStem)] + ext;
        }

        var stemCheck = Path.GetFileNameWithoutExtension(cleaned);
        if (ReservedDeviceNames.Contains(stemCheck))
            cleaned = "_" + cleaned;

        return cleaned;
    }

    public static string ResolveUniqueTargetPath(string downloadsDirectory, string? suggestedPathOrName, string? sourceUri)
    {
        lock (ReservationSync)
        {
            return FindNextAvailablePathLocked(downloadsDirectory, suggestedPathOrName, sourceUri);
        }
    }

    // Mereservasi path target secara atomik untuk mencegah race condition antar unduhan bersamaan.
    public static string ReserveUniqueTargetPath(string downloadsDirectory, string? suggestedPathOrName, string? sourceUri)
    {
        lock (ReservationSync)
        {
            var candidate = FindNextAvailablePathLocked(downloadsDirectory, suggestedPathOrName, sourceUri);
            ActiveReservations.Add(candidate);
            return candidate;
        }
    }

    public static void ReleaseReservedTargetPath(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return;

        string normalized;
        try
        {
            normalized = Path.GetFullPath(targetPath);
        }
        catch
        {
            return;
        }

        lock (ReservationSync)
        {
            ActiveReservations.Remove(normalized);
        }
    }

    private static string FindNextAvailablePathLocked(string downloadsDirectory, string? suggestedPathOrName, string? sourceUri)
    {
        Directory.CreateDirectory(downloadsDirectory);

        var fileName = ResolveSafeFileName(suggestedPathOrName, sourceUri);
        var fullPath = Path.GetFullPath(Path.Combine(downloadsDirectory, fileName));
        if (!IsPathTakenLocked(fullPath))
            return fullPath;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 1; ; i++)
        {
            var candidate = Path.GetFullPath(Path.Combine(downloadsDirectory, $"{stem} ({i}){ext}"));
            if (!IsPathTakenLocked(candidate))
                return candidate;
        }
    }

    private static bool IsPathTakenLocked(string fullPath) =>
        ActiveReservations.Contains(fullPath) ||
        File.Exists(fullPath) ||
        File.Exists(fullPath + ".crdownload") ||
        Directory.Exists(fullPath);
}
