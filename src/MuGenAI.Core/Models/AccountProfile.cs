using System.Text.Json.Serialization;

namespace MuGenAI.Core.Models;

// Curated GitHub Dark-friendly accent colors for distinguishing multi-account profiles.
public static class ProfileColorPalette
{
    public const string DefaultMuseColor = "#58a6ff";
    public const string DefaultGeminiColor = "#a371f7";

    public static IReadOnlyList<string> Swatches { get; } =
    [
        "#58a6ff", // Blue
        "#a371f7", // Purple
        "#3fb950", // Green
        "#d29922", // Amber
        "#f78166", // Coral
        "#39c5cf", // Cyan
        "#db61a2", // Pink
        "#79c0ff"  // Sky
    ];

    public static string GetDefaultColor(ServiceId serviceId) => serviceId switch
    {
        ServiceId.Gemini => DefaultGeminiColor,
        _ => DefaultMuseColor
    };

    public static bool IsValidHexColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        if (trimmed.Length != 7 || trimmed[0] != '#')
            return false;

        for (var i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(trimmed[i]))
                return false;
        }

        return true;
    }

    public static string NormalizeColor(string? value, ServiceId fallbackService)
    {
        if (IsValidHexColor(value))
            return value!.Trim().ToLowerInvariant();

        return GetDefaultColor(fallbackService);
    }
}

// Persistent metadata for an isolated Muse or Gemini account profile stored under data/profiles/<FolderName>.
public sealed class AccountProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ServiceId ServiceId { get; set; } = ServiceId.Muse;
    public string FolderName { get; set; } = string.Empty;
    public string AccentColor { get; set; } = ProfileColorPalette.DefaultMuseColor;
    public double ZoomFactor { get; set; } = 1.0;
    public bool IsDefault { get; set; } = false;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedUtc { get; set; }

    [JsonIgnore]
    public ServiceDefinition Service => ServiceCatalog.Get(ServiceId);

    [JsonIgnore]
    public string DisplayTitle => $"{Service.DisplayName} · {Name}";

    public AccountProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        ServiceId = ServiceId,
        FolderName = FolderName,
        AccentColor = AccentColor,
        ZoomFactor = ZoomFactor,
        IsDefault = IsDefault,
        CreatedUtc = CreatedUtc,
        LastUsedUtc = LastUsedUtc
    };
}

// Root JSON payload serialized to data/profiles.json.
public sealed class ProfileRegistryData
{
    public int SchemaVersion { get; set; } = 1;
    public List<AccountProfile> Profiles { get; set; } = [];
    public List<string> PendingDeletedFolders { get; set; } = [];
}

public sealed record ProfileDeleteResult(
    bool Success,
    string? ErrorMessage = null,
    bool FolderDeleted = false,
    bool PendingCleanupOnExit = false,
    string? FolderErrorMessage = null);
