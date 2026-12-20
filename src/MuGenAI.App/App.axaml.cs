using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MuGenAI.App.Services;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App;

public partial class App : Application
{
    private AppShellCoordinator? _coordinator;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = new PortablePaths();
            paths.EnsureDirectories();

            var settingsStore = new SettingsStore(paths);
            var settings = settingsStore.LoadSettings();
            var profileStore = new ProfileStore(paths);
            var logHub = new LogHub(paths);
            var infoVer = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
                ?? "2.1.2";
            var plusIdx = infoVer.IndexOf('+');
            var appVersion = plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
            logHub.Info($"MuGenAI-CEF v{appVersion} starting in portable multi-account mode.");

            var launchRequest = Program.InitialLaunchRequest.Kind != LaunchRequestKind.Default
                ? Program.InitialLaunchRequest
                : LaunchArgumentParser.ParseCommandLine(desktop.Args);

            _coordinator = new AppShellCoordinator(
                desktop,
                paths,
                settingsStore,
                profileStore,
                settings,
                logHub);
            _coordinator.Start(launchRequest);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
