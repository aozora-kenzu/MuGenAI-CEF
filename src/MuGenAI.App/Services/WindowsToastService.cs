using Avalonia.Controls;
using Avalonia.Platform;
using CommunityToolkit.WinUI.Notifications;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Menampilkan Windows Toast Notification (App Notification / Notification Center) saat MuGenAI berada di background
// atau System Tray. Klik pada toast membawa jendela MuGenAI ke depan dan mengaktifkan tab layanan terkait.
// Bila registrasi/pengiriman toast gagal di lingkungan Windows terbatas, layanan jatuh kembali secara senyap ke suara saja.
public sealed class WindowsToastService : IDisposable
{
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2.5);

    private readonly PortablePaths _paths;
    private readonly LogHub? _logHub;
    private readonly object _sync = new();
    private readonly Dictionary<(ServiceId ServiceId, NotificationSoundKind Kind), DateTimeOffset> _lastShown = new();

    private Action<ServiceId?>? _onActivated;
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

    public void Register(Action<ServiceId?> onActivated)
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
        ServiceId serviceId,
        NotificationSoundKind kind,
        string reason,
        Func<uint, bool>? isOwnedProcess = null)
    {
        if (_disposed || !enabled || !_available)
            return false;

        if (!SoundNotificationService.IsApplicationInBackgroundOrTray(window, isOwnedProcess))
            return false;

        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var key = (serviceId, kind);
            if (_lastShown.TryGetValue(key, out var last) && now - last < Cooldown)
                return false;

            _lastShown[key] = now;
        }

        try
        {
            var (title, body) = BuildToastMessage(serviceId, kind, reason);
            var builder = new ToastContentBuilder()
                .AddArgument("action", "focus")
                .AddArgument("service", serviceId.ToString())
                .AddText(title)
                .AddText(body)
                // Audio toast disenyapkan karena MuGenAI sudah mengelola nada notifikasi sendiri via SoundNotificationService.
                .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), silent: true);

            if (!string.IsNullOrWhiteSpace(_logoFilePath) && File.Exists(_logoFilePath))
                builder.AddAppLogoOverride(new Uri(_logoFilePath), ToastGenericAppLogoCrop.Default);

            builder.Show(toast =>
            {
                toast.Tag = $"{serviceId}-{kind}";
                toast.Group = "MuGenAI-CEF";
            });

            _logHub?.Info($"[Toast] Shown Windows notification for {serviceId} ({kind}): {title}");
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
                // Abaikan error saat shutdown
            }
            _registered = false;
        }
    }

    private void OnToastActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        if (_disposed)
            return;

        ServiceId? targetService = null;
        try
        {
            var args = ToastArguments.Parse(e.Argument);
            if (args.TryGetValue("service", out var rawService) &&
                Enum.TryParse<ServiceId>(rawService, ignoreCase: true, out var parsed))
            {
                targetService = parsed;
            }
        }
        catch
        {
            // Tetap fokuskan jendela utama meski argumen toast tidak terbaca
        }

        _onActivated?.Invoke(targetService);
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
        ServiceId serviceId,
        NotificationSoundKind kind,
        string reason)
    {
        var name = ServiceCatalog.Get(serviceId).DisplayName;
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
