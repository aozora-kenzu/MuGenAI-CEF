using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using MuGenAI.Core.Models;

namespace MuGenAI.App.Services;

// Menjamin hanya satu instance MuGenAI per direktori portabel menggunakan Named Mutex + Named Pipe IPC.
// Jika instance kedua dibuka, sinyal "SHOW" (atau "SHOW:<ServiceId>") dikirim ke instance aktif lalu instance kedua keluar bersih.
public sealed class SingleInstanceService : IDisposable
{
    private const string ShowSignal = "SHOW";
    private const string ShowServicePrefix = "SHOW:";

    private readonly string _pipeName;
    private readonly Mutex _mutex;
    private bool _mutexOwned;
    private CancellationTokenSource? _listenerCts;
    private bool _disposed;

    private SingleInstanceService(string pipeName, Mutex mutex, bool isPrimary)
    {
        _pipeName = pipeName;
        _mutex = mutex;
        _mutexOwned = isPrimary;
        IsPrimaryInstance = isPrimary;
    }

    public bool IsPrimaryInstance { get; }

    public static SingleInstanceService Acquire(string portableBaseDirectory)
    {
        var key = ComputeLocationKey(portableBaseDirectory);
        var mutexName = $"Local\\MuGenAI-CEF-Mutex-{key}";
        var pipeName = $"MuGenAI-CEF-IPC-{key}";

        var mutex = new Mutex(initiallyOwned: false, mutexName, out _);
        bool acquired;
        try
        {
            // Tunggu singkat agar alur Update & Restart dapat mengambil alih lock dengan mulus.
            acquired = mutex.WaitOne(TimeSpan.FromSeconds(2));
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        return new SingleInstanceService(pipeName, mutex, acquired);
    }

    public bool SignalPrimaryInstance(ServiceId? targetService = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(timeout: 1500);
            using var writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: false);
            var payload = targetService.HasValue ? $"{ShowServicePrefix}{targetService.Value}" : ShowSignal;
            writer.WriteLine(payload);
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartListening(Action<ServiceId?> onShowRequested)
    {
        if (!IsPrimaryInstance || _disposed || _listenerCts is not null)
            return;

        _listenerCts = new CancellationTokenSource();
        var token = _listenerCts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.In,
                        maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                    var raw = (await reader.ReadLineAsync(token))?.Trim();
                    if (string.IsNullOrEmpty(raw))
                        continue;

                    if (raw.Equals(ShowSignal, StringComparison.OrdinalIgnoreCase))
                    {
                        onShowRequested(null);
                    }
                    else if (raw.StartsWith(ShowServicePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        var svcText = raw[ShowServicePrefix.Length..].Trim();
                        ServiceId? parsed = Enum.TryParse<ServiceId>(svcText, ignoreCase: true, out var svc) ? svc : null;
                        onShowRequested(parsed);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    try
                    {
                        await Task.Delay(250, token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }, token);
    }

    // Lepaskan mutex & hentikan listener sebelum proses Update & Restart meluncurkan binary baru.
    public void ReleaseForRestart()
    {
        StopListener();
        ReleaseMutexOnce();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        StopListener();
        ReleaseMutexOnce();
        _mutex.Dispose();
    }

    private void StopListener()
    {
        if (_listenerCts is null)
            return;

        try
        {
            _listenerCts.Cancel();
        }
        catch
        {
            // Abaikan error cancel saat shutdown
        }
        _listenerCts.Dispose();
        _listenerCts = null;
    }

    private void ReleaseMutexOnce()
    {
        if (!_mutexOwned)
            return;

        _mutexOwned = false;
        try
        {
            _mutex.ReleaseMutex();
        }
        catch
        {
            // Abaikan jika mutex sudah tidak dimiliki thread ini
        }
    }

    private static string ComputeLocationKey(string path)
    {
        var normalized = Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash)[..12];
    }
}
