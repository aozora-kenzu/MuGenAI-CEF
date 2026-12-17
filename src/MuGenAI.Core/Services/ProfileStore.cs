using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;

namespace MuGenAI.Core.Services;

// Manages persistent multi-account profiles in data/profiles.json with automatic migration
// from v1.0.0 default data/profiles/muse and data/profiles/gemini folders.
public sealed class ProfileStore
{
    public const string DefaultMuseProfileId = "muse-default";
    public const string DefaultGeminiProfileId = "gemini-default";
    public const string DefaultMuseFolderName = "muse";
    public const string DefaultGeminiFolderName = "gemini";
    public const int MaxProfileNameLength = 48;

    private static readonly HashSet<string> ReservedFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "_shared", ".", "..",
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly PortablePaths _paths;
    private readonly object _sync = new();
    private List<AccountProfile> _profiles = [];
    private bool _loaded;

    public ProfileStore(PortablePaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public IReadOnlyList<AccountProfile> LoadOrMigrate(AppSettings? legacySettings = null)
    {
        lock (_sync)
        {
            if (File.Exists(_paths.ProfilesFilePath))
            {
                if (TryReadRegistry(_paths.ProfilesFilePath, out var loaded))
                {
                    var sanitized = SanitizeProfiles(loaded.Profiles);
                    if (sanitized.Count == 0)
                    {
                        sanitized = CreateDefaultMigratedProfiles(legacySettings);
                        SaveLocked(sanitized);
                    }
                    else if (!ProfilesEqual(loaded.Profiles, sanitized))
                    {
                        SaveLocked(sanitized);
                    }

                    _profiles = sanitized;
                    _loaded = true;
                    return SnapshotLocked();
                }

                BackupCorruptRegistryFile();
            }

            var migrated = CreateDefaultMigratedProfiles(legacySettings);
            SaveLocked(migrated);
            _profiles = migrated;
            _loaded = true;
            return SnapshotLocked();
        }
    }

    public IReadOnlyList<AccountProfile> GetAll()
    {
        lock (_sync)
        {
            EnsureLoadedLocked();
            return SnapshotLocked();
        }
    }

    public IReadOnlyList<AccountProfile> GetByService(ServiceId serviceId)
    {
        lock (_sync)
        {
            EnsureLoadedLocked();
            return _profiles
                .Where(p => p.ServiceId == serviceId)
                .Select(static p => p.Clone())
                .ToArray();
        }
    }

    public AccountProfile? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        lock (_sync)
        {
            EnsureLoadedLocked();
            var match = _profiles.FirstOrDefault(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
            return match?.Clone();
        }
    }

    public AccountProfile CreateProfile(ServiceId serviceId, string name, string? accentColor = null)
    {
        var normalizedName = NormalizeAndValidateName(name);
        var normalizedColor = ProfileColorPalette.NormalizeColor(accentColor, serviceId);

        lock (_sync)
        {
            EnsureLoadedLocked();

            var baseSlug = BuildSlug(serviceId, normalizedName);
            var (id, folderName) = GenerateUniqueIdentityLocked(baseSlug);

            var profile = new AccountProfile
            {
                Id = id,
                Name = normalizedName,
                ServiceId = serviceId,
                FolderName = folderName,
                AccentColor = normalizedColor,
                ZoomFactor = 1.0,
                IsDefault = false,
                CreatedUtc = DateTimeOffset.UtcNow
            };

            var profileDir = _paths.GetProfileDirectory(profile.FolderName);
            Directory.CreateDirectory(profileDir);

            _profiles.Add(profile);
            SaveLocked(_profiles);
            return profile.Clone();
        }
    }

    public AccountProfile RenameProfile(string id, string newName, string? newAccentColor = null)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Profile ID is required.", nameof(id));

        var normalizedName = NormalizeAndValidateName(newName);

        lock (_sync)
        {
            EnsureLoadedLocked();

            var target = _profiles.FirstOrDefault(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Profile '{id}' was not found.");

            target.Name = normalizedName;
            if (!string.IsNullOrWhiteSpace(newAccentColor))
                target.AccentColor = ProfileColorPalette.NormalizeColor(newAccentColor, target.ServiceId);

            SaveLocked(_profiles);
            return target.Clone();
        }
    }

    public bool UpdateZoom(string id, double zoomFactor)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        var clamped = ClampZoom(zoomFactor);

        lock (_sync)
        {
            EnsureLoadedLocked();

            var target = _profiles.FirstOrDefault(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target is null)
                return false;

            if (Math.Abs(target.ZoomFactor - clamped) < 0.001)
                return true;

            target.ZoomFactor = clamped;
            SaveLocked(_profiles);
            return true;
        }
    }

    public bool MarkUsed(string id, DateTimeOffset? timestampUtc = null)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        lock (_sync)
        {
            EnsureLoadedLocked();

            var target = _profiles.FirstOrDefault(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target is null)
                return false;

            target.LastUsedUtc = timestampUtc ?? DateTimeOffset.UtcNow;
            SaveLocked(_profiles);
            return true;
        }
    }

    public ProfileDeleteResult DeleteProfile(string id, bool isCurrentlyRunning, bool deleteProfileFolder = true)
    {
        if (string.IsNullOrWhiteSpace(id))
            return new ProfileDeleteResult(false, "Profile ID is required.");

        if (isCurrentlyRunning)
            return new ProfileDeleteResult(false, "Cannot delete a profile while its window is open.");

        AccountProfile removed;
        string safeFolderPath = string.Empty;
        bool hasSafeFolder;

        lock (_sync)
        {
            EnsureLoadedLocked();

            var index = _profiles.FindIndex(p => p.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return new ProfileDeleteResult(false, $"Profile '{id}' was not found.");

            if (_profiles.Count <= 1)
                return new ProfileDeleteResult(false, "At least one profile must remain.");

            removed = _profiles[index];
            hasSafeFolder = _paths.TryResolveProfileDirectory(removed.FolderName, out safeFolderPath);
            _profiles.RemoveAt(index);
            SaveLocked(_profiles);
        }

        var folderDeleted = false;
        if (deleteProfileFolder && hasSafeFolder && Directory.Exists(safeFolderPath))
        {
            folderDeleted = TryDeleteDirectoryWithRetry(safeFolderPath);
        }

        return new ProfileDeleteResult(true, null, folderDeleted);
    }

    public string GetProfileDirectoryPath(AccountProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return _paths.GetProfileDirectory(profile.FolderName);
    }

    public static string NormalizeAndValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Profile name cannot be empty.", nameof(name));

        var sb = new StringBuilder(name.Length);
        var prevSpace = false;
        foreach (var ch in name.Trim())
        {
            if (char.IsControl(ch))
                continue;

            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }

            sb.Append(ch);
            prevSpace = false;
        }

        var cleaned = sb.ToString().Trim();
        if (cleaned.Length == 0)
            throw new ArgumentException("Profile name cannot be empty.", nameof(name));

        if (cleaned.Length > MaxProfileNameLength)
            cleaned = cleaned[..MaxProfileNameLength].TrimEnd();

        return cleaned;
    }

    public static bool IsSafeFolderName(string? folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            return false;

        var trimmed = folderName.Trim();
        if (trimmed.Length > 64 || ReservedFolderNames.Contains(trimmed))
            return false;

        foreach (var ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
                return false;
        }

        return true;
    }

    public static bool IsSafeProfileId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        var trimmed = id.Trim();
        if (trimmed.Length > 64)
            return false;

        foreach (var ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
                return false;
        }

        return true;
    }

    private void EnsureLoadedLocked()
    {
        if (_loaded)
            return;

        LoadOrMigrate();
    }

    private List<AccountProfile> CreateDefaultMigratedProfiles(AppSettings? legacySettings)
    {
        var now = DateTimeOffset.UtcNow;
        var museZoom = ClampZoom(legacySettings?.GetZoom(ServiceId.Muse) ?? 1.0);
        var geminiZoom = ClampZoom(legacySettings?.GetZoom(ServiceId.Gemini) ?? 1.0);

        return
        [
            new AccountProfile
            {
                Id = DefaultMuseProfileId,
                Name = "Default",
                ServiceId = ServiceId.Muse,
                FolderName = DefaultMuseFolderName,
                AccentColor = ProfileColorPalette.DefaultMuseColor,
                ZoomFactor = museZoom,
                IsDefault = true,
                CreatedUtc = now
            },
            new AccountProfile
            {
                Id = DefaultGeminiProfileId,
                Name = "Default",
                ServiceId = ServiceId.Gemini,
                FolderName = DefaultGeminiFolderName,
                AccentColor = ProfileColorPalette.DefaultGeminiColor,
                ZoomFactor = geminiZoom,
                IsDefault = true,
                CreatedUtc = now
            }
        ];
    }

    private List<AccountProfile> SanitizeProfiles(IEnumerable<AccountProfile>? rawProfiles)
    {
        var result = new List<AccountProfile>();
        if (rawProfiles is null)
            return result;

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawProfiles)
        {
            if (raw is null)
                continue;

            var id = raw.Id?.Trim() ?? string.Empty;
            var folder = raw.FolderName?.Trim() ?? string.Empty;

            if (!IsSafeProfileId(id) ||
                !IsSafeFolderName(folder) ||
                !_paths.TryResolveProfileDirectory(folder, out _))
            {
                continue;
            }

            if (!seenIds.Add(id) || !seenFolders.Add(folder))
                continue;

            if (!Enum.IsDefined(raw.ServiceId))
                continue;

            string safeName;
            try
            {
                safeName = NormalizeAndValidateName(raw.Name);
            }
            catch
            {
                safeName = raw.IsDefault ? "Default" : id;
            }

            result.Add(new AccountProfile
            {
                Id = id,
                Name = safeName,
                ServiceId = raw.ServiceId,
                FolderName = folder,
                AccentColor = ProfileColorPalette.NormalizeColor(raw.AccentColor, raw.ServiceId),
                ZoomFactor = ClampZoom(raw.ZoomFactor),
                IsDefault = raw.IsDefault,
                CreatedUtc = raw.CreatedUtc == default ? DateTimeOffset.UtcNow : raw.CreatedUtc,
                LastUsedUtc = raw.LastUsedUtc
            });
        }

        return result;
    }

    private (string Id, string FolderName) GenerateUniqueIdentityLocked(string baseSlug)
    {
        for (var attempt = 0; attempt < 32; attempt++)
        {
            var suffix = Guid.NewGuid().ToString("N")[..6];
            var candidate = $"{baseSlug}-{suffix}";
            if (candidate.Length > 64)
                candidate = candidate[..64].TrimEnd('-');

            var idExists = _profiles.Any(p => p.Id.Equals(candidate, StringComparison.OrdinalIgnoreCase));
            var folderExists = _profiles.Any(p => p.FolderName.Equals(candidate, StringComparison.OrdinalIgnoreCase));
            if (idExists || folderExists || !IsSafeFolderName(candidate))
                continue;

            if (_paths.TryResolveProfileDirectory(candidate, out var fullPath) && !Directory.Exists(fullPath))
                return (candidate, candidate);
        }

        var fallback = $"profile-{Guid.NewGuid():N}"[..20];
        return (fallback, fallback);
    }

    private static string BuildSlug(ServiceId serviceId, string name)
    {
        var prefix = serviceId == ServiceId.Gemini ? "gemini" : "muse";
        var sb = new StringBuilder(32);
        var lastDash = false;

        foreach (var ch in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }

            if (sb.Length >= 24)
                break;
        }

        var nameSlug = sb.ToString().Trim('-');
        if (string.IsNullOrEmpty(nameSlug))
            return prefix;

        if (nameSlug.Equals(prefix, StringComparison.OrdinalIgnoreCase))
            return prefix;

        return $"{prefix}-{nameSlug}";
    }

    private static double ClampZoom(double zoom)
    {
        if (double.IsNaN(zoom) || double.IsInfinity(zoom) || zoom <= 0)
            return 1.0;

        return Math.Round(Math.Clamp(zoom, 0.5, 2.0), 2);
    }

    private static bool TryReadRegistry(string filePath, out ProfileRegistryData data)
    {
        data = new ProfileRegistryData();
        try
        {
            var json = File.ReadAllText(filePath);
            var parsed = JsonSerializer.Deserialize<ProfileRegistryData>(json, JsonOptions);
            if (parsed?.Profiles is null)
                return false;

            data = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void BackupCorruptRegistryFile()
    {
        try
        {
            if (!File.Exists(_paths.ProfilesFilePath))
                return;

            var backupPath = $"{_paths.ProfilesFilePath}.corrupt.{DateTime.UtcNow:yyyyMMddHHmmss}";
            File.Move(_paths.ProfilesFilePath, backupPath, overwrite: true);
        }
        catch
        {
            // Best-effort backup only; fallback migration will still proceed.
        }
    }

    private void SaveLocked(List<AccountProfile> profiles)
    {
        var dir = Path.GetDirectoryName(_paths.ProfilesFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var payload = new ProfileRegistryData
        {
            SchemaVersion = 1,
            Profiles = profiles
        };

        var tempFile = _paths.ProfilesFilePath + ".tmp";
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        File.WriteAllText(tempFile, json);
        File.Move(tempFile, _paths.ProfilesFilePath, overwrite: true);
    }

    private IReadOnlyList<AccountProfile> SnapshotLocked() =>
        _profiles.Select(static p => p.Clone()).ToArray();

    private static bool ProfilesEqual(List<AccountProfile> original, List<AccountProfile> sanitized)
    {
        if (original.Count != sanitized.Count)
            return false;

        for (var i = 0; i < original.Count; i++)
        {
            var a = original[i];
            var b = sanitized[i];
            if (a is null ||
                !string.Equals(a.Id, b.Id, StringComparison.Ordinal) ||
                !string.Equals(a.Name, b.Name, StringComparison.Ordinal) ||
                a.ServiceId != b.ServiceId ||
                !string.Equals(a.FolderName, b.FolderName, StringComparison.Ordinal) ||
                !string.Equals(a.AccentColor, b.AccentColor, StringComparison.Ordinal) ||
                Math.Abs(a.ZoomFactor - b.ZoomFactor) > 0.0001 ||
                a.IsDefault != b.IsDefault)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryDeleteDirectoryWithRetry(string fullPath)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (Directory.Exists(fullPath))
                    Directory.Delete(fullPath, recursive: true);
                return true;
            }
            catch (IOException)
            {
                Thread.Sleep(150);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(150);
            }
        }

        return !Directory.Exists(fullPath);
    }
}
