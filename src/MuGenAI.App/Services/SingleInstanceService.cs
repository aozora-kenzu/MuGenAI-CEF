using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using MuGenAI.Core.Services;

namespace MuGenAI.App.Services;

// Ensures a single MuGenAI-CEF instance per portable directory using a Named Mutex + Named Pipe IPC.
// Second-instance launches (CLI --profile/--split/--launcher or Windows toast clicks) forward a LaunchRequest
// to the running instance and exit cleanly.
public sealed class SingleInstanceService : IDisposable
{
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
            // Short wait so Update & Restart handoff can acquire the mutex smoothly.
            acquired = mutex.WaitOne(TimeSpan.FromSeconds(2));
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        return new SingleInstanceService(pipeName, mutex, acquired);
    }

    public bool SignalPrimaryInstance(LaunchRequest request)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(timeout: 1500);
            using var writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: false);
            var payload = LaunchArgumentParser.SerializeIpcCommand(request);
            writer.WriteLine(payload);
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartListening(Action<LaunchRequest> onLaunchRequested)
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

                    var parsed = LaunchArgumentParser.ParseIpcCommand(raw);
                    onLaunchRequested(parsed);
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

    // Release mutex & stop listener before Update & Restart spawns the new binary.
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
            // Ignore cancellation errors during shutdown.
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
            // Ignore if mutex is no longer owned by this thread.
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
