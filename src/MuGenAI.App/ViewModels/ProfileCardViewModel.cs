using Avalonia.Media;
using MuGenAI.Core.Models;

namespace MuGenAI.App.ViewModels;

public sealed class ProfileCardViewModel
{
    private static readonly IBrush RunningFgBrush = new SolidColorBrush(Color.Parse("#3fb950"));
    private static readonly IBrush RunningBgBrush = new SolidColorBrush(Color.Parse("#152b1d"));
    private static readonly IBrush IdleFgBrush = new SolidColorBrush(Color.Parse("#8b949e"));
    private static readonly IBrush IdleBgBrush = new SolidColorBrush(Color.Parse("#0d1117"));
    private static readonly IBrush IdleBorderBrush = new SolidColorBrush(Color.Parse("#30363d"));

    public ProfileCardViewModel(AccountProfile profile, bool isRunning, int totalProfileCount)
    {
        Profile = profile.Clone();
        IsRunning = isRunning;
        CanDelete = !isRunning && totalProfileCount > 1;
        AccentBrush = ParseBrush(profile.AccentColor, ProfileColorPalette.GetDefaultColor(profile.ServiceId));
    }

    public AccountProfile Profile { get; }
    public string Id => Profile.Id;
    public string Name => Profile.Name;
    public ServiceId ServiceId => Profile.ServiceId;
    public string ServiceDisplayName => Profile.Service.DisplayName;
    public string ServiceIconName => Profile.ServiceId == ServiceId.Gemini ? "gemini" : "muse";
    public string FolderName => Profile.FolderName;
    public string FolderDisplay => $"data\\profiles\\{Profile.FolderName}";
    public string DisplayTitle => Profile.DisplayTitle;
    public bool IsDefault => Profile.IsDefault;
    public bool IsRunning { get; }
    public bool CanDelete { get; }

    public IBrush AccentBrush { get; }
    public string StatusLabel => IsRunning ? "Running" : "Idle";
    public string PrimaryActionLabel => IsRunning ? "Focus" : "Launch";
    public IBrush StatusForeground => IsRunning ? RunningFgBrush : IdleFgBrush;
    public IBrush StatusBackground => IsRunning ? RunningBgBrush : IdleBgBrush;
    public IBrush StatusBorderBrush => IsRunning ? RunningFgBrush : IdleBorderBrush;

    public string LastUsedDisplay
    {
        get
        {
            if (!Profile.LastUsedUtc.HasValue)
                return "Never launched";

            var local = Profile.LastUsedUtc.Value.ToLocalTime();
            var age = DateTimeOffset.Now - local;
            if (age.TotalMinutes < 1)
                return "Active just now";
            if (age.TotalHours < 1)
                return $"Used {(int)age.TotalMinutes}m ago";
            if (age.TotalDays < 1)
                return $"Used {(int)age.TotalHours}h ago";
            return $"Used {local:yyyy-MM-dd HH:mm}";
        }
    }

    public override string ToString() => DisplayTitle;

    private static IBrush ParseBrush(string? hex, string fallbackHex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex, out var parsed))
            return new SolidColorBrush(parsed);

        return new SolidColorBrush(Color.Parse(fallbackHex));
    }
}
