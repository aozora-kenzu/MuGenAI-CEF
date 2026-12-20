using Avalonia;
using CommunityToolkit.WinUI.Notifications;
using MuGenAI.App.Browser;
using MuGenAI.App.Services;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.App;

internal static class Program
{
    public static SingleInstanceService? SingleInstance { get; private set; }
    public static LaunchRequest InitialLaunchRequest { get; private set; } = new(LaunchRequestKind.Default);

    [STAThread]
    public static int Main(string[] args)
    {
        // Matikan EcoQoS/power throttling Windows sebelum bercabang ke subprocess CEF
        // agar proses browser, GPU, dan renderer tidak terkena pembatasan frame Efficiency Mode.
        ProcessPerformanceHelper.DisablePowerThrottling();

        if (CefRuntimeBootstrap.TryExecuteSubprocess(args, out var subprocessExitCode))
            return subprocessExitCode;

        var paths = new PortablePaths();
        paths.EnsureDirectories();

        var launchRequest = ResolveLaunchRequest(args);

        using var singleInstance = SingleInstanceService.Acquire(paths.BaseDirectory);
        if (!singleInstance.IsPrimaryInstance)
        {
            singleInstance.SignalPrimaryInstance(launchRequest);
            return 0;
        }

        var startupSettings = new SettingsStore(paths).LoadSettings();

        SingleInstance = singleInstance;
        InitialLaunchRequest = launchRequest;
        try
        {
            BuildAvaloniaApp(startupSettings.DisableDirectComposition).StartWithClassicDesktopLifetime(args);
            return 0;
        }
        finally
        {
            SingleInstance = null;
        }
    }

    public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(disableDirectComposition: false);

    public static AppBuilder BuildAvaloniaApp(bool disableDirectComposition)
    {
        var win32Options = disableDirectComposition
            ? new Win32PlatformOptions
            {
                // Fallback kompatibilitas saat pengguna secara eksplisit menonaktifkan DirectComposition.
                RenderingMode = [Win32RenderingMode.Software],
                CompositionMode = [Win32CompositionMode.RedirectionSurface]
            }
            : new Win32PlatformOptions
            {
                // Gunakan DirectComposition ringan secara langsung (tanpa layer WinRT WinUIComposition)
                // untuk menghindari perebutan kompositor tambahan dengan child HWND DirectComposition CEF pada iGPU.
                RenderingMode = [Win32RenderingMode.AngleEgl, Win32RenderingMode.Software],
                CompositionMode =
                [
                    Win32CompositionMode.DirectComposition,
                    Win32CompositionMode.RedirectionSurface
                ]
            };

        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(win32Options)
            .LogToTrace();
    }

    internal static LaunchRequest ResolveLaunchRequest(string[]? args)
    {
        var cliRequest = LaunchArgumentParser.ParseCommandLine(args);
        if (cliRequest.Kind != LaunchRequestKind.Default)
            return cliRequest;

        if (args is null)
            return cliRequest;

        foreach (var arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg))
                continue;

            try
            {
                var parsed = ToastArguments.Parse(arg);
                if (parsed.TryGetValue("profile", out var rawProfile) && ProfileStore.IsSafeProfileId(rawProfile))
                    return new LaunchRequest(LaunchRequestKind.SingleProfile, rawProfile.Trim());

                if (parsed.TryGetValue("service", out var rawSvc) &&
                    Enum.TryParse<ServiceId>(rawSvc, ignoreCase: true, out var svc))
                {
                    var defaultId = svc == ServiceId.Gemini
                        ? ProfileStore.DefaultGeminiProfileId
                        : ProfileStore.DefaultMuseProfileId;
                    return new LaunchRequest(LaunchRequestKind.SingleProfile, defaultId);
                }
            }
            catch
            {
                // Abaikan argumen yang bukan berformat ToastArguments.
            }
        }

        return cliRequest;
    }
}
