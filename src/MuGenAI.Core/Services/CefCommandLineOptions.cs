using MuGenAI.Core.Models;

namespace MuGenAI.Core.Services;

public sealed record CefSwitchEntry(string Name, string? Value = null)
{
    public string Formatted => string.IsNullOrEmpty(Value) ? Name : $"{Name}={Value}";
}

// Membangun daftar switch command-line Chromium/CEF berdasarkan pengaturan performa pengguna.
public static class CefCommandLineOptions
{
    public static IReadOnlyList<CefSwitchEntry> GetSwitchEntries(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var switches = new List<CefSwitchEntry>
        {
            new("disable-background-timer-throttling"),
            new("disable-backgrounding-occluded-windows"),
            new("disable-renderer-backgrounding"),
            new("disable-features", "CalculateNativeWinOcclusion")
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
