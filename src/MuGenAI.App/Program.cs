using Avalonia;
using CommunityToolkit.WinUI.Notifications;
using MuGenAI.App.Browser;
using MuGenAI.App.Services;
using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;

namespace MuGenAI.App;

internal static class Program
{
    public static SingleInstanceService? SingleInstance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (CefRuntimeBootstrap.TryExecuteSubprocess(args, out var subprocessExitCode))
            return subprocessExitCode;

        var paths = new PortablePaths();
        paths.EnsureDirectories();

        using var singleInstance = SingleInstanceService.Acquire(paths.BaseDirectory);
        if (!singleInstance.IsPrimaryInstance)
        {
            var requestedService = ParseRequestedServiceFromArgs(args);
            singleInstance.SignalPrimaryInstance(requestedService);
            return 0;
        }

        SingleInstance = singleInstance;
        ProcessPerformanceHelper.DisablePowerThrottling();
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
        finally
        {
            SingleInstance = null;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                // Keep Avalonia's shell compositor separate from CEF's Chromium compositor.
                RenderingMode = [Win32RenderingMode.Software],
                CompositionMode = [Win32CompositionMode.RedirectionSurface]
            })
            .LogToTrace();

    private static ServiceId? ParseRequestedServiceFromArgs(string[] args)
    {
        foreach (var arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg))
                continue;

            try
            {
                var parsed = ToastArguments.Parse(arg);
                if (parsed.TryGetValue("service", out var rawSvc) &&
                    Enum.TryParse<ServiceId>(rawSvc, ignoreCase: true, out var svc))
                {
                    return svc;
                }
            }
            catch
            {
                // Abaikan argumen yang bukan format ToastArguments
            }
        }

        return null;
    }
}
