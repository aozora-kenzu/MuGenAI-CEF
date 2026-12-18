using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

public enum NotificationSoundKind
{
    TaskCompleted,
    AttentionRequired
}

// Pemutar suara notifikasi portabel (zero-dependency via winmm.dll PlaySound + aset WAV tertanam di memori).
// Suara HANYA diputar ketika jendela profil pemicu berada di background (tertutup jendela lain, termasuk jendela
// MuGenAI-CEF lainnya seperti Muse/Launcher), diminimize, atau tersembunyi di System Tray.
public sealed class SoundNotificationService : IDisposable
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;
    private const uint GaRoot = 2;
    private const uint GaRootOwner = 3;
    private const string EmbeddedNotificationAssetUri = "avares://MuGenAI-CEF/Assets/mixkit-positive-notification-951.wav";

    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan MinGlobalPlaybackGap = TimeSpan.FromMilliseconds(400);

    private readonly LogHub? _logHub;
    private readonly object _sync = new();
    private readonly Dictionary<(string ProfileKey, NotificationSoundKind Kind), DateTimeOffset> _lastPlayed = new();
    private DateTimeOffset _lastAnyPlayed = DateTimeOffset.MinValue;

    private GCHandle _completedHandle;
    private GCHandle _attentionHandle;
    private bool _sharedHandle;
    private bool _disposed;

    public SoundNotificationService(LogHub? logHub = null)
    {
        _logHub = logHub;

        // Muat aset WAV notifikasi tertanam sekali saja dan pin di memori untuk pemutaran SND_ASYNC yang aman.
        var embeddedWav = TryLoadEmbeddedNotificationWav();
        if (embeddedWav is not null)
        {
            _completedHandle = GCHandle.Alloc(embeddedWav, GCHandleType.Pinned);
            _attentionHandle = _completedHandle;
            _sharedHandle = true;
            return;
        }

        // Fallback ke sintesis PCM WAV jika aset tertanam tidak tersedia.
        var completedWav = BuildChimeWav([(659.25, 110, 0.24), (880.00, 150, 0.22)], gapMs: 25);
        var attentionWav = BuildChimeWav([(587.33, 95, 0.26), (783.99, 95, 0.24), (587.33, 120, 0.22)], gapMs: 35);

        _completedHandle = GCHandle.Alloc(completedWav, GCHandleType.Pinned);
        _attentionHandle = GCHandle.Alloc(attentionWav, GCHandleType.Pinned);
    }

    public static bool IsWindowInBackgroundOrTray(Window window, Func<uint, bool>? isWindowOwnedProcess = null)
    {
        var isVisible = window.IsVisible;
        var isMinimized = window.WindowState == WindowState.Minimized;
        if (!isVisible || isMinimized)
            return true;

        var fgHwnd = GetForegroundWindow();
        if (fgHwnd == IntPtr.Zero)
            return true;

        var targetHwnd = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var fgRootHwnd = GetAncestor(fgHwnd, GaRoot);
        var fgRootOwnerHwnd = GetAncestor(fgHwnd, GaRootOwner);
        _ = GetWindowThreadProcessId(fgHwnd, out var foregroundPid);

        return TaskbarIdentityHelper.EvaluateWindowBackgroundState(
            isVisible: isVisible,
            isMinimized: isMinimized,
            targetHwnd: targetHwnd,
            foregroundHwnd: fgHwnd,
            foregroundRootHwnd: fgRootHwnd,
            foregroundRootOwnerHwnd: fgRootOwnerHwnd,
            foregroundProcessId: foregroundPid,
            currentProcessId: (uint)Environment.ProcessId,
            isWindowOwnedProcess: isWindowOwnedProcess);
    }

    public static bool IsApplicationInBackgroundOrTray(Window window, Func<uint, bool>? isWindowOwnedProcess = null) =>
        IsWindowInBackgroundOrTray(window, isWindowOwnedProcess);

    public bool NotifyIfBackground(
        Window window,
        bool enabled,
        NotificationSoundKind kind,
        string? reason = null,
        Func<uint, bool>? isWindowOwnedProcess = null,
        string? profileKey = null)
    {
        if (_disposed || !enabled)
            return false;

        if (!IsWindowInBackgroundOrTray(window, isWindowOwnedProcess))
            return false;

        var normalizedProfile = string.IsNullOrWhiteSpace(profileKey)
            ? "default"
            : profileKey.Trim().ToLowerInvariant();

        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var key = (normalizedProfile, kind);
            if (_lastPlayed.TryGetValue(key, out var last) && now - last < Cooldown)
                return false;

            if (now - _lastAnyPlayed < MinGlobalPlaybackGap)
                return false;

            _lastPlayed[key] = now;
            _lastAnyPlayed = now;
        }

        try
        {
            var ptr = kind == NotificationSoundKind.AttentionRequired
                ? _attentionHandle.AddrOfPinnedObject()
                : _completedHandle.AddrOfPinnedObject();

            PlaySound(ptr, IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);

            if (!string.IsNullOrWhiteSpace(reason))
                _logHub?.Info($"[Sound] Played {kind} alert (background/tray): {reason}");

            return true;
        }
        catch (Exception ex)
        {
            _logHub?.Warn($"[Sound] Failed to play notification sound: {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
        }
        catch
        {
            // Abaikan error saat shutdown
        }

        if (_completedHandle.IsAllocated)
            _completedHandle.Free();
        if (!_sharedHandle && _attentionHandle.IsAllocated)
            _attentionHandle.Free();
    }

    private byte[]? TryLoadEmbeddedNotificationWav()
    {
        try
        {
            var uri = new Uri(EmbeddedNotificationAssetUri);
            if (!AssetLoader.Exists(uri))
                return null;

            using var stream = AssetLoader.Open(uri);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var bytes = ms.ToArray();
            if (bytes.Length >= 44)
                return bytes;
        }
        catch (Exception ex)
        {
            _logHub?.Warn($"[Sound] Failed to load embedded notification WAV; using fallback chime: {ex.Message}");
        }

        return null;
    }

    // Sintesis WAV 16-bit mono 22050 Hz dengan envelope fade-in/out agar suara halus tanpa bunyi klik.
    private static byte[] BuildChimeWav(IReadOnlyList<(double FreqHz, int DurationMs, double Volume)> notes, int gapMs)
    {
        const int sampleRate = 22050;
        const short bitsPerSample = 16;
        const short channels = 1;

        var gapSamples = (int)(sampleRate * (gapMs / 1000.0));
        var totalSamples = 0;
        for (var i = 0; i < notes.Count; i++)
        {
            totalSamples += (int)(sampleRate * (notes[i].DurationMs / 1000.0));
            if (i + 1 < notes.Count)
                totalSamples += gapSamples;
        }

        var pcm = new short[totalSamples];
        var cursor = 0;

        for (var n = 0; n < notes.Count; n++)
        {
            var (freq, durMs, vol) = notes[n];
            var count = (int)(sampleRate * (durMs / 1000.0));
            var attackSamples = Math.Max(1, Math.Min(count / 6, (int)(sampleRate * 0.012)));

            for (var i = 0; i < count && cursor < totalSamples; i++, cursor++)
            {
                var t = i / (double)sampleRate;
                var env = i < attackSamples
                    ? i / (double)attackSamples
                    : Math.Pow(1.0 - (i - attackSamples) / (double)Math.Max(1, count - attackSamples), 1.6);

                // Nada fundamental + harmonik kedua lembut
                var sample = Math.Sin(2.0 * Math.PI * freq * t) * 0.85
                           + Math.Sin(2.0 * Math.PI * freq * 2.0 * t) * 0.15;

                pcm[cursor] = (short)Math.Clamp(sample * env * vol * short.MaxValue, short.MinValue, short.MaxValue);
            }

            if (n + 1 < notes.Count)
                cursor += gapSamples;
        }

        var dataBytes = pcm.Length * sizeof(short);
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(sampleRate * channels * (bitsPerSample / 8));
        bw.Write((short)(channels * (bitsPerSample / 8)));
        bw.Write(bitsPerSample);
        bw.Write("data"u8);
        bw.Write(dataBytes);

        foreach (var s in pcm)
            bw.Write(s);

        return ms.ToArray();
    }

    [DllImport("winmm.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
