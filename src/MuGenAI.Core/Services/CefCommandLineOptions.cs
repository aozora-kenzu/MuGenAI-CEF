using MuGenAI.Core.Models;

namespace MuGenAI.Core.Services;

public sealed record CefSwitchEntry(string Name, string? Value = null)
{
    public string Formatted => string.IsNullOrEmpty(Value) ? Name : $"{Name}={Value}";
}

// Builds Chromium/CEF command-line switches for smooth rendering, multi-thread rasterization,
// trimmed Chrome background subsystems (Electron-like footprint), and user-configurable GPU options.
public static class CefCommandLineOptions
{
    public const string DefaultDisabledFeatures =
        "CalculateNativeWinOcclusion," +
        "DropInputEventsWhilePaintHolding," +
        "ScreenAIOCREnabled," +
        "SpareRendererForSitePerProcess," +
        "LocalNetworkAccessChecks," +
        "OptimizationHints," +
        "OptimizationGuideModelDownloading," +
        "AutofillServerCommunication," +
        "MediaRouter," +
        "DialMediaRouteProvider," +
        "GlobalMediaControls," +
        "Translate";

    public static IReadOnlyList<CefSwitchEntry> GetSwitchEntries(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var switches = new List<CefSwitchEntry>
        {
            // Keep rendering responsive and align frame pacing with Gemini Desktop (Electron).
            new("disable-background-timer-throttling"),
            new("disable-backgrounding-occluded-windows"),
            new("disable-renderer-backgrounding"),
            new("disable-features", DefaultDisabledFeatures),
            new("enable-main-frame-before-activation"),
            new("num-raster-threads", "2"),
            new("process-per-site"),
            new("wm-window-animations-disabled"),
            new("enable-smooth-scrolling"),
            new("ignore-gpu-blocklist"),
            new("use-angle", "d3d11"),

            // Trim unused Chrome background services (component updater, sync, extensions,
            // phishing DOM classifiers, telemetry) so CEF stays as lean as Electron.
            new("disable-component-update"),
            new("disable-background-networking"),
            new("disable-sync"),
            new("disable-extensions"),
            new("disable-client-side-phishing-detection"),
            new("disable-domain-reliability"),
            new("no-pings")
        };

        if (settings.DisableGpuVsync)
            switches.Add(new("disable-gpu-vsync"));

        if (settings.EnableGpuRasterZeroCopy)
        {
            switches.Add(new("enable-gpu-rasterization"));
            switches.Add(new("enable-zero-copy"));
        }

        if (settings.DisableDirectComposition)
            switches.Add(new("disable-direct-composition"));

        return switches;
    }

    public static IReadOnlyList<string> GetSwitches(AppSettings settings) =>
        GetSwitchEntries(settings).Select(static entry => entry.Formatted).ToArray();
}
