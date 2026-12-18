using System.Security.Cryptography;
using System.Text;
using MuGenAI.Core.Models;

namespace MuGenAI.Core.Services;

// Builds Windows Taskbar AppUserModelIDs and relaunch commands so the Launcher and each
// profile / split workspace appear as separate, independently pinnable taskbar buttons.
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
