using MuGenAI.App.Services;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Browser;

// Mengelola siklus hidup host CEF per layanan dengan inisialisasi malas saat tab pertama kali diaktifkan.
public sealed class BrowserHostManager : IDisposable
{
    private readonly PortablePaths _paths;
    private readonly LogHub _logHub;
    private readonly Dictionary<ServiceId, IBrowserHost> _hosts = new();
    private bool _disposed;

    public BrowserHostManager(PortablePaths paths, LogHub logHub, AppSettings? settings = null)
    {
        _paths = paths;
        _logHub = logHub;

        foreach (var service in ServiceCatalog.All)
        {
            var profileDir = _paths.GetProfileDirectory(service.ProfileFolderName);
            var initialZoom = settings?.GetZoom(service.Id) ?? 1.0;
            var host = new CefBrowserHost(service, profileDir, _paths.DownloadsDirectory, _logHub, initialZoom, settings);
            host.UrlChanged += (_, url) => HostUrlChanged?.Invoke(this, (service.Id, url));
            host.StatusChanged += (_, message) => HostStatusChanged?.Invoke(this, (service.Id, message));
            host.DownloadCompleted += (_, message) => HostDownloadCompleted?.Invoke(this, (service.Id, message));
            host.NotificationRequested += (_, args) => HostNotificationRequested?.Invoke(this, (service.Id, args.Kind, args.Reason));
            host.ShortcutPressed += (_, action) => HostShortcutPressed?.Invoke(this, action);
            host.RuntimeMissing += (_, message) => HostRuntimeMissing?.Invoke(this, message);
            _hosts[service.Id] = host;
        }
    }

    public event EventHandler<(ServiceId ServiceId, string Url)>? HostUrlChanged;
    public event EventHandler<(ServiceId ServiceId, string Message)>? HostStatusChanged;
    public event EventHandler<(ServiceId ServiceId, string Message)>? HostDownloadCompleted;
    public event EventHandler<(ServiceId ServiceId, NotificationSoundKind Kind, string Reason)>? HostNotificationRequested;
    public event EventHandler<AppShortcutAction>? HostShortcutPressed;
    public event EventHandler<string>? HostRuntimeMissing;

    public IBrowserHost GetHost(ServiceId serviceId) => _hosts[serviceId];

    public async Task<bool> ActivateAsync(ServiceId serviceId)
    {
        if (_disposed)
            return false;

        var host = _hosts[serviceId];
        return await host.EnsureInitializedAsync();
    }

    public async Task ActivateSplitAsync()
    {
        if (_disposed)
            return;

        await Task.WhenAll(_hosts.Values.Select(static h => h.EnsureInitializedAsync()));
        RefreshAllBounds();
    }

    public void RefreshAllBounds()
    {
        if (_disposed)
            return;

        foreach (var host in _hosts.Values)
            host.RefreshBounds();
    }

    public void NotifyAllWindowMoved()
    {
        if (_disposed)
            return;

        foreach (var host in _hosts.Values)
            host.NotifyWindowMoved();
    }

    public void SetAllBackgroundMonitoring(bool isBackground)
    {
        if (_disposed)
            return;

        foreach (var host in _hosts.Values)
            host.SetBackgroundMonitoring(isBackground);
    }

    public void ApplyAllReducedMotion(bool enabled)
    {
        if (_disposed)
            return;

        foreach (var host in _hosts.Values)
            host.ApplyReducedMotion(enabled);
    }

    public void SetAllSleepWhenHidden(bool enabled)
    {
        if (_disposed)
            return;

        foreach (var host in _hosts.Values)
            host.SetSleepWhenHidden(enabled);
    }

    public bool OwnsProcessId(uint processId)
    {
        if (_disposed || processId == 0)
            return false;

        foreach (var host in _hosts.Values)
        {
            if (host.BrowserProcessId == processId)
                return true;
        }

        return false;
    }

    // Menutup seluruh browser CEF dan popup terkait secara terkoordinasi sebelum CefRuntime.Shutdown().
    public async Task CloseAllBrowsersAsync(TimeSpan? timeout = null)
    {
        if (_disposed)
            return;

        var hosts = _hosts.Values.ToArray();
        await Task.WhenAll(hosts.Select(h => h.CloseBrowserAsync(timeout ?? TimeSpan.FromSeconds(5))));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var host in _hosts.Values)
            host.Dispose();
        _hosts.Clear();
    }
}
