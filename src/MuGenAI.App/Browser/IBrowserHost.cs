using Avalonia.Controls;
using MuGenAI.App.Services;
using MuGenAI.Core.Models;

namespace MuGenAI.App.Browser;

// Kontrak host browser untuk satu tab layanan MuGenAI-CEF.
public interface IBrowserHost : IDisposable
{
    ServiceDefinition Service { get; }
    Control View { get; }
    string CurrentUrl { get; }
    double ZoomFactor { get; }
    bool IsBrowserReady { get; }
    bool IsInitializing { get; }
    uint BrowserProcessId { get; }

    event EventHandler<string>? UrlChanged;
    event EventHandler<string>? StatusChanged;
    event EventHandler<string>? DownloadCompleted;
    event EventHandler<(NotificationSoundKind Kind, string Reason)>? NotificationRequested;
    event EventHandler<AppShortcutAction>? ShortcutPressed;
    event EventHandler<string>? RuntimeMissing;

    Task<bool> EnsureInitializedAsync();
    void NavigateHome();
    void Reload();
    void GoBack();
    void GoForward();
    void SetZoom(double zoomFactor);
    void SetHostVisible(bool visible);
    void RefreshBounds();
    void NotifyWindowMoved();
    void SetBackgroundMonitoring(bool isBackground);
    void ApplyReducedMotion(bool enabled);
    void ApplyForceSmoothAnimations(bool enabled);
    void SetSleepWhenHidden(bool enabled);
    Task<bool> ClearCacheAsync();
    Task<bool> ClearSessionAsync();
    Task<bool> CloseBrowserAsync(TimeSpan? timeout = null);
}
