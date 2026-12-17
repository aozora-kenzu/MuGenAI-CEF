namespace MuGenAI.Core.Services;

public enum LaunchRequestKind
{
    Default,
    Launcher,
    SingleProfile,
    SplitProfiles
}

public sealed record LaunchRequest(
    LaunchRequestKind Kind,
    string? PrimaryProfileId = null,
    string? SecondaryProfileId = null);

// Parses command-line launch arguments and single-instance IPC payloads for multi-account routing.
public static class LaunchArgumentParser
{
    public static LaunchRequest ParseCommandLine(string[]? args)
    {
        if (args is null || args.Length == 0)
            return new LaunchRequest(LaunchRequestKind.Default);

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i]?.Trim();
            if (string.IsNullOrEmpty(arg))
                continue;

            if (arg.Equals("--launcher", StringComparison.OrdinalIgnoreCase))
                return new LaunchRequest(LaunchRequestKind.Launcher);

            if (arg.Equals("--profile", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var id = args[i + 1]?.Trim();
                if (ProfileStore.IsSafeProfileId(id))
                    return new LaunchRequest(LaunchRequestKind.SingleProfile, id);
            }

            if (arg.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase))
            {
                var id = arg["--profile=".Length..].Trim();
                if (ProfileStore.IsSafeProfileId(id))
                    return new LaunchRequest(LaunchRequestKind.SingleProfile, id);
            }

            if (arg.Equals("--split", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (TryParseSplitPair(args[i + 1], ',', out var left, out var right))
                    return new LaunchRequest(LaunchRequestKind.SplitProfiles, left, right);
            }

            if (arg.StartsWith("--split=", StringComparison.OrdinalIgnoreCase))
            {
                var value = arg["--split=".Length..];
                if (TryParseSplitPair(value, ',', out var left, out var right))
                    return new LaunchRequest(LaunchRequestKind.SplitProfiles, left, right);
            }
        }

        return new LaunchRequest(LaunchRequestKind.Default);
    }

    public static string SerializeIpcCommand(LaunchRequest request) => request.Kind switch
    {
        LaunchRequestKind.Launcher => "LAUNCHER",
        LaunchRequestKind.SingleProfile when ProfileStore.IsSafeProfileId(request.PrimaryProfileId)
            => $"PROFILE:{request.PrimaryProfileId}",
        LaunchRequestKind.SplitProfiles when ProfileStore.IsSafeProfileId(request.PrimaryProfileId) &&
                                             ProfileStore.IsSafeProfileId(request.SecondaryProfileId)
            => $"SPLIT:{request.PrimaryProfileId}:{request.SecondaryProfileId}",
        _ => "FOCUS"
    };

    public static LaunchRequest ParseIpcCommand(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return new LaunchRequest(LaunchRequestKind.Default);

        var trimmed = message.Trim();
        if (trimmed.Equals("LAUNCHER", StringComparison.OrdinalIgnoreCase))
            return new LaunchRequest(LaunchRequestKind.Launcher);

        if (trimmed.StartsWith("PROFILE:", StringComparison.OrdinalIgnoreCase))
        {
            var id = trimmed["PROFILE:".Length..].Trim();
            if (ProfileStore.IsSafeProfileId(id))
                return new LaunchRequest(LaunchRequestKind.SingleProfile, id);
        }

        if (trimmed.StartsWith("SPLIT:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed["SPLIT:".Length..];
            if (TryParseSplitPair(rest, ':', out var left, out var right))
                return new LaunchRequest(LaunchRequestKind.SplitProfiles, left, right);
        }

        return new LaunchRequest(LaunchRequestKind.Default);
    }

    private static bool TryParseSplitPair(string? raw, char separator, out string left, out string right)
    {
        left = string.Empty;
        right = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var parts = raw.Split(separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
            return false;

        if (!ProfileStore.IsSafeProfileId(parts[0]) || !ProfileStore.IsSafeProfileId(parts[1]))
            return false;

        if (parts[0].Equals(parts[1], StringComparison.OrdinalIgnoreCase))
            return false;

        left = parts[0];
        right = parts[1];
        return true;
    }
}
