using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Win32;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Mendaftarkan global hotkey Windows (default Ctrl+Alt+M) untuk menampilkan atau menyembunyikan jendela utama.
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x4D47; // "MG"
    private const uint WmHotkey = 0x0312;

    private readonly Window _window;
    private readonly Action _onPressed;
    private readonly LogHub? _logHub;

    private IntPtr _hwnd;
    private bool _hookAdded;
    private bool _registered;
    private bool _disposed;

    public GlobalHotkeyService(Window window, Action onPressed, LogHub? logHub = null)
    {
        _window = window;
        _onPressed = onPressed;
        _logHub = logHub;
    }

    public string ActiveGesture { get; private set; } = "Ctrl+Alt+M";
    public bool IsRegistered => _registered;

    public bool Register(string? gesture)
    {
        if (_disposed)
            return false;

        Unregister();

        _hwnd = _window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (_hwnd == IntPtr.Zero)
            return false;

        var parsed = HotkeyGestureParser.ParseOrDefault(gesture);
        ActiveGesture = parsed.NormalizedGesture;

        if (!_hookAdded)
        {
            Win32Properties.AddWndProcHookCallback(_window, WndProc);
            _hookAdded = true;
        }

        _registered = RegisterHotKey(_hwnd, HotkeyId, parsed.Modifiers, parsed.VirtualKey);
        if (_registered)
            _logHub?.Info($"Global hotkey registered ({ActiveGesture}).");
        else
            _logHub?.Warn($"Could not register global hotkey ({ActiveGesture}); it may be in use by another app.");

        return _registered;
    }

    public void Unregister()
    {
        if (_registered && _hwnd != IntPtr.Zero)
            UnregisterHotKey(_hwnd, HotkeyId);

        _registered = false;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Unregister();
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            _onPressed();
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
