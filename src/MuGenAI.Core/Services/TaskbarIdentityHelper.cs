using System.Security.Cryptography;
using System.Text;
using MuGenAI.Core.Models;

namespace MuGenAI.Core.Services;

// Builds Windows Taskbar AppUserModelIDs, relaunch commands, dynamic toast logo filenames,
// and per-window foreground/background evaluation for multi-window notifications.
public static class TaskbarIdentityHelper
{
    public const string LauncherAppId = "AKZTeam.MuGenAI-CEF.Launcher";
    private const int MaxAppIdLength = 120;

    public static string BuildProfileAppId(string profileId)
    {
        var safe = SanitizeToken(profileId);
        var candidate = $"AKZTeam.MuGenAI-CEF.Profile.{safe}";
        if (candidate.Length <= MaxAppIdLength)
            return candidate;

        var hash = ComputeShortHash(profileId);
        return $"AKZTeam.MuGenAI-CEF.Profile.{safe[..Math.Min(safe.Length, 48)]}.{hash}";
    }

    public static string BuildSplitAppId(string leftProfileId, string rightProfileId)
    {
        var leftSafe = SanitizeToken(leftProfileId);
        var rightSafe = SanitizeToken(rightProfileId);
        var candidate = $"AKZTeam.MuGenAI-CEF.Split.{leftSafe}.{rightSafe}";
        if (candidate.Length <= MaxAppIdLength)
            return candidate;

        var hash = ComputeShortHash($"{leftProfileId}|{rightProfileId}");
        return $"AKZTeam.MuGenAI-CEF.Split.{hash}";
    }

    public static string BuildSplitIconFileName(string leftProfileId, string rightProfileId)
    {
        var hash = ComputeShortHash($"{leftProfileId.Trim().ToLowerInvariant()}|{rightProfileId.Trim().ToLowerInvariant()}");
        return $"split-{hash}.ico";
    }

    // Names each Windows Toast PNG logo by service + normalized badge color so editing a profile's
    // badge color automatically bypasses Windows Notification Center's file-path image cache.
    public static string BuildToastLogoFileName(AccountProfile profile) =>
        BuildToastLogoFileName(profile.ServiceId, profile.AccentColor);

    public static string BuildToastLogoFileName(ServiceId serviceId, string? accentColor)
    {
        var serviceToken = serviceId == ServiceId.Gemini ? "gemini" : "muse";
        var normalizedHex = ProfileColorPalette.NormalizeColor(accentColor, serviceId)
            .TrimStart('#')
            .ToLowerInvariant();
        return $"toast-{serviceToken}-{normalizedHex}.png";
    }

    // Determines whether a specific workspace window is in the background or tray.
    // Compares top-level HWNDs (not just Environment.ProcessId) so switching from Gemini
    // to another MuGenAI-CEF window (e.g., Muse or Launcher) correctly treats Gemini as background.
    public static bool EvaluateWindowBackgroundState(
        bool isVisible,
        bool isMinimized,
        nint targetHwnd,
        nint foregroundHwnd,
        nint foregroundRootHwnd,
        nint foregroundRootOwnerHwnd,
        uint foregroundProcessId,
        uint currentProcessId,
        Func<uint, bool>? isWindowOwnedProcess = null)
    {
        if (!isVisible || isMinimized)
            return true;

        if (foregroundHwnd == 0)
            return true;

        if (targetHwnd != 0 &&
            (foregroundHwnd == targetHwnd ||
             foregroundRootHwnd == targetHwnd ||
             foregroundRootOwnerHwnd == targetHwnd))
        {
            return false;
        }

        // Allow detached child browser windows owned by this specific workspace window to count as foreground,
        // while never treating other Avalonia windows sharing currentProcessId as foreground.
        if (foregroundProcessId != 0 &&
            foregroundProcessId != currentProcessId &&
            isWindowOwnedProcess is not null &&
            isWindowOwnedProcess(foregroundProcessId))
        {
            return false;
        }

        return true;
    }

    public static string BuildRelaunchCommand(string? executablePath, string arguments)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            return string.Empty;

        var trimmed = executablePath.Trim();
        return string.IsNullOrWhiteSpace(arguments)
            ? $"\"{trimmed}\""
            : $"\"{trimmed}\" {arguments.Trim()}";
    }

    public static string BuildWorkspaceDisplayName(AccountProfile primary, AccountProfile? secondary) =>
        secondary is null
            ? primary.DisplayTitle
            : $"{primary.DisplayTitle} + {secondary.DisplayTitle}";

    private static string SanitizeToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "default";

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
                sb.Append(ch);
            else
                sb.Append('_');
        }

        var result = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(result) ? "default" : result;
    }

    private static string ComputeShortHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input.Trim().ToLowerInvariant()));
        return Convert.ToHexString(bytes)[..12].ToLowerInvariant();
    }
}
