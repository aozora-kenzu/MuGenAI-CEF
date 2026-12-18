using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App.ViewModels;

public enum ToastLevel
{
    Info,
    Success,
    Warning,
    Error
}

// ViewModel utama shell MuGenAI (tab Muse/Gemini/Split, toast, Live Log, dan state modal About/Updater).
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxUiLogEntries = 500;

    private readonly SettingsStore _settingsStore;
    private readonly LogHub _logHub;
    private readonly bool _startupDisableGpuVsync;
    private readonly bool _startupEnableGpuRasterZeroCopy;
    private readonly bool _startupDisableDirectComposition;
    private CancellationTokenSource? _toastCts;
    private bool _disposed;

    public MainViewModel(PortablePaths paths, SettingsStore settingsStore, AppSettings settings, LogHub logHub)
    {
        Paths = paths;
        _settingsStore = settingsStore;
        Settings = settings;
        _logHub = logHub;

        _activeService = settings.ActiveService;
        _isSplitView = settings.SplitView;
        _isLiveLogsVisible = settings.ShowLiveLogs;
        _closeToTray = settings.CloseToTray;
        _checkUpdatesOnStartup = settings.CheckUpdatesOnStartup;
        _enableSoundNotifications = settings.EnableSoundNotifications;
        _enableToastNotifications = settings.EnableToastNotifications;
        _disableGpuVsync = settings.DisableGpuVsync;
        _enableGpuRasterZeroCopy = settings.EnableGpuRasterZeroCopy;
        _disableDirectComposition = settings.DisableDirectComposition;
        _reducedMotion = settings.ReducedMotion;
        _forceSmoothAnimations = settings.ForceSmoothAnimations;
        _sleepInactiveTab = settings.SleepInactiveTab;
        _openLastWorkspaceOnStartup = settings.OpenLastWorkspaceOnStartup;

        _startupDisableGpuVsync = settings.DisableGpuVsync;
        _startupEnableGpuRasterZeroCopy = settings.EnableGpuRasterZeroCopy;
        _startupDisableDirectComposition = settings.DisableDirectComposition;

        var infoVer = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
            ?? "2.1.0";
        var plusIdx = infoVer.IndexOf('+');
        AppVersion = plusIdx > 0 ? infoVer[..plusIdx] : infoVer;

        foreach (var entry in _logHub.GetSnapshot())
            LiveLogs.Add(entry);

        _logHub.EntryAdded += OnLogEntryAdded;
        _logHub.Cleared += OnLogCleared;
    }

    public PortablePaths Paths { get; }
    public AppSettings Settings { get; }
    public LogHub LogHub => _logHub;
    public ObservableCollection<LogEntry> LiveLogs { get; } = [];

    public string AppVersion { get; }
    public string AppVersionDisplay => $"v{AppVersion}";
    public string AboutSubtitleDisplay => "Portable Muse & Gemini Desktop Client · .NET 10 · Avalonia 12 · CEF";
    public string StackDisplay => ".NET 10 · Avalonia UI 12 · CommunityToolkit.Mvvm · CEF";
    public string AppFolderPath => Paths.BaseDirectory;
    public string DataFolderPath => Paths.DataDirectory;
    public string CefFolderPath => Paths.CefDirectory;
    public string CefRequiredVersionDisplay => $"v{CefRuntimeFileValidator.ExpectedRuntimeVersion}";
    public string CefRuntimeArchiveName => CefRuntimeFileValidator.RuntimeAssetFileName;
    public string CefManualDownloadUrl => CefRuntimeInstallerService.ManualReleasePageUrl;

    // Metadata tautan dibangun dengan UriBuilder agar selalu valid dan terpusat
    public string EmailAddress => "aozora@botsec.dev";
    public string EmailUrl => "mailto:" + EmailAddress;
    public string WebsiteUrl => new UriBuilder("https", "botsec.dev").Uri.AbsoluteUri.TrimEnd('/');
    public string TelegramHandle => "@AozoraKZ";
    public string TelegramUrl => new UriBuilder("https", "t.me", -1, "/AozoraKZ").Uri.AbsoluteUri;
    public string GitHubProfileUrl => new UriBuilder("https", "github.com", -1, "/aozora-kenzu").Uri.AbsoluteUri;
    public string GitHubRepoUrl => new UriBuilder("https", "github.com", -1, "/aozora-kenzu/MuGenAI-CEF").Uri.AbsoluteUri;

    [ObservableProperty] private ServiceId _activeService;
    [ObservableProperty] private bool _isSplitView;
    [ObservableProperty] private bool _isLiveLogsVisible;
    [ObservableProperty] private bool _closeToTray;
    [ObservableProperty] private bool _checkUpdatesOnStartup;
    [ObservableProperty] private bool _enableSoundNotifications;
    [ObservableProperty] private bool _enableToastNotifications;
    [ObservableProperty] private bool _disableGpuVsync;
    [ObservableProperty] private bool _enableGpuRasterZeroCopy;
    [ObservableProperty] private bool _disableDirectComposition;
    [ObservableProperty] private bool _reducedMotion;
    [ObservableProperty] private bool _forceSmoothAnimations;
    [ObservableProperty] private bool _sleepInactiveTab;
    [ObservableProperty] private bool _openLastWorkspaceOnStartup;
    [ObservableProperty] private bool _isCefMissing;
    [ObservableProperty] private string _cefMissingMessage = "CEF runtime files are required in data\\cef\\ to display Muse and Gemini.";
    [ObservableProperty] private bool _isDownloadingCefRuntime;
    [ObservableProperty] private double _cefDownloadProgressPercent;
    [ObservableProperty] private bool _isCefDownloadIndeterminate;
    [ObservableProperty] private string _cefDownloadStatusText = string.Empty;
    [ObservableProperty] private string _statusText = "Ready.";
    [ObservableProperty] private string _currentUrl = string.Empty;
    [ObservableProperty] private string _toastText = string.Empty;
    [ObservableProperty] private bool _isToastVisible;
    [ObservableProperty] private ToastLevel _toastLevel = ToastLevel.Info;

    // State kartu Application Update pada modal About (terhubung ke UpdateCoordinator & UpdateService)
    [ObservableProperty] private string _updateStatusMessage = "Click Check Now to query GitHub Releases.";
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private bool _canSelfUpdate;
    [ObservableProperty] private bool _isApplyingUpdate;

    public Func<Task>? CheckForUpdatesHandler { get; set; }
    public Func<Task>? UpdateAndRestartHandler { get; set; }
    public Action<bool>? ReducedMotionChangedHandler { get; set; }
    public Action<bool>? ForceSmoothAnimationsChangedHandler { get; set; }
    public Action<bool>? SleepInactiveTabChangedHandler { get; set; }
    public Action? RestartAppHandler { get; set; }

    public bool RequiresPerformanceRestart =>
        DisableGpuVsync != _startupDisableGpuVsync ||
        EnableGpuRasterZeroCopy != _startupEnableGpuRasterZeroCopy ||
        DisableDirectComposition != _startupDisableDirectComposition;

    public ServiceDefinition ActiveServiceDefinition => ServiceCatalog.Get(ActiveService);
    public bool IsMuseTabActive => !IsSplitView && ActiveService == ServiceId.Muse;
    public bool IsGeminiTabActive => !IsSplitView && ActiveService == ServiceId.Gemini;
    public string ZoomDisplay => $"{Math.Round(Settings.GetZoom(ActiveService) * 100)}%";
    public string LogCountDisplay => $"{LiveLogs.Count} entries";

    private static readonly IBrush BlueBrush = new SolidColorBrush(Color.Parse("#58a6ff"));
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse("#3fb950"));
    private static readonly IBrush YellowBrush = new SolidColorBrush(Color.Parse("#e3b341"));
    private static readonly IBrush RedBrush = new SolidColorBrush(Color.Parse("#f85149"));

    public IBrush ToastAccentBrush => ToastLevel switch
    {
        ToastLevel.Success => GreenBrush,
        ToastLevel.Warning => YellowBrush,
        ToastLevel.Error => RedBrush,
        _ => BlueBrush
    };

    public string ToastIconName => ToastLevel switch
    {
        ToastLevel.Success => "checkmark-circle-02",
        ToastLevel.Warning => "alert-02",
        ToastLevel.Error => "alert-02",
        _ => "information-circle"
    };

    partial void OnActiveServiceChanged(ServiceId value)
    {
        Settings.ActiveService = value;
        SaveSettings();
        OnPropertyChanged(nameof(ActiveServiceDefinition));
        OnPropertyChanged(nameof(IsMuseTabActive));
        OnPropertyChanged(nameof(IsGeminiTabActive));
        OnPropertyChanged(nameof(ZoomDisplay));
    }

    partial void OnIsSplitViewChanged(bool value)
    {
        Settings.SplitView = value;
        SaveSettings();
        OnPropertyChanged(nameof(IsMuseTabActive));
        OnPropertyChanged(nameof(IsGeminiTabActive));
    }

    partial void OnIsLiveLogsVisibleChanged(bool value)
    {
        Settings.ShowLiveLogs = value;
        SaveSettings();
    }

    partial void OnCloseToTrayChanged(bool value)
    {
        Settings.CloseToTray = value;
        SaveSettings();
    }

    partial void OnCheckUpdatesOnStartupChanged(bool value)
    {
        Settings.CheckUpdatesOnStartup = value;
        SaveSettings();
    }

    partial void OnEnableSoundNotificationsChanged(bool value)
    {
        Settings.EnableSoundNotifications = value;
        SaveSettings();
    }

    partial void OnEnableToastNotificationsChanged(bool value)
    {
        Settings.EnableToastNotifications = value;
        SaveSettings();
    }

    partial void OnDisableGpuVsyncChanged(bool value)
    {
        Settings.DisableGpuVsync = value;
        SaveSettings();
        OnPropertyChanged(nameof(RequiresPerformanceRestart));
    }

    partial void OnEnableGpuRasterZeroCopyChanged(bool value)
    {
        Settings.EnableGpuRasterZeroCopy = value;
        SaveSettings();
        OnPropertyChanged(nameof(RequiresPerformanceRestart));
    }

    partial void OnDisableDirectCompositionChanged(bool value)
    {
        Settings.DisableDirectComposition = value;
        SaveSettings();
        OnPropertyChanged(nameof(RequiresPerformanceRestart));
    }

    partial void OnReducedMotionChanged(bool value)
    {
        Settings.ReducedMotion = value;
        if (value && ForceSmoothAnimations)
            ForceSmoothAnimations = false;
        SaveSettings();
        ReducedMotionChangedHandler?.Invoke(value);
    }

    partial void OnForceSmoothAnimationsChanged(bool value)
    {
        Settings.ForceSmoothAnimations = value;
        if (value && ReducedMotion)
            ReducedMotion = false;
        SaveSettings();
        ForceSmoothAnimationsChangedHandler?.Invoke(value);
    }

    partial void OnSleepInactiveTabChanged(bool value)
    {
        Settings.SleepInactiveTab = value;
        SaveSettings();
        SleepInactiveTabChangedHandler?.Invoke(value);
    }

    partial void OnOpenLastWorkspaceOnStartupChanged(bool value)
    {
        Settings.OpenLastWorkspaceOnStartup = value;
        SaveSettings();
    }

    public void TriggerRestartApp() => RestartAppHandler?.Invoke();

    partial void OnToastLevelChanged(ToastLevel value)
    {
        OnPropertyChanged(nameof(ToastAccentBrush));
        OnPropertyChanged(nameof(ToastIconName));
    }

    public double AdjustActiveZoom(double delta)
    {
        var next = Settings.SetZoom(ActiveService, Settings.GetZoom(ActiveService) + delta);
        SaveSettings();
        OnPropertyChanged(nameof(ZoomDisplay));
        StatusText = $"{ActiveServiceDefinition.DisplayName} zoom {Math.Round(next * 100)}%";
        return next;
    }

    public void SaveSettings()
    {
        try
        {
            _settingsStore.SaveSettings(Settings);
        }
        catch (Exception ex)
        {
            _logHub.Warn($"Failed to save settings: {ex.Message}");
        }
    }

    public void ShowToast(string message, ToastLevel level = ToastLevel.Info, int durationMs = 3500)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _toastCts = new CancellationTokenSource();
        var token = _toastCts.Token;

        ToastLevel = level;
        ToastText = message;
        IsToastVisible = true;

        _ = HideToastLaterAsync(durationMs, token);
    }

    public void ClearLogs()
    {
        _logHub.Clear();
    }

    public string BuildLogsExportText() =>
        string.Join(Environment.NewLine, LiveLogs.Select(e => e.Formatted));

    public async Task TriggerCheckForUpdatesAsync()
    {
        if (IsCheckingUpdates)
            return;

        if (CheckForUpdatesHandler is not null)
        {
            await CheckForUpdatesHandler();
            return;
        }

        UpdateStatusMessage = $"MuGenAI-CEF {AppVersionDisplay} — update service is unavailable.";
        _logHub.Warn(UpdateStatusMessage);
    }

    public async Task TriggerUpdateAndRestartAsync()
    {
        if (IsApplyingUpdate || !CanSelfUpdate)
            return;

        if (UpdateAndRestartHandler is not null)
            await UpdateAndRestartHandler();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _logHub.EntryAdded -= OnLogEntryAdded;
        _logHub.Cleared -= OnLogCleared;
        _toastCts?.Cancel();
        _toastCts?.Dispose();
    }

    private async Task HideToastLaterAsync(int durationMs, CancellationToken token)
    {
        try
        {
            await Task.Delay(durationMs, token);
            if (!token.IsCancellationRequested)
                IsToastVisible = false;
        }
        catch (OperationCanceledException)
        {
            // Toast baru menggantikan toast sebelumnya
        }
    }

    private void OnLogEntryAdded(object? sender, LogEntry entry)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
                return;

            if (LiveLogs.Count >= MaxUiLogEntries)
                LiveLogs.RemoveAt(0);

            LiveLogs.Add(entry);
            OnPropertyChanged(nameof(LogCountDisplay));
        });
    }

    private void OnLogCleared(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
                return;

            LiveLogs.Clear();
            OnPropertyChanged(nameof(LogCountDisplay));
        });
    }
}
