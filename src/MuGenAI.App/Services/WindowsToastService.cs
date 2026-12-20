using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform;
using CommunityToolkit.WinUI.Notifications;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

public sealed record ToastActivationTarget(string? ProfileId, ServiceId? FallbackService);

// Menampilkan Windows Toast Notifications saat jendela MuGenAI-CEF berada di latar belakang atau system tray.
// Mengklik toast akan memfokuskan (atau membuka) jendela profil akun yang tepat melalui routing profileId.
public sealed class WindowsToastService : IDisposable
{
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2.5);

    private readonly PortablePaths _paths;
    private readonly LogHub? _logHub;
    private readonly object _sync = new();
    private readonly Dictionary<(string ProfileKey, NotificationSoundKind Kind), DateTimeOffset> _lastShown = new();

    private Action<ToastActivationTarget>? _onActivated;
    private string? _logoFilePath;
    private bool _registered;
    private bool _available;
    private bool _disposed;

    public WindowsToastService(PortablePaths paths, LogHub? logHub = null)
    {
        _paths = paths;
        _logHub = logHub;
    }

    public bool IsAvailable => _available;

    public void Register(Action<ToastActivationTarget> onActivated)
    {
        if (_disposed || _registered)
            return;

        _onActivated = onActivated;
        _logoFilePath = EnsureToastLogoFile();

        try
        {
            ToastNotificationManagerCompat.OnActivated += OnToastActivated;
            _registered = true;
            _available = true;
            _logHub?.Info("Windows toast notification handler registered.");
        }
        catch (Exception ex)
        {
            _available = false;
            _logHub?.Warn($"Windows toast notifications unavailable; falling back to sound alerts only: {ex.Message}");
        }
    }

    public bool NotifyIfBackground(
        Window window,
        bool enabled,
        AccountProfile profile,
        NotificationSoundKind kind,
        string reason,
        Func<uint, bool>? isOwnedProcess = null)
    {
        if (_disposed || !enabled || !_available || profile is null)
            return false;

        if (!SoundNotificationService.IsWindowInBackgroundOrTray(window, isOwnedProcess))
            return false;

        var profileKey = profile.Id.ToLowerInvariant();
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var key = (profileKey, kind);
            if (_lastShown.TryGetValue(key, out var last) && now - last < Cooldown)
                return false;

            _lastShown[key] = now;
        }

        try
        {
            var (title, body) = BuildToastMessage(profile, kind, reason);
            var builder = new ToastContentBuilder()
                .AddArgument("action", "focus")
                .AddArgument("profile", profile.Id)
                .AddArgument("service", profile.ServiceId.ToString())
                .AddText(title)
                .AddText(body)
                // Bisukan audio toast bawaan Windows karena MuGenAI-CEF memutar alert WAV sendiri melalui SoundNotificationService.
                .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), silent: true);

            var logoPath = EnsureProfileToastLogoFile(profile) ?? _logoFilePath;
            if (!string.IsNullOrWhiteSpace(logoPath) && File.Exists(logoPath))
                builder.AddAppLogoOverride(new Uri(logoPath), ToastGenericAppLogoCrop.Default);

            var safeTag = BuildSafeToastTag(profile.Id, kind);
            builder.Show(toast =>
            {
                toast.Tag = safeTag;
                toast.Group = "MuGenAI-CEF";
            });

            _logHub?.Info($"[Toast] Shown Windows notification for {profile.DisplayTitle} ({kind}): {title}");
            return true;
        }
        catch (Exception ex)
        {
            _available = false;
            _logHub?.Warn($"[Toast] Failed to display Windows notification; falling back to sound alerts only: {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _onActivated = null;

        if (_registered)
        {
            try
            {
                ToastNotificationManagerCompat.OnActivated -= OnToastActivated;
            }
            catch
            {
                // Abaikan error saat shutdown.
            }
            _registered = false;
        }
    }

    private void OnToastActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        if (_disposed)
            return;

        string? profileId = null;
        ServiceId? fallbackService = null;
        try
        {
            var args = ToastArguments.Parse(e.Argument);
            if (args.TryGetValue("profile", out var rawProfile) && ProfileStore.IsSafeProfileId(rawProfile))
                profileId = rawProfile.Trim();

            if (args.TryGetValue("service", out var rawService) &&
                Enum.TryParse<ServiceId>(rawService, ignoreCase: true, out var parsed))
            {
                fallbackService = parsed;
            }
        }
        catch
        {
            // Tetap fokuskan jendela meskipun argumen toast gagal diurai.
        }

        _onActivated?.Invoke(new ToastActivationTarget(profileId, fallbackService));
    }

    // WinRT ToastNotification.Tag dibatasi maksimal 64 karakter.
    private static string BuildSafeToastTag(string profileId, NotificationSoundKind kind)
    {
        var raw = $"{profileId}-{kind}";
        if (raw.Length <= 60)
            return raw;

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profileId)))[..12];
        return $"p-{hash}-{kind}";
    }

    private string? EnsureProfileToastLogoFile(AccountProfile profile)
    {
        try
        {
            var fileName = TaskbarIdentityHelper.BuildToastLogoFileName(profile);
            var logoPath = Path.Combine(_paths.DataDirectory, "icons", fileName);
            if (File.Exists(logoPath) && new FileInfo(logoPath).Length > 0)
                return logoPath;

            return ProfileIconGenerator.TryWriteToastPngFile(logoPath, profile, secondary: null, size: 128)
                ? logoPath
                : null;
        }
        catch
        {
            return null;
        }
    }

    private string? EnsureToastLogoFile()
    {
        try
        {
            var logoPath = Path.Combine(_paths.DataDirectory, "appicon.png");
            if (File.Exists(logoPath) && new FileInfo(logoPath).Length > 0)
                return logoPath;

            var uri = new Uri("avares://MuGenAI-CEF/Assets/appicon.png");
            if (!AssetLoader.Exists(uri))
                return null;

            Directory.CreateDirectory(_paths.DataDirectory);
            using var src = AssetLoader.Open(uri);
            using var dst = File.Create(logoPath);
            src.CopyTo(dst);
            return logoPath;
        }
        catch
        {
            return null;
        }
    }

    private static (string Title, string Body) BuildToastMessage(
        AccountProfile profile,
        NotificationSoundKind kind,
        string reason)
    {
        var name = profile.DisplayTitle;
        var cleanReason = (reason ?? string.Empty).Trim();

        if (cleanReason.Equals("response_finished", StringComparison.OrdinalIgnoreCase))
            return ($"{name} finished", $"Your {name} response is ready. Click to view.");

        if (cleanReason.Equals("approval_prompt", StringComparison.OrdinalIgnoreCase))
            return ($"{name} needs your approval", $"A confirmation or approval prompt is waiting in {name}.");

        if (cleanReason.Equals("web_notification", StringComparison.OrdinalIgnoreCase) ||
            cleanReason.Contains("web notification", StringComparison.OrdinalIgnoreCase))
            return ($"{name} notification", $"New notification received from {name}. Click to open.");

        if (cleanReason.StartsWith("Downloaded ", StringComparison.OrdinalIgnoreCase))
            return ($"{name} download complete", cleanReason);

        if (cleanReason.Contains("permission", StringComparison.OrdinalIgnoreCase))
            return ($"{name} permission request", cleanReason);

        var defaultTitle = kind == NotificationSoundKind.AttentionRequired
            ? $"{name} needs your attention"
            : $"{name} update";
        var defaultBody = string.IsNullOrWhiteSpace(cleanReason)
            ? $"Click to bring {name} to the front."
            : cleanReason;

        return (defaultTitle, defaultBody);
    }
}
