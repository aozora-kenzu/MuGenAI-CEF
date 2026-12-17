using Avalonia.Threading;
using MuGenAI.App.ViewModels;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Mengoordinasikan cek rilis GitHub (manual & otomatis saat startup), verifikasi SHA-256 wajib,
// serta alur Update & Restart dengan lifecycle pembatalan & disposal yang aman terhadap race condition.
public sealed class UpdateCoordinator : IDisposable
{
    private readonly MainViewModel _vm;
    private readonly UpdateService _updateService;
    private readonly Action _requestCleanExit;
    private readonly CancellationTokenSource _disposeCts = new();

    private AppUpdateCheckResult? _latestResult;
    private int _checkInProgress;
    private int _applyInProgress;
    private int _activeOperations;
    private int _disposed;
    private int _serviceDisposed;

    public UpdateCoordinator(
        MainViewModel viewModel,
        UpdateService updateService,
        Action requestCleanExit)
    {
        _vm = viewModel;
        _updateService = updateService;
        _requestCleanExit = requestCleanExit;

        _vm.CheckForUpdatesHandler = () => CheckForUpdatesAsync(silentIfUpToDate: false);
        _vm.UpdateAndRestartHandler = ApplyUpdateAndRestartAsync;
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public void ScheduleStartupCheckIfEnabled()
    {
        if (!_vm.CheckUpdatesOnStartup || IsDisposed)
            return;

        var token = _disposeCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(4), token).ConfigureAwait(false);
                if (!token.IsCancellationRequested && !IsDisposed)
                    await CheckForUpdatesAsync(silentIfUpToDate: true).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Dibatalkan secara bersih saat aplikasi ditutup sebelum delay startup selesai.
            }
        });
    }

    public async Task CheckForUpdatesAsync(bool silentIfUpToDate)
    {
        if (!TryEnterOperation())
            return;

        if (Interlocked.CompareExchange(ref _checkInProgress, 1, 0) != 0)
        {
            ExitOperation();
            return;
        }

        var token = _disposeCts.Token;
        try
        {
            await PostUiSafeAsync(() =>
            {
                _vm.IsCheckingUpdates = true;
                _vm.UpdateStatusMessage = "Checking GitHub Releases...";
            }).ConfigureAwait(false);

            var result = await _updateService.CheckForUpdatesAsync(_vm.AppVersion, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || IsDisposed)
                return;

            _latestResult = result;

            await PostUiSafeAsync(() =>
            {
                _vm.UpdateStatusMessage = result.Message;
                _vm.CanSelfUpdate = result.CanSelfUpdate;

                if (result.Success && result.UpdateAvailable)
                {
                    _vm.LogHub.Info($"Update available: v{result.LatestVersion} (current v{result.CurrentVersion}).");
                    var toastText = result.CanSelfUpdate
                        ? $"MuGenAI-CEF v{result.LatestVersion} is available — open About to update."
                        : result.Message;
                    _vm.ShowToast(toastText, result.CanSelfUpdate ? ToastLevel.Success : ToastLevel.Warning, 5000);
                }
                else if (result.Success)
                {
                    _vm.LogHub.Info(result.Message);
                    if (!silentIfUpToDate)
                        _vm.ShowToast(result.Message, ToastLevel.Info);
                }
                else
                {
                    _vm.LogHub.Warn(result.Message);
                    if (!silentIfUpToDate)
                        _vm.ShowToast(result.Message, ToastLevel.Warning);
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Pemeriksaan dibatalkan saat shutdown.
        }
        finally
        {
            await PostUiSafeAsync(() => _vm.IsCheckingUpdates = false).ConfigureAwait(false);
            Interlocked.Exchange(ref _checkInProgress, 0);
            ExitOperation();
        }
    }

    public async Task ApplyUpdateAndRestartAsync()
    {
        if (!TryEnterOperation())
            return;

        if (Interlocked.CompareExchange(ref _applyInProgress, 1, 0) != 0)
        {
            ExitOperation();
            return;
        }

        var token = _disposeCts.Token;
        try
        {
            var release = _latestResult;
            if (release is null || !release.CanSelfUpdate)
                return;

            var currentExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExe) ||
                !currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(currentExe).Equals(UpdateService.ExecutableFileName, StringComparison.OrdinalIgnoreCase))
            {
                const string msg = "Self-update is only available when running the published portable MuGenAI-CEF.exe.";
                await PostUiSafeAsync(() =>
                {
                    _vm.UpdateStatusMessage = msg;
                    _vm.ShowToast(msg, ToastLevel.Warning, 4500);
                }).ConfigureAwait(false);
                _vm.LogHub.Warn(msg);
                return;
            }

            await PostUiSafeAsync(() =>
            {
                _vm.IsApplyingUpdate = true;
                _vm.UpdateStatusMessage = $"Downloading MuGenAI-CEF v{release.LatestVersion}...";
            }).ConfigureAwait(false);

            var progress = new Progress<string>(status =>
            {
                if (!IsDisposed)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!IsDisposed)
                        {
                            _vm.UpdateStatusMessage = status;
                            _vm.StatusText = status;
                        }
                    });
                }
            });

            var stagedExePath = await _updateService.DownloadAndVerifyUpdateAsync(
                release,
                _vm.Paths.UpdatesDirectory,
                progress,
                token).ConfigureAwait(false);

            if (token.IsCancellationRequested || IsDisposed)
                return;

            _vm.LogHub.Info($"Verified update binary at {Path.GetFileName(stagedExePath)}. Launching updater...");
            await PostUiSafeAsync(() =>
            {
                _vm.UpdateStatusMessage = "Restarting to apply verified update...";
                _vm.ShowToast("Applying verified update and restarting...", ToastLevel.Success);
            }).ConfigureAwait(false);

            // Lepaskan single-instance mutex sebelum proses baru diluncurkan oleh skrip updater.
            Program.SingleInstance?.ReleaseForRestart();

            UpdateService.LaunchSelfReplaceUpdater(
                Environment.ProcessId,
                currentExe,
                stagedExePath,
                _vm.Paths.UpdatesDirectory);

            _requestCleanExit();
        }
        catch (OperationCanceledException)
        {
            // Pengunduhan update dibatalkan saat shutdown.
        }
        catch (Exception ex)
        {
            var errMsg = $"Update failed: {ex.Message}";
            _vm.LogHub.Error(errMsg);
            await PostUiSafeAsync(() =>
            {
                _vm.UpdateStatusMessage = errMsg;
                _vm.ShowToast(errMsg, ToastLevel.Error, 5000);
                _vm.IsApplyingUpdate = false;
            }).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _applyInProgress, 0);
            ExitOperation();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _vm.CheckForUpdatesHandler = null;
        _vm.UpdateAndRestartHandler = null;

        try
        {
            _disposeCts.Cancel();
        }
        catch
        {
            // Abaikan error pembatalan saat shutdown
        }

        // Tunda disposal HttpClient/UpdateService bila masih ada request aktif agar tidak terjadi ObjectDisposedException.
        TryDisposeOwnedResourcesIfIdle();
    }

    private bool TryEnterOperation()
    {
        if (IsDisposed)
            return false;

        Interlocked.Increment(ref _activeOperations);
        if (IsDisposed)
        {
            ExitOperation();
            return false;
        }

        return true;
    }

    private void ExitOperation()
    {
        if (Interlocked.Decrement(ref _activeOperations) == 0 && IsDisposed)
            TryDisposeOwnedResourcesIfIdle();
    }

    private void TryDisposeOwnedResourcesIfIdle()
    {
        if (Volatile.Read(ref _activeOperations) != 0)
            return;

        if (Interlocked.Exchange(ref _serviceDisposed, 1) != 0)
            return;

        _updateService.Dispose();
        _disposeCts.Dispose();
    }

    private async Task PostUiSafeAsync(Action action)
    {
        if (IsDisposed)
            return;

        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsDisposed)
                    action();
            });
        }
        catch
        {
            // Dispatcher dapat sudah berhenti ketika aplikasi sedang shutdown.
        }
    }
}
