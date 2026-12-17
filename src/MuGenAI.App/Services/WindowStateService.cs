using Avalonia;
using Avalonia.Controls;
using MuGenAI.Core.Models;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Menyimpan dan memulihkan posisi, ukuran, serta status Maximized jendela ke data/window-state.json
// dengan validasi terhadap layar monitor yang sedang aktif.
public sealed class WindowStateService
{
    private readonly SettingsStore _settingsStore;
    private readonly LogHub? _logHub;

    private int? _lastNormalX;
    private int? _lastNormalY;
    private double _lastNormalWidth = 1280;
    private double _lastNormalHeight = 820;

    public WindowStateService(SettingsStore settingsStore, LogHub? logHub = null)
    {
        _settingsStore = settingsStore;
        _logHub = logHub;
    }

    public void AttachAndRestore(Window window)
    {
        var saved = _settingsStore.LoadWindowState();
        _lastNormalWidth = saved.Width >= window.MinWidth ? saved.Width : 1280;
        _lastNormalHeight = saved.Height >= window.MinHeight ? saved.Height : 820;
        _lastNormalX = saved.X;
        _lastNormalY = saved.Y;

        window.Width = _lastNormalWidth;
        window.Height = _lastNormalHeight;

        if (saved.X.HasValue && saved.Y.HasValue)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(saved.X.Value, saved.Y.Value);
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.PositionChanged += (_, _) => CaptureNormalBounds(window);
        window.Resized += (_, _) => CaptureNormalBounds(window);

        window.Opened += (_, _) =>
        {
            ValidatePositionOnActiveScreens(window);
            if (saved.IsMaximized)
                window.WindowState = WindowState.Maximized;
        };
    }

    public void Save(Window window)
    {
        CaptureNormalBounds(window);

        var data = new WindowStateData
        {
            X = _lastNormalX,
            Y = _lastNormalY,
            Width = _lastNormalWidth >= window.MinWidth ? _lastNormalWidth : 1280,
            Height = _lastNormalHeight >= window.MinHeight ? _lastNormalHeight : 820,
            IsMaximized = window.WindowState == WindowState.Maximized
        };

        try
        {
            _settingsStore.SaveWindowState(data);
        }
        catch (Exception ex)
        {
            _logHub?.Warn($"Failed to save window state: {ex.Message}");
        }
    }

    private void CaptureNormalBounds(Window window)
    {
        if (window.WindowState != WindowState.Normal)
            return;

        if (window.Bounds.Width >= window.MinWidth)
            _lastNormalWidth = Math.Round(window.Bounds.Width);
        if (window.Bounds.Height >= window.MinHeight)
            _lastNormalHeight = Math.Round(window.Bounds.Height);

        _lastNormalX = window.Position.X;
        _lastNormalY = window.Position.Y;
    }

    private void ValidatePositionOnActiveScreens(Window window)
    {
        try
        {
            var screens = window.Screens.All;
            if (screens.Count == 0)
                return;

            var pos = window.Position;
            var isVisibleOnAnyScreen = screens.Any(s =>
                pos.X + 80 > s.WorkingArea.X &&
                pos.X < s.WorkingArea.X + s.WorkingArea.Width &&
                pos.Y + 24 > s.WorkingArea.Y &&
                pos.Y < s.WorkingArea.Y + s.WorkingArea.Height);

            if (isVisibleOnAnyScreen)
                return;

            var area = (window.Screens.Primary ?? screens[0]).WorkingArea;
            var scaling = window.RenderScaling > 0 ? window.RenderScaling : 1.0;
            var pixelWidth = (int)Math.Round(window.Width * scaling);
            var pixelHeight = (int)Math.Round(window.Height * scaling);

            window.Position = new PixelPoint(
                area.X + Math.Max(0, (area.Width - pixelWidth) / 2),
                area.Y + Math.Max(0, (area.Height - pixelHeight) / 2));

            _lastNormalX = window.Position.X;
            _lastNormalY = window.Position.Y;
        }
        catch
        {
            // Validasi monitor bersifat best-effort, tidak boleh menghambat startup
        }
    }
}
