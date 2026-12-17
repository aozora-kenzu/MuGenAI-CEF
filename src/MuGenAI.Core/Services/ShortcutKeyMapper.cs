using MuGenAI.Core.Models;

namespace MuGenAI.Core.Services;

// Pemetaan tombol virtual Win32 untuk pintasan Ctrl+1/2/3/R/L/Q dari WebView2 AcceleratorKeyPressed.
public static class ShortcutKeyMapper
{
    public const uint Vk1 = 0x31;
    public const uint Vk2 = 0x32;
    public const uint Vk3 = 0x33;
    public const uint VkL = 0x4C;
    public const uint VkQ = 0x51;
    public const uint VkR = 0x52;

    public static bool TryMapCtrlShortcut(
        uint virtualKey,
        bool isCtrlPressed,
        bool isAltPressed,
        bool isShiftPressed,
        out AppShortcutAction action)
    {
        action = default;

        // Hanya cocokkan Ctrl murni (tanpa Alt atau Shift) agar Ctrl+Shift+R / AltGr tidak terganggu.
        if (!isCtrlPressed || isAltPressed || isShiftPressed)
            return false;

        switch (virtualKey)
        {
            case Vk1:
                action = AppShortcutAction.SelectMuse;
                return true;
            case Vk2:
                action = AppShortcutAction.SelectGemini;
                return true;
            case Vk3:
                action = AppShortcutAction.ToggleSplit;
                return true;
            case VkR:
                action = AppShortcutAction.Reload;
                return true;
            case VkL:
                action = AppShortcutAction.ToggleLiveLogs;
                return true;
            case VkQ:
                action = AppShortcutAction.Exit;
                return true;
            default:
                return false;
        }
    }
}
