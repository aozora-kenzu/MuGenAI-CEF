using System.Collections.Specialized;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MuGenAI.App.Browser;
using MuGenAI.App.Services;
using MuGenAI.App.ViewModels;
using MuGenAI.Core.Models;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Views;

// Jendela workspace CEF khusus yang menampung 1 profil akun (mode Single) atau 2 profil akun
// berdampingan (mode Split), masing-masing dengan CefRequestContext terisolasi serta kontrol zoom/sesi per profil.
public sealed partial class WorkspaceWindow : Window
{
    private sealed class WorkspacePane
    {
        public WorkspacePane(AccountProfile profile, CefBrowserHost host)
        {
            Profile = profile.Clone();
            Host = host;
        }

        public AccountProfile Profile { get; set; }
        public CefBrowserHost Host { get; }
    }

    private static readonly IBrush BlueBrush = new SolidColorBrush(Color.Parse("#58a6ff"));
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse("#3fb950"));
    private static readonly IBrush YellowBrush = new SolidColorBrush(Color.Parse("#e3b341"));
    private static readonly IBrush RedBrush = new SolidColorBrush(Color.Parse("#f85149"));

    private readonly MainViewModel _shell;
    private readonly ProfileStore _profileStore;
    private readonly WindowStateService _windowStateService;
    private readonly Action _openLauncherAction;
    private readonly Action<Window> _openAboutAction;
    private readonly Action _exitAllAction;
    private readonly Action<WorkspaceWindow, AccountProfile, NotificationSoundKind, string> _notificationCallback;
    private readonly Action? _focusStateChangedCallback;

    private readonly WorkspacePane _primaryPane;
    private readonly WorkspacePane? _secondaryPane;
    private WorkspacePane _activePane;

    private CancellationTokenSource? _toastCts;
    private bool _isLogsVisible;
    private bool _browsersClosed;
    private bool _closeAttemptedWithTimeout;
    private bool _closingBrowsers;
    private bool _disposed;

    public WorkspaceWindow(
        MainViewModel shell,
        ProfileStore profileStore,
        WindowStateService windowStateService,
        AccountProfile primaryProfile,
        AccountProfile? secondaryProfile,
        Action openLauncherAction,
        Action<Window> openAboutAction,
        Action exitAllAction,
        Action<WorkspaceWindow, AccountProfile, NotificationSoundKind, string> notificationCallback,
        bool restoreSavedBounds = true,
        Action? focusStateChangedCallback = null)
    {
        _shell = shell;
        _profileStore = profileStore;
        _windowStateService = windowStateService;
        _openLauncherAction = openLauncherAction;
        _openAboutAction = openAboutAction;
        _exitAllAction = exitAllAction;
        _notificationCallback = notificationCallback;
        _focusStateChangedCallback = focusStateChangedCallback;

        DataContext = shell;
        InitializeComponent();

        _primaryPane = CreatePane(primaryProfile);
        PrimaryContainer.Child = _primaryPane.Host;
        _activePane = _primaryPane;

        if (secondaryProfile is not null)
        {
            _secondaryPane = CreatePane(secondaryProfile);
            SecondaryContainer.Child = _secondaryPane.Host;
            BrowserGrid.ColumnDefinitions = new ColumnDefinitions("*,*");
            SecondaryContainer.IsVisible = true;
            SecondaryContainer.BorderThickness = new Thickness(1, 0, 0, 0);
            SecondaryPaneButton.IsVisible = true;
        }
        else
        {
            BrowserGrid.ColumnDefinitions = new ColumnDefinitions("*,0");
            SecondaryContainer.IsVisible = false;
            SecondaryContainer.BorderThickness = new Thickness(0);
            SecondaryPaneButton.IsVisible = false;
        }

        _isLogsVisible = _shell.Settings.ShowLiveLogs;
        LiveLogsDrawer.IsVisible = _isLogsVisible;
        LiveLogsToggleButton.Classes.Set("active", _isLogsVisible);

        if (restoreSavedBounds)
        {
            _windowStateService.AttachAndRestore(this);
        }
        else
        {
            Width = 1280;
            Height = 820;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        RefreshHeaderVisuals();
        ApplyTaskbarIdentity();
        _shell.LiveLogs.CollectionChanged += OnLiveLogsCollectionChanged;

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
        Activated += (_, _) =>
        {
            UpdateBackgroundMonitoring();
            _focusStateChangedCallback?.Invoke();
        };
        Deactivated += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            UpdateBackgroundMonitoring();
            _focusStateChangedCallback?.Invoke();
        }, DispatcherPriority.Background);
        KeyDown += OnWindowKeyDown;
        Resized += (_, _) => RefreshAllBounds();
        PositionChanged += (_, _) => NotifyAllWindowMoved();
        PropertyChanged += OnWindowPropertyChanged;
    }

    public bool IsSplitMode => _secondaryPane is not null;

    public IReadOnlyList<string> ProfileIds => _secondaryPane is not null
        ? [_primaryPane.Profile.Id, _secondaryPane.Profile.Id]
        : [_primaryPane.Profile.Id];

    public bool ContainsProfile(string profileId) =>
        _primaryPane.Profile.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase) ||
        (_secondaryPane is not null && _secondaryPane.Profile.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase));

    public bool MatchesExactPair(string leftProfileId, string rightProfileId) =>
        _secondaryPane is not null &&
        _primaryPane.Profile.Id.Equals(leftProfileId, StringComparison.OrdinalIgnoreCase) &&
        _secondaryPane.Profile.Id.Equals(rightProfileId, StringComparison.OrdinalIgnoreCase);

    public bool OwnsProcessId(uint processId)
    {
        if (_disposed || processId == 0)
            return false;

        if (_primaryPane.Host.BrowserProcessId == processId)
            return true;

        return _secondaryPane is not null && _secondaryPane.Host.BrowserProcessId == processId;
    }

    public void FocusAndSelectProfile(string? profileId = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();

            if (!string.IsNullOrWhiteSpace(profileId))
            {
                if (_secondaryPane is not null &&
                    _secondaryPane.Profile.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase))
                {
                    SelectPane(_secondaryPane);
                }
                else if (_primaryPane.Profile.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase))
                {
                    SelectPane(_primaryPane);
                }
            }
        });
    }

    public void RefreshProfileMetadata(AccountProfile updated)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
                return;

            if (_primaryPane.Profile.Id.Equals(updated.Id, StringComparison.OrdinalIgnoreCase))
                _primaryPane.Profile = updated.Clone();
            else if (_secondaryPane is not null && _secondaryPane.Profile.Id.Equals(updated.Id, StringComparison.OrdinalIgnoreCase))
                _secondaryPane.Profile = updated.Clone();
            else
                return;

            RefreshHeaderVisuals();
            ApplyTaskbarIdentity();
        });
    }

    public async Task<bool> ClearProfileSessionAsync(string profileId)
    {
        if (_disposed)
            return false;

        WorkspacePane? target = null;
        if (_primaryPane.Profile.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase))
            target = _primaryPane;
        else if (_secondaryPane is not null && _secondaryPane.Profile.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase))
            target = _secondaryPane;

        if (target is null)
            return false;

        var cleared = await target.Host.ClearSessionAsync();
        if (cleared)
            ShowLocalToast($"{target.Profile.DisplayTitle} session cleared.", ToastLevel.Success);
        return cleared;
    }

    public void ApplyReducedMotion(bool enabled)
    {
        if (_disposed)
            return;

        _primaryPane.Host.ApplyReducedMotion(enabled);
        _secondaryPane?.Host.ApplyReducedMotion(enabled);
    }

    public void ApplyForceSmoothAnimations(bool enabled)
    {
        if (_disposed)
            return;

        _primaryPane.Host.ApplyForceSmoothAnimations(enabled);
        _secondaryPane?.Host.ApplyForceSmoothAnimations(enabled);
    }

    public void SetSleepWhenHidden(bool enabled)
    {
        if (_disposed)
            return;

        _primaryPane.Host.SetSleepWhenHidden(enabled);
        _secondaryPane?.Host.SetSleepWhenHidden(enabled);
    }

    public async Task<bool> CloseBrowsersForShutdownAsync(TimeSpan timeout)
    {
        if (_browsersClosed)
            return true;

        _closingBrowsers = true;
        var allClosed = false;
        try
        {
            var tasks = new List<Task<bool>>(2) { _primaryPane.Host.CloseBrowserAsync(timeout) };
            if (_secondaryPane is not null)
                tasks.Add(_secondaryPane.Host.CloseBrowserAsync(timeout));

            var results = await Task.WhenAll(tasks);
            allClosed = results.All(static closed => closed);
        }
        catch (Exception ex)
        {
            _shell.LogHub.Warn($"Error closing workspace CEF browsers: {ex.Message}");
        }
        finally
        {
            if (allClosed)
                _browsersClosed = true;
            else
                _closeAttemptedWithTimeout = true;

            _closingBrowsers = false;
        }

        return allClosed;
    }

    public void ShowLocalToast(string message, ToastLevel level = ToastLevel.Info, int durationMs = 3500)
    {
        if (string.IsNullOrWhiteSpace(message) || _disposed)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
                return;

            _toastCts?.Cancel();
            _toastCts?.Dispose();
            _toastCts = new CancellationTokenSource();
            var token = _toastCts.Token;

            LocalToastText.Text = message;
            LocalToastIcon.IconName = level switch
            {
                ToastLevel.Success => "checkmark-circle-02",
                ToastLevel.Warning => "alert-02",
                ToastLevel.Error => "alert-02",
                _ => "information-circle"
            };
            LocalToastIcon.Foreground = level switch
            {
                ToastLevel.Success => GreenBrush,
                ToastLevel.Warning => YellowBrush,
                ToastLevel.Error => RedBrush,
                _ => BlueBrush
            };
            LocalToastBorder.IsVisible = true;

            _ = HideLocalToastLaterAsync(durationMs, token);
        });
    }

    private WorkspacePane CreatePane(AccountProfile profile)
    {
        var profileDir = _profileStore.GetProfileDirectoryPath(profile);
        var host = new CefBrowserHost(
            profile.Service,
            profileDir,
            _shell.Paths.DownloadsDirectory,
            _shell.LogHub,
            initialZoom: profile.ZoomFactor,
            settings: _shell.Settings);

        var pane = new WorkspacePane(profile, host);

        host.UrlChanged += (_, url) => Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && ReferenceEquals(_activePane, pane))
                ActiveUrlText.Text = url;
        });
        host.DownloadCompleted += (_, message) => ShowLocalToast(message, ToastLevel.Success);
        host.NotificationRequested += (_, args) => _notificationCallback(this, pane.Profile, args.Kind, args.Reason);
        host.ShortcutPressed += (_, action) => Dispatcher.UIThread.Post(() => HandleShortcutAction(action));
        host.RuntimeMissing += (_, message) => ShowLocalToast(message, ToastLevel.Error, 5000);

        return pane;
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        ApplyTaskbarIdentity();

        try
        {
            var tasks = new List<Task<bool>>(2) { _primaryPane.Host.EnsureInitializedAsync() };
            if (_secondaryPane is not null)
                tasks.Add(_secondaryPane.Host.EnsureInitializedAsync());

            await Task.WhenAll(tasks);
            RefreshAllBounds();
            UpdateBackgroundMonitoring();
        }
        catch (Exception ex)
        {
            _shell.LogHub.Error($"Failed to initialize workspace browser: {ex.Message}");
            ShowLocalToast($"Browser initialization failed: {ex.Message}", ToastLevel.Error, 5000);
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        _windowStateService.Save(this);

        if (CefRuntimeBootstrap.IsInitialized && !_browsersClosed && !_closeAttemptedWithTimeout)
        {
            e.Cancel = true;
            if (!_closingBrowsers)
                _ = PrepareCloseAndCloseWindowAsync();
            return;
        }

        CleanupResources();
    }

    private async Task PrepareCloseAndCloseWindowAsync()
    {
        await CloseBrowsersForShutdownAsync(TimeSpan.FromSeconds(5));
        Dispatcher.UIThread.Post(Close);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _windowStateService.Save(this);
        CleanupResources();
    }

    private void CleanupResources()
    {
        if (_disposed)
            return;

        _disposed = true;
        _shell.LiveLogs.CollectionChanged -= OnLiveLogsCollectionChanged;
        _toastCts?.Cancel();
        _toastCts?.Dispose();
        _primaryPane.Host.Dispose();
        _secondaryPane?.Host.Dispose();
        PrimaryContainer.Child = null;
        SecondaryContainer.Child = null;
    }

    private void ApplyTaskbarIdentity()
    {
        if (_disposed)
            return;

        TaskbarIdentityService.ApplyWorkspaceIdentity(
            this,
            _shell.Paths,
            _profileStore,
            _primaryPane.Profile,
            _secondaryPane?.Profile,
            _shell.LogHub);
    }

    private void RefreshHeaderVisuals()
    {
        PrimaryPaneLabel.Text = _primaryPane.Profile.DisplayTitle;
        PrimaryServiceIcon.IconName = _primaryPane.Profile.ServiceId == ServiceId.Gemini ? "gemini" : "muse";
        PrimaryAccentDot.Background = ParseBrush(_primaryPane.Profile.AccentColor, ProfileColorPalette.GetDefaultColor(_primaryPane.Profile.ServiceId));

        if (_secondaryPane is not null)
        {
            SecondaryPaneLabel.Text = _secondaryPane.Profile.DisplayTitle;
            SecondaryServiceIcon.IconName = _secondaryPane.Profile.ServiceId == ServiceId.Gemini ? "gemini" : "muse";
            SecondaryAccentDot.Background = ParseBrush(_secondaryPane.Profile.AccentColor, ProfileColorPalette.GetDefaultColor(_secondaryPane.Profile.ServiceId));
            Title = $"{_primaryPane.Profile.DisplayTitle} + {_secondaryPane.Profile.DisplayTitle} — MuGenAI-CEF";
        }
        else
        {
            Title = $"{_primaryPane.Profile.DisplayTitle} — MuGenAI-CEF";
        }

        PrimaryPaneButton.Classes.Set("active", ReferenceEquals(_activePane, _primaryPane));
        SecondaryPaneButton.Classes.Set("active", _secondaryPane is not null && ReferenceEquals(_activePane, _secondaryPane));
        ZoomDisplayText.Text = $"{Math.Round(_activePane.Host.ZoomFactor * 100)}%";
        ActiveUrlText.Text = _activePane.Host.CurrentUrl;
    }

    private void SelectPane(WorkspacePane pane)
    {
        _activePane = pane;
        RefreshHeaderVisuals();
    }

    private void RefreshAllBounds()
    {
        if (_disposed)
            return;

        _primaryPane.Host.RefreshBounds();
        _secondaryPane?.Host.RefreshBounds();
    }

    private void NotifyAllWindowMoved()
    {
        if (_disposed)
            return;

        _primaryPane.Host.NotifyWindowMoved();
        _secondaryPane?.Host.NotifyWindowMoved();
    }

    public void RefreshBackgroundMonitoring() => UpdateBackgroundMonitoring();

    private void UpdateBackgroundMonitoring()
    {
        if (_disposed)
            return;

        var isBackground = SoundNotificationService.IsWindowInBackgroundOrTray(this, OwnsProcessId);
        _primaryPane.Host.SetBackgroundMonitoring(isBackground);
        _secondaryPane?.Host.SetBackgroundMonitoring(isBackground);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            RefreshAllBounds();
            UpdateBackgroundMonitoring();
            _focusStateChangedCallback?.Invoke();
        }
        else if (e.Property == IsVisibleProperty)
        {
            UpdateBackgroundMonitoring();
            _focusStateChangedCallback?.Invoke();
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control)
            return;

        AppShortcutAction? action = e.Key switch
        {
            Key.D1 or Key.NumPad1 => AppShortcutAction.SelectMuse,
            Key.D2 or Key.NumPad2 => AppShortcutAction.SelectGemini,
            Key.R => AppShortcutAction.Reload,
            Key.L => AppShortcutAction.ToggleLiveLogs,
            Key.Q => AppShortcutAction.Exit,
            _ => null
        };

        if (action.HasValue)
        {
            e.Handled = true;
            HandleShortcutAction(action.Value);
        }
    }

    private void HandleShortcutAction(AppShortcutAction action)
    {
        switch (action)
        {
            case AppShortcutAction.SelectMuse:
                SelectPane(_primaryPane);
                break;
            case AppShortcutAction.SelectGemini:
                if (_secondaryPane is not null)
                    SelectPane(_secondaryPane);
                break;
            case AppShortcutAction.Reload:
                _activePane.Host.Reload();
                break;
            case AppShortcutAction.ToggleLiveLogs:
                ToggleLiveLogs();
                break;
            case AppShortcutAction.Exit:
                _exitAllAction();
                break;
        }
    }

    private void ToggleLiveLogs()
    {
        _isLogsVisible = !_isLogsVisible;
        LiveLogsDrawer.IsVisible = _isLogsVisible;
        LiveLogsToggleButton.Classes.Set("active", _isLogsVisible);
        _shell.IsLiveLogsVisible = _isLogsVisible;
        RefreshAllBounds();
    }

    private void OnLiveLogsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_isLogsVisible)
            return;

        Dispatcher.UIThread.Post(() => LiveLogsScrollViewer.ScrollToEnd(), DispatcherPriority.Background);
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>() is not null)
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        BeginMoveDrag(e);
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private async Task HideLocalToastLaterAsync(int durationMs, CancellationToken token)
    {
        try
        {
            await Task.Delay(durationMs, token);
            if (!token.IsCancellationRequested && !_disposed)
                LocalToastBorder.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
            // Digantikan oleh toast yang lebih baru.
        }
    }

    private static IBrush ParseBrush(string? hex, string fallbackHex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex, out var parsed))
            return new SolidColorBrush(parsed);

        return new SolidColorBrush(Color.Parse(fallbackHex));
    }

    private void OnOpenLauncherClick(object? sender, RoutedEventArgs e) => _openLauncherAction();
    private void OnPrimaryPaneClick(object? sender, RoutedEventArgs e) => SelectPane(_primaryPane);
    private void OnSecondaryPaneClick(object? sender, RoutedEventArgs e)
    {
        if (_secondaryPane is not null)
            SelectPane(_secondaryPane);
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => _activePane.Host.GoBack();
    private void OnForwardClick(object? sender, RoutedEventArgs e) => _activePane.Host.GoForward();
    private void OnReloadClick(object? sender, RoutedEventArgs e) => _activePane.Host.Reload();
    private void OnHomeClick(object? sender, RoutedEventArgs e) => _activePane.Host.NavigateHome();

    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => AdjustActiveZoom(-0.1);
    private void OnZoomInClick(object? sender, RoutedEventArgs e) => AdjustActiveZoom(0.1);

    private void AdjustActiveZoom(double delta)
    {
        var next = Math.Round(Math.Clamp(_activePane.Host.ZoomFactor + delta, 0.5, 2.0), 2);
        _activePane.Host.SetZoom(next);
        _activePane.Profile.ZoomFactor = next;
        _profileStore.UpdateZoom(_activePane.Profile.Id, next);
        ZoomDisplayText.Text = $"{Math.Round(next * 100)}%";
    }

    private void OnDownloadsClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_shell.Paths.DownloadsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _shell.Paths.DownloadsDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowLocalToast($"Could not open downloads folder: {ex.Message}", ToastLevel.Error);
            _shell.LogHub.Error($"Failed to open downloads folder: {ex.Message}");
        }
    }

    private async void OnClearSessionClick(object? sender, RoutedEventArgs e)
    {
        var profile = _activePane.Profile;
        var dialog = new ConfirmDialogWindow(
            title: $"Clear {profile.DisplayTitle} Session?",
            message: $"This will clear cookies, cache, and site storage for {profile.DisplayTitle} and sign you out of this profile. Other accounts are not affected.",
            confirmLabel: "Clear Session");

        var confirmed = await dialog.ShowDialog<bool>(this);
        if (!confirmed)
            return;

        var cleared = await _activePane.Host.ClearSessionAsync();
        ShowLocalToast(
            cleared
                ? $"{profile.DisplayTitle} session cleared."
                : $"{profile.DisplayTitle} is not initialized yet.",
            cleared ? ToastLevel.Success : ToastLevel.Warning);
    }

    private void OnToggleLiveLogsClick(object? sender, RoutedEventArgs e) => ToggleLiveLogs();
    private void OnAboutClick(object? sender, RoutedEventArgs e) => _openAboutAction(this);
    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object? sender, RoutedEventArgs e) => ToggleMaximize();
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnCopyLogsClick(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;

        var text = _shell.BuildLogsExportText();
        if (string.IsNullOrEmpty(text))
        {
            ShowLocalToast("No logs to copy.", ToastLevel.Warning);
            return;
        }

        await clipboard.SetTextAsync(text);
        ShowLocalToast("Copied live logs to clipboard.", ToastLevel.Success);
    }

    private void OnClearLogsClick(object? sender, RoutedEventArgs e)
    {
        _shell.ClearLogs();
        ShowLocalToast("Live logs cleared.", ToastLevel.Info);
    }
}
