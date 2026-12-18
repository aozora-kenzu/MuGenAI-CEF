using MuGenAI.Core.Models;
using MuGenAI.Core.Paths;
using MuGenAI.Core.Services;

namespace MuGenAI.Core.Tests;

public sealed class Stage3ShellCoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "MuGenAI_Stage3_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void AppSettings_ZoomIsClampedPerService()
    {
        var settings = new AppSettings();

        Assert.Equal(2.0, settings.SetZoom(ServiceId.Muse, 3.5));
        Assert.Equal(0.5, settings.SetZoom(ServiceId.Gemini, 0.1));
        Assert.Equal(2.0, settings.GetZoom(ServiceId.Muse));
        Assert.Equal(0.5, settings.GetZoom(ServiceId.Gemini));
    }

    [Fact]
    public void AppSettings_ForceSmoothAnimationsDefaultsTrueAndPersists()
    {
        var paths = new PortablePaths(_tempDir);
        var store = new SettingsStore(paths);

        var defaults = store.LoadSettings();
        Assert.True(defaults.ForceSmoothAnimations);
        Assert.False(defaults.ReducedMotion);

        defaults.ForceSmoothAnimations = false;
        defaults.ReducedMotion = true;
        store.SaveSettings(defaults);

        var reloaded = store.LoadSettings();
        Assert.False(reloaded.ForceSmoothAnimations);
        Assert.True(reloaded.ReducedMotion);
    }

    [Fact]
    public void HotkeyGestureParser_ParsesValidGesturesAndFallsBackSafely()
    {
        Assert.True(HotkeyGestureParser.TryParse("ctrl+alt+a", out var parsed));
        Assert.Equal("Ctrl+Alt+A", parsed.NormalizedGesture);
        Assert.Equal((uint)'A', parsed.VirtualKey);
        Assert.Equal(HotkeyGestureParser.ModControl | HotkeyGestureParser.ModAlt | HotkeyGestureParser.ModNoRepeat, parsed.Modifiers);

        var fallback = HotkeyGestureParser.ParseOrDefault("invalid-gesture");
        Assert.Equal("Ctrl+Alt+M", fallback.NormalizedGesture);
    }

    [Fact]
    public void LogHub_RedactsSensitiveValuesAndRaisesEvents()
    {
        var paths = new PortablePaths(_tempDir);
        var hub = new LogHub(paths);
        LogEntry? captured = null;
        hub.EntryAdded += (_, entry) => captured = entry;

        hub.Info("Auth header Bearer secretToken12345 and api_key=sk_live_abc999");

        Assert.NotNull(captured);
        Assert.DoesNotContain("secretToken12345", captured!.Message);
        Assert.DoesNotContain("sk_live_abc999", captured.Message);
        Assert.Contains("[REDACTED]", captured.Message);
        Assert.Single(hub.GetSnapshot());
    }

    [Fact]
    public void ShortcutKeyMapper_MapsCtrlShortcutsAndIgnoresOtherModifiers()
    {
        Assert.True(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.Vk1, true, false, false, out var a1));
        Assert.Equal(AppShortcutAction.SelectMuse, a1);

        Assert.True(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.Vk2, true, false, false, out var a2));
        Assert.Equal(AppShortcutAction.SelectGemini, a2);

        Assert.True(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.Vk3, true, false, false, out var a3));
        Assert.Equal(AppShortcutAction.ToggleSplit, a3);

        Assert.True(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.VkR, true, false, false, out var ar));
        Assert.Equal(AppShortcutAction.Reload, ar);

        Assert.True(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.VkL, true, false, false, out var al));
        Assert.Equal(AppShortcutAction.ToggleLiveLogs, al);

        Assert.True(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.VkQ, true, false, false, out var aq));
        Assert.Equal(AppShortcutAction.Exit, aq);

        // Jangan cegat jika tanpa Ctrl, atau memakai Shift/Alt (mis. AltGr / Ctrl+Shift+R).
        Assert.False(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.VkL, false, false, false, out _));
        Assert.False(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.VkR, true, false, true, out _));
        Assert.False(ShortcutKeyMapper.TryMapCtrlShortcut(ShortcutKeyMapper.Vk1, true, true, false, out _));
        Assert.False(ShortcutKeyMapper.TryMapCtrlShortcut(0x43, true, false, false, out _)); // Ctrl+C
    }

    [Fact]
    public void CefCommandLineOptions_AppliesPerformanceFlagsAndSeparatesKeyValueSwitches()
    {
        var defaultEntries = CefCommandLineOptions.GetSwitchEntries(new AppSettings());
        Assert.Contains(defaultEntries, e => e.Name == "disable-background-timer-throttling" && e.Value is null);
        Assert.Contains(defaultEntries, e => e.Name == "disable-renderer-backgrounding" && e.Value is null);
        Assert.Contains(defaultEntries, e => e.Name == "disable-features" && e.Value == CefCommandLineOptions.DefaultDisabledFeatures);
        Assert.Contains(defaultEntries, e => e.Name == "enable-main-frame-before-activation" && e.Value is null);
        Assert.Contains(defaultEntries, e => e.Name == "num-raster-threads" && e.Value == "2");
        Assert.Contains(defaultEntries, e => e.Name == "process-per-site" && e.Value is null);
        Assert.Contains(defaultEntries, e => e.Name == "wm-window-animations-disabled" && e.Value is null);
        Assert.Contains(defaultEntries, e => e.Name == "enable-smooth-scrolling" && e.Value is null);
        Assert.Contains(defaultEntries, e => e.Name == "ignore-gpu-blocklist" && e.Value is null);
        Assert.Contains(defaultEntries, e => e.Name == "use-angle" && e.Value == "d3d11");

        var defaultArgs = CefCommandLineOptions.GetSwitches(new AppSettings());
        Assert.Contains($"disable-features={CefCommandLineOptions.DefaultDisabledFeatures}", defaultArgs);
        Assert.Contains("enable-main-frame-before-activation", defaultArgs);
        Assert.Contains("num-raster-threads=2", defaultArgs);
        Assert.Contains("process-per-site", defaultArgs);
        Assert.Contains("wm-window-animations-disabled", defaultArgs);
        Assert.Contains("enable-smooth-scrolling", defaultArgs);
        Assert.Contains("ignore-gpu-blocklist", defaultArgs);
        Assert.Contains("use-angle=d3d11", defaultArgs);
        Assert.Contains("disable-component-update", defaultArgs);
        Assert.Contains("disable-background-networking", defaultArgs);
        Assert.Contains("disable-sync", defaultArgs);
        Assert.Contains("disable-extensions", defaultArgs);
        Assert.Contains("disable-client-side-phishing-detection", defaultArgs);
        Assert.Contains("disable-domain-reliability", defaultArgs);
        Assert.Contains("no-pings", defaultArgs);
        Assert.DoesNotContain("disable-gpu-vsync", defaultArgs);
        Assert.DoesNotContain("enable-zero-copy", defaultArgs);
        Assert.DoesNotContain("disable-direct-composition", defaultArgs);

        var tuned = new AppSettings
        {
            DisableGpuVsync = true,
            EnableGpuRasterZeroCopy = true,
            DisableDirectComposition = true
        };
        var tunedArgs = CefCommandLineOptions.GetSwitches(tuned);
        Assert.Contains("disable-gpu-vsync", tunedArgs);
        Assert.Contains("enable-gpu-rasterization", tunedArgs);
        Assert.Contains("enable-zero-copy", tunedArgs);
        Assert.Contains("disable-direct-composition", tunedArgs);
    }

    [Fact]
    public void CefRuntimeFileValidator_DetectsMissingFilesVersionMismatchAndPassesWhenComplete()
    {
        var missingResult = CefRuntimeFileValidator.ValidateDirectory(Path.Combine(_tempDir, "does-not-exist"));
        Assert.False(missingResult.IsValid);
        Assert.Equal(CefRuntimeFileValidator.RequiredRelativeFiles.Count, missingResult.MissingFiles.Count);
        Assert.Contains("Download CEF Runtime", missingResult.BuildErrorMessage(_tempDir));

        var runtimeDir = Path.Combine(_tempDir, "cef-runtime");
        Directory.CreateDirectory(runtimeDir);
        File.WriteAllText(Path.Combine(runtimeDir, "libcef.dll"), "stub");

        var partialResult = CefRuntimeFileValidator.ValidateDirectory(runtimeDir);
        Assert.False(partialResult.IsValid);
        Assert.DoesNotContain("libcef.dll", partialResult.MissingFiles);
        Assert.Contains("locales/en-US.pak", partialResult.MissingFiles);

        foreach (var rel in CefRuntimeFileValidator.RequiredRelativeFiles)
        {
            var full = Path.Combine(runtimeDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "stub");
        }

        // Tanpa .cef-version harus dianggap mismatch bila requireVersionMatch = true.
        var noMarkerResult = CefRuntimeFileValidator.ValidateDirectory(runtimeDir, requireVersionMatch: true);
        Assert.False(noMarkerResult.IsValid);
        Assert.Empty(noMarkerResult.MissingFiles);
        Assert.True(noMarkerResult.VersionMismatch);

        // Versi berbeda juga harus ditolak.
        var markerPath = Path.Combine(runtimeDir, CefRuntimeFileValidator.VersionMarkerFileName);
        File.WriteAllText(markerPath, "140.0.1\r\n");
        var wrongVersionResult = CefRuntimeFileValidator.ValidateDirectory(runtimeDir, requireVersionMatch: true);
        Assert.False(wrongVersionResult.IsValid);
        Assert.True(wrongVersionResult.VersionMismatch);
        Assert.Equal("140.0.1", wrongVersionResult.InstalledVersion);
        Assert.Contains("mismatch", wrongVersionResult.BuildErrorMessage(runtimeDir), StringComparison.OrdinalIgnoreCase);

        // Versi cocok dan seluruh berkas lengkap -> valid.
        File.WriteAllText(markerPath, CefRuntimeFileValidator.ExpectedRuntimeVersion + "\r\n");
        var completeResult = CefRuntimeFileValidator.ValidateDirectory(runtimeDir, requireVersionMatch: true);
        Assert.True(completeResult.IsValid);
        Assert.Empty(completeResult.MissingFiles);
        Assert.False(completeResult.VersionMismatch);
        Assert.Equal(CefRuntimeFileValidator.ExpectedRuntimeVersion, completeResult.InstalledVersion);
        Assert.Equal(string.Empty, completeResult.BuildErrorMessage(runtimeDir));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
