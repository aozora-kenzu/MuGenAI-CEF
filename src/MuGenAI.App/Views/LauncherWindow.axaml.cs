using System.Collections.Specialized;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MuGenAI.App.Services;
using MuGenAI.App.ViewModels;
using MuGenAI.Core.Models;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Views;

// Main multi-account dashboard window ("MuGenAI-CEF Launcher") for creating, editing,
// launching, splitting, clearing, and deleting isolated Muse and Gemini account profiles.
public sealed partial class LauncherWindow : Window
{
    private readonly LauncherViewModel _vm;
    private readonly AppShellCoordinator _coordinator;
    private readonly CefRuntimeInstallerService _cefInstaller = new();
    private CancellationTokenSource? _cefDownloadCts;
    private bool _disposed;

    public LauncherWindow(LauncherViewModel viewModel, AppShellCoordinator coordinator)
    {
        _vm = viewModel;
        _coordinator = coordinator;

        DataContext = viewModel;
        InitializeComponent();

        _vm.Shell.LiveLogs.CollectionChanged += OnLiveLogsCollectionChanged;
        LiveLogsToggleButton.Classes.Set("active", _vm.Shell.IsLiveLogsVisible);
        UpdateFilterButtonVisuals();

        KeyDown += OnWindowKeyDown;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_coordinator.IsShuttingDown)
            return;

        // If any workspace window is running, or CloseToTray is enabled with tray icon active,
        // hide the Launcher instead of terminating running workspaces.
        if (_coordinator.ShouldHideLauncherOnClose())
        {
            e.Cancel = true;
            Hide();
            _vm.Shell.LogHub.Info("Launcher window hidden to background/tray.");
            return;
        }

        e.Cancel = true;
        _coordinator.RequestExit();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_disposed)
            return;

        _disposed = true;
        _vm.Shell.LiveLogs.CollectionChanged -= OnLiveLogsCollectionChanged;
        _cefDownloadCts?.Cancel();
        _cefDownloadCts?.Dispose();
        _cefInstaller.Dispose();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control)
            return;

        if (e.Key == Key.L)
        {
            e.Handled = true;
            ToggleLiveLogs();
        }
        else if (e.Key == Key.Q)
        {
            e.Handled = true;
            _coordinator.RequestExit();
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>() is not null)
            return;

        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnLiveLogsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_vm.Shell.IsLiveLogsVisible)
            return;

        Dispatcher.UIThread.Post(() => LiveLogsScrollViewer.ScrollToEnd(), DispatcherPriority.Background);
    }

    private void UpdateFilterButtonVisuals()
    {
        FilterAllButton.Classes.Set("active", _vm.IsFilterAll);
        FilterMuseButton.Classes.Set("active", _vm.IsFilterMuse);
        FilterGeminiButton.Classes.Set("active", _vm.IsFilterGemini);
    }

    private void ToggleLiveLogs()
    {
        _vm.Shell.IsLiveLogsVisible = !_vm.Shell.IsLiveLogsVisible;
        LiveLogsToggleButton.Classes.Set("active", _vm.Shell.IsLiveLogsVisible);
    }

    private void OnFilterAllClick(object? sender, RoutedEventArgs e)
    {
        _vm.FilterMode = ProfileFilterMode.All;
        UpdateFilterButtonVisuals();
    }

    private void OnFilterMuseClick(object? sender, RoutedEventArgs e)
    {
        _vm.FilterMode = ProfileFilterMode.Muse;
        UpdateFilterButtonVisuals();
    }

    private void OnFilterGeminiClick(object? sender, RoutedEventArgs e)
    {
        _vm.FilterMode = ProfileFilterMode.Gemini;
        UpdateFilterButtonVisuals();
    }

    private async void OnAddProfileClick(object? sender, RoutedEventArgs e)
    {
        var defaultService = _vm.FilterMode == ProfileFilterMode.Muse ? ServiceId.Muse : ServiceId.Gemini;
        await ShowAddProfileDialogAsync(defaultService);
    }

    private async void OnQuickAddMuseClick(object? sender, RoutedEventArgs e) =>
        await ShowAddProfileDialogAsync(ServiceId.Muse);

    private async void OnQuickAddGeminiClick(object? sender, RoutedEventArgs e) =>
        await ShowAddProfileDialogAsync(ServiceId.Gemini);

    private async Task ShowAddProfileDialogAsync(ServiceId defaultService)
    {
        var dialog = new ProfileEditorWindow(existingProfile: null, defaultService: defaultService);
        var result = await dialog.ShowDialog<ProfileEditorResult?>(this);
        if (result is null)
            return;

        _coordinator.CreateProfile(result.ServiceId, result.Name, result.AccentColor);
    }

    private async void OnLaunchProfileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string profileId })
            await _coordinator.LaunchProfileAsync(profileId);
    }

    private async void OnLaunchSplitClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSplitLeft is null || _vm.SelectedSplitRight is null)
            return;

        await _coordinator.LaunchSplitAsync(_vm.SelectedSplitLeft.Id, _vm.SelectedSplitRight.Id);
    }

    private async void OnEditProfileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string profileId })
            return;

        var existing = _coordinator.FindProfile(profileId);
        if (existing is null)
            return;

        var dialog = new ProfileEditorWindow(existingProfile: existing);
        var result = await dialog.ShowDialog<ProfileEditorResult?>(this);
        if (result is null)
            return;

        _coordinator.RenameProfile(existing.Id, result.Name, result.AccentColor);
    }

    private async void OnClearProfileSessionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string profileId })
            return;

        var profile = _coordinator.FindProfile(profileId);
        if (profile is null)
            return;

        var dialog = new ConfirmDialogWindow(
            title: $"Clear {profile.DisplayTitle} Session?",
            message: $"This will clear cookies, cache, and sign-in data for {profile.DisplayTitle}. Other accounts will not be affected.",
            confirmLabel: "Clear Session");

        var confirmed = await dialog.ShowDialog<bool>(this);
        if (!confirmed)
            return;

        await _coordinator.ClearProfileSessionAsync(profile.Id);
    }

    private async void OnDeleteProfileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string profileId })
            return;

        var profile = _coordinator.FindProfile(profileId);
        if (profile is null)
            return;

        var dialog = new ConfirmDialogWindow(
            title: $"Delete {profile.DisplayTitle}?",
            message: $"This permanently removes the '{profile.Name}' account and deletes its local browser profile folder (data\\profiles\\{profile.FolderName}).",
            confirmLabel: "Delete Account");

        var confirmed = await dialog.ShowDialog<bool>(this);
        if (!confirmed)
            return;

        await _coordinator.DeleteProfileAsync(profile.Id);
    }

    private void OnDownloadsClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_vm.Shell.Paths.DownloadsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _vm.Shell.Paths.DownloadsDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _vm.Shell.ShowToast($"Could not open downloads folder: {ex.Message}", ToastLevel.Error);
            _vm.Shell.LogHub.Error($"Failed to open downloads folder: {ex.Message}");
        }
    }

    private void OnToggleLiveLogsClick(object? sender, RoutedEventArgs e) => ToggleLiveLogs();
    private void OnAboutClick(object? sender, RoutedEventArgs e) => _coordinator.OpenAbout(this);
    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
    private void OnExitAllClick(object? sender, RoutedEventArgs e) => _coordinator.RequestExit();

    private async void OnCopyLogsClick(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;

        var text = _vm.Shell.BuildLogsExportText();
        if (string.IsNullOrEmpty(text))
        {
            _vm.Shell.ShowToast("No logs to copy.", ToastLevel.Warning);
            return;
        }

        await clipboard.SetTextAsync(text);
        _vm.Shell.ShowToast("Copied live logs to clipboard.", ToastLevel.Success);
    }

    private void OnClearLogsClick(object? sender, RoutedEventArgs e)
    {
        _vm.Shell.ClearLogs();
        _vm.Shell.ShowToast("Live logs cleared.", ToastLevel.Info);
    }

    private async void OnDownloadCefClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.Shell.IsDownloadingCefRuntime)
            return;

        _cefDownloadCts?.Cancel();
        _cefDownloadCts?.Dispose();
        _cefDownloadCts = new CancellationTokenSource();
        var token = _cefDownloadCts.Token;

        _vm.Shell.IsDownloadingCefRuntime = true;
        _vm.Shell.IsCefDownloadIndeterminate = true;
        _vm.Shell.CefDownloadProgressPercent = 0;
        _vm.Shell.CefDownloadStatusText = $"Resolving CEF runtime {CefRuntimeFileValidator.RuntimeReleaseTag}...";
        _vm.Shell.LogHub.Info($"Starting on-demand CEF runtime download ({CefRuntimeFileValidator.RuntimeReleaseTag}) into data\\cef\\.");

        var progress = new Progress<CefDownloadProgress>(report =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed)
                    return;

                _vm.Shell.CefDownloadStatusText = report.StageMessage;
                _vm.Shell.StatusText = report.StageMessage;
                if (report.Percentage.HasValue)
                {
                    _vm.Shell.IsCefDownloadIndeterminate = false;
                    _vm.Shell.CefDownloadProgressPercent = Math.Clamp(report.Percentage.Value, 0.0, 100.0);
                }
                else
                {
                    _vm.Shell.IsCefDownloadIndeterminate = true;
                }
            });
        });

        try
        {
            await _cefInstaller.InstallRuntimeAsync(
                _vm.Shell.Paths.CefDirectory,
                _vm.Shell.Paths.UpdatesDirectory,
                progress,
                token);

            if (_disposed || token.IsCancellationRequested)
                return;

            _vm.Shell.IsDownloadingCefRuntime = false;
            _vm.Shell.ShowToast($"CEF runtime v{CefRuntimeFileValidator.ExpectedRuntimeVersion} installed into data\\cef\\.", ToastLevel.Success, 4000);
            _coordinator.TryInitializeCefRuntime();
        }
        catch (OperationCanceledException)
        {
            if (!_disposed)
            {
                _vm.Shell.IsDownloadingCefRuntime = false;
                _vm.Shell.CefDownloadStatusText = "CEF runtime download canceled.";
                _vm.Shell.LogHub.Info("CEF runtime download canceled by user.");
                _vm.Shell.ShowToast("CEF runtime download canceled.", ToastLevel.Info);
            }
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                _vm.Shell.IsDownloadingCefRuntime = false;
                var msg = $"Automatic CEF runtime download failed: {ex.Message} You can retry or use Manual Download to extract {CefRuntimeFileValidator.RuntimeAssetFileName} into data\\cef\\.";
                _vm.Shell.CefMissingMessage = msg;
                _vm.Shell.LogHub.Error(msg);
                _vm.Shell.ShowToast($"CEF download failed: {ex.Message}", ToastLevel.Error, 6000);
            }
        }
    }

    private void OnCancelCefDownloadClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            _cefDownloadCts?.Cancel();
        }
        catch
        {
            // Ignore cancel errors.
        }
    }

    private void OnManualDownloadCefClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _vm.Shell.CefManualDownloadUrl,
                UseShellExecute = true
            });
            _vm.Shell.LogHub.Info($"Opened manual CEF runtime release page: {_vm.Shell.CefManualDownloadUrl}");
        }
        catch (Exception ex)
        {
            _vm.Shell.ShowToast($"Could not open release page: {ex.Message}", ToastLevel.Error);
            _vm.Shell.LogHub.Error($"Failed to open manual CEF runtime release page: {ex.Message}");
        }
    }

    private void OnOpenCefFolderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_vm.Shell.Paths.CefDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _vm.Shell.Paths.CefDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _vm.Shell.ShowToast($"Could not open data\\cef folder: {ex.Message}", ToastLevel.Error);
            _vm.Shell.LogHub.Error($"Failed to open data\\cef folder: {ex.Message}");
        }
    }

    private void OnRetryCefClick(object? sender, RoutedEventArgs e)
    {
        if (_vm.Shell.IsDownloadingCefRuntime)
            return;

        _coordinator.TryInitializeCefRuntime();
    }
}
