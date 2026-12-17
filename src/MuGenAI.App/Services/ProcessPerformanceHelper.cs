using System.Runtime.InteropServices;

namespace MuGenAI.App.Services;

// Menonaktifkan Windows EcoQoS (Efficiency Mode) dan pembatasan resolusi timer pada proses MuGenAI-CEF
// agar proses induk dan proses turunan CEF tidak terkena throttling penjadwalan frame di Windows 11.
internal static class ProcessPerformanceHelper
{
    private const int ProcessPowerThrottlingInfoClass = 4;
    private const uint ProcessPowerThrottlingCurrentVersion = 1;
    private const uint ProcessPowerThrottlingExecutionSpeed = 0x1;
    private const uint ProcessPowerThrottlingIgnoreTimerResolution = 0x4;

    public static void DisablePowerThrottling()
    {
        // Panggil terpisah agar tetap kompatibel di Windows 10 lama (yang belum mengenal flag IgnoreTimerResolution 0x4).
        TryDisableFlag(ProcessPowerThrottlingExecutionSpeed);
        TryDisableFlag(ProcessPowerThrottlingIgnoreTimerResolution);
    }

    private static void TryDisableFlag(uint controlMask)
    {
        try
        {
            var state = new ProcessPowerThrottlingState
            {
                Version = ProcessPowerThrottlingCurrentVersion,
                ControlMask = controlMask,
                StateMask = 0
            };

            _ = SetProcessInformation(
                GetCurrentProcess(),
                ProcessPowerThrottlingInfoClass,
                ref state,
                (uint)Marshal.SizeOf<ProcessPowerThrottlingState>());
        }
        catch
        {
            // Bersifat best-effort; tidak boleh menghambat startup aplikasi pada versi Windows lama.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessPowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref ProcessPowerThrottlingState processInformation,
        uint processInformationSize);
}
