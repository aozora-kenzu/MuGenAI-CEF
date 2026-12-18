namespace MuGenAI.Core.Models;

public sealed class AppSettings
{
    public ServiceId ActiveService { get; set; } = ServiceId.Muse;
    public bool SplitView { get; set; } = false;
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public bool ShowLiveLogs { get; set; } = false;
    public bool EnableGlobalHotkey { get; set; } = true;
    public string GlobalHotkeyGesture { get; set; } = "Ctrl+Alt+M";
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool EnableSoundNotifications { get; set; } = true;
    public bool EnableToastNotifications { get; set; } = true;
    public bool DisableGpuVsync { get; set; } = false;
    public bool EnableGpuRasterZeroCopy { get; set; } = false;
    public bool DisableDirectComposition { get; set; } = false;
    public bool ReducedMotion { get; set; } = false;
    public bool ForceSmoothAnimations { get; set; } = true;
    public bool SleepInactiveTab { get; set; } = false;
    public bool OpenLastWorkspaceOnStartup { get; set; } = false;
    public LastWorkspaceState LastWorkspace { get; set; } = new();
    public double ZoomMuse { get; set; } = 1.0;
    public double ZoomGemini { get; set; } = 1.0;

    public double GetZoom(ServiceId id) => id switch
    {
        ServiceId.Gemini => Math.Clamp(ZoomGemini, 0.5, 2.0),
        _ => Math.Clamp(ZoomMuse, 0.5, 2.0)
    };

    public double SetZoom(ServiceId id, double value)
    {
        var clamped = Math.Round(Math.Clamp(value, 0.5, 2.0), 2);
        if (id == ServiceId.Gemini)
            ZoomGemini = clamped;
        else
            ZoomMuse = clamped;

        return clamped;
    }
}

public sealed class LastWorkspaceState
{
    public bool IsSplit { get; set; } = false;
    public string? PrimaryProfileId { get; set; }
    public string? SecondaryProfileId { get; set; }
}

public sealed class WindowStateData
{
    public int? X { get; set; }
    public int? Y { get; set; }
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 820;
    public bool IsMaximized { get; set; } = false;
}
