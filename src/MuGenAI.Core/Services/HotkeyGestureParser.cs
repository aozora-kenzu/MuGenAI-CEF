namespace MuGenAI.Core.Services;

// Mengurai string shortcut global (mis. "Ctrl+Alt+M") menjadi flag modifier Win32 dan Virtual-Key code.
public sealed record ParsedHotkey(uint Modifiers, uint VirtualKey, string NormalizedGesture);

public static class HotkeyGestureParser
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    public static ParsedHotkey ParseOrDefault(string? gesture)
    {
        if (TryParse(gesture, out var parsed))
            return parsed;

        return new ParsedHotkey(ModControl | ModAlt | ModNoRepeat, (uint)'M', "Ctrl+Alt+M");
    }

    public static bool TryParse(string? gesture, out ParsedHotkey parsed)
    {
        parsed = default!;
        if (string.IsNullOrWhiteSpace(gesture))
            return false;

        uint modifiers = 0;
        uint? vk = null;
        string? keyLabel = null;

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in parts)
        {
            var token = raw.ToUpperInvariant();
            switch (token)
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModControl;
                    break;
                case "ALT":
                    modifiers |= ModAlt;
                    break;
                case "SHIFT":
                    modifiers |= ModShift;
                    break;
                case "WIN":
                case "META":
                    modifiers |= ModWin;
                    break;
                default:
                    if (vk is not null)
                        return false;
                    if (!TryParseVirtualKey(token, out var keyCode, out var label))
                        return false;
                    vk = keyCode;
                    keyLabel = label;
                    break;
            }
        }

        if (modifiers == 0 || vk is null || keyLabel is null)
            return false;

        var labels = new List<string>(4);
        if ((modifiers & ModControl) != 0) labels.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) labels.Add("Alt");
        if ((modifiers & ModShift) != 0) labels.Add("Shift");
        if ((modifiers & ModWin) != 0) labels.Add("Win");
        labels.Add(keyLabel);

        parsed = new ParsedHotkey(modifiers | ModNoRepeat, vk.Value, string.Join('+', labels));
        return true;
    }

    private static bool TryParseVirtualKey(string token, out uint vk, out string label)
    {
        vk = 0;
        label = string.Empty;

        if (token.Length == 1)
        {
            var c = token[0];
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
            {
                vk = c;
                label = token;
                return true;
            }
        }

        if (token.StartsWith('F') && int.TryParse(token[1..], out var fn) && fn is >= 1 and <= 12)
        {
            vk = (uint)(0x70 + fn - 1);
            label = $"F{fn}";
            return true;
        }

        return false;
    }
}
