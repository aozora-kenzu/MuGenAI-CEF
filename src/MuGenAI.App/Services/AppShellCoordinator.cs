using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using MuGenAI.App.Browser;
using MuGenAI.App.ViewModels;
using MuGenAI.App.Views;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Koordinator pusat untuk Launcher multi-akun MuGenAI-CEF v2.0.0 dan siklus hidup CEF multi-jendela.
// Mengelola satu instance CefRuntimeBootstrap bersama, ProfileStore, LauncherWindow, dan seluruh WorkspaceWindow yang aktif.
public sealed class AppShellCoordinator
{
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly PortablePaths _paths;
    private readonly SettingsStore _settingsStore;
    private readonly ProfileStore _profileStore;
    private readonly AppSettings _settings;
    private readonly LogHub _logHub;
    private readonly MainViewModel _shellVm;
    private readonly LauncherViewModel _launcherVm;
    private readonly WindowStateService _windowStateService;
    private readonly TrayIconService _trayService;
    private readonly SoundNotificationService _soundService;
    private readonly WindowsToastService _toastService;
    private readonly UpdateCoordinator _updateCoordinator;
    private readonly LauncherWindow _launcherWindow;
    private readonly List<WorkspaceWindow> _workspaces = [];

    private GlobalHotkeyService? _hotkeyService;
    private bool _startupApplied;
    private bool _isShuttingDown;
    private bool _disposed;

    public AppShellCoordinator(
        IClassicDesktopStyleApplicationLifetime desktop,
        PortablePaths paths,
        SettingsStore settingsStore,
        ProfileStore profileStore,
        AppSettings settings,
        LogHub logHub)
    {
        _desktop = desktop;
        _paths = paths;
        _settingsStore = settingsStore;
        _profileStore = profileStore;
        _settings = settings;
        _logHub = logHub;

        _profileStore.LoadOrMigrate(_settings);
        PurgePendingDeletedFolders("startup");

        _shellVm = new MainViewModel(_paths, _settingsStore, _settings, _logHub);
        _launcherVm = new LauncherViewModel(_shellVm);
        _windowStateService = new WindowStateService(_settingsStore, _logHub);
        _trayService = new TrayIconService(_logHub);
        _soundService = new SoundNotificationService(_logHub);
        _toastService = new WindowsToastService(_paths, _logHub);
        _updateCoordinator = new UpdateCoordinator(_shellVm, new UpdateService(), RequestExit);

        _shellVm.ReducedMotionChangedHandler = enabled =>
        {
            foreach (var ws in _workspaces.ToArray())
                ws.ApplyReducedMotion(enabled);
        };
        _shellVm.ForceSmoothAnimationsChangedHandler = enabled =>
        {
            foreach (var ws in _workspaces.ToArray())
                ws.ApplyForceSmoothAnimations(enabled);
        };
        _shellVm.SleepInactiveTabChangedHandler = enabled =>
        {
            foreach (var ws in _workspaces.ToArray())
                ws.SetSleepWhenHidden(enabled);
        };
        _shellVm.RestartAppHandler = RestartApplication;

        _launcherWindow = new LauncherWindow(_launcherVm, this);
        _launcherWindow.Activated += (_, _) => ScheduleRefreshAllWorkspacesBackgroundMonitoring();
        _launcherWindow.Deactivated += (_, _) => ScheduleRefreshAllWorkspacesBackgroundMonitoring();
        RefreshLauncherProfiles();
    }

    public bool IsShuttingDown => _isShuttingDown;
    public LauncherWindow LauncherWindow => _launcherWindow;

    public void Start(LaunchRequest initialRequest)
    {
        _desktop.MainWindow = _launcherWindow;
        _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var initialProfiles = _profileStore.GetAll();
        var initialRunning = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        _trayService.Register(
            onToggleVisibility: () => Dispatcher.UIThread.Post(ToggleGlobalVisibility),
            onShowLauncher: ShowLauncher,
            onOpenProfile: profileId => Dispatcher.UIThread.Post(() => _ = LaunchProfileAsync(profileId)),
            onExit: RequestExit,
            initialProfiles: initialProfiles,
            runningProfileIds: initialRunning);

        _toastService.Register(target => Dispatcher.UIThread.Post(() =>
        {
            if (!string.IsNullOrWhiteSpace(target.ProfileId))
                _ = LaunchProfileAsync(target.ProfileId);
            else if (target.FallbackService.HasValue)
                _ = FocusOrLaunchServiceAsync(target.FallbackService.Value);
            else
                ShowLauncher();
        }));

        Program.SingleInstance?.StartListening(request => Dispatcher.UIThread.Post(() =>
            _ = HandleIpcLaunchRequestAsync(request)));

        _launcherWindow.Opened += async (_, _) =>
        {
            if (_startupApplied)
                return;

            _startupApplied = true;

            if (_settings.EnableGlobalHotkey)
            {
                _hotkeyService = new GlobalHotkeyService(
                    _launcherWindow,
                    () => Dispatcher.UIThread.Post(ToggleGlobalVisibility),
                    _logHub);
                _hotkeyService.Register(_settings.GlobalHotkeyGesture);
            }

            _updateCoordinator.ScheduleStartupCheckIfEnabled();

            var cefReady = TryInitializeCefRuntime();
            if (cefReady)
                await HandleInitialLaunchRequestAsync(initialRequest);

            if (_settings.StartMinimized && _trayService.IsRegistered)
                _launcherWindow.Hide();
        };
    }

    public bool ShouldHideLauncherOnClose() =>
        _workspaces.Count > 0 || (_settings.CloseToTray && _trayService.IsRegistered);

    public bool TryInitializeCefRuntime()
    {
        var validation = CefRuntimeFileValidator.ValidateDirectory(_paths.CefDirectory, requireVersionMatch: true);
        if (!validation.IsValid)
        {
            var msg = validation.BuildErrorMessage(_paths.CefDirectory);
            _shellVm.CefMissingMessage = msg;
            _shellVm.IsCefMissing = true;
            _launcherVm.NotifyCefAvailabilityChanged();
            _logHub.Warn(msg);
            _shellVm.ShowToast("CEF runtime required in data\\cef\\ — click Download CEF Runtime to install.", ToastLevel.Warning, 6000);
            return false;
        }

        try
        {
            if (!CefRuntimeBootstrap.IsInitialized)
                CefRuntimeBootstrap.Initialize(_paths, _settings);

            _shellVm.IsCefMissing = false;
            _launcherVm.NotifyCefAvailabilityChanged();
            _logHub.Info($"CEF runtime v{CefRuntimeFileValidator.ExpectedRuntimeVersion} initialized from data\\cef\\.");
            return true;
        }
        catch (Exception ex)
        {
            var msg = $"CEF runtime failed to initialize: {ex.Message} " +
                      "Click Download CEF Runtime to repair data\\cef\\ automatically, or use Manual Download and click Retry.";
            _shellVm.CefMissingMessage = msg;
            _shellVm.IsCefMissing = true;
            _launcherVm.NotifyCefAvailabilityChanged();
            _logHub.Error(msg);
            return false;
        }
    }

    public AccountProfile? FindProfile(string profileId) => _profileStore.FindById(profileId);

    public bool IsProfileRunning(string profileId) =>
        _workspaces.Any(w => w.ContainsProfile(profileId));

    public void CreateProfile(ServiceId serviceId, string name, string accentColor)
    {
        try
        {
            var created = _profileStore.CreateProfile(serviceId, name, accentColor);
            RefreshLauncherProfiles();
            _logHub.Info($"Created account profile '{created.DisplayTitle}' (data\\profiles\\{created.FolderName}).");
            _shellVm.ShowToast($"Added {created.DisplayTitle}.", ToastLevel.Success);
        }
        catch (Exception ex)
        {
            _logHub.Error($"Failed to create profile: {ex.Message}");
            _shellVm.ShowToast($"Could not create profile: {ex.Message}", ToastLevel.Error);
        }
    }

    public void RenameProfile(string profileId, string newName, string newAccentColor)
    {
        try
        {
            var updated = _profileStore.RenameProfile(profileId, newName, newAccentColor);
            foreach (var ws in _workspaces)
                ws.RefreshProfileMetadata(updated);

            RefreshLauncherProfiles();
            _logHub.Info($"Updated account profile '{updated.DisplayTitle}'.");
            _shellVm.ShowToast($"Saved changes to {updated.DisplayTitle}.", ToastLevel.Success);
        }
        catch (Exception ex)
        {
            _logHub.Error($"Failed to update profile: {ex.Message}");
            _shellVm.ShowToast($"Could not update profile: {ex.Message}", ToastLevel.Error);
        }
    }

    public bool ReorderProfile(string sourceProfileId, string targetProfileId, bool insertAfter)
    {
        try
        {
            if (!_profileStore.MoveProfile(sourceProfileId, targetProfileId, insertAfter))
                return false;

            RefreshLauncherProfiles();
            _logHub.Info($"Reordered account profile '{sourceProfileId}' {(insertAfter ? "after" : "before")} '{targetProfileId}'.");
            return true;
        }
        catch (Exception ex)
        {
            _logHub.Error($"Failed to reorder profile: {ex.Message}");
            _shellVm.ShowToast($"Could not reorder account: {ex.Message}", ToastLevel.Error);
            return false;
        }
    }

    public async Task ClearProfileSessionAsync(string profileId)
    {
        var profile = _profileStore.FindById(profileId);
        if (profile is null)
            return;

        var runningWorkspace = _workspaces.FirstOrDefault(w => w.ContainsProfile(profileId));
        if (runningWorkspace is not null)
        {
            var cleared = await runningWorkspace.ClearProfileSessionAsync(profileId);
            _shellVm.ShowToast(
                cleared ? $"{profile.DisplayTitle} session cleared." : $"Could not clear {profile.DisplayTitle} session.",
                cleared ? ToastLevel.Success : ToastLevel.Warning);
            return;
        }

        // Profile is idle: remove and recreate its local browser profile folder cleanly.
        try
        {
            string? clearError = null;
            var cleared = await Task.Run(() => _profileStore.TryClearIdleProfileDirectory(profile.Id, out clearError));
            if (cleared)
            {
                _logHub.Info($"Cleared idle profile folder for '{profile.DisplayTitle}'.");
                _shellVm.ShowToast($"{profile.DisplayTitle} session cleared.", ToastLevel.Success);
            }
            else
            {
                _logHub.Warn($"Partially cleared idle profile folder for '{profile.DisplayTitle}': {clearError}");
                _shellVm.ShowToast($"{profile.DisplayTitle} cleared (some locked CEF files remain until app exit).", ToastLevel.Warning, 5000);
            }
        }
        catch (Exception ex)
        {
            _logHub.Error($"Failed to clear session for '{profile.DisplayTitle}': {ex.Message}");
            _shellVm.ShowToast($"Could not clear session: {ex.Message}", ToastLevel.Error);
        }
    }

    public async Task DeleteProfileAsync(string profileId)
    {
        var profile = _profileStore.FindById(profileId);
        if (profile is null)
            return;

        if (IsProfileRunning(profileId))
        {
            _shellVm.ShowToast("Cannot delete a profile while its window is open.", ToastLevel.Warning);
            return;
        }

        var result = await Task.Run(() =>
            _profileStore.DeleteProfile(profileId, isCurrentlyRunning: false, deleteProfileFolder: true));

        if (!result.Success)
        {
            _shellVm.ShowToast(result.ErrorMessage ?? "Could not delete profile.", ToastLevel.Warning);
            return;
        }

        ClearDeletedProfileFromLastWorkspace(profile.Id);
        RefreshLauncherProfiles();

        if (result.FolderDeleted)
        {
            _logHub.Info($"Deleted account profile '{profile.DisplayTitle}' and removed data\\profiles\\{profile.FolderName}.");
            _shellVm.ShowToast($"Deleted {profile.DisplayTitle}.", ToastLevel.Success);
        }
        else if (result.PendingCleanupOnExit)
        {
            _logHub.Warn($"Deleted account profile '{profile.DisplayTitle}', but data\\profiles\\{profile.FolderName} is locked by active CEF runtime ({result.FolderErrorMessage ?? "file in use"}). Scheduled automatic removal on exit.");
            _shellVm.ShowToast($"Deleted {profile.DisplayTitle} — locked folder will be removed on exit.", ToastLevel.Info, 5000);
        }
        else
        {
            _logHub.Warn($"Deleted account profile '{profile.DisplayTitle}', but folder data\\profiles\\{profile.FolderName} could not be removed ({result.FolderErrorMessage ?? "unknown error"}).");
            _shellVm.ShowToast($"Deleted {profile.DisplayTitle}, but profile folder could not be removed.", ToastLevel.Warning, 5000);
        }
    }

    public Task<bool> LaunchProfileAsync(string profileId)
    {
        if (!EnsureCefReadyForLaunch())
            return Task.FromResult(false);

        var profile = _profileStore.FindById(profileId);
        if (profile is null)
        {
            _shellVm.ShowToast("Selected account profile was not found.", ToastLevel.Warning);
            return Task.FromResult(false);
        }

        var existing = _workspaces.FirstOrDefault(w => w.ContainsProfile(profile.Id));
        if (existing is not null)
        {
            existing.FocusAndSelectProfile(profile.Id);
            _logHub.Info($"Focused existing window for '{profile.DisplayTitle}'.");
            return Task.FromResult(true);
        }

        OpenWorkspaceWindow(profile, secondary: null);
        return Task.FromResult(true);
    }

    public Task<bool> LaunchSplitAsync(string leftProfileId, string rightProfileId)
    {
        if (!EnsureCefReadyForLaunch())
            return Task.FromResult(false);

        if (leftProfileId.Equals(rightProfileId, StringComparison.OrdinalIgnoreCase))
        {
            _shellVm.ShowToast("Select two different accounts to launch Split Workspace.", ToastLevel.Warning);
            return Task.FromResult(false);
        }

        var left = _profileStore.FindById(leftProfileId);
        var right = _profileStore.FindById(rightProfileId);
        if (left is null || right is null)
        {
            _shellVm.ShowToast("One of the selected Split accounts was not found.", ToastLevel.Warning);
            return Task.FromResult(false);
        }

        var exactMatch = _workspaces.FirstOrDefault(w => w.MatchesExactPair(left.Id, right.Id));
        if (exactMatch is not null)
        {
            exactMatch.FocusAndSelectProfile(left.Id);
            return Task.FromResult(true);
        }

        if (IsProfileRunning(left.Id))
        {
            _shellVm.ShowToast($"'{left.DisplayTitle}' is already open in another window. Close it first to open in Split View.", ToastLevel.Warning, 4500);
            return Task.FromResult(false);
        }

        if (IsProfileRunning(right.Id))
        {
            _shellVm.ShowToast($"'{right.DisplayTitle}' is already open in another window. Close it first to open in Split View.", ToastLevel.Warning, 4500);
            return Task.FromResult(false);
        }

        OpenWorkspaceWindow(left, right);
        return Task.FromResult(true);
    }

    public void ShowLauncher()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isShuttingDown)
                return;

            RefreshLauncherProfiles();
            _launcherWindow.Show();
            if (_launcherWindow.WindowState == WindowState.Minimized)
                _launcherWindow.WindowState = WindowState.Normal;
            _launcherWindow.Activate();
        });
    }

    public async void OpenAbout(Window owner)
    {
        var about = new AboutWindow(_shellVm);
        await about.ShowDialog(owner);
    }

    public void RequestExit()
    {
        Dispatcher.UIThread.Post(() => _ = ExitApplicationAsync());
    }

    private void OpenWorkspaceWindow(AccountProfile primary, AccountProfile? secondary)
    {
        var restoreSavedBounds = _workspaces.Count == 0;
        var workspace = new WorkspaceWindow(
            _shellVm,
            _profileStore,
            _windowStateService,
            primary,
            secondary,
            openLauncherAction: ShowLauncher,
            openAboutAction: OpenAbout,
            exitAllAction: RequestExit,
            notificationCallback: OnWorkspaceNotificationRequested,
            restoreSavedBounds: restoreSavedBounds,
            focusStateChangedCallback: ScheduleRefreshAllWorkspacesBackgroundMonitoring);

        workspace.Closed += (_, _) =>
        {
            _workspaces.Remove(workspace);
            RefreshLauncherProfiles();
            ScheduleRefreshAllWorkspacesBackgroundMonitoring();

            if (!_isShuttingDown && _workspaces.Count == 0 && !_launcherWindow.IsVisible)
            {
                if (!(_settings.CloseToTray && _trayService.IsRegistered))
                    ShowLauncher();
            }
        };

        _workspaces.Add(workspace);

        _profileStore.MarkUsed(primary.Id);
        if (secondary is not null)
            _profileStore.MarkUsed(secondary.Id);

        _settings.LastWorkspace = new LastWorkspaceState
        {
            IsSplit = secondary is not null,
            PrimaryProfileId = primary.Id,
            SecondaryProfileId = secondary?.Id
        };
        _shellVm.SaveSettings();

        RefreshLauncherProfiles();
        workspace.Show();
        workspace.Activate();
        ScheduleRefreshAllWorkspacesBackgroundMonitoring();

        var desc = secondary is not null
            ? $"{primary.DisplayTitle} + {secondary.DisplayTitle} (Split)"
            : primary.DisplayTitle;
        _logHub.Info($"Launched workspace: {desc}.");
    }

    private bool EnsureCefReadyForLaunch()
    {
        if (CefRuntimeBootstrap.IsInitialized)
            return true;

        return TryInitializeCefRuntime();
    }

    private async Task HandleInitialLaunchRequestAsync(LaunchRequest request)
    {
        switch (request.Kind)
        {
            case LaunchRequestKind.Launcher:
                return;

            case LaunchRequestKind.SingleProfile when !string.IsNullOrWhiteSpace(request.PrimaryProfileId):
                if (await LaunchProfileAsync(request.PrimaryProfileId))
                    _launcherWindow.Hide();
                return;

            case LaunchRequestKind.SplitProfiles when !string.IsNullOrWhiteSpace(request.PrimaryProfileId) &&
                                                      !string.IsNullOrWhiteSpace(request.SecondaryProfileId):
                if (await LaunchSplitAsync(request.PrimaryProfileId, request.SecondaryProfileId))
                    _launcherWindow.Hide();
                return;

            case LaunchRequestKind.Default when _settings.OpenLastWorkspaceOnStartup:
                var last = _settings.LastWorkspace;
                var opened = false;
                if (last.IsSplit &&
                    !string.IsNullOrWhiteSpace(last.PrimaryProfileId) &&
                    !string.IsNullOrWhiteSpace(last.SecondaryProfileId))
                {
                    opened = await LaunchSplitAsync(last.PrimaryProfileId, last.SecondaryProfileId);
                }
                else if (!string.IsNullOrWhiteSpace(last.PrimaryProfileId))
                {
                    opened = await LaunchProfileAsync(last.PrimaryProfileId);
                }

                if (opened)
                    _launcherWindow.Hide();
                return;
        }
    }

    private async Task HandleIpcLaunchRequestAsync(LaunchRequest request)
    {
        if (_isShuttingDown)
            return;

        switch (request.Kind)
        {
            case LaunchRequestKind.SingleProfile when !string.IsNullOrWhiteSpace(request.PrimaryProfileId):
                await LaunchProfileAsync(request.PrimaryProfileId);
                return;

            case LaunchRequestKind.SplitProfiles when !string.IsNullOrWhiteSpace(request.PrimaryProfileId) &&
                                                      !string.IsNullOrWhiteSpace(request.SecondaryProfileId):
                await LaunchSplitAsync(request.PrimaryProfileId, request.SecondaryProfileId);
                return;

            case LaunchRequestKind.Launcher:
                ShowLauncher();
                return;

            default:
                ShowLauncher();
                _shellVm.ShowToast("MuGenAI-CEF is already running — opened Launcher.", ToastLevel.Info);
                _logHub.Info("Second instance launch detected; focused Launcher.");
                return;
        }
    }

    private async Task LaunchDefaultProfileForServiceAsync(ServiceId serviceId)
    {
        var profiles = _profileStore.GetByService(serviceId);
        var target = profiles.FirstOrDefault(p => p.IsDefault) ?? profiles.FirstOrDefault();
        if (target is null)
        {
            ShowLauncher();
            return;
        }

        await LaunchProfileAsync(target.Id);
    }

    private async Task FocusOrLaunchServiceAsync(ServiceId serviceId)
    {
        var running = _workspaces.FirstOrDefault(w =>
            w.ProfileIds.Any(id => _profileStore.FindById(id)?.ServiceId == serviceId));
        if (running is not null)
        {
            var matchingId = running.ProfileIds.FirstOrDefault(id => _profileStore.FindById(id)?.ServiceId == serviceId);
            running.FocusAndSelectProfile(matchingId);
            return;
        }

        await LaunchDefaultProfileForServiceAsync(serviceId);
    }

    private void OnWorkspaceNotificationRequested(
        WorkspaceWindow sourceWindow,
        AccountProfile profile,
        NotificationSoundKind kind,
        string reason)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isShuttingDown)
                return;

            _soundService.NotifyIfBackground(
                sourceWindow,
                _shellVm.EnableSoundNotifications,
                kind,
                $"[{profile.DisplayTitle}] {reason}",
                sourceWindow.OwnsProcessId,
                profile.Id);

            _toastService.NotifyIfBackground(
                sourceWindow,
                _shellVm.EnableToastNotifications,
                profile,
                kind,
                reason,
                sourceWindow.OwnsProcessId);
        });
    }

    private void ScheduleRefreshAllWorkspacesBackgroundMonitoring()
    {
        if (_isShuttingDown)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_isShuttingDown)
                return;

            foreach (var ws in _workspaces.ToArray())
                ws.RefreshBackgroundMonitoring();
        }, DispatcherPriority.Background);
    }

    private void ToggleGlobalVisibility()
    {
        var anyVisible = _launcherWindow.IsVisible && _launcherWindow.WindowState != WindowState.Minimized
                         || _workspaces.Any(w => w.IsVisible && w.WindowState != WindowState.Minimized);

        if (anyVisible)
        {
            if (_launcherWindow.IsVisible)
                _launcherWindow.Hide();
            foreach (var ws in _workspaces)
                ws.Hide();
        }
        else if (_workspaces.Count > 0)
        {
            foreach (var ws in _workspaces)
                ws.FocusAndSelectProfile();
        }
        else
        {
            ShowLauncher();
        }
    }

    private void RefreshLauncherProfiles()
    {
        var profiles = _profileStore.GetAll();
        var running = new HashSet<string>(
            _workspaces.SelectMany(w => w.ProfileIds),
            StringComparer.OrdinalIgnoreCase);

        _launcherVm.Reload(profiles, running);
        _trayService.UpdateProfiles(profiles, running);
    }

    private void RestartApplication()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) ||
                !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(exePath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                _shellVm.ShowToast("Please restart MuGenAI-CEF manually to apply CEF performance settings.", ToastLevel.Info);
                return;
            }

            try
            {
                _shellVm.SaveSettings();
                Program.SingleInstance?.ReleaseForRestart();

                Process.Start(new ProcessStartInfo(exePath)
                {
                    WorkingDirectory = _paths.BaseDirectory,
                    UseShellExecute = true
                });

                _logHub.Info("Restarting MuGenAI-CEF to apply CEF performance settings...");
                RequestExit();
            }
            catch (Exception ex)
            {
                _logHub.Error($"Failed to restart MuGenAI-CEF: {ex.Message}");
                _shellVm.ShowToast($"Could not restart automatically: {ex.Message}", ToastLevel.Error);
            }
        });
    }

    private async Task ExitApplicationAsync()
    {
        if (_isShuttingDown)
            return;

        _isShuttingDown = true;
        _logHub.Info("Exiting MuGenAI-CEF...");

        var allBrowsersClosed = true;
        try
        {
            var workspacesSnapshot = _workspaces.ToArray();
            if (CefRuntimeBootstrap.IsInitialized && workspacesSnapshot.Length > 0)
            {
                var closeResults = await Task.WhenAll(
                    workspacesSnapshot.Select(w => w.CloseBrowsersForShutdownAsync(TimeSpan.FromSeconds(5))));
                allBrowsersClosed = closeResults.All(static closed => closed);
            }

            foreach (var ws in workspacesSnapshot)
            {
                try
                {
                    ws.Close();
                }
                catch
                {
                    // Abaikan error penutupan jendela individual saat exit.
                }
            }

            _workspaces.Clear();
            _launcherWindow.Close();
        }
        finally
        {
            DisposeServices();
            var remainingBrowsers = CefRuntimeBootstrap.ActiveBrowserCount;
            if (allBrowsersClosed && remainingBrowsers == 0)
            {
                CefRuntimeBootstrap.Shutdown();
            }
            else if (CefRuntimeBootstrap.IsInitialized)
            {
                _logHub.Warn(
                    $"Skipping CefRuntime.Shutdown() because {Math.Max(remainingBrowsers, 1)} CEF browser instance(s) did not close before timeout.");
            }
            PurgePendingDeletedFolders("shutdown");
            _desktop.Shutdown();
        }
    }

    private void ClearDeletedProfileFromLastWorkspace(string deletedProfileId)
    {
        var last = _settings.LastWorkspace;
        if (last is null)
            return;

        var changed = false;
        if (string.Equals(last.PrimaryProfileId, deletedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            last.PrimaryProfileId = null;
            last.IsSplit = false;
            changed = true;
        }

        if (string.Equals(last.SecondaryProfileId, deletedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            last.SecondaryProfileId = null;
            last.IsSplit = false;
            changed = true;
        }

        if (changed)
            _shellVm.SaveSettings();
    }

    private void PurgePendingDeletedFolders(string stage)
    {
        try
        {
            var purged = _profileStore.PurgePendingDeletedFolders();
            foreach (var folder in purged)
                _logHub.Info($"Removed deferred profile folder data\\profiles\\{folder} during {stage}.");
        }
        catch (Exception ex)
        {
            _logHub.Warn($"Failed to purge deferred profile folders during {stage}: {ex.Message}");
        }
    }

    private void DisposeServices()
    {
        if (_disposed)
            return;

        _disposed = true;
        _hotkeyService?.Dispose();
        _hotkeyService = null;
        _trayService.Dispose();
        _toastService.Dispose();
        _soundService.Dispose();
        _updateCoordinator.Dispose();
        _shellVm.Dispose();
    }
}
