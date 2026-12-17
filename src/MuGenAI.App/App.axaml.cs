using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MuGenAI.App.Browser;
using MuGenAI.App.Services;
using MuGenAI.App.ViewModels;
using MuGenAI.App.Views;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App;

public partial class App : Application
{
    private UpdateCoordinator? _updateCoordinator;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = new PortablePaths();
            paths.EnsureDirectories();

            var settingsStore = new SettingsStore(paths);
            var settings = settingsStore.LoadSettings();
            var logHub = new LogHub(paths);
            logHub.Info("MuGenAI-CEF starting in portable mode.");

            var viewModel = new MainViewModel(paths, settingsStore, settings, logHub);
            var hostManager = new BrowserHostManager(paths, logHub, settings);
            var windowStateService = new WindowStateService(settingsStore, logHub);
            var trayService = new TrayIconService(logHub);

            var mainWindow = new MainWindow(viewModel, hostManager, windowStateService, trayService);
            _updateCoordinator = new UpdateCoordinator(
                viewModel,
                new UpdateService(),
                mainWindow.RequestExit);

            mainWindow.Opened += (_, _) => _updateCoordinator?.ScheduleStartupCheckIfEnabled();
            mainWindow.Closed += (_, _) =>
            {
                _updateCoordinator?.Dispose();
                _updateCoordinator = null;
            };

            desktop.MainWindow = mainWindow;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

            Program.SingleInstance?.StartListening(mainWindow.FocusFromSecondInstance);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
