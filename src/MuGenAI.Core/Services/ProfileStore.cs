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

    private static readonly int[] DeleteRetryDelaysMs = [100, 150, 250, 350, 500];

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
    private List<string> _pendingDeletedFolders = [];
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
                    var rawPending = loaded.PendingDeletedFolders ?? [];
                    var sanitizedPending = SanitizePendingFolders(rawPending, sanitized);

                    if (sanitized.Count == 0)
                    {
                        sanitized = CreateDefaultMigratedProfiles(legacySettings);
                        sanitizedPending = SanitizePendingFolders(sanitizedPending, sanitized);
                        _profiles = sanitized;
                        _pendingDeletedFolders = sanitizedPending;
                        SaveLocked();
                    }
                    else
                    {
                        _profiles = sanitized;
                        _pendingDeletedFolders = sanitizedPending;
                        if (!ProfilesEqual(loaded.Profiles, sanitized) || !StringListEqual(rawPending, sanitizedPending))
                            SaveLocked();
                    }

                    _loaded = true;
                    return SnapshotLocked();
                }

                BackupCorruptRegistryFile();
            }

            _profiles = CreateDefaultMigratedProfiles(legacySettings);
            _pendingDeletedFolders = [];
            SaveLocked();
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

    public IReadOnlyList<string> GetPendingDeletedFolders()
    {
        lock (_sync)
        {
            EnsureLoadedLocked();
            return [.. _pendingDeletedFolders];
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
            SaveLocked();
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

            SaveLocked();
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
            SaveLocked();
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
            SaveLocked();
            return true;
        }
    }

    public bool MoveProfile(string sourceId, string targetId, bool insertAfter = false)
    {
        if (string.IsNullOrWhiteSpace(sourceId) || string.IsNullOrWhiteSpace(targetId))
            return false;

        var trimmedSource = sourceId.Trim();
        var trimmedTarget = targetId.Trim();
        if (trimmedSource.Equals(trimmedTarget, StringComparison.OrdinalIgnoreCase))
            return false;

        lock (_sync)
        {
            EnsureLoadedLocked();

            var sourceIndex = _profiles.FindIndex(p => p.Id.Equals(trimmedSource, StringComparison.OrdinalIgnoreCase));
            var initialTargetIndex = _profiles.FindIndex(p => p.Id.Equals(trimmedTarget, StringComparison.OrdinalIgnoreCase));
            if (sourceIndex < 0 || initialTargetIndex < 0)
                return false;

            var moving = _profiles[sourceIndex];
            _profiles.RemoveAt(sourceIndex);

            var targetIndex = _profiles.FindIndex(p => p.Id.Equals(trimmedTarget, StringComparison.OrdinalIgnoreCase));
            var insertIndex = insertAfter ? targetIndex + 1 : targetIndex;
            if (insertIndex == sourceIndex)
            {
                _profiles.Insert(sourceIndex, moving);
                return false;
            }

            _profiles.Insert(insertIndex, moving);
            SaveLocked();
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
            SaveLocked();
        }

        var folderDeleted = false;
        var pendingCleanupOnExit = false;
        string? folderError = null;

        if (deleteProfileFolder && hasSafeFolder)
        {
            if (!Directory.Exists(safeFolderPath))
            {
                folderDeleted = true;
            }
            else
            {
                folderDeleted = TryDeleteDirectoryWithRetry(safeFolderPath, out folderError);
                if (!folderDeleted && Directory.Exists(safeFolderPath))
                {
                    // CEF's NetworkService/BrowserContext may still hold a handle until CefRuntime.Shutdown().
                    // Persist the folder name so shutdown (after CEF exits) and next startup cleanly remove it.
                    lock (_sync)
                    {
                        var stillUsedByActiveProfile = _profiles.Any(p =>
                            p.FolderName.Equals(removed.FolderName, StringComparison.OrdinalIgnoreCase));
                        if (!stillUsedByActiveProfile &&
                            IsSafeFolderName(removed.FolderName) &&
                            !_pendingDeletedFolders.Contains(removed.FolderName, StringComparer.OrdinalIgnoreCase))
                        {
                            _pendingDeletedFolders.Add(removed.FolderName);
                            SaveLocked();
                        }
                    }

                    pendingCleanupOnExit = true;
                }
            }
        }

        return new ProfileDeleteResult(true, null, folderDeleted, pendingCleanupOnExit, folderError);
    }

    // Attempts to remove any profile folders whose deletion was deferred due to active CEF file locks.
    // Call before CefRuntimeBootstrap.Initialize (startup) and right after CefRuntimeBootstrap.Shutdown (exit).
    public IReadOnlyList<string> PurgePendingDeletedFolders()
    {
        List<string> candidates;
        HashSet<string> activeFolders;

        lock (_sync)
        {
            EnsureLoadedLocked();
            if (_pendingDeletedFolders.Count == 0)
                return [];

            candidates = [.. _pendingDeletedFolders];
            activeFolders = new HashSet<string>(
                _profiles.Select(static p => p.FolderName),
                StringComparer.OrdinalIgnoreCase);
        }

        var removedFromDisk = new List<string>();
        var clearedFromQueue = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var folderName in candidates)
        {
            if (!IsSafeFolderName(folderName) ||
                activeFolders.Contains(folderName) ||
                !_paths.TryResolveProfileDirectory(folderName, out var fullPath))
            {
                clearedFromQueue.Add(folderName);
                continue;
            }

            if (!Directory.Exists(fullPath))
            {
                clearedFromQueue.Add(folderName);
                continue;
            }

            if (TryDeleteDirectoryWithRetry(fullPath, out _))
            {
                removedFromDisk.Add(folderName);
                clearedFromQueue.Add(folderName);
            }
        }

        if (clearedFromQueue.Count > 0)
        {
            lock (_sync)
            {
                var before = _pendingDeletedFolders.Count;
                _pendingDeletedFolders.RemoveAll(f => clearedFromQueue.Contains(f));
                if (_pendingDeletedFolders.Count != before)
                    SaveLocked();
            }
        }

        return removedFromDisk;
    }

    // Clears an idle profile's directory safely (normalizing attributes and sweeping unlocked files).
    public bool TryClearIdleProfileDirectory(string profileId, out string? errorMessage)
    {
        errorMessage = null;
        var profile = FindById(profileId);
        if (profile is null)
        {
            errorMessage = "Profile not found.";
            return false;
        }

        if (!_paths.TryResolveProfileDirectory(profile.FolderName, out var fullPath))
        {
            errorMessage = "Invalid profile folder path.";
            return false;
        }

        var cleared = !Directory.Exists(fullPath) || TryDeleteDirectoryWithRetry(fullPath, out errorMessage);
        Directory.CreateDirectory(fullPath);
        return cleared;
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

    private List<string> SanitizePendingFolders(IEnumerable<string>? rawFolders, IReadOnlyList<AccountProfile> activeProfiles)
    {
        var result = new List<string>();
        if (rawFolders is null)
            return result;

        var activeFolderSet = new HashSet<string>(
            activeProfiles.Select(static p => p.FolderName),
            StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawFolders)
        {
            var folder = raw?.Trim() ?? string.Empty;
            if (!IsSafeFolderName(folder) ||
                activeFolderSet.Contains(folder) ||
                !_paths.TryResolveProfileDirectory(folder, out _) ||
                !seen.Add(folder))
            {
                continue;
            }

            result.Add(folder);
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
            var pendingExists = _pendingDeletedFolders.Contains(candidate, StringComparer.OrdinalIgnoreCase);
            if (idExists || folderExists || pendingExists || !IsSafeFolderName(candidate))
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

    private void SaveLocked()
    {
        var dir = Path.GetDirectoryName(_paths.ProfilesFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var payload = new ProfileRegistryData
        {
            SchemaVersion = 1,
            Profiles = _profiles,
            PendingDeletedFolders = _pendingDeletedFolders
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

    private static bool StringListEqual(List<string> original, List<string> sanitized)
    {
        if (original.Count != sanitized.Count)
            return false;

        for (var i = 0; i < original.Count; i++)
        {
            if (!string.Equals(original[i], sanitized[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static bool TryDeleteDirectoryWithRetry(string fullPath, out string? lastError)
    {
        lastError = null;
        if (!Directory.Exists(fullPath))
            return true;

        for (var attempt = 0; attempt < DeleteRetryDelaysMs.Length; attempt++)
        {
            try
            {
                ClearReadOnlyAttributes(fullPath);
                Directory.Delete(fullPath, recursive: true);
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lastError = ex.Message;

                // Sweep all unlocked files and empty subfolders even if a single lock file is held.
                DeleteUnlockedEntriesBestEffort(fullPath);
                if (!Directory.Exists(fullPath))
                    return true;

                // On first lock failure, nudge GC once so any disposed CefGlue wrappers release refcounts.
                if (attempt == 0)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                Thread.Sleep(DeleteRetryDelaysMs[attempt]);
            }
        }

        if (!Directory.Exists(fullPath))
            return true;

        try
        {
            Directory.Delete(fullPath, recursive: true);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lastError = ex.Message;
            return !Directory.Exists(fullPath);
        }
    }

    private static void ClearReadOnlyAttributes(string rootPath)
    {
        try
        {
            var rootInfo = new DirectoryInfo(rootPath);
            if (!rootInfo.Exists)
                return;

            if ((rootInfo.Attributes & FileAttributes.ReadOnly) != 0)
                rootInfo.Attributes &= ~FileAttributes.ReadOnly;

            foreach (var file in rootInfo.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try
                {
                    if ((file.Attributes & FileAttributes.ReadOnly) != 0)
                        file.Attributes &= ~FileAttributes.ReadOnly;
                }
                catch
                {
                    // Best-effort attribute normalization.
                }
            }

            foreach (var dir in rootInfo.EnumerateDirectories("*", SearchOption.AllDirectories))
            {
                try
                {
                    if ((dir.Attributes & FileAttributes.ReadOnly) != 0)
                        dir.Attributes &= ~FileAttributes.ReadOnly;
                }
                catch
                {
                    // Best-effort attribute normalization.
                }
            }
        }
        catch
        {
            // Best-effort attribute normalization.
        }
    }

    private static void DeleteUnlockedEntriesBestEffort(string rootPath)
    {
        if (!Directory.Exists(rootPath))
            return;

        try
        {
            foreach (var file in Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attrs = File.GetAttributes(file);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                    File.Delete(file);
                }
                catch
                {
                    // Keep sweeping remaining unlocked files.
                }
            }

            var subDirs = Directory.EnumerateDirectories(rootPath, "*", SearchOption.AllDirectories)
                .OrderByDescending(static d => d.Length);
            foreach (var subDir in subDirs)
            {
                try
                {
                    Directory.Delete(subDir, recursive: false);
                }
                catch
                {
                    // Non-empty (locked file inside) or still in use.
                }
            }

            try
            {
                Directory.Delete(rootPath, recursive: false);
            }
            catch
            {
                // Still has locked entries; caller will retry or defer to exit.
            }
        }
        catch
        {
            // Ignore enumeration errors during best-effort sweep.
        }
    }
}
