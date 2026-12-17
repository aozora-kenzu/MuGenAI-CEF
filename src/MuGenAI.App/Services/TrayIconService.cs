using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MuGenAI.Core.Models;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Mengelola ikon system tray Avalonia dan mendaftarkannya ke TrayIcon.Icons milik Application.
// Jika pendaftaran gagal, IsRegistered bernilai false agar CloseToTray tidak menyembunyikan jendela tanpa jalur keluar.
public sealed class TrayIconService : IDisposable
{
    private readonly LogHub? _logHub;
    private TrayIcon? _trayIcon;
    private bool _disposed;

    public TrayIconService(LogHub? logHub = null)
    {
        _logHub = logHub;
    }

    public bool IsRegistered { get; private set; }

    public bool Register(
        Action onToggleVisibility,
        Action onShowWindow,
        Action<ServiceId> onOpenService,
        Action onExit)
    {
        if (_disposed || IsRegistered)
            return IsRegistered;

        if (Application.Current is not { } app)
            return false;

        var menu = new NativeMenu();

        var showItem = new NativeMenuItem("Show MuGenAI-CEF");
        showItem.Click += (_, _) => onShowWindow();

        var museItem = new NativeMenuItem("Open Muse");
        museItem.Click += (_, _) => onOpenService(ServiceId.Muse);

        var geminiItem = new NativeMenuItem("Open Gemini");
        geminiItem.Click += (_, _) => onOpenService(ServiceId.Gemini);

        var exitItem = new NativeMenuItem("Exit MuGenAI-CEF");
        exitItem.Click += (_, _) => onExit();

        menu.Items.Add(showItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(museItem);
        menu.Items.Add(geminiItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exitItem);

        var trayIcon = new TrayIcon
        {
            ToolTipText = "MuGenAI-CEF - Muse & Gemini",
            Menu = menu,
            IsVisible = true
        };

        try
        {
            var iconUri = new Uri("avares://MuGenAI-CEF/Assets/appicon.png");
            if (AssetLoader.Exists(iconUri))
            {
                using var stream = AssetLoader.Open(iconUri);
                trayIcon.Icon = new WindowIcon(new Bitmap(stream));
            }
        }
        catch
        {
            // Ikon visual bersifat opsional; menu tray tetap berjalan
        }

        trayIcon.Clicked += (_, _) => onToggleVisibility();

        try
        {
            TrayIcon.SetIcons(app, new TrayIcons { trayIcon });
            _trayIcon = trayIcon;
            IsRegistered = true;
            _logHub?.Info("System tray icon registered.");
            return true;
        }
        catch (Exception ex)
        {
            trayIcon.Dispose();
            IsRegistered = false;
            _logHub?.Warn($"System tray registration failed; close-to-tray disabled: {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        IsRegistered = false;

        if (_trayIcon is not null)
        {
            try
            {
                _trayIcon.IsVisible = false;
                if (Application.Current is { } app)
                    TrayIcon.SetIcons(app, null);
                _trayIcon.Dispose();
            }
            catch
            {
                // Jangan melempar exception saat proses shutdown
            }
            _trayIcon = null;
        }
    }
}
